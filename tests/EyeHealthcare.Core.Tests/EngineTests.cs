using EyeHealthcare.Core;
using Xunit;

public class EngineTests
{
    readonly Engine engine = new(new(), new());
    void Advance(long ms, long idle = 0) => engine.Tick(ms, ms, idle);

    [Fact]
    public void Cycle()
    {
        List<string> events = [];
        engine.Changed += (_, _, name) => events.Add(name);
        for (int n = 1; n <= 2; n++)
        {
            Advance(1199900);
            Assert.Equal(Phase.Working, engine.Current);
            Advance(100);
            Assert.Equal(Phase.MicroBreak, engine.Current);
            Advance(19999);
            Assert.Equal(n * 1200000, engine.State.WorkMs);
            Advance(1);
            Advance(0);
        }
        Advance(480000);
        Assert.Equal(Phase.BreakWarning, engine.Current);
        Advance(119000);
        Assert.False(engine.State.Mandatory);
        Advance(1000);
        Assert.True(engine.State.Mandatory);
        Advance(599999);
        Assert.Equal(3000000, engine.State.WorkMs);
        Advance(1);
        Advance(0);
        Assert.Equal(0, engine.State.WorkMs);
        Assert.Equal(2, events.Count(x => x == "MicroBreak"));
        Assert.Single(events, x => x == "BreakWarning");
        Assert.Single(events, x => x == "Completed");
    }

    [Fact]
    public void IdleGap()
    {
        Advance(5000);
        Advance(240000, 240000);
        Advance(120000, 360000);
        Assert.Equal(Phase.IdlePaused, engine.Current);
        Advance(1000);
        Assert.Equal(5000, engine.State.WorkMs);
        Advance(3000);
        Assert.Equal(8000, engine.State.WorkMs);
    }

    [Fact]
    public void ShortGapCommittedOnInput()
    {
        Advance(10000, 10000);
        Advance(1000);
        Assert.Equal(11000, engine.State.WorkMs);
    }

    [Fact]
    public void LockAndSleepOverlap()
    {
        engine.SystemEvent(false, true);
        engine.SystemEvent(false, true);
        engine.SystemEvent(true, true);
        engine.SystemEvent(false, false);
        Advance(3600000);
        engine.SystemEvent(true, false);
        engine.Tick(1000, 3600000, 0);
        Assert.Equal(1000, engine.State.WorkMs);
    }

    [Fact]
    public void RestoreAndSleep()
    {
        var e = new Engine(new(), new() { WorkMs = 2940000, Saved = DateTimeOffset.MinValue });
        Assert.Equal(60000, e.Left);
        e.Tick(60000, 60000, 0);
        e.SystemEvent(true, true);
        e.Tick(0, 600000, 0);
        Assert.False(e.State.Mandatory);
        Assert.Equal(0, e.State.WorkMs);
    }

    [Fact]
    public void SkipLateReminder()
    {
        Advance(2930000);
        Assert.Equal(Phase.BreakWarning, engine.Current);
        Advance(70000);
        engine.Override();
        var id = engine.State.Id;
        engine.Override();
        Assert.True(engine.State.Interrupted);
        Assert.Equal(id, engine.State.Id);
    }
}

public class EdgeCases
{
    [Fact]
    public void DemoDoesNotChangeDefaults()
    {
        var e = new Engine(new(ExcludeIdle: false), new(), true);
        e.Tick(50000, 50000, 50000);
        Assert.Equal(Phase.BreakWarning, e.Current);
        e.Tick(10000, 10000, 60000);
        Assert.Equal(30000, e.Left);
        e.Tick(30000, 30000, 90000);
        Assert.Equal(Phase.IdlePaused, e.Current);
        e.Tick(500, 500, 90500);
        Assert.Equal(0, e.State.WorkMs);
        Assert.Equal(50, e.Options.Work);
    }

    [Fact]
    public void WallClockDoesNotSetRemaining()
    {
        foreach (var saved in new[] { DateTimeOffset.MinValue, DateTimeOffset.MaxValue })
        {
            var e = new Engine(new(), new() { Saved = saved, Mandatory = true, Remaining = 12345 });
            e.Tick(500, 500, 0);
            Assert.Equal(11845, e.Left);
        }
    }

    [Fact]
    public void OptionsCannotCancelRest()
    {
        var e = new Engine(new(), new() { Mandatory = true, Remaining = 20000 });
        Assert.Throws<InvalidOperationException>(() => e.Configure(new(Soft: true)));
        Assert.False(new Settings(Work: 21).Valid());
        Assert.False(new Snapshot { Mandatory = true }.Valid());
    }

    [Fact]
    public void NoRepeatWhenRestoredAfterMicro()
    {
        var e = new Engine(new(), new() { WorkMs = 1200000, LastMicro = 1200000, Remaining = 100 });
        e.Tick(100, 100, 0);
        e.Tick(100, 100, 0);
        Assert.Equal(Phase.Working, e.Current);
        Assert.Equal(1200100, e.State.WorkMs);
    }
}
