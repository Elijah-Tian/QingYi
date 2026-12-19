using System.Globalization;
using System.Runtime.InteropServices;

namespace QingYi;

// 使用本机 Windows SAPI。朗读无需打开 Codex，也不保存文字或音频。
internal sealed class Speech : IDisposable
{
    private const int Async = 1, Purge = 2, PlainText = 16;
    private object? synthesizer;
    private readonly object? output;

    // 默认播放到系统设备。测试可传入内存流，校验波形而不打扰用户。
    internal Speech(object? output = null) => this.output = output;

    // 翻译后优先采用实际语种。未提交的输入使用字符集判断，避免重发翻译请求。
    internal static string Language(string? label, string text)
    {
        string name = (label ?? "").Trim();
        if (name.Contains("中文") || name.Contains("汉语") || name.Contains("普通话"))
            return name.Contains("繁") ? "zh-TW" : "zh-CN";
        string? code = name switch
        {
            "英语" or "英文" or "美式英语" or "English" => "en",
            "日语" or "日文" => "ja", "韩语" or "韩文" or "朝鲜语" => "ko",
            "法语" or "法文" => "fr", "德语" or "德文" => "de",
            "西班牙语" => "es", "意大利语" => "it", "葡萄牙语" => "pt",
            "俄语" or "俄文" => "ru", "荷兰语" => "nl", "波兰语" => "pl",
            "土耳其语" => "tr", "越南语" => "vi", "泰语" => "th",
            "印尼语" or "印度尼西亚语" => "id", "阿拉伯语" => "ar", "印地语" => "hi",
            _ => null
        };
        if (code != null) return code;
        if (name.Length is >= 2 and <= 12 && name.All(c => char.IsAsciiLetter(c) || c == '-'))
        {
            try
            {
                var culture = CultureInfo.GetCultureInfo(name);
                if (culture.TwoLetterISOLanguageName.Length == 2) return culture.Name;
            }
            catch (CultureNotFoundException) { }
        }
        bool han = false;
        foreach (var c in text)
        {
            switch (c)
            {
                case >= '\u3040' and <= '\u30ff': return "ja";
                case >= '\uac00' and <= '\ud7af': return "ko";
                case >= '\u0400' and <= '\u04ff': return "ru";
                case >= '\u0600' and <= '\u06ff': return "ar";
                case >= '\u0900' and <= '\u097f': return "hi";
                case >= '\u0e00' and <= '\u0e7f': return "th";
                case >= '\u3400' and <= '\u9fff': han = true; break;
            }
        }
        return han ? "zh-CN" : "en";
    }

    // 先匹配地区，再匹配同语种，不用其他语言的声音硬读。
    internal static int Match(string language, IReadOnlyList<string> voices)
    {
        var primary = language.Split('-')[0];
        int fallback = -1;
        for (int i = 0; i < voices.Count; i++)
        {
            if (voices[i].Equals(language, StringComparison.OrdinalIgnoreCase)) return i;
            if (fallback < 0 && voices[i].Split('-')[0].Equals(primary, StringComparison.OrdinalIgnoreCase))
                fallback = i;
        }
        return fallback;
    }

    private static void SelectVoice(object instance, string language, string? label)
    {
        dynamic speaker = instance;
        dynamic tokens = speaker.GetVoices();
        try
        {
            List<string> languages = [];
            for (int i = 0; i < tokens.Count; i++)
            {
                dynamic token = tokens.Item(i);
                try
                {
                    string hex = token.GetAttribute("Language");
                    int id = int.Parse(hex.Split(';')[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    languages.Add(CultureInfo.GetCultureInfo(id).Name);
                }
                catch (Exception e) when (e is ArgumentException or FormatException or OverflowException or COMException)
                {
                    languages.Add("");
                }
                finally { Marshal.ReleaseComObject(token); }
            }
            int index = Match(language, languages);
            if (index < 0)
            {
                string display = string.IsNullOrWhiteSpace(label) ? language : label;
                throw new UserError($"未找到可朗读“{display}”的本地语音。可在 Windows 设置的“时间和语言 → 语音”中添加语音包。");
            }
            object selected = tokens.Item(index);
            try { speaker.Voice = (dynamic)selected; }
            finally { Marshal.ReleaseComObject(selected); }
        }
        finally { Marshal.ReleaseComObject(tokens); }
    }

    // 纯文本标志可避免将选中的 XML、网页或代码作为 SAPI 指令处理。
    internal void Start(string text, string? label)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new UserError("请先输入要朗读的内容。");
        if (text.Length > Catalog.TextLimit * 4) throw new UserError("内容过长，请分段朗读。");
        Dispose();
        try
        {
            var type = Type.GetTypeFromProgID("SAPI.SpVoice") ?? throw new UserError("系统没有可用的 Windows 语音服务。");
            synthesizer = Activator.CreateInstance(type)!;
            SelectVoice(synthesizer, Language(label, text), label);
            dynamic voice = synthesizer;
            if (output != null) voice.AudioOutputStream = (dynamic)output;
            voice.Speak(text.Trim(), Async | PlainText);
        }
        catch { Dispose(); throw; }
    }

    // 仅在播放时查询完成状态，UI 线程不等待音频结束。
    internal bool Done()
    {
        if (synthesizer == null) return true;
        dynamic voice = synthesizer;
        if (!voice.WaitUntilDone(0)) return false;
        dynamic status = voice.Status;
        try { Marshal.ThrowExceptionForHR((int)status.LastHResult); }
        finally { Marshal.ReleaseComObject(status); }
        return true;
    }

    public void Dispose()
    {
        if (synthesizer == null) return;
        dynamic voice = synthesizer;
        synthesizer = null;
        try { voice.Speak("", Async | Purge | PlainText); }
        catch (COMException) { }
        finally { Marshal.ReleaseComObject(voice); }
    }
}
