using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace QingYi;

public partial class App : Application
{
    private EventWaitHandle? reopen;
    private RegisteredWaitHandle? registration;
    private Forms.NotifyIcon? tray;
    private System.Drawing.Icon? symbol;
    private History? history;
    private Selection? selection;
    private Shortcut? shortcut;
    private Panel? panel;
    private Badge? badge;
    private readonly Codex engine = new();
    private DispatcherTimer? timer;
    private string SettingsPath => Path.Combine(Catalog.DataRoot, "preferences.json");
    private Preferences prefs = new();

    // 单实例二次启动唤回输入框。默认不开机启动、不写入系统服务。
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        reopen = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\QingYi.Show.1", out bool first);
        if (!first) { if (!e.Args.Contains("--background")) reopen.Set(); Shutdown(); return; }
        try
        {
            Directory.CreateDirectory(Catalog.DataRoot);
            prefs = Preferences.Load(SettingsPath);
            Palette(prefs.Theme);
            history = new History(Path.Combine(Catalog.DataRoot, "history.sqlite"));
            shortcut = new Shortcut();
            selection = new Selection();
            badge = new Badge();
            selection.BadgeHandle = badge.Prepare();
            selection.Offer += badge.Offer;
            selection.Dismiss += badge.Dismiss;
            badge.Confirmed += TranslatePick;
            var problems = new List<string>();
            if (!shortcut.Set(prefs.Shortcut))
            {
                var fallback = Catalog.Shortcuts.FirstOrDefault(shortcut.Set);
                if (fallback != null) { prefs = prefs with { Shortcut = fallback }; prefs.Save(SettingsPath); }
                problems.Add(fallback == null ? "快捷键冲突，请从托盘打开设置。" : "原快捷键已被占用，现使用 " + fallback + "。");
            }
            if (!selection.Enable(prefs.Selection)) problems.Add("划词监听不可用，仍可通过快捷键输入。");
            panel = new Panel(history, engine, prefs, Apply);
            MainWindow = panel;
            shortcut.Pressed += ShowEditor;
            CreateTray();
            registration = ThreadPool.RegisterWaitForSingleObject(reopen, (_, _) => Dispatcher.BeginInvoke(ShowEditor), null, -1, false);
            SystemEvents.UserPreferenceChanged += Changed;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            timer.Tick += (_, _) =>
            {
                engine.Reap();
                try { history.Maintain(); panel.PurgeExpired(); }
                catch (Microsoft.Data.Sqlite.SqliteException) { panel.Alert("本地缓存暂时不可用。"); }
            };
            timer.Start();
            if (!e.Args.Contains("--background") || problems.Count > 0) ShowEditor();
            if (problems.Count > 0) panel.Alert(string.Join("\n", problems));
        }
        catch (Exception ex)
        {
            MessageBox.Show("轻译未能启动，请检查本地数据目录和系统组件。\n" + ex.GetBaseException().Message, "轻译", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(1);
        }
    }
    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("快捷翻译", null, (_, _) => ShowEditor());
        menu.Items.Add("翻译历史", null, (_, _) => panel!.ShowHistory());
        menu.Items.Add("设置", null, (_, _) => panel!.ShowSettings());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出轻译", null, (_, _) => Shutdown());
        symbol = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray = new Forms.NotifyIcon { Icon = symbol, Text = "轻译 · " + prefs.Shortcut, ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) ShowEditor(); };
    }
    private void ShowEditor() { selection?.Cancel(); panel?.ShowEditor(); }

    private async void TranslatePick(Pick pick)
    {
        try
        {
            string value = await Selection.Resolve(pick);
            if (Desktop.GetForegroundWindow() == pick.Window) panel!.ShowSelection(value, pick.Point);
        }
        catch (Exception ex)
        {
            ShowEditor(); panel?.Alert(ex is UserError ? ex.Message : "无法获取选区，请使用快捷输入。");
        }
    }

    // 先检查快捷键冲突，任一设置写入失败时恢复旧的运行状态。
    private Preferences Apply(Preferences next, bool? start)
    {
        var old = prefs;
        bool prior = Desktop.StartsWithWindows();
        if (!shortcut!.Set(next.Shortcut)) throw new UserError("快捷键已被占用，请选择其他组合。");
        try
        {
            if (!selection!.Enable(next.Selection)) throw new UserError("无法启用划词，请检查系统权限。");
            if (start.HasValue && prior != start.Value) Desktop.SetStartup(start.Value);
            next.Save(SettingsPath);
        }
        catch
        {
            shortcut.Set(old.Shortcut); selection!.Enable(old.Selection);
            if (start.HasValue && prior != Desktop.StartsWithWindows()) Desktop.SetStartup(prior);
            throw;
        }
        prefs = next;
        Palette(prefs.Theme);
        if (tray != null) tray.Text = "轻译 · " + prefs.Shortcut;
        return prefs;
    }

    private void Changed(object sender, UserPreferenceChangedEventArgs args)
    {
        if (prefs.Theme == Catalog.Themes[0]) Dispatcher.BeginInvoke(() => Palette(prefs.Theme));
    }

    // 窗口与各浮层使用相同的语义色，切换系统外观时实时更新。
    internal static void Palette(string theme)
    {
        bool dark = Desktop.Dark(theme);
        var styles = Current.Resources.MergedDictionaries[0];
        (string, string, string)[] colors = [
            ("Surface","#F3F5F9","#22242B"),("Card","#FFFFFF","#30323A"),
            ("Ink","#171C26","#F5F6FA"),("Muted","#616B7B","#B7BECF"),
            ("Edge","#3341526E","#4D9297A3"),("Line","#1B344764","#26E1E6FF"),
            ("Hover","#12053A87","#16FFFFFF"),("Wash","#E4EFFF","#263C57"),
            ("Blue","#0964D7","#79B9FF"),("Warn","#BD3027","#FF9288"),("Green","#1B9965","#52D492")
        ];
        foreach (var (key, light, night) in colors)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : light));
            brush.Freeze(); styles[key] = brush;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= Changed;
        timer?.Stop(); registration?.Unregister(null); reopen?.Dispose();
        panel?.Stop(); selection?.Dispose(); shortcut?.Dispose();
        if (tray != null) { tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); }
        symbol?.Dispose(); engine.Dispose(); history?.Dispose();
        base.OnExit(e);
    }
}
