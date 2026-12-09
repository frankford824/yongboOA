using System.Text.Json;
using Microsoft.Data.Sqlite;
using YongboOA.Core.Api;

namespace YongboOA.Core.Services;

public sealed record ImPending(long Conversation, string Key, string Body, string? Error, long ReplyTo = 0, ImAttachment? Attachment = null);

public sealed class ImCache : IDisposable
{
    private static readonly Lazy<bool> Provider = new(() =>
    {
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        return true;
    });

    private sealed record MessageMetadata(long ReplyTo, string? Forwarded, long Asset, string? AssetName, DateTimeOffset? Edited,
        bool Revoked, long ChatFile = 0, string? CardKind = null, string? CardId = null, string? CardTitle = null);
    private sealed record PendingMetadata(long ReplyTo, ImAttachment? Attachment);

    private readonly SqliteConnection db;

    public ImCache(string path)
    {
        _ = Provider.Value;
        db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
        db.Open();
        Exec("""
            PRAGMA journal_mode=WAL;
            PRAGMA busy_timeout=3000;
            PRAGMA secure_delete=ON;
            CREATE TABLE IF NOT EXISTS conversation(
                cid INTEGER PRIMARY KEY,
                kind TEXT NOT NULL,
                name TEXT NOT NULL,
                first_seq INTEGER NOT NULL,
                last_seq INTEGER NOT NULL,
                read_only INTEGER NOT NULL,
                can_invite INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS cursor(cid INTEGER PRIMARY KEY, seq INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS visible_scope(cid INTEGER PRIMARY KEY, first_seq INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS read_state(cid INTEGER PRIMARY KEY, seq INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS message(cid INTEGER, seq INTEGER, sender INTEGER, name TEXT, key TEXT, body TEXT, created TEXT, PRIMARY KEY(cid,seq));
            CREATE TABLE IF NOT EXISTS pending(cid INTEGER NOT NULL, key TEXT PRIMARY KEY, body TEXT, error TEXT);
            """);
        using var migration = db.BeginTransaction();
        foreach (var table in new[] { "conversation", "message", "pending" })
        {
            using var columns = Query($"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='metadata'", tx: migration);
            if ((long)columns.ExecuteScalar()! == 0)
                Exec($"ALTER TABLE {table} ADD COLUMN metadata TEXT NOT NULL DEFAULT ''", tx: migration);
        }
        migration.Commit();
    }

    private static string RetentionCutoffUtc() => DateTimeOffset.UtcNow.AddYears(-2).ToString("O");

