using System.Runtime.InteropServices;
namespace CodexMonitor;

// Windows ships the SQLite provider. All data parameters are bound as UTF-8.
public sealed class IndexDb : IDisposable
{
    const string Lib = "winsqlite3.dll";
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_open16([MarshalAs(UnmanagedType.LPWStr)] string path, out IntPtr db);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int size, out IntPtr stmt, IntPtr tail);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_bind_text(IntPtr stmt, int i, byte[] value, int n, IntPtr destroy);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_reset(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    readonly IntPtr db;
    readonly Dictionary<string, IntPtr> statements = new();
    public IndexDb(string path)
    {
        Check(sqlite3_open16(path, out db));
        sqlite3_busy_timeout(db, 3000);
        Exec("PRAGMA journal_mode=WAL");
        Exec("PRAGMA synchronous=NORMAL");
        Exec("PRAGMA secure_delete=ON");
        Exec("CREATE TABLE IF NOT EXISTS files(source TEXT, path TEXT, data TEXT, PRIMARY KEY(source,path))");
        Exec("CREATE TABLE IF NOT EXISTS events(source TEXT, uid TEXT, day INTEGER, data TEXT, PRIMARY KEY(source,uid))");
    }
    static void Check(int code) { if (code != 0) throw new IOException("SQLite " + code); }
    void Query(string sql, Action<string>? take, params string[] args)
    {
        if (!statements.TryGetValue(sql, out var stmt))
        {
            Check(sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(sql + "\0"), -1, out stmt, IntPtr.Zero));
            statements[sql] = stmt;
        }
        try
        {
            for (int i = 0; i < args.Length; i++) Check(sqlite3_bind_text(stmt, i + 1, Encoding.UTF8.GetBytes(args[i] + "\0"), -1, new IntPtr(-1)));
            int rc;
            while ((rc = sqlite3_step(stmt)) == 100) take?.Invoke(Marshal.PtrToStringUTF8(sqlite3_column_text(stmt, 0))!);
            if (rc != 101) Check(rc);
        }
        finally { sqlite3_reset(stmt); }
    }
    void Exec(string sql, params string[] args) => Query(sql, null, args);
    public Cursor? Get(string source, string path)
    {
        lock (this) { Cursor? c = null; Query("SELECT data FROM files WHERE source=? AND path=?", s => c = JsonSerializer.Deserialize<Cursor>(s), source, path); return c; }
    }
    internal void PruneFiles(string source, HashSet<string> live, int days)
    {
        lock (this)
        {
            List<string> stale = [];
            var cutoff = DateTime.UtcNow.AddDays(-days);
            Query("SELECT path FROM files WHERE source=?", path => {
                if (!live.Contains(path) && stale.Count < 256) stale.Add(path);
            }, source);
            foreach (string path in stale)
                if (Get(source, path)?.Modified < cutoff)
                    Exec("DELETE FROM files WHERE source=? AND path=?", source, path);
        }
    }
    public void Replay(Action<Entry> callback)
    {
        lock (this) Query("SELECT data FROM events ORDER BY rowid", s =>
        {
            var e = JsonSerializer.Deserialize<Entry>(s)!;
            callback(e with { Data = e.Data with { Cmd = Privacy.Clean(e.Data.Cmd), Body = Privacy.Clean(e.Data.Body) } });
        });
    }
    public void Save(string source, string path, Cursor c, List<Entry> events)
    {
        lock (this)
        {
            Exec("BEGIN IMMEDIATE");
            try
            {
                foreach (var e in events) Exec("INSERT OR IGNORE INTO events VALUES(?,?,?,?)", source, e.Uid, e.Data.At.ToUnixTimeSeconds().ToString(), JsonSerializer.Serialize(e));
                Exec("INSERT OR REPLACE INTO files VALUES(?,?,?)", source, path, JsonSerializer.Serialize(c));
                Exec("COMMIT");
            }
            catch { Exec("ROLLBACK"); throw; }
        }
    }
    public void Purge(int days)
    {
        lock (this)
        {
            if (days == 0) { Exec("DELETE FROM files"); Exec("DELETE FROM events"); Exec("VACUUM"); Exec("PRAGMA wal_checkpoint(TRUNCATE)"); }
            else Exec("DELETE FROM events WHERE day<?", DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeSeconds().ToString());
        }
    }
    public void Dispose() { lock (this) { foreach (var s in statements.Values) sqlite3_finalize(s); statements.Clear(); sqlite3_close(db); } }
}
