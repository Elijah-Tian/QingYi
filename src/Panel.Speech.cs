using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QingYi;

internal partial class Panel
{
    private readonly DispatcherTimer speechTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly Speech speech;
    private Button? playing;

    // 同一时刻只允许一个区块发声。再次点击同一按钮立即停止。
    private void ReadAloud(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        bool same = playing == button;
        StopSpeech();
        // 点击原文喇叭后保留输入焦点，下一次回车仍可以直接翻译。
        if (button == ReadInput && button.IsMouseOver) Editor.Focus();
        if (same) return;
        ClearNotice();
        var result = vm.Current?.Result;
        var (text, language) = button == ReadTranslation ? (vm.Translation, result?.Target) :
            button == ReadContext ? (vm.Context, "简体中文") : (Editor.Text, result?.Source);
        try
        {
            speech.Start(text, language);
            playing = button;
            button.Content = "\uE71A";
            button.SetResourceReference(ForegroundProperty, "Blue");
            button.ToolTip = "停止朗读";
            AutomationProperties.SetName(button, "停止朗读");
            speechTimer.Start();
        }
        catch (Exception ex) { SpeechFailed(ex); }
    }

    private void CheckSpeech(object? sender, EventArgs e)
    {
        try { if (speech.Done()) StopSpeech(); }
        catch (Exception ex) { SpeechFailed(ex); }
    }

    private void SpeechFailed(Exception ex)
    {
        StopSpeech();
        Alert(ex is UserError ? ex.Message : "无法朗读，请检查 Windows 语音包和音频输出设备。");
    }

    // 窗口收起、内容被替换或切换页面时同步释放音频资源与按钮状态。
    private void StopSpeech()
    {
        speechTimer.Stop();
        speech.Dispose();
        if (playing == null) return;
        playing.ClearValue(ContentControl.ContentProperty);
        playing.ClearValue(ForegroundProperty);
        playing.ClearValue(ToolTipProperty);
        playing.ClearValue(AutomationProperties.NameProperty);
        playing = null;
    }
}