    private SqliteCommand Query(string sql, long cid = 0, long seq = 0, string key = "", string body = "", SqliteTransaction? tx = null)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$c", cid);
        cmd.Parameters.AddWithValue("$s", seq);
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$b", body);
        return cmd;
    }

    private void Exec(string sql, long cid = 0, long seq = 0, string key = "", string body = "", SqliteTransaction? tx = null)
    {
        using var cmd = Query(sql, cid, seq, key, body, tx);
        cmd.ExecuteNonQuery();
    }

    public long Cursor(long cid)
    {
        using var cmd = Query("SELECT seq FROM cursor WHERE cid=$c", cid);
        return (long?)cmd.ExecuteScalar() ?? 0;
    }

    public long ReadSeq(long cid)
    {
        using var cmd = Query("SELECT seq FROM read_state WHERE cid=$c", cid);
        return (long?)cmd.ExecuteScalar() ?? 0;
    }

    public void MarkRead(long cid, long seq)
    {
        if (seq <= 0) return;
        var current = ReadSeq(cid);
        if (seq > current)
            Exec("INSERT OR REPLACE INTO read_state VALUES($c,$s)", cid, seq);
    }

    public IReadOnlyList<ImConversation> Conversations()
    {
        using var cmd = Query("SELECT cid,kind,name,first_seq,last_seq,read_only,can_invite,metadata FROM conversation ORDER BY CASE WHEN kind='direct' THEN 1 ELSE 0 END, name");
        using var r = cmd.ExecuteReader();
        var items = new List<ImConversation>();
        while (r.Read())
        {
            items.Add(ReadMetadata<ImConversation>(r.GetString(7)) ?? new ImConversation(
                r.GetInt64(0),
                r.GetString(1),
                r.GetString(2),
                r.GetInt64(3),
                r.GetInt64(4),
                r.GetInt64(5) != 0,
                r.GetInt64(6) != 0));
        }
        return items;
    }

    public void Apply(long cid, ImPage page)
    {
        using var tx = db.BeginTransaction();
        using (var cursor = Query("SELECT seq FROM cursor WHERE cid=$c", cid, tx: tx))
        {
            if (cursor.ExecuteScalar() is long current && current > page.Next) return;
        }
        Exec("DELETE FROM message WHERE cid=$c AND seq<$s", cid, page.First, tx: tx);
        foreach (var m in page.Messages)
        {
            using var cmd = Query("INSERT OR REPLACE INTO message(cid,seq,sender,name,key,body,created,metadata) VALUES($c,$s,$sender,$name,$k,$b,$created,$meta)", cid, m.Seq, m.Key, m.Body, tx);
            cmd.Parameters.AddWithValue("$sender", m.Sender);
            cmd.Parameters.AddWithValue("$name", m.Name);
            // 统一规范为 UTC ISO-8601，确保 SQLite 按字符串比较两年留存边界在任意时区下准确无误。
            cmd.Parameters.AddWithValue("$created", m.Created.ToUniversalTime().ToString("O"));
            cmd.Parameters.AddWithValue("$meta", JsonSerializer.Serialize(new MessageMetadata(m.ReplyTo, m.Forwarded, m.Asset, m.AssetName,
                m.Edited, m.Revoked, m.ChatFile, m.CardKind, m.CardId, m.CardTitle)));
            cmd.ExecuteNonQuery();
            Exec("DELETE FROM pending WHERE cid=$c AND key=$k", cid, key: m.Key, tx: tx);
        }
        Exec("INSERT OR REPLACE INTO cursor VALUES($c,$s)", cid, page.Next, tx: tx);
        tx.Commit();
    }

    public void PurgeUnauthorized(IEnumerable<ImConversation> authorized)
    {
        var allowed = authorized.ToDictionary(c => c.Id);
        using var tx = db.BeginTransaction();
        var keys = new List<long>();
        using (var c = Query(
            "SELECT cid FROM conversation UNION SELECT cid FROM cursor UNION SELECT cid FROM pending UNION SELECT cid FROM message UNION SELECT cid FROM visible_scope UNION SELECT cid FROM read_state",
            tx: tx))
        using (var r = c.ExecuteReader())
        {
            while (r.Read()) keys.Add(r.GetInt64(0));
        }

        foreach (var id in keys)
        {
            if (!allowed.TryGetValue(id, out var conversation))
            {
                RemoveConversation(id, tx);
                continue;
            }

            using var previous = Query("SELECT first_seq FROM visible_scope WHERE cid=$c", id, tx: tx);
            if (previous.ExecuteScalar() is long first && conversation.First < first)
                Exec("INSERT OR REPLACE INTO cursor VALUES($c,$s)", id, conversation.First - 1, tx: tx);
            Exec("INSERT OR REPLACE INTO visible_scope VALUES($c,$s)", id, conversation.First, tx: tx);
            Exec("DELETE FROM message WHERE cid=$c AND seq<$s", id, conversation.First, tx: tx);
            if (conversation.ReadOnly) Exec("UPDATE pending SET error='对方账号已停用' WHERE cid=$c", id, tx: tx);
        }

        Exec("DELETE FROM conversation", tx: tx);
        foreach (var conv in allowed.Values)
        {
            using var ins = db.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT OR REPLACE INTO conversation(cid,kind,name,first_seq,last_seq,read_only,can_invite,metadata) VALUES($c,$kind,$name,$first,$last,$ro,$inv,$meta)";
            ins.Parameters.AddWithValue("$c", conv.Id);
            ins.Parameters.AddWithValue("$kind", conv.Kind);
            ins.Parameters.AddWithValue("$name", conv.Name);
            ins.Parameters.AddWithValue("$first", conv.First);
            ins.Parameters.AddWithValue("$last", conv.Last);
            ins.Parameters.AddWithValue("$ro", conv.ReadOnly ? 1 : 0);
            ins.Parameters.AddWithValue("$inv", conv.CanInvite ? 1 : 0);
            ins.Parameters.AddWithValue("$meta", JsonSerializer.Serialize(conv));
            ins.ExecuteNonQuery();
        }

        Exec("DELETE FROM message WHERE created<$b", body: RetentionCutoffUtc(), tx: tx);
        tx.Commit();
    }

    public void RemoveConversation(long id)
    {
        using var tx = db.BeginTransaction();
        RemoveConversation(id, tx);
        tx.Commit();
    }

    private void RemoveConversation(long id, SqliteTransaction tx)
        => Exec("DELETE FROM conversation WHERE cid=$c; DELETE FROM cursor WHERE cid=$c; DELETE FROM visible_scope WHERE cid=$c; DELETE FROM read_state WHERE cid=$c; DELETE FROM pending WHERE cid=$c; DELETE FROM message WHERE cid=$c",
            id, tx: tx);

    public void Queue(long cid, string key, string text, long replyTo = 0, ImAttachment? attachment = null)
    {
        using var cmd = Query("INSERT INTO pending(cid,key,body,error,metadata) VALUES($c,$k,$b,NULL,$meta)", cid, key: key, body: text);
        cmd.Parameters.AddWithValue("$meta", JsonSerializer.Serialize(new PendingMetadata(replyTo, attachment)));
        cmd.ExecuteNonQuery();
    }

    public void Drop(string key)
        => Exec("DELETE FROM pending WHERE key=$k", key: key);

    public void Fail(string key, string reason)
        => Exec("UPDATE pending SET error=$b WHERE key=$k", key: key, body: reason);

    /// <summary>保留原 client_msg_id 重新排队补发失败消息。</summary>
    public void Retry(string key)
        => Exec("UPDATE pending SET error=NULL WHERE key=$k", key: key);

    public IReadOnlyList<ImPending> Pending()
    {
        using var c = Query("SELECT cid,key,body,error,metadata FROM pending ORDER BY rowid");
        using var r = c.ExecuteReader();
        var items = new List<ImPending>();
        while (r.Read())
        {
            var meta = ReadMetadata<PendingMetadata>(r.GetString(4));
            items.Add(new ImPending(r.GetInt64(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), meta?.ReplyTo ?? 0, meta?.Attachment));
        }
        return items;
    }

    public Dictionary<long, int> PendingCounts()
    {
        using var c = Query("SELECT cid, COUNT(*) FROM pending GROUP BY cid");
        using var r = c.ExecuteReader();
        var result = new Dictionary<long, int>();
        while (r.Read()) result[r.GetInt64(0)] = r.GetInt32(1);
        return result;
    }

    public Dictionary<long, ImMessage> LastMessages()
    {
        using var c = Query("""
            SELECT m.cid, m.seq, m.sender, m.name, m.key, m.body, m.created, m.metadata
            FROM message m
            INNER JOIN (
                SELECT cid, MAX(seq) AS max_seq
                FROM message
                WHERE created >= $b
                GROUP BY cid
            ) latest ON m.cid = latest.cid AND m.seq = latest.max_seq
            """, body: RetentionCutoffUtc());
        using var r = c.ExecuteReader();
        var result = new Dictionary<long, ImMessage>();
        while (r.Read())
        {
            result[r.GetInt64(0)] = ReadMessage(r, 1);
        }
        return result;
    }

    public IReadOnlyList<ImMessage> Messages(long cid, long before = long.MaxValue)
    {
        using var c = Query(
            "SELECT seq,sender,name,key,body,created,metadata FROM message WHERE cid=$c AND seq<$s AND created >= $b ORDER BY seq DESC LIMIT 100",
            cid, before, body: RetentionCutoffUtc());
        using var r = c.ExecuteReader();
        var result = new List<ImMessage>();
        while (r.Read())
            result.Add(ReadMessage(r));
        result.Reverse();
        return result;
    }

    /// <summary>离线时也可检索本地保留期内的已缓存消息。</summary>
    public IReadOnlyList<ImMessage> LocalSearch(long cid, string query)
    {
        var q = query.Trim();
        if (q.Length == 0) return [];
        using var c = db.CreateCommand();
        c.CommandText = """
            SELECT seq,sender,name,key,body,created,metadata
            FROM message
            WHERE cid=$c AND created >= $cutoff AND (body LIKE $q ESCAPE '\' OR name LIKE $q ESCAPE '\')
            ORDER BY seq DESC
            LIMIT 100
            """;
        var escaped = q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        c.Parameters.AddWithValue("$c", cid);
        c.Parameters.AddWithValue("$cutoff", RetentionCutoffUtc());
        c.Parameters.AddWithValue("$q", $"%{escaped}%");
        using var r = c.ExecuteReader();
        var result = new List<ImMessage>();
        while (r.Read())
            result.Add(ReadMessage(r));
        return result;
    }

    public ImMessage? Message(long cid, long seq)
    {
        using var c = Query("SELECT seq,sender,name,key,body,created,metadata FROM message WHERE cid=$c AND seq=$s AND created >= $b",
            cid, seq, body: RetentionCutoffUtc());
        using var r = c.ExecuteReader();
        return r.Read() ? ReadMessage(r) : null;
    }

    private static T? ReadMetadata<T>(string value) where T : class =>
        value.Length == 0 ? null : JsonSerializer.Deserialize<T>(value);

    private static ImMessage ReadMessage(SqliteDataReader reader, int offset = 0)
    {
        var meta = ReadMetadata<MessageMetadata>(reader.GetString(offset + 6));
        return new ImMessage(reader.GetInt64(offset), reader.GetInt64(offset + 1), reader.GetString(offset + 2),
            reader.GetString(offset + 3), reader.GetString(offset + 4), DateTimeOffset.Parse(reader.GetString(offset + 5)),
            meta?.ReplyTo ?? 0, meta?.Forwarded, meta?.Asset ?? 0, meta?.AssetName, meta?.Edited, meta?.Revoked ?? false,
            meta?.ChatFile ?? 0, meta?.CardKind, meta?.CardId, meta?.CardTitle);
    }

    public void Clear()
        => Exec("DELETE FROM conversation; DELETE FROM message; DELETE FROM cursor; DELETE FROM visible_scope; DELETE FROM read_state; DELETE FROM pending");

    public void Dispose() => db.Dispose();
}
