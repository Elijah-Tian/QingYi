global using System;
global using System.IO;
global using System.Linq;
global using System.Collections.Generic;
global using System.Threading;
global using System.Threading.Tasks;
global using System.Text;
global using System.Text.Json;
global using System.Text.Json.Serialization;
using System.Security.Cryptography;

namespace QingYi;

internal static class Catalog
{
    public const string Auto = "自动";
    public const string Custom = "自定义";
    public const string General = "通用场景";
    public const int TextLimit = 24000;
    public static readonly string[] Languages = [Auto, "简体中文", "繁體中文", "英语", "日语", "韩语", "法语", "德语", "西班牙语", "意大利语", "葡萄牙语", "俄语", "荷兰语", "波兰语", "土耳其语", "越南语", "泰语", "印尼语", "阿拉伯语", "印地语"];
    public static readonly string[] Scenes = [General, "软件开发", "数据分析", "人力资源", "商务办公", "金融财务", "法律法务", "医疗健康", Custom];
    public static readonly string[] Themes = ["跟随系统", "浅色", "深色"];
    public static readonly string[] Shortcuts = ["Alt + Q", "Alt + W", "Alt + T", "Ctrl + Alt + Q", "Ctrl + Alt + T", "Ctrl + Shift + Y"];
    public static string DataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QingYi");
}

internal sealed record Preferences
{
    public string Scene { get; init; } = Catalog.General;
    public string Description { get; init; } = "";
    public string Target { get; init; } = Catalog.Auto;
    public string Model { get; init; } = "";
    public string Theme { get; init; } = Catalog.Themes[0];
    public string Shortcut { get; init; } = Catalog.Shortcuts[0];
    public bool Selection { get; init; } = true;
    public string CliPath { get; init; } = "";
    public bool Welcomed { get; init; }

    // 从本地读取设置，对过期选项和损坏的文件恢复默认值。
    public static Preferences Load(string path)
    {
        try
        {
            var s = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new();
            var custom = (s.Description ?? "").Trim();
            return s with
            {
                Scene = Catalog.Scenes.Contains(s.Scene) && (s.Scene != Catalog.Custom || custom.Length is > 0 and <= 500) ? s.Scene : Catalog.General,
                Description = custom.Length <= 500 ? custom : "",
                Target = Catalog.Languages.Contains(s.Target) ? s.Target : Catalog.Auto,
                Theme = Catalog.Themes.Contains(s.Theme) ? s.Theme : Catalog.Themes[0],
                Shortcut = Catalog.Shortcuts.Contains(s.Shortcut) ? s.Shortcut : Catalog.Shortcuts[0],
                CliPath = s.CliPath ?? "",
                Model = s.Model ?? ""
            };
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    // 临时文件写完后再替换，避免进程异常退出破坏配置。
    public void Save(string path)
    {
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(path + ".new", path, true);
    }
}

internal sealed record Query(string Text, string Target, string Scene, string Detail, string Model)
{
    // 序列化完整键，防止不同语言、场景或模型间串用译文。保留大小写。
    [JsonIgnore] public string Key => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)));
    public static Query Create(string text, Preferences settings, string model)
    {
        text = text.ReplaceLineEndings("\n").Trim();
        if (text.Length == 0 || text.Contains('\0')) throw new UserError("请输入有效的翻译内容。");
        if (text.Length > Catalog.TextLimit) throw new UserError($"单次支持 {Catalog.TextLimit:N0} 个字符，请分段翻译。");
        return new(text, settings.Target, settings.Scene, settings.Scene == Catalog.Custom ? settings.Description.Trim() : "", model);
    }
}

internal sealed record Answer(string Source, string Target, string Kind, string Translation, string Context)
{
    // 仅接收完整的结构化结果。长文不因输出截断而被误缓存。
    public static Answer Parse(string json, Query request)
    {
        try
        {
            var a = JsonSerializer.Deserialize<Answer>(json, JsonSerializerOptions.Web);
            if (a is not null && a.Kind is "word" or "phrase" or "sentence" or "passage" &&
                !string.IsNullOrWhiteSpace(a.Translation) && !string.IsNullOrWhiteSpace(a.Source) &&
                !string.IsNullOrWhiteSpace(a.Target) && a.Context != null && a.Source.Length <= 48 && a.Target.Length <= 48)
                return a with { Translation = a.Translation.Trim(), Context = request.Scene == Catalog.General ? "" : a.Context.Trim() };
        }
        catch (JsonException) { }
        throw new UserError("译文格式不完整，请重试或分段翻译。");
    }
}

internal record Entry(Query Request, Answer Result, int Hits, DateTimeOffset Last, DateTimeOffset Expires);
internal record HistoryRow(string Id, string Preview, string Caption, int Hits, DateTimeOffset Last);
internal sealed class UserError(string message) : Exception(message);
