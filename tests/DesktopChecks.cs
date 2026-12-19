using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using QingYi;
using Panel = QingYi.Panel;
using Px = System.Drawing.Point;

internal static class DesktopChecks
{
    [DllImport("user32")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] private static extern void mouse_event(uint f, int x, int y, uint buttons, nuint info);
    [DllImport("user32")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint info);

    // 单独的可控文本进程。鼠标和按键测试只作用于此窗口和临时翻译面板。
    internal static int Fixture()
    {
        var app = new Application();
        var text = new TextBox { Text = "branch", FontSize = 30, Padding = new Thickness(20), FontFamily = new FontFamily("Consolas") };
        var target = new Window { Content = text, Title = "轻译 · 模拟文本选区", Width = 440, Height = 200, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen };

        target.ContentRendered += (_, _) =>
        {
            target.Activate(); text.Focus();
            Task.Run(() => { Console.ReadLine(); app.Dispatcher.Invoke(() => { text.SelectAll(); Console.WriteLine(text.SelectionLength); Console.Out.Flush(); }); });
            var begin = text.PointToScreen(new Point(23, 38));
            var end = text.PointToScreen(new Point(145, 39));
            Console.WriteLine($"{(int)begin.X},{(int)begin.Y},{(int)end.X},{(int)end.Y}");
            Console.Out.Flush();
        };
        return app.Run(target);
    }
    private static void Assert(bool b, string name)
    {
        if (!b) throw new Exception("FAIL " + name);
        Console.WriteLine("PASS " + name);
    }
    private static async Task Await(Func<bool> test, int ms = 3000)
    {
        for (int i = 0; i < ms / 30 && !test(); i++) await Task.Delay(30);
    }
    private static void Key(byte k) { keybd_event(k, 0, 0, 0); keybd_event(k, 0, 2, 0); }
    internal static int Run()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/QingYi;component/Style.xaml", UriKind.Relative) });
        var temp = Directory.CreateTempSubdirectory();
        using var store = new History(Path.Combine(temp.FullName, "check.sqlite"));
        using var codex = new Codex();
        var prefs = new Preferences { Model = "fixture", Welcomed = true };
        var q = Query.Create("branch", prefs, prefs.Model);
        store.Store(q, new Answer("英语", "简体中文", "word", "树枝", ""));
        var panel = new Panel(store, codex, prefs, (p, _) => p);
        var badge = new Badge();
        using var reader = new Selection { BadgeHandle = badge.Prepare() };
        using var keys = new Shortcut();
        var initial = Desktop.Cursor;
        var launch = new ProcessStartInfo(Environment.ProcessPath!) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath!) == "dotnet") launch.ArgumentList.Add(typeof(Program).Assembly.Location);
        launch.ArgumentList.Add("--fixture");
        using var child = Process.Start(launch)!;
        int code = 0;
        async Task Flow()
        {
            Pick? pick = null;
            reader.Offer += value => { pick = value; badge.Offer(value); };
            reader.Dismiss += badge.Dismiss;
            badge.Confirmed += value => panel.ShowSelection(value.Text!, value.Point);
            keys.Pressed += panel.ShowEditor;
            Assert(reader.Enable(true) && keys.Set("Ctrl + Alt + Q"), "监听鼠标和热键");
            var line = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
            int[] points = line!.Split(',').Select(int.Parse).ToArray();
            var (x, y, end) = (points[0], points[1], points[2]);
            await Task.Delay(250);
            var under = Desktop.WindowFromPoint(new(x, y));
            Desktop.GetWindowThreadProcessId(under, out var targetPid);
            Console.WriteLine($"target={child.Id}, found={targetPid}, {x},{y} to {end}");
            Assert(targetPid == child.Id, "坐标在受控测试窗口");
            SetCursorPos(x, y);
            await Task.Delay(70);
            mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0);
            await Task.Delay((int)Desktop.GetDoubleClickTime() + 100);
            var foreground = Desktop.GetForegroundWindow();
            Desktop.GetWindowThreadProcessId(foreground, out var pid);
            Assert(pid == child.Id && Desktop.Contains(foreground, new(x, y)), "测试窗口前台");
            SetCursorPos(x, y); await Task.Delay(50); Console.WriteLine("mouse=" + Desktop.Cursor);
            var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
            void MoveMouse(int tx, int ty) => mouse_event(0xC001, (int)((tx - screen.Left + .5) * 65536 / screen.Width), (int)((ty - screen.Top + .5) * 65536 / screen.Height), 0, 0);
            MoveMouse(x, y);
            mouse_event(2, 0, 0, 0, 0);
            try { await Task.Delay(80); for (int i = 1; i <= 8; i++) { MoveMouse(x + (end - x) * i / 8, y); await Task.Delay(45); } }
            finally { mouse_event(4, 0, 0, 0, 0); }
            await Await(() => badge.IsVisible, 1600);
            if (pick?.Text == "branch") Console.WriteLine("PASS real drag");
            else if (Desktop.GetForegroundWindow() == foreground)
            {
                // 有些远程桌面会合并拖动消息，补测真实的双击选词。
                MoveMouse(x + 30, y);
                await Task.Delay(50);
                for (int i = 0; i < 2; i++) { mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0); await Task.Delay(85); }
                await Await(() => badge.IsVisible, 1700);
                if (pick?.Text == "branch") Console.WriteLine("PASS real double-click");
            }
            if (pick?.Text != "branch")
            {
                Console.WriteLine("fallback test using explicit fixture selection");
                child.StandardInput.WriteLine("select"); child.StandardInput.Flush();
                Console.WriteLine("fixture selected=" + await child.StandardOutput.ReadLineAsync());
                reader.Check(new(x, y), new(end, y));
                await Await(() => badge.IsVisible);
            }
            Assert(badge.IsVisible && pick?.Text == "branch", "跨进程 UIA 选区读取 branch");
            Assert(Desktop.GetForegroundWindow() == foreground && !panel.IsVisible && store.Peek(q.Key)!.Hits == 1, "只选中时不调用翻译、不抢焦点");
            var center = badge.PointToScreen(new Point(23, 23));
            SetCursorPos((int)center.X, (int)center.Y);
            await Task.Delay(120);
            Assert(Desktop.IsOwn(Desktop.WindowFromPoint(Desktop.Cursor)), "图标点击命中");
            mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0);
            await Await(() => panel.Result.IsVisible);
            Assert(panel.IsActive && panel.MainText.Text == "树枝" && store.Peek(q.Key)!.Hits == 2, "图标点击后浮窗显示");
            Key(27);
            await Await(() => !panel.IsVisible);
            Assert(!panel.IsVisible, "Esc 关闭");
            Desktop.SetForegroundWindow(foreground);
            await Task.Delay(120);
            Assert(Desktop.GetForegroundWindow() == foreground, "回到受控窗口");
            keybd_event(17, 0, 0, 0); keybd_event(18, 0, 0, 0); Key(81); keybd_event(18, 0, 2, 0); keybd_event(17, 0, 2, 0);
            await Await(() => panel.IsVisible && panel.IsActive);
            Assert(panel.IsActive && panel.Editor.IsKeyboardFocusWithin, "快捷键唤回并自动聚焦");
            panel.Editor.Text = "branch";
            panel.Editor.CaretIndex = 6;
            keybd_event(16, 0, 0, 0); Key(13); keybd_event(16, 0, 2, 0);
            await Task.Delay(200);
            Assert(panel.Editor.Text.Contains('\n') && !panel.Result.IsVisible, "Shift+Enter 换行");
            Assert(panel.IsActive, "输入焦点仍在临时窗口");
            Key(13);
            await Await(() => panel.Result.IsVisible);
            Assert(panel.Result.IsVisible && store.Peek(q.Key)!.Hits == 3, "Enter 提交翻译");
        }
        app.Dispatcher.BeginInvoke(async () =>
        {
            try { await Flow(); }
            catch (Exception e) { Console.Error.WriteLine(e); code = 1; }
            finally
            {
                panel.Stop(); reader.Enable(false);
                SetCursorPos(initial.X, initial.Y);
                if (!child.HasExited) child.Kill();
                app.Shutdown();
            }
        });
        app.Run();
        store.Dispose(); temp.Delete(true);
        return code;
    }
}
