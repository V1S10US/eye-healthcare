using EyeHealthcare.Core;
using EyeHealthcare.Storage;
using Xunit;

public class StorageTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory().FullName;
    [Fact]
    public void RestoreAndInterrupt()
    {
        using (var s = new Store(root))
        {
            s.Save(new(Rest: 12));
            var e = new Engine(s.LoadSettings(), s.Restore());
            e.Changed += s.Commit;
            e.Tick(3000000, 3000000, 0);
            e.Tick(1000, 1000, 0);
            s.Commit(e.State, e.State, "Checkpoint");
        }
        File.WriteAllText(Path.Combine(root, "state.json"), "{");
        using var db = new Store(root);
        var restored = new Engine(db.LoadSettings(), db.Restore());
        Assert.Equal(719000, restored.Left);
        restored.Changed += db.Commit;
        restored.Override();
        Assert.Equal((3000000L, 1L, 0L, 1L), db.Stats(7));
        Assert.True(db.Restore().Interrupted);
        db.Clear();
        Assert.Equal(0, db.Stats(1).Work);
    }

    [Fact]
    public void Corrupt()
    {
        foreach (string file in new[] { "settings.json", "state.json", "eyehealthcare.db" })
            File.WriteAllText(Path.Combine(root, file), new string('!', 500));
        using var s = new Store(root);
        Assert.Equal(new Settings(), s.LoadSettings());
        Assert.Equal(0, s.Restore().WorkMs);
        Assert.Contains("Invalid", File.ReadAllText(Directory.GetFiles(Path.Combine(root, "logs")).Single()));
    }
    public void Dispose() => Directory.Delete(root, true);
}
