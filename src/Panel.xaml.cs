using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using PointPx = System.Drawing.Point;

namespace QingYi;

internal partial class Panel : Window
{
    private readonly TranslationModel vm = new();
    private readonly History history;
    private readonly Codex engine;
    private readonly Func<Preferences, bool?, Preferences> persist;
    private Preferences prefs;
    private bool updating = true, dialog, dragged, exiting, composing;
    private PointPx? anchor;
    private CancellationTokenSource? job, lookup;
    private Choice[] models = [];
    private string connection = "正在读取 Codex 模型…";
    private string lastDefault = "";
    private DateTime fetched;
    private int revision, noticeVersion, searchVersion;
    private bool Busy => job != null;
    internal bool AutoHide { get; init; } = true;
    private int pageSize = 50;
    private readonly string modelFile = Path.Combine(Catalog.DataRoot, "default-model.txt");

    public Panel(History store, Codex client, Preferences initial, Func<Preferences, bool?, Preferences> save, Speech? reader = null)
    {
        history = store; engine = client; prefs = initial; persist = save;
        speech = reader ?? new Speech();
        speechTimer.Tick += CheckSpeech;
        InitializeComponent();
        DataContext = vm;
        TargetPicker.ItemsSource = Catalog.Languages;
        Scene.ItemsSource = Catalog.Scenes;
        Options.Saved += Save;
        Options.Error += Alert;
        Options.Refresh += Discover;
        Options.Dialog += opened => dialog = opened;
        try { if (File.Exists(modelFile)) lastDefault = File.ReadAllText(modelFile).Trim(); } catch (IOException) { }
        BindChoices();
        TextCompositionManager.AddPreviewTextInputStartHandler(Editor, (_, _) => composing = true);
        TextCompositionManager.AddPreviewTextInputHandler(Editor, (_, _) => composing = false);
        Editor.LostKeyboardFocus += (_, _) => composing = false;
        SizeChanged += (_, _) => Reposition();
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Desktop.SetWindowLongW(h, -20, Desktop.GetWindowLongW(h, -20) | 0x80);
        };
    }

    internal static List<Choice> WithDefault(Choice[] available, string selected)
    {
        var result = new List<Choice> { new("", "Codex 默认", null, true) };
        result.AddRange(available);
        if (selected != "" && !available.Any(c => c.Model == selected)) result.Add(new(selected, selected, null, false));
        return result;
    }
    private void BindChoices()
    {
        updating = true;
        Scene.SelectedItem = prefs.Scene;
        TargetPicker.SelectedItem = prefs.Target;
        AutoTarget.Visibility = VisibleIf(prefs.Target == Catalog.Auto);
        Model.ItemsSource = WithDefault(models, prefs.Model);
        Model.SelectedItem = Model.Items.Cast<Choice>().First(m => m.Model == prefs.Model);
        Dot.SetResourceReference(ShapeColor, models.Length > 0 ? "Green" : "Muted");
        Model.ToolTip = connection;
        Tip.Text = $"按 {prefs.Shortcut} 随时输入，回车翻译。原文和场景将发给 Codex，消耗账号额度。";
        updating = false;
    }
    private static readonly DependencyProperty ShapeColor = System.Windows.Shapes.Shape.FillProperty;
    private static Visibility VisibleIf(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    // 目录读取不发起模型推理。保留最后一次已知的默认模型，供离线查询缓存使用。
    private Task? fetching;
    private void Discover(string path) => fetching = LoadCatalog(path);
    private async Task LoadCatalog(string path)
    {
        lookup?.Cancel();
        using var current = new CancellationTokenSource();
        lookup = current;
        try
        {
            var loaded = await Task.Run(() => engine.Discover(path, current.Token), current.Token);
            if (current.IsCancellationRequested || exiting) return;
            var message = $"已连接 ChatGPT  ·  {loaded.Length} 个模型可用";
            if (path == prefs.CliPath)
            {
                models = loaded; connection = message; fetched = DateTime.UtcNow;
                lastDefault = engine.DefaultModel;
                try { File.WriteAllText(modelFile, lastDefault); } catch (IOException) { }
                BindChoices();
            }
            if (Options.IsVisible && Options.PathValue == path) Options.SetModels(loaded, message);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (current.IsCancellationRequested || exiting) return;
            var message = Explain(ex);
            if (path == prefs.CliPath) { models = []; connection = message; BindChoices(); }
            if (Options.IsVisible && Options.PathValue == path) Options.SetModels([], message);
        }
        finally { if (lookup == current) lookup = null; }
    }
    private static string Explain(Exception ex) => ex is UserError ? ex.Message : "操作失败，请检查本地数据目录或 Codex 连接。";

    private void Present(PointPx? at)
    {
        dragged = false; anchor = at;
        var p = at ?? Desktop.Cursor;
        Scroll.MaxHeight = Math.Clamp(System.Windows.Forms.Screen.FromPoint(p).WorkingArea.Height / Desktop.Scale(p) - 155, 150, 640);
        if (!IsVisible)
        {
            Opacity = 0; Show(); UpdateLayout();
            if (SystemParameters.ClientAreaAnimation)
                BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
            else Opacity = 1;
        }
        Reposition();
        Desktop.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        Activate();
        if (!Busy && lookup == null && DateTime.UtcNow - fetched > TimeSpan.FromMinutes(5)) Discover(prefs.CliPath);
    }
    private void Reposition()
    {
        if (!IsVisible || dragged) return;
        Desktop.Place(this, anchor ?? Desktop.Cursor, anchor == null, 26);
    }
    private void MovePanel(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        dragged = true;
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    private void Page(FrameworkElement page)
    {
        StopSpeech();
        bool home = page == TranslatePage;
        TranslatePage.Visibility = VisibleIf(home);
        Options.Visibility = VisibleIf(page == Options);
        HistoryPage.Visibility = VisibleIf(page == HistoryPage);
        Logo.Visibility = SettingsButton.Visibility = HistoryButton.Visibility = VisibleIf(home);
        Back.Visibility = VisibleIf(!home);
        SaveOptions.Visibility = VisibleIf(page == Options);
        Heading.Text = home ? "轻译" : page == Options ? "设置" : "翻译历史";
        Scroll.ScrollToTop();
        ClearAll.Content = "清空历史";
        ClearNotice();
    }

    internal void ShowEditor()
    {
        if (dialog) return;
        Page(TranslatePage); Compact(false);
        Welcome.Visibility = VisibleIf(!prefs.Welcomed);
        Present(null);
        Editor.Focus(); Editor.SelectAll();
    }

    internal void ShowSelection(string text, PointPx point)
    {
        if (dialog) return;
        Cancel(); Page(TranslatePage);
        Welcome.Visibility = Visibility.Collapsed;
        SetText(text); Compact(true);
        Present(point);
        _ = Translate(false);
    }

    // 划词结果只保留一行原文，点编辑图标才展开完整输入框。
    private void Compact(bool compact)
    {
        SourceCard.Visibility = VisibleIf(!compact);
        Excerpt.Visibility = CancelCompact.Visibility = VisibleIf(compact);
        ExcerptText.Text = compact ? Editor.Text.Trim().ReplaceLineEndings(" ") : "";
    }
    private void EditOriginal(object sender, RoutedEventArgs e) { StopSpeech(); Compact(false); Editor.Focus(); }
    private void SetText(string text)
    {
        updating = true;
        vm.Original = text;
        updating = false;
        EditedCore();
        Editor.ScrollToHome();
    }
    private void Edited(object sender, TextChangedEventArgs args)
    {
        if (!updating && IsInitialized) EditedCore();
    }

    // 编辑或变更语种时立即失效旧结果，避免异步返回覆盖新内容。
    private void EditedCore()
    {
        Cancel(); ClearNotice(); Compact(false); Render(null);
        bool empty = Editor.Text.Length == 0;
        ClearInput.Visibility = VisibleIf(!empty);
        ReadInput.Visibility = VisibleIf(!string.IsNullOrWhiteSpace(Editor.Text));
        Placeholder.Visibility = VisibleIf(empty);
        Counter.Text = empty ? "Shift + Enter 换行" : $"{Editor.Text.Length:N0} 字符";
    }
    private void Render(Entry? e, string origin = "")
    {
        vm.Display(e, origin);
        Result.Visibility = VisibleIf(e != null);
        ContextBlock.Visibility = VisibleIf(e?.Result.Context.Length > 0);
        Editor.MinHeight = e == null ? 75 : 28;
        Editor.MaxHeight = e == null ? 180 : 88;
        MainText.ScrollToHome(); ExtraText.ScrollToHome();
        AutoTarget.Text = e == null ? "中 / 英" : e.Result.Target;
    }
    private void SetBusy(bool busy)
    {
        Loading.Visibility = VisibleIf(busy);
        PreviewText.Visibility = Visibility.Collapsed; PreviewText.Clear();
        SubmitLabel.Text = busy ? "取消" : "翻译";
        EnterMark.Visibility = VisibleIf(!busy);
        Selectors.IsEnabled = TargetPicker.IsEnabled = !busy;
        HistoryButton.IsEnabled = SettingsButton.IsEnabled = !busy;
    }
    private void Cancel()
    {
        StopSpeech();
        revision++;
        if (job != null) Compact(false);
        job?.Cancel(); job = null;
        SetBusy(false);
    }
    private async Task Translate(bool force, Query? original = null)
    {
        Cancel(); ClearNotice(); Welcome.Visibility = Visibility.Collapsed;
        var version = revision;
        using var source = new CancellationTokenSource();
        job = source;
        var ct = source.Token;
        try
        {
            SetBusy(true);
            Stage.Text = "正在连接 Codex…";
            var raw = Editor.Text;
            string model = original?.Model ?? (prefs.Model.Length == 0 ? lastDefault : prefs.Model);
            var q = original ?? Query.Create(raw, prefs, model);
            // 已有离线缓存时无需等待启动 Codex；默认模型刚切换时刷新缓存键。
            var hit = force || model == "" ? null : history.Peek(q.Key);
            Answer answer;
            if (hit != null) answer = hit.Result;
            else
            {
                Render(null);
                if (fetching is { IsCompleted: false } pending)
                {
                    await pending.WaitAsync(ct);
                    if (original == null && prefs.Model == "") q = q with { Model = lastDefault };
                    if (models.Length == 0) throw new UserError(connection);
                }
                if (engine.Models.Length == 0 || q.Model == "")
                {
                    var loaded = await Task.Run(() => engine.Discover(prefs.CliPath, ct), ct);
                    ct.ThrowIfCancellationRequested();
                    models = loaded; lastDefault = engine.DefaultModel; fetched = DateTime.UtcNow;
                    connection = $"已连接 ChatGPT  ·  {models.Length} 个模型可用";
                    BindChoices();
                    if (original == null && prefs.Model == "") q = q with { Model = lastDefault };
                    if (!force) hit = history.Peek(q.Key);
                }
                if (!force && hit == null && model != q.Model) hit = history.Peek(q.Key);
                Stage.Text = "正在翻译  ·  " + q.Model;
                var preview = new Progress<string>(text =>
                {
                    if (version == revision && job == source && !ct.IsCancellationRequested)
                    {
                        PreviewText.Text = text;
                        PreviewText.Visibility = Visibility.Visible;
                    }
                });
                answer = hit?.Result ?? await Task.Run(() => engine.Translate(q, prefs.CliPath, ct, preview), ct);
            }
            if (version != revision || ct.IsCancellationRequested) return;
            Entry stored;
            try { stored = history.Store(q, answer); }
            catch (Microsoft.Data.Sqlite.SqliteException)
            {
                stored = new(q, answer, 1, DateTimeOffset.Now, DateTimeOffset.MaxValue);
                Alert("译文已生成，但未能写入本地历史。");
            }
            Render(stored, hit != null ? "本地缓存" : "Codex");
            if (!prefs.Welcomed) Remember(prefs with { Welcomed = true });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (version == revision) Alert(Explain(ex)); }
        finally { if (version == revision) { job = null; SetBusy(false); if (vm.Current == null) Compact(false); } }
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (composing) return;
            e.Handled = true;
            if (playing != null) StopSpeech();
            else if (Busy) Cancel();
            else if (TranslatePage.Visibility != Visibility.Visible) GoBack(sender, e);
            else Dismiss();
        }
        else if (e.Key == Key.Enter && Editor.IsKeyboardFocusWithin && !composing && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (!e.IsRepeat && !Busy) await Translate(false);
        }
    }
    private async void SubmitClick(object s, RoutedEventArgs e) { if (Busy) Cancel(); else await Translate(false); }
    private async void Force(object s, RoutedEventArgs e) => await Translate(true, vm.Current?.Request);
    private void ResetText(object s, RoutedEventArgs e) { SetText(""); Editor.Focus(); }
    private void CopyTranslation(object s, RoutedEventArgs e) => Copy(vm.Translation);
    private void CopyContext(object s, RoutedEventArgs e) => Copy(vm.Context);
    private void Copy(string value)
    {
        try { Clipboard.SetText(value); Confirm("已复制"); } catch (System.Runtime.InteropServices.ExternalException) { Alert("剪贴板正忙，请重试。"); }
    }
    private void GotIt(object s, RoutedEventArgs e) { Remember(prefs with { Welcomed = true }); Welcome.Visibility = Visibility.Collapsed; Editor.Focus(); }
    private void ClearNotice() { noticeVersion++; NoticeBox.Visibility = Visibility.Collapsed; }
    internal void Alert(string message)
    {
        noticeVersion++; Notice.Text = message; Notice.SetResourceReference(ForegroundProperty, "Warn"); NoticeBox.Visibility = Visibility.Visible;
    }
    private async void Confirm(string message)
    {
        var version = ++noticeVersion; Notice.Text = message; Notice.SetResourceReference(ForegroundProperty, "Blue"); NoticeBox.Visibility = Visibility.Visible;
        await Task.Delay(1300);
        if (version == noticeVersion) ClearNotice();
    }

    private bool Remember(Preferences value, bool? startup = null)
    {
        try { prefs = persist(value, startup); return true; }
        catch (Exception ex) { BindChoices(); Alert(Explain(ex)); return false; }
    }
    private void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating || TargetPicker.SelectedItem is not string target) return;
        EditedCore(); Remember(prefs with { Target = target }); AutoTarget.Visibility = VisibleIf(prefs.Target == Catalog.Auto);
    }
    private void ModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating || Model.SelectedItem is not Choice choice) return;
        EditedCore(); Remember(prefs with { Model = choice.Model });
    }
    private void SceneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating || Scene.SelectedItem is not string scene) return;
        if (scene == Catalog.Custom && prefs.Description == "") { BindChoices(); ShowSettings(true); return; }
        EditedCore(); Remember(prefs with { Scene = scene });
    }

    private void CommitOptions(object s, RoutedEventArgs e) => Options.Save();
    private void OpenSettings(object s, RoutedEventArgs e) => ShowSettings();
    internal void ShowSettings(bool custom = false)
    {
        if (dialog) return;
        Cancel(); Page(Options);
        Options.Begin(prefs, custom, models, connection);
        if (!IsVisible) Present(null);
        if (custom) Options.Description.BringIntoView();
    }
    private void Save(Preferences next, bool start)
    {
        bool reconnect = prefs.CliPath != next.CliPath;
        if (!Remember(next with { Welcomed = true }, start)) return;
        if (reconnect) { models = []; lastDefault = ""; Discover(next.CliPath); }
        EditedCore(); BindChoices(); Page(TranslatePage); Welcome.Visibility = Visibility.Collapsed;
        Confirm("设置已保存"); Editor.Focus();
    }
    private void GoBack(object s, RoutedEventArgs e)
    {
        if (Options.IsVisible && Options.PathValue != prefs.CliPath) Discover(prefs.CliPath);
        Page(TranslatePage); Editor.Focus();
    }

    private void OpenHistory(object s, RoutedEventArgs e) => ShowHistory();
    internal void ShowHistory()
    {
        if (dialog) return;
        Cancel(); Page(HistoryPage); Search.Clear(); pageSize = 50;
        UpdateRows();
        if (!IsVisible) Present(null);
        Search.Focus();
    }
    private async void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized) return;
        int version = ++searchVersion;
        SearchHint.Visibility = VisibleIf(Search.Text == ""); ClearAll.Content = "清空历史";
        await Task.Delay(140);
        if (version == searchVersion && HistoryPage.IsVisible) { pageSize = 50; UpdateRows(); }
    }
    private void UpdateRows()
    {
        try
        {
            var rows = history.Search(Search.Text, 0, pageSize + 1);
            More.Visibility = VisibleIf(rows.Count > pageSize);
            Rows.ItemsSource = rows.Take(pageSize);
            NoRows.Visibility = VisibleIf(rows.Count == 0);
            EmptyLabel.Text = Search.Text == "" ? "还没有翻译记录" : "没有匹配的记录";
            ClearAll.Visibility = VisibleIf(rows.Count > 0 && Search.Text == "");
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { Alert("本地记录暂时无法读取。"); }
    }
    private void LoadMore(object s, RoutedEventArgs e) { pageSize += 50; UpdateRows(); }
    private void ReadRow(object s, RoutedEventArgs e)
    {
        if (((Button)s).DataContext is not HistoryRow row) return;
        Entry? entry;
        try { entry = history.Peek(row.Id); } catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or JsonException) { Alert("这条记录暂时无法读取。"); return; }
        if (entry == null) { UpdateRows(); return; }
        Page(TranslatePage); Welcome.Visibility = Visibility.Collapsed;
        SetText(entry.Request.Text); Render(entry, "历史记录");
    }
    private void DeleteRow(object s, RoutedEventArgs e)
    {
        if (((Button)s).DataContext is not HistoryRow row) return;
        try { history.Remove(row.Id); } catch (Microsoft.Data.Sqlite.SqliteException) { Alert("未能删除记录，请稍后重试。"); return; }
        if (vm.Current?.Request.Key == row.Id) SetText("");
        UpdateRows();
    }
    private void ClearClick(object s, RoutedEventArgs e)
    {
        if ((string)ClearAll.Content == "清空历史") { ClearAll.Content = "确认清空全部记录"; return; }
        try { history.Clear(); } catch (Microsoft.Data.Sqlite.SqliteException) { Alert("未能清空历史，请稍后重试。"); return; }
        SetText(""); UpdateRows(); Confirm("已清空本地历史和缓存");
    }
    internal void PurgeExpired()
    {
        if (vm.Current is { } r && r.Expires <= DateTimeOffset.Now) SetText("");
        if (HistoryPage.IsVisible) UpdateRows();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (Application.Current?.Dispatcher.HasShutdownStarted == true || exiting) return;
        e.Cancel = true; Dismiss();
    }
    private void FocusLost(object? s, EventArgs e)
    {
        if (AutoHide && !dialog && IsVisible && TranslatePage.IsVisible && !TargetPicker.IsDropDownOpen && !Scene.IsDropDownOpen && !Model.IsDropDownOpen)
            Dismiss();
    }
    private void CloseClick(object s, RoutedEventArgs e) => Dismiss();
    private void Dismiss()
    {
        Cancel(); Hide();
        if (vm.Current != null) SetText("");
    }
    internal void Stop() { exiting = true; Cancel(); lookup?.Cancel(); }
}
