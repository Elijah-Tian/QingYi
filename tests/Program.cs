using QingYi;
using System.IO;
using System.Text.Json;

internal sealed class TestClock : TimeProvider
{
    public DateTimeOffset Current = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Current;
}

internal static class Program
{
    private static int checks;
    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new Exception("验证失败 " + name);
        checks++;
    }
    private static void Reject(Action action, string label)
    {
        try { action(); } catch (UserError) { checks++; return; }
        throw new Exception("错误放行 " + label);
    }

    // 测试只操作临时目录；只有显式传入 --live 才发送两条固定的测试文本。
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--speech")) return SpeechChecks.Run();
        if (args.Contains("--speech-offline")) return VisualChecks.Run(offline: true);
        if (args.Contains("--ui")) return VisualChecks.Run();
        if (args.Contains("--fixture")) return DesktopChecks.Fixture();
        if (args.Contains("--desktop")) return DesktopChecks.Run();
        var root = Directory.CreateTempSubdirectory("QingYi-");
        try
        {
            Assert(Speech.Language(null, "branch") == "en", "翻译前直接读英文");
            Assert(Speech.Language(null, "一句中文") == "zh-CN", "翻译前直接读中文");
            Assert(Speech.Language("法语", "bonjour") == "fr", "采用实际源语言");
            Assert(Speech.Language("繁體中文", "你好") == "zh-TW", "繁体语音");
            Assert(Speech.Language(null, "新しい") == "ja", "含汉字的日语");
            Assert(Speech.Match("zh-TW", ["en-US","zh-CN","zh-TW"]) == 2, "地区优先");
            Assert(Speech.Match("zh-TW", ["en-US","zh-CN"]) == 1, "同语种回退");
            Assert(Speech.Match("ko", ["en-US","zh-CN"]) == -1, "缺少语音不猜读");
            using (var speaker = new Speech()) Reject(() => speaker.Start(" ", null), "空文本不能朗读");
            var time = new TestClock();
            var settings = new Preferences { Scene = "软件开发" };
            var q = Query.Create("  branch ", settings, "test");
            var a = new Answer("英语", "简体中文", "word", "树枝", "分支");
            var file = Path.Combine(root.FullName, "history.db");
            Assert(q.Key != Query.Create("Branch", settings, "test").Key && q.Text == "branch", "保留大小写");
            Assert(q.Key != (q with { Scene = "通用场景" }).Key && q.Key != (q with { Target = "日语" }).Key &&
                   q.Key != (q with { Model = "a" }).Key && q.Key != (q with { Detail = "会计" }).Key, "不同缓存键");
            Reject(() => Query.Create(" \n", settings, "test"), "空内容");
            Reject(() => Query.Create(new string('a', 24001), settings, "test"), "超长内容");
            Assert(Codex.Preview("{\"translation\":\"第一行\\n第二行\\") == "第一行\n第二行", "未完成的转义字符");
            Assert(Codex.Preview("{\"source\":\"日语\",\"translation\":\"本地\\u4e") == "本地", "跨块 Unicode");
            Assert(Codex.Preview("{\"translation\":\"已经完成\",\"context\":\"abc") == "已经完成", "只显示已完成译文");
            Assert(Codex.Preview("{\"context\":\"translation\"") == null, "忽略无关字段");
            Reject(() => Answer.Parse("{}", q), "损坏的结果");
            Reject(() => Answer.Parse("not json", q), "无效协议");
            Reject(() => Codex.EnsureIncluded(JsonSerializer.SerializeToElement(new { ordinaryUsageAllowed = false })), "额度耗尽");
            Reject(() => Codex.EnsureIncluded(JsonSerializer.SerializeToElement(new { })), "未知额度");
            Reject(() => Codex.EnsureIncluded(JsonSerializer.SerializeToElement(new { ordinaryUsageAllowed = true, rateLimits = new { primary = new { usedPercent = 100 } } })), "窗口耗尽");
            using (var h = new History(file, time))
            {
                foreach (int i in Enumerable.Range(1, 10))
                {
                    var e = h.Store(q, a);
                    Assert(e.Expires == time.Current.AddDays(i == 1 ? 7 : i < 5 ? 14 : i < 10 ? 30 : 60) && e.Hits == i, "频率 " + i);
                    time.Current = time.Current.AddDays(1);
                }
                Assert(h.Search("BRAN").Count == 1 && h.Search("树").Count == 1 && h.Search("%").Count == 0, "搜索合并");
                time.Current = time.Current.AddDays(30);
                Assert(h.Peek(q.Key)!.Hits == 10, "历史只读");
                var update = h.Store(q, a with { Translation = "更新" });
                Assert(update.Hits == 11 && update.Expires == time.Current.AddDays(7), "滚动窗口");
                Assert(h.Search("更新").Count == 1 && h.Search("树").Count == 0, "覆盖旧译文");
                time.Current = update.Expires;
                Assert(h.Peek(q.Key) == null && h.Search("").Count == 0, "精确过期");
                Assert(h.Store(q, a).Hits == 1, "过期重新查询");
                h.Remove(q.Key);
                Assert(h.Store(q, a).Expires == time.Current.AddDays(7), "单删并级联清理");
                h.Clear();
                Assert(h.Search("").Count == 0, "清空");
                Assert(h.Store(q, a with { Kind = "sentence" }).Expires == time.Current.AddDays(7), "句子");
                Assert(h.Store(q, a with { Kind = "passage" }).Expires == time.Current.AddDays(1), "长文");
            }
            using (var h = new History(file, time)) { Assert(h.Peek(q.Key)?.Hits == 2, "重新打开数据库"); }
            using (var h = new History(file, time, 160000))
            {
                for (int i = 0; i < 5; i++) h.Store(q, a);
                for (int i = 0; i < 20; i++) h.Store(q with { Text = i + new string('x', 5000) }, a);
                Assert(h.Peek(q.Key) != null && h.Search("").Count < 21 && new FileInfo(file).Length <= 160000, "容量限制优先保留高频");
            }
            string path = Path.Combine(root.FullName, "prefs.json");
            settings.Save(path);
            Assert(Preferences.Load(path) == settings, "保存偏好");
            File.WriteAllText(path, "{invalid");
            Assert(Preferences.Load(path) == new Preferences(), "损坏偏好");
            string link = Path.Combine(root.FullName, "QingYi.lnk");
            Desktop.SetShortcut(true, link);
            Assert(File.Exists(link), "生成临时启动快捷方式");
            Desktop.SetShortcut(false, link);
            Assert(!File.Exists(link), "删除临时启动快捷方式");
            Console.WriteLine($"PASS {checks} checks");
            if (args.Contains("--live")) Live(q).GetAwaiter().GetResult();
            return 0;
        }
        finally { root.Delete(true); }
    }

    private static async Task Live(Query q)
    {
        using var cli = new Codex();
        var models = await cli.Discover("", default);
        Console.WriteLine("models " + models.Length + " / " + cli.DefaultModel);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var a = await cli.Translate(q with { Model = cli.DefaultModel }, "", default);
        Console.WriteLine($"{watch.Elapsed.TotalSeconds:F2}s {a}");
        Assert(a.Kind == "word" && a.Translation.Contains("树") && a.Context.Contains("分支"), "真实 Codex 翻译");
        watch.Restart();
        var second = Query.Create("请打开窗口。\n\n今天阳光很好。", new Preferences(), cli.DefaultModel);
        var b = await cli.Translate(second, "", default);
        Console.WriteLine($"{watch.Elapsed.TotalSeconds:F2}s {b}");
        Assert(b.Kind == "passage" && b.Translation.Contains("window", StringComparison.OrdinalIgnoreCase)
            && b.Translation.Contains('\n') && b.Context == "", "同进程新会话与中文段落译英");
    }
}
