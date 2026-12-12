using EyeHealthcare.Core;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace EyeHealthcare.Storage;

public sealed class Store : IDisposable
{
    readonly string root;
    readonly SqliteConnection db;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    string PathOf(string name) => Path.Combine(root, name);
    public bool First => !File.Exists(PathOf("settings.json"));

    public Store(string folder)
    {
        root = folder;
        Directory.CreateDirectory(PathOf("logs"));
        string file = PathOf("eyehealthcare.db");
        db = new(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false, DefaultTimeout = 1 }.ToString());
        try { Open(); }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26)
        {
            db.Close();
            Log("Damaged SQLite database");
            string backup = file + "." + Guid.NewGuid();
            foreach (string suffix in new[] { "", "-wal", "-shm" })
                if (File.Exists(file + suffix)) File.Move(file + suffix, backup + suffix);
            Open();
        }
    }

    void Open()
    {
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS State(Id INTEGER PRIMARY KEY, Payload TEXT);
            CREATE TABLE IF NOT EXISTS Events(Id INTEGER PRIMARY KEY, SessionId TEXT, Utc TEXT, Kind TEXT);
            CREATE TABLE IF NOT EXISTS Sessions(Id TEXT, Day TEXT, Work INTEGER, PRIMARY KEY(Id,Day));
            CREATE TABLE IF NOT EXISTS Breaks(Id INTEGER PRIMARY KEY, SessionId TEXT, Kind TEXT,
                Started TEXT, ExpectedMs INTEGER, Finished TEXT, Result TEXT, Day TEXT);
            CREATE INDEX IF NOT EXISTS ByDay ON Breaks(Day);
            """;
        command.ExecuteNonQuery();
    }

    public void Log(string text)
    {
        try
        {
            File.AppendAllText(PathOf($"logs/app-{DateTime.Now:yyyyMMdd}.log"), $"{DateTimeOffset.UtcNow:O} {text}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    T? Read<T>(string file, Func<T, bool> valid, string? payload = null) where T : class
    {
        try
        {
            if (payload == null && !File.Exists(PathOf(file))) return null;
            var value = JsonSerializer.Deserialize<T>(payload ?? File.ReadAllText(PathOf(file)), Json);
            if (value != null && valid(value)) return value;
        }
        catch (Exception ex) when (ex is JsonException or IOException or FormatException) { }
        Log("Invalid " + file);
        return null;
    }

    void Write(string name, string data)
    {
        var file = PathOf(name);
        File.WriteAllText(file + ".tmp", data);
        File.Move(file + ".tmp", file, true);
    }

    public Settings LoadSettings() => Read<Settings>("settings.json", s => s.Valid()) ?? new();
    public void Save(Settings options)
    {
        if (!options.Valid()) throw new ArgumentException();
        Write("settings.json", JsonSerializer.Serialize(options, Json));
    }

    Snapshot last = new();
    public Snapshot Restore()
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Payload FROM State WHERE Id=1";
        var backup = Read<Snapshot>("state.json", s => s.Valid());
        last = (cmd.ExecuteScalar() is string data ? Read<Snapshot>("SQLite", s => s.Valid(), data) : null)
               ?? backup ?? new();
        if (last.Saved > DateTimeOffset.UtcNow.AddMinutes(1)) Log("Clock moved backwards");
        return last;
    }

    public void Commit(Snapshot before, Snapshot next, string kind)
    {
        var now = DateTimeOffset.UtcNow;
        string json = JsonSerializer.Serialize(next with { Saved = now }, Json);
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$day", now.LocalDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$at", now.ToString("O"));
        cmd.Parameters.AddWithValue("$id", before.Id.ToString());
        cmd.Parameters.AddWithValue("$kind", kind);
        cmd.Parameters.AddWithValue("$payload", json);
        cmd.Parameters.AddWithValue("$duration", next.Remaining);
        cmd.Parameters.AddWithValue("$delta", Math.Max(0, before.WorkMs - (last.Id == before.Id ? last.WorkMs : 0)));
        cmd.CommandText = """
            INSERT OR REPLACE INTO State VALUES(1,$payload);
            INSERT INTO Sessions VALUES($id,$day,$delta)
                ON CONFLICT(Id,Day) DO UPDATE SET Work=Work+$delta;
            """;
        if (kind != "Checkpoint")
            cmd.CommandText += "INSERT INTO Events(SessionId,Utc,Kind) VALUES($id,$at,$kind);";
        if (kind is "MandatoryBreak" or "MicroBreak")
            cmd.CommandText += "INSERT INTO Breaks(SessionId,Kind,Started,ExpectedMs) VALUES($id,$kind,$at,$duration);";
        if (kind is "Completed" or "EmergencyOverride" or "MicroCompleted")
            cmd.CommandText += """
                UPDATE Breaks SET Finished=$at, Day=$day,
                    Result=CASE WHEN $kind='EmergencyOverride' THEN 'Interrupted' ELSE 'Completed' END
                    WHERE SessionId=$id AND Finished IS NULL;
                """;
        cmd.ExecuteNonQuery();
        tx.Commit();
        last = next;
        if (kind != "Checkpoint") Log(kind);
        Write("state.json", json);
    }

    public (long Work, long Sessions, long Completed, long Interrupted) Stats(int days)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT COALESCE(SUM(Work),0),COUNT(DISTINCT Id),
            (SELECT COUNT(*) FROM Breaks WHERE Kind='MandatoryBreak' AND Result='Completed' AND Day BETWEEN $from AND $to),
            (SELECT COUNT(*) FROM Breaks WHERE Result='Interrupted' AND Day BETWEEN $from AND $to)
            FROM Sessions WHERE Work>0 AND Day BETWEEN $from AND $to
            """;
        cmd.Parameters.AddWithValue("$from", DateTime.Today.AddDays(1 - days).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$to", DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        using var r = cmd.ExecuteReader();
        r.Read();
        return (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3));
    }

    public void Clear()
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "BEGIN; DELETE FROM Sessions; DELETE FROM Breaks WHERE Finished IS NOT NULL; DELETE FROM Events; COMMIT;";
        cmd.ExecuteNonQuery();
    }
    public void Dispose() => db.Dispose();
}
