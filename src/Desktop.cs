using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using DrawingPoint = System.Drawing.Point;
using Screen = System.Windows.Forms.Screen;

namespace QingYi;

// 只与当前用户桌面交互，无需管理员、服务或轮询全局键盘。
internal static class Desktop
{
    internal const int Hotkey = 0x0312;
    internal const int MouseHook = 14, Down = 0x201, Up = 0x202;
    internal delegate nint Hook(int code, nint message, nint data);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32")] internal static extern bool GetCursorPos(out DrawingPoint point);
    [DllImport("user32")] internal static extern nint WindowFromPoint(DrawingPoint point);
    [DllImport("user32")] internal static extern nint GetAncestor(nint hwnd, int flags);
    [DllImport("user32")] internal static extern bool SetForegroundWindow(nint window);
    [DllImport("user32")] internal static extern uint GetDoubleClickTime();
    [DllImport("user32")] internal static extern bool SetWindowPos(nint handle, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] internal static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport("user32")] internal static extern int SetWindowLongW(nint hwnd, int index, int value);
    [DllImport("user32")] internal static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32")] internal static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32")] internal static extern nint SetWindowsHookExW(int id, Hook callback, nint module, uint tid);
    [DllImport("user32")] internal static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] internal static extern nint CallNextHookEx(nint hook, int code, nint msg, nint data);
    [DllImport("kernel32")] internal static extern nint GetModuleHandleW(nint name);
    [DllImport("user32")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")] internal static extern nint GetClipboardOwner();
    [DllImport("user32")] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] internal static extern short GetAsyncKeyState(int code);
    [DllImport("user32")] internal static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder name, int max);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Bounds rect);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32")] private static extern nint MonitorFromPoint(DrawingPoint p, uint flags);
    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    internal struct Input
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }

    public static string Class(nint hwnd) { var s = new StringBuilder(256); GetClassName(hwnd, s, s.Capacity); return s.ToString(); }
    public static bool IsOwn(nint hwnd) { GetWindowThreadProcessId(hwnd, out var id); return id == Environment.ProcessId; }
    public static DrawingPoint Cursor { get { GetCursorPos(out var p); return p; } }
    public static bool Contains(nint hwnd, DrawingPoint p) => hwnd != 0 && GetWindowRect(hwnd, out var b) &&
        p.X >= b.Left && p.X < b.Right && p.Y >= b.Top && p.Y < b.Bottom;
    public static double Scale(DrawingPoint p) => GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;

    // 在目标显示器按物理像素定位；弹窗向下空间不足时改为上方，避免被任务栏截断。
    public static void Place(Window w, DrawingPoint p, bool center, int offset = 18)
    {
        var handle = new WindowInteropHelper(w).EnsureHandle();
        var rect = Screen.FromPoint(p).WorkingArea;
        double scale = Scale(p);
        w.MaxHeight = Math.Max(150, rect.Height / scale - 8);
        w.MaxWidth = Math.Max(180, rect.Width / scale - 6);
        w.UpdateLayout();
        var width = (int)Math.Ceiling((w.ActualWidth > 0 ? w.ActualWidth : w.Width) * scale);
        var height = (int)Math.Ceiling((w.ActualHeight > 0 ? w.ActualHeight : w.Height) * scale);
        var x = center ? rect.Left + (rect.Width - width) / 2 : p.X - (width > 100 ? (int)(40 * scale) : 0);
        var y = center ? rect.Top + (rect.Height - height) / 2 : p.Y + (int)(scale * offset);
        if (!center && y + height > rect.Bottom) y = p.Y - height - (int)(scale * offset);
        x = Math.Clamp(x, rect.Left, Math.Max(rect.Left, rect.Right - width));
        y = Math.Clamp(y, rect.Top, Math.Max(rect.Top, rect.Bottom - height));
        SetWindowPos(handle, 0, x, y, 0, 0, 0x15);
    }

    internal static bool Dark(string theme) => theme == "深色" || (theme == "跟随系统" &&
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0);

    private static string StartupPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "QingYi.lnk");
    public static bool StartsWithWindows() => File.Exists(StartupPath);
    public static void SetStartup(bool enabled) => SetShortcut(enabled, StartupPath);

    // 用户主动开启时创建单个当前用户启动快捷方式，卸载程序只清理这一个文件。
    internal static void SetShortcut(bool enabled, string file)
    {
        if (!enabled) { File.Delete(file); return; }
        var type = Type.GetTypeFromProgID("WScript.Shell", true)!;
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic link = shell.CreateShortcut(file);
            try
            {
                link.TargetPath = Environment.ProcessPath!;
                link.Arguments = "--background";
                link.WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath!)!;
                link.Description = "轻译";
                link.Save();
            }
            finally { Marshal.FinalReleaseComObject(link); }
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}

// 使用独立消息窗口持有全局快捷键，注册新组合失败时仍保留旧组合。
internal sealed class Shortcut : IDisposable
{
    private readonly HwndSource source;
    private string? current;
    private int id;
    public event Action? Pressed;
    public Shortcut()
    {
        source = new HwndSource(new HwndSourceParameters("QingYi.Shortcut") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        source.AddHook(Handle);
    }
    private nint Handle(nint hwnd, int message, nint param, nint other, ref bool handled)
    {
        if (message == Desktop.Hotkey && param == id) { handled = true; Pressed?.Invoke(); }
        return 0;
    }
    public bool Set(string combo)
    {
        if (combo == current) return true;
        int next = id == 1 ? 2 : 1;
        uint mods = 0x4000u | (combo.Contains("Alt") ? 1u : 0u) | (combo.Contains("Ctrl") ? 2u : 0u) | (combo.Contains("Shift") ? 4u : 0u);
        if (!Desktop.RegisterHotKey(source.Handle, next, mods, combo[^1])) return false;
        if (id != 0) Desktop.UnregisterHotKey(source.Handle, id);
        id = next; current = combo;
        return true;
    }
    public void Dispose()
    {
        if (id != 0) Desktop.UnregisterHotKey(source.Handle, id);
        source.Dispose();
    }
}
