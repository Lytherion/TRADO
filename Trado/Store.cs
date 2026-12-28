using Microsoft.Data.Sqlite;
using System.Globalization;
using System.IO;

namespace Trado;

sealed class Store : IDisposable
{
    readonly SqliteConnection db;
    static string Connection(string path, bool readOnly = false) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Pooling = false,
        ForeignKeys = true,
        DefaultTimeout = 3,
        Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate
    }.ToString();

    public Store(string path)
    {
        db = new(Connection(path)); db.Open();
        using var schema = new StreamReader(typeof(Store).Assembly.GetManifestResourceStream("Trado.Schema.sql")!);
        try { Initialize(schema.ReadToEnd()); }
        catch { db.Dispose(); throw; }
    }

    void Initialize(string schema)
    {
        var columns = new HashSet<string>();
        using (var cmd = Command("PRAGMA table_info(tasks)"))
        using (var reader = cmd.ExecuteReader())
            while (reader.Read()) columns.Add(reader.GetString(1));

        using var links = Command("SELECT 1 FROM pragma_foreign_key_list('tasks') WHERE [from]='recurring_id' AND [table]='recurring_tasks' AND on_delete='SET NULL'");
        bool rebuild = columns.Count > 0 && (columns.Contains("due_time") || columns.Contains("snooze_until") || links.ExecuteScalar() == null);
        // Rebuild without cascading deletes to legacy tables referencing task IDs.
        if (rebuild) Execute("PRAGMA foreign_keys=OFF");
        using (var tx = db.BeginTransaction())
        {
            if (rebuild)
            {
                var times = new[] { "snooze_until", "remind_time", "due_time" }.Where(columns.Contains).ToArray();
                if (times.Length == 0) throw new InvalidDataException("旧任务表缺少提醒时间字段");
                var due = times.Length == 1 ? times[0] : $"coalesce({string.Join(',', times)})";
                Execute($"""
                    CREATE TEMP TABLE legacy_tasks AS
                    SELECT id,title,description,start_time,{due} AS remind_time,status,tags,recurring_id,
                           notified,created_at,updated_at,completed_at FROM tasks;
                    DROP TABLE tasks;
                    """, tx);
            }
            Execute(schema, tx);
            var ruleColumns = new HashSet<string>();
            using (var cmd = Command("PRAGMA table_info(recurring_tasks)", tx))
            using (var reader = cmd.ExecuteReader())
                while (reader.Read()) ruleColumns.Add(reader.GetString(1));
            foreach (var (name, value) in new[] { ("trade_rank", 0), ("quarter_month", 1), ("holiday_shift", 0) })
                if (!ruleColumns.Contains(name))
                    Execute($"ALTER TABLE recurring_tasks ADD COLUMN {name} INTEGER NOT NULL DEFAULT {value}", tx);
            if (rebuild)
                Execute("""
                    INSERT INTO tasks(id,title,description,start_time,remind_time,status,tags,recurring_id,
                                      notified,created_at,updated_at,completed_at)
                    SELECT id,title,description,start_time,remind_time,status,tags,
                           CASE WHEN recurring_id IN (SELECT id FROM recurring_tasks) THEN recurring_id END,
                           notified,created_at,updated_at,completed_at FROM legacy_tasks;
                    DROP TABLE legacy_tasks;
                    """, tx);
            Execute("UPDATE tasks SET notified=0 WHERE status=0 AND notified IS NOT 0", tx);
            tx.Commit();
        }
        if (rebuild) Execute("PRAGMA foreign_keys=ON");
    }

    public static void Snapshot(string source, string target)
    {
        if (File.Exists(target)) throw new IOException("目标数据库已存在");
        using var from = new SqliteConnection(Connection(source, true)); from.Open();
        using var to = new SqliteConnection(Connection(target)); to.Open();
        from.BackupDatabase(to);
        using var cmd = to.CreateCommand(); cmd.CommandText = "PRAGMA integrity_check";
        if (cmd.ExecuteScalar()?.ToString() != "ok") throw new InvalidDataException("副本完整性检查失败");
        cmd.CommandText = "SELECT notified,recurring_id FROM tasks LIMIT 1"; cmd.ExecuteScalar();
    }

    static string Table(Kind k) => k switch { Kind.Task => "tasks", Kind.Rule => "recurring_tasks", Kind.Note => "permanent_tasks", _ => throw new ArgumentException() };
    static string Stamp(DateTime value) => value.ToString("yyyy-MM-ddTHH:mm:ss.ffffff", CultureInfo.InvariantCulture);
    SqliteCommand Command(string sql, SqliteTransaction? tx = null, params object?[] values)
    {
        var cmd = db.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql;
        for (int i = 0; i < values.Length; i++) cmd.Parameters.AddWithValue("@p" + i, values[i] ?? DBNull.Value);
        return cmd;
    }
    int Execute(string sql, SqliteTransaction? tx = null, params object?[] values)
    {
        using var cmd = Command(sql, tx, values); return cmd.ExecuteNonQuery();
    }
    static Item Read(SqliteDataReader r, Kind k)
    {
        string S(string col) => r[col].ToString() ?? "";
        DateTime? D(string col) => S(col) == "" ? null : DateTime.Parse(S(col), CultureInfo.InvariantCulture);
        var item = new Item(k) { Id = (long)r["id"], Title = S("title"), Description = S("description"), Tags = S("tags"), Created = D("created_at")!.Value };
        return k switch
        {
            Kind.Task => item with { Start = D("start_time"), Due = D("remind_time"), Done = S("status") == "1", Notified = S("notified") == "1", RuleId = r["recurring_id"] as long?, Completed = D("completed_at") },
            Kind.Rule => item with
            {
                Due = D("remind_time"),
                Repeat = S("recur_type"),
                Rank = int.Parse(S("trade_rank")),
                QuarterMonth = int.Parse(S("quarter_month")),
                Shift = (HolidayShift)int.Parse(S("holiday_shift")),
                Interval = int.Parse(S("recur_interval")),
                Days = S("recur_days").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray(),
                Until = D("recur_end_date"),
                Last = D("last_generated_date"),
                Active = S("is_active") == "1"
            },
            _ => item
        };
    }
    public List<Item> List(Kind k)
    {
        var order = k == Kind.Note ? "created_at DESC" : "remind_time,id";
        using var cmd = Command($"SELECT * FROM {Table(k)} ORDER BY {order}");
        using var reader = cmd.ExecuteReader(); List<Item> result = [];
        while (reader.Read()) result.Add(Read(reader, k)); return result;
    }
    public void Save(Item x)
    {
        if (string.IsNullOrWhiteSpace(x.Title)) throw new ArgumentException("请输入标题");
        Dictionary<string, object?> fields = new() { ["title"] = x.Title, ["description"] = x.Description, ["tags"] = x.Tags };
        if (x.Id == 0) fields["created_at"] = Stamp(x.Created);
        if (x.Kind != Kind.Rule) fields["updated_at"] = Stamp(DateTime.Now);
        if (x.Kind == Kind.Task)
        {
            fields["start_time"] = x.Start is DateTime start ? Stamp(start) : null;
            fields["remind_time"] = x.Due is DateTime due ? Stamp(due) : null;
            fields["status"] = x.Done; fields["notified"] = x.Notified;
            fields["completed_at"] = x.Done ? Stamp(x.Completed ?? DateTime.Now) : null;
        }
        if (x.Kind == Kind.Rule)
        {
            fields["remind_time"] = x.Due!.Value.ToString("HH:mm:ss"); fields["recur_type"] = x.Repeat;
            fields["recur_days"] = string.Join(',', x.Days); fields["recur_end_date"] = x.Until?.ToString("yyyy-MM-dd");
            fields["trade_rank"] = x.Rank; fields["quarter_month"] = x.QuarterMonth; fields["holiday_shift"] = (int)x.Shift;
            fields["recur_interval"] = x.Interval; fields["is_active"] = x.Active;
        }
        var parameters = fields.Keys.Select((_, i) => "@p" + i).ToList();
        string sql = x.Id == 0 ? $"INSERT INTO {Table(x.Kind)} ({string.Join(',', fields.Keys)}) VALUES ({string.Join(',', parameters)})" :
            $"UPDATE {Table(x.Kind)} SET {string.Join(',', fields.Keys.Zip(parameters, (k, p) => k + "=" + p))} WHERE id=@p{fields.Count}";
        var values = fields.Values.ToList(); if (x.Id != 0) values.Add(x.Id);
        if (Execute(sql, null, values.ToArray()) != 1) throw new InvalidOperationException("记录已失效，请刷新");
    }
    public void Delete(Item x)
    {
        using var tx = db.BeginTransaction();
        if (x.Kind == Kind.Rule) Execute("UPDATE tasks SET recurring_id=NULL WHERE recurring_id=@p0", tx, x.Id);
        Execute($"DELETE FROM {Table(x.Kind)} WHERE id=@p0", tx, x.Id); tx.Commit();
    }
    public bool Generate(DateTime day, List<Item> rules)
    {
        if (rules.Count == 0) return false;
        using var tx = db.BeginTransaction(); string date = day.ToString("yyyy-MM-dd");
        foreach (var r in rules)
        {
            if (Execute("UPDATE recurring_tasks SET last_generated_date=@p0 WHERE id=@p1 AND (last_generated_date IS NULL OR last_generated_date<@p0)", tx, date, r.Id) != 1) continue;
            Execute("DELETE FROM tasks WHERE recurring_id=@p0 AND status=0", tx, r.Id);
            Execute("INSERT INTO tasks(title,description,tags,recurring_id,remind_time,created_at) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)", tx, r.Title, r.Description, r.Tags, r.Id, Stamp(day.Date + r.Due!.Value.TimeOfDay), Stamp(DateTime.Now));
        }
        tx.Commit(); return true;
    }
    public Item? Pending(long id, DateTime now, SqliteTransaction? tx = null)
    {
        using var cmd = Command("SELECT * FROM tasks WHERE id=@p0 AND status=0 AND notified=0 AND remind_time<=@p1", tx, id, Stamp(now));
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? Read(reader, Kind.Task) : null;
    }

    public void Resolve(Item original, DateTime? snooze, bool detach = false)
    {
        using var tx = db.BeginTransaction();
        var now = DateTime.Now;
        var current = Pending(original.Id, now, tx);
        if (current != null && current.Due == original.Due)
        {
            if (snooze.HasValue)
                // Only the explicit next-day action survives the next rule generation.
                Execute("UPDATE tasks SET remind_time=@p0,updated_at=@p1,recurring_id=@p2 WHERE id=@p3",
                    tx, Stamp(snooze.Value), Stamp(now), detach ? null : current.RuleId, original.Id);
            else
                Execute("UPDATE tasks SET status=1,notified=1,completed_at=@p0,updated_at=@p0 WHERE id=@p1", tx, Stamp(now), original.Id);
        }
        tx.Commit();
    }

    public Item? Due(DateTime now)
    {
        using var cmd = Command("SELECT * FROM tasks WHERE status=0 AND notified=0 AND remind_time IS NOT NULL AND remind_time<=@p0 ORDER BY remind_time,id LIMIT 1", null, Stamp(now));
        using var reader = cmd.ExecuteReader(); return reader.Read() ? Read(reader, Kind.Task) : null;
    }
    public string? PillPosition
    {
        get
        {
            using var cmd = Command("SELECT value FROM settings WHERE key='pillPosition'");
            return cmd.ExecuteScalar() as string;
        }
        set => Execute("INSERT OR REPLACE INTO settings(key,value) VALUES('pillPosition',@p0)", null, value);
    }
    public void Dispose() => db.Dispose();
}
