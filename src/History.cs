using Microsoft.Data.Sqlite;

namespace QingYi;

// 共用一份记录，访问时间戳仅用于计算滚动窗口，浏览历史不会计次。
internal sealed class History : IDisposable
{
    private readonly SqliteConnection db;
    private readonly long budget;
    private readonly TimeProvider clock;
    static History() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());

    // 数据文件只存储在本机。测试可以传入可控时钟和较小容量。
    internal History(string file, TimeProvider? time = null, long capacity = 100_000_000)
    {
        clock = time ?? TimeProvider.System;
        budget = capacity;
        db = new(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false, DefaultTimeout = 2 }.ToString());
        db.Open();
        Run("""
            PRAGMA auto_vacuum=FULL;
            PRAGMA secure_delete=ON;
            PRAGMA foreign_keys=ON;
            CREATE TABLE IF NOT EXISTS translations(
              id TEXT PRIMARY KEY, request TEXT NOT NULL, result TEXT NOT NULL,
              original TEXT NOT NULL, summary TEXT NOT NULL, hits INTEGER NOT NULL,
              last INTEGER NOT NULL, expires INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS by_expiry ON translations(expires);
            CREATE INDEX IF NOT EXISTS by_recent ON translations(last DESC);
            CREATE TABLE IF NOT EXISTS visits(
              item TEXT NOT NULL REFERENCES translations(id) ON DELETE CASCADE, moment INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS by_item ON visits(item,moment);
            CREATE INDEX IF NOT EXISTS by_time ON visits(moment);
            """);
        Maintain();
    }

    // 所有动态参数走绑定，包括搜索词和粘贴的多行文本。
    private SqliteCommand Command(string sql, params object[] values)
    {
        var c = db.CreateCommand();
        c.CommandText = sql;
        for (int i = 0; i < values.Length; i++) c.Parameters.AddWithValue("$" + i, values[i]);
        return c;
    }
    private void Run(string sql, params object[] values)
    {
        using var c = Command(sql, values);
        c.ExecuteNonQuery();
    }
    private long Count(string sql, params object[] values)
    {
        using var c = Command(sql, values);
        return Convert.ToInt64(c.ExecuteScalar());
    }
    private long Now => clock.GetUtcNow().ToUnixTimeMilliseconds();
    private const long Day = 86_400_000;

    // 计数包含本次成功请求，保留期从本次开始，非按自然日切换。
    internal static int Lifetime(string kind, long frequency) => kind switch
    {
        "passage" => 1,
        "sentence" => 7,
        _ => frequency switch { >= 10 => 60, >= 5 => 30, >= 2 => 14, _ => 7 }
    };

    // 不增加查询次数，过期数据即使尚未物理清理也不能返回。
    public Entry? Peek(string key)
    {
        using var cmd = Command("SELECT request,result,hits,last,expires FROM translations WHERE id=$0 AND expires>$1", key, Now);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        var query = JsonSerializer.Deserialize<Query>(r.GetString(0))!;
        var answer = JsonSerializer.Deserialize<Answer>(r.GetString(1))!;
        return new(query, answer, r.GetInt32(2), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(3)), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(4)));
    }

    // 命中缓存和成功的重新翻译共用事务，失败和取消不会替换旧结果。
    public Entry Store(Query q, Answer a)
    {
        var id = q.Key;
        long now = Now;
        Run("BEGIN IMMEDIATE");
        try
        {
            Purge(now);
            var recent = Count("SELECT count(*) FROM visits WHERE item=$0", id) + 1;
            long expires = now + Day * Lifetime(a.Kind, recent);
            Run("""
                INSERT INTO translations VALUES($0,$1,$2,$3,$4,1,$5,$6)
                ON CONFLICT(id) DO UPDATE SET result=excluded.result, summary=excluded.summary,
                   hits=hits+1,last=excluded.last,expires=excluded.expires
                """, id, JsonSerializer.Serialize(q), JsonSerializer.Serialize(a), q.Text, a.Translation, now, expires);
            Run("INSERT INTO visits VALUES($0,$1)", id, now);
            var result = Peek(id)!;
            Trim();
            Run("COMMIT");
            return result;
        }
        catch { Run("ROLLBACK"); throw; }
    }

    // 分页获取摘要，避免列表一次读入全部长文。LIKE 特殊字符按字面值检索。
    public List<HistoryRow> Search(string keyword, int offset = 0, int limit = 50)
    {
        using var cmd = Command("""
            SELECT id,substr(original,1,120),substr(summary,1,150),hits,last FROM translations
            WHERE expires>$0 AND (instr(lower(original),lower($1))>0 OR instr(lower(summary),lower($1))>0)
            ORDER BY last DESC,rowid DESC LIMIT $2 OFFSET $3
            """, Now, keyword.Trim(), limit, offset);
        using var r = cmd.ExecuteReader();
        List<HistoryRow> list = [];
        while (r.Read()) list.Add(new(r.GetString(0), r.GetString(1).ReplaceLineEndings(" "), r.GetString(2).ReplaceLineEndings(" "),
            r.GetInt32(3), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(4)).ToLocalTime()));
        return list;
    }

    private void Purge(long now)
    {
        Run("DELETE FROM translations WHERE expires<=$0", now);
        Run("DELETE FROM visits WHERE moment<=$0", now - 30 * Day);
    }

    // 容量到顶时按近 30 天频率、最近查询时间依次淘汰。提交时 SQLite 回收空页。
    private void Trim()
    {
        var size = Count("PRAGMA page_size");
        while ((Count("PRAGMA page_count") - Count("PRAGMA freelist_count")) * size > budget)
        {
            using var c = Command("""
                DELETE FROM translations WHERE id IN (
                    SELECT id FROM translations LEFT JOIN visits ON item=id
                    GROUP BY id ORDER BY count(moment),last LIMIT 1)
                """);
            if (c.ExecuteNonQuery() == 0) break;
        }
    }
    public void Maintain() { Purge(Now); Trim(); }
    public void Remove(string key) => Run("DELETE FROM translations WHERE id=$0", key);
    public void Clear() => Run("DELETE FROM translations");
    public void Dispose() => db.Dispose();
}
