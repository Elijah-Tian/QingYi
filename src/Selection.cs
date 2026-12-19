using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using PointPx = System.Drawing.Point;

namespace QingYi;

internal sealed record Pick(nint Window, PointPx Point, string? Text);

// 鼠标钩子只处理位置与时间。跨进程 UIA 调用在后台线程执行，绝不在钩子内等待。
internal sealed class Selection : IDisposable
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Desktop.Hook proc;
    private nint hook;
    private PointPx down, prior;
    private long last;
    private bool twice;
    private int generation;
    private readonly SemaphoreSlim readers = new(2);
    public event Action<Pick>? Offer;
    public event Action? Dismiss;
    public nint BadgeHandle { get; set; }
    public Selection() { proc = Mouse; }
    public bool Enable(bool on)
    {
        if (on && hook == 0) hook = Desktop.SetWindowsHookExW(Desktop.MouseHook, proc, Desktop.GetModuleHandleW(0), 0);
        if (!on && hook != 0) { Desktop.UnhookWindowsHookEx(hook); hook = 0; Cancel(); }
        return !on || hook != 0;
    }
    public void Cancel() { generation++; Dismiss?.Invoke(); }
    private nint Mouse(int code, nint msg, nint data)
    {
        if (code >= 0 && msg is Desktop.Down or Desktop.Up or 0x204 or 0x207 or 0x20A)
        {
            var p = Marshal.PtrToStructure<PointPx>(data);
            if (!Desktop.IsWindowVisible(BadgeHandle) || !Desktop.Contains(BadgeHandle, p))
            {
                if (msg == Desktop.Down)
                {
                    long now = Environment.TickCount64;
                    twice = now - last <= Desktop.GetDoubleClickTime() && Math.Abs(prior.X - p.X) < 6 && Math.Abs(prior.Y - p.Y) < 6;
                    last = now; prior = down = p;
                }
                if (msg != Desktop.Up) dispatcher.BeginInvoke(Cancel, DispatcherPriority.Input);
                else if (twice || Math.Abs(down.X - p.X) > 3 || Math.Abs(down.Y - p.Y) > 3)
                {
                    var begin = down;
                    dispatcher.BeginInvoke(() => Check(begin, p), DispatcherPriority.Input);
                }
            }
        }
        return Desktop.CallNextHookEx(hook, code, msg, data);
    }

    // 按下与松开须属于同一前台窗口，避开桌面、托盘、滑块拖动和应用自身。
    internal async void Check(PointPx start, PointPx p)
    {
        int version = generation;
        var hwnd = Desktop.GetForegroundWindow();
        if (hwnd == 0 || Desktop.IsOwn(hwnd) || Desktop.Class(hwnd) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "#32768") return;
        await Task.Delay(120);
        if (version != generation || hwnd != Desktop.GetForegroundWindow() || !Desktop.Contains(hwnd, start) || !Desktop.Contains(hwnd, p)) return;
        if (!readers.Wait(0)) return;
        var read = Task.Run(() =>
        {
            try { return ReadSelection(hwnd, p); }
            catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException or ArgumentException or NotSupportedException or UnauthorizedAccessException) { return null; }
            finally { readers.Release(); }
        });
        if (await Task.WhenAny(read, Task.Delay(1300)) != read || !read.IsCompletedSuccessfully || version != generation || hwnd != Desktop.GetForegroundWindow()) return;
        var pick = await read;
        if (pick != null && version == generation) Offer?.Invoke(pick);
    }

    // 首选文本模式的精确选区；仅在浏览器等兼容目标中允许用户点击后再复制。
    private static Pick? ReadSelection(nint hwnd, PointPx p)
    {
        var focus = AutomationElement.FocusedElement;
        var at = AutomationElement.FromPoint(new System.Windows.Point(p.X, p.Y));
        if (focus?.Current.IsPassword == true || at?.Current.IsPassword == true) return null;
        if (Desktop.GetAncestor(Desktop.WindowFromPoint(p), 2) != hwnd) return null;
        bool editable = false;
        foreach (var first in new[] { at, focus })
        {
            var node = first;
            for (int depth = 0; depth < 9 && node != null; depth++)
            {
                var type = node.Current.ControlType;
                if (node.Current.IsPassword || type == ControlType.Slider || type == ControlType.ScrollBar) return null;
                if (type == ControlType.Text || type == ControlType.Document || type == ControlType.Edit) editable = true;
                if (node.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) && pattern is TextPattern tp &&
                    tp.SupportedTextSelection != SupportedTextSelection.None)
                {
                    foreach (var range in tp.GetSelection())
                    {
                        var value = range.GetText(Catalog.TextLimit + 1);
                        if (string.IsNullOrWhiteSpace(value)) continue;
                        var boxes = range.GetBoundingRectangles();
                        if (boxes.Length > 0 && !boxes.Any(r => r.Left - 64 <= p.X && p.X <= r.Right + 64 && r.Top - 40 <= p.Y && p.Y <= r.Bottom + 40)) continue;
                        return new(hwnd, p, value);
                    }
                }
                if (type == ControlType.Window) break;
                node = TreeWalker.ControlViewWalker.GetParent(node);
            }
        }
        // 只对可识别的文本区域提供兼容复制。终端内 Ctrl+C 有中断命令的含义，始终禁用。
        var cls = Desktop.Class(hwnd);
        if (editable && (cls.StartsWith("Chrome_WidgetWin") || cls is "MozillaWindowClass" or "OpusApp" or "WeChatMainWndForPC"))
            return new(hwnd, p, null);
        return null;
    }

    // 只有用户点击且原窗口仍处于前台时才模拟复制。剪贴板变化时不覆盖其他应用的新内容。
    public static async Task<string> Resolve(Pick pick)
    {
        if (pick.Text != null) return pick.Text;
        if (pick.Window != Desktop.GetForegroundWindow() || new[] { 0x11, 0x12, 0x10, 0x5B, 0x5C }.Any(k => Desktop.GetAsyncKeyState(k) < 0))
            throw new UserError("选区已变化，请重新选择文字。");
        try
        {
            Desktop.GetWindowThreadProcessId(pick.Window, out var expectedPid);
            var version = Desktop.GetClipboardSequenceNumber();
            var old = Clipboard.GetDataObject();
            var backup = new DataObject();
            if (old != null)
            {
                foreach (var format in old.GetFormats(false))
                {
                    var value = old.GetData(format, false);
                    if (value != null) backup.SetData(format, value, false);
                }
            }
            if (version != Desktop.GetClipboardSequenceNumber() || pick.Window != Desktop.GetForegroundWindow())
                throw new UserError("剪贴板正在使用，请重新选择文字。");
            Desktop.Input Key(ushort key, bool up = false) => new() { Type = 1, Key = key, Flags = up ? 2u : 0u };
            if (Desktop.SendInput(4, [Key(17), Key(67), Key(67, true), Key(17, true)], Marshal.SizeOf<Desktop.Input>()) != 4)
                throw new UserError("当前应用不允许复制，请使用快捷输入。");
            for (int i = 0; i < 25; i++)
            {
                await Task.Delay(20);
                if (Desktop.GetClipboardSequenceNumber() == version) continue;
                if (pick.Window != Desktop.GetForegroundWindow()) break;
                var copied = Desktop.GetClipboardSequenceNumber();
                Desktop.GetWindowThreadProcessId(Desktop.GetClipboardOwner(), out var owner);
                if (expectedPid == 0 || owner != expectedPid) break;
                string text = Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(text)) break;
                if (copied != Desktop.GetClipboardSequenceNumber()) break;
                if (old == null) Clipboard.Clear(); else Clipboard.SetDataObject(backup, true);
                return text;
            }
        }
        catch (ExternalException) { }
        throw new UserError("未读到选中文字，请复制后在快捷输入框中翻译。");
    }
    public void Dispose() => Enable(false);
}
