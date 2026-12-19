using QingYi;
using System.Windows;
using System.IO;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Input;
using Panel = QingYi.Panel;

internal static class VisualChecks
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Check(bool valid, string name)
    {
        if (!valid) throw new Exception("UI 验证失败 " + name);
        Console.WriteLine("PASS " + name);
    }
    // 使用临时缓存和内存设置运行实际窗口，绝不更改用户的启动项或查询历史。
    internal static int Run(bool offline = false)
    {

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/QingYi;component/Style.xaml", UriKind.Relative) });
        var temp = Directory.CreateTempSubdirectory();
        using var cache = new History(Path.Combine(temp.FullName, "ui.sqlite"));
        using var engine = new Codex();
        // 离线用例故意指向一个不存在的 CLI，验证朗读可在没有账号连接时使用。
        Preferences prefs = offline
            ? new() { Model = "offline-test", CliPath = Path.Combine(temp.FullName, "missing", "codex.exe") }
            : new();
        // 将所有按钮的真实语音送到测试内存流，不发声。
        var output = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpMemoryStream", true)!)!;
        var panel = new Panel(cache, engine, prefs, (p, _) => prefs = p, new Speech(output)) { AutoHide = false };
        async Task Save(string name)
        {
            await Task.Delay(250);
            panel.UpdateLayout();
            var capture = new RenderTargetBitmap((int)panel.ActualWidth * 2, (int)panel.ActualHeight * 2, 192, 192, System.Windows.Media.PixelFormats.Pbgra32);
            capture.Render(panel);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(capture));
            Directory.CreateDirectory(".qa");
            using var stream = File.Create(".qa/" + name + ".png");
            png.Save(stream);
        }
        async Task RunFlow()
        {
            App.Palette("浅色");
            panel.ShowEditor();
            await Save("start");
            panel.ShowSettings(true);
            panel.Options.Description.Text = "Vue 与 TypeScript 前端开发";
            await Save("settings");
            panel.ShowEditor();
            panel.Options.Scene.SelectedItem = "软件开发";
            panel.ShowSettings();
            panel.Options.Scene.SelectedItem = "软件开发";
            var save = panel.SaveOptions;
            Click(save);
            Check(prefs.Scene == "软件开发" && panel.TranslatePage.IsVisible, "保存工作场景");
            await Save("quick");
            var model = offline ? prefs.Model : engine.DefaultModel;
            if (offline)
                Check(engine.Models.Length == 0, "没有可用的 Codex 连接");
            else
            {
                for (int i = 0; i < 320 && model.Length == 0; i++) { await Task.Delay(100); model = engine.DefaultModel; }
                if (model.Length == 0) Console.WriteLine(panel.Model.ToolTip);
                Check(model.Length > 0, "读取实际模型目录");
            }
            var query = Query.Create("branch", prefs, model);
            var answer = new Answer("英语", "简体中文", "word", "n. 树枝；分支；分行\nv. 分叉；分支", "在 Git 中，branch 表示一条独立的开发分支。\n例如，feature branch 指功能分支。");
            cache.Store(query, answer);
            cache.Store(query with { Text = "persistent" }, answer with { Translation = "adj. 持续的，坚持不懈的", Context = "持久化的" });
            panel.Editor.Text = "branch";
            string Name(Button b) => System.Windows.Automation.AutomationProperties.GetName(b);
            Click(panel.ReadInput);
            Check(panel.ReadInput.IsVisible && Name(panel.ReadInput) == "停止朗读" && !panel.Result.IsVisible, "翻译前朗读原文");
            Click(panel.ReadInput);
            Check(Name(panel.ReadInput) == "朗读原文" && (string)panel.ReadInput.Content == "\uE767", "再次点击停止并恢复图标");
            Click(panel.ReadInput);
            panel.Editor.Text = "新的原文";
            Check(Name(panel.ReadInput) == "朗读原文" && !panel.NoticeBox.IsVisible, "编辑时中断旧语音");
            panel.Editor.Text = "branch";
            Click(panel.Submit);
            await Save("result");
            Check(panel.Result.IsVisible && panel.MainText.Text.Contains("树枝") && panel.ExtraText.Text.Contains("Git") && cache.Peek(query.Key)?.Hits == 2, "命中缓存，双板块译文");
            Click(panel.ReadTranslation);
            Check(Name(panel.ReadTranslation) == "停止朗读", "译文朗读");
            Click(panel.ReadContext);
            Check(Name(panel.ReadTranslation) == "朗读译文" && Name(panel.ReadContext) == "停止朗读", "切换区块终止旧语音");
            for (int i = 0; i < 50 && Name(panel.ReadContext) == "停止朗读"; i++) await Task.Delay(100);
            Check(Name(panel.ReadContext) == "朗读环境语义" && !panel.NoticeBox.IsVisible, "自然结束后重置");
            App.Palette("深色");
            await Save("dark");
            panel.ShowSelection("branch", Desktop.Cursor);
            await Save("compact");
            Check(panel.Excerpt.IsVisible && panel.Result.IsVisible && !panel.SourceCard.IsVisible, "划词紧凑布局");
            Click(panel.ReadExcerpt);
            Check(Name(panel.ReadExcerpt) == "停止朗读" && cache.Peek(query.Key)?.Hits == 3, "划词朗读不增加查询次数");
            panel.ShowHistory();
            Check(Name(panel.ReadExcerpt) == "朗读原文", "离开翻译页停止朗读");
            await Save("history");
            var presenter = (ContentPresenter)panel.Rows.ItemContainerGenerator.ContainerFromIndex(0);
            var row = (DockPanel)System.Windows.Media.VisualTreeHelper.GetChild(presenter, 0);
            Click((Button)row.Children[1]);
            Click(panel.ReadTranslation);
            Check(Name(panel.ReadTranslation) == "停止朗读" && cache.Peek(query.Key)?.Hits == 3, "回看历史时朗读，不新增查询");
            panel.ShowHistory();
            panel.Search.Text = "persist";
            await Task.Delay(300);
            Check(panel.Rows.Items.Count == 1, "按原文过滤历史");
            panel.Search.Clear(); await Task.Delay(300);
            Click(panel.ClearAll);
            Check(cache.Search("").Count == 2, "误触清空不丢数据");
            Click(panel.ClearAll);
            Check(cache.Search("").Count == 0, "二次确认清空");
            Click(panel.Back);
            Check(panel.Editor.Text == "" && panel.Placeholder.IsVisible, "清空后收起译文");
            panel.ShowSettings();
            await Save("dark_settings");
            var badge = new Badge();
            badge.Prepare();
            badge.Offer(new(Desktop.GetForegroundWindow(), Desktop.Cursor, "branch"));
            await Task.Delay(80);
            Check(badge.IsVisible && !badge.IsActive, "图标不抢焦点");
            badge.Dismiss();
            using var shortcut = new Shortcut();
            Check(shortcut.Set("Ctrl + Alt + Q"), "全局快捷键注册");
            using var conflict = new Shortcut();
            Check(!conflict.Set("Ctrl + Alt + Q"), "热键冲突识别");
        }
        int code = 0;
        app.Dispatcher.BeginInvoke(async () =>
        {
            try { await RunFlow(); }
            catch (Exception e) { Console.Error.WriteLine(e); code = 1; }
            finally { panel.Stop(); app.Shutdown(); }
        });
        app.Run();
        System.Runtime.InteropServices.Marshal.ReleaseComObject(output);
        cache.Dispose(); temp.Delete(true);
        return code;
    }
}
