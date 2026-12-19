using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;

namespace QingYi;

// 在同一浮窗编辑副本，点击保存后才切换快捷键、启动项、模型与场景。
internal partial class Options : UserControl
{
    public event Action<Preferences, bool>? Saved;
    public event Action<string>? Refresh;
    public event Action<string>? Error;
    public event Action<bool>? Dialog;
    private Preferences draft = new();
    public string PathValue => draft.CliPath;
    public Options()
    {
        InitializeComponent();
        Hotkey.ItemsSource = Catalog.Shortcuts;
        Scene.ItemsSource = Catalog.Scenes;
        Theme.ItemsSource = Catalog.Themes;
        TargetPicker.ItemsSource = Catalog.Languages;
    }
    public void Begin(Preferences p, bool custom, Choice[] models, string connection)
    {
        draft = p;
        Startup.IsChecked = Desktop.StartsWithWindows();
        PickText.IsChecked = p.Selection;
        Hotkey.SelectedItem = p.Shortcut;
        TargetPicker.SelectedItem = p.Target;
        Theme.SelectedItem = p.Theme;
        Description.Text = p.Description;
        Scene.SelectedItem = custom ? Catalog.Custom : p.Scene;
        PathCaption();
        SetModels(models, connection, p.Model);
        if (custom) { Description.Focus(); Description.SelectAll(); }
    }
    public void SetModels(Choice[] models, string message, string? selected = null)
    {
        string model = selected ?? (Model.SelectedItem as Choice)?.Model ?? draft.Model;
        Model.ItemsSource = Panel.WithDefault(models, model);
        Model.SelectedItem = Model.Items.Cast<Choice>().FirstOrDefault(m => m.Model == model);
        Connection.Text = message;
    }
    private void PathCaption()
    {
        FileLabel.Text = draft.CliPath == "" ? "自动查找 codex.exe" : draft.CliPath;
        FileLabel.ToolTip = FileLabel.Text;
        ResetPath.Visibility = draft.CliPath == "" ? Visibility.Collapsed : Visibility.Visible;
    }
    private void SceneChange(object sender, SelectionChangedEventArgs e)
    {
        Detail.Visibility = (string?)Scene.SelectedItem == Catalog.Custom ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Reload(object sender, RoutedEventArgs e)
    {
        Connection.Text = "正在读取账号和模型…"; Refresh?.Invoke(draft.CliPath);
    }
    private void Browse(object sender, RoutedEventArgs e)
    {
        var file = new OpenFileDialog { Filter = "Codex 命令行|codex.exe", Title = "选择官方 Codex 可执行文件" };
        Dialog?.Invoke(true);
        try
        {
            if (file.ShowDialog(Window.GetWindow(this)) != true) return;
            draft = draft with { CliPath = file.FileName };
            PathCaption(); Reload(sender, e);
        }
        finally { Dialog?.Invoke(false); }
    }
    private void UseDefault(object sender, RoutedEventArgs e)
    {
        draft = draft with { CliPath = "" };
        PathCaption(); Reload(sender, e);
    }
    internal void Save()
    {
        if ((string)Scene.SelectedItem == Catalog.Custom && string.IsNullOrWhiteSpace(Description.Text))
        {
            Description.Focus(); Error?.Invoke("请填写自定义工作场景。"); return;
        }
        var p = draft with
        {
            Scene = (string)Scene.SelectedItem,
            Description = Description.Text.Trim(),
            Target = (string)TargetPicker.SelectedItem,
            Theme = (string)Theme.SelectedItem,
            Shortcut = (string)Hotkey.SelectedItem,
            Selection = PickText.IsChecked == true,
            Model = (Model.SelectedItem as Choice)?.Model ?? draft.Model
        };
        Saved?.Invoke(p, Startup.IsChecked == true);
    }
}
