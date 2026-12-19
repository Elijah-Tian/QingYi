using System.ComponentModel;
namespace QingYi;

// 原文和译文共享视图模型。历史回看展示当时的目标语言、模型和场景。
internal sealed class TranslationModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private string text = "";
    public string Original
    {
        get => text;
        set { if (text == value) return; text = value; PropertyChanged?.Invoke(this, new(nameof(Original))); }
    }
    public Entry? Current { get; private set; }
    public string Detected => Current?.Result.Source ?? "自动检测";
    public string Translation => Current?.Result.Translation ?? "";
    public string Context => Current?.Result.Context ?? "";
    public string ContextTitle => "环境语义  ·  " + Current?.Request.Scene;
    public string ResultTitle => (Current?.Result.Kind is "word" or "phrase" ? "通用词义" : "通用翻译") + "  ·  " + Current?.Result.Target;
    public string Provenance { get; private set; } = "";
    public void Display(Entry? e, string origin = "")
    {
        Current = e;
        Provenance = e == null ? "" : $"{origin}  ·  {e.Request.Model}  ·  查询 {e.Hits} 次";
        PropertyChanged?.Invoke(this, new(null));
    }
}
