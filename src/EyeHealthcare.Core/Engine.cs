namespace EyeHealthcare.Core;

public sealed record Settings(int Work = 50, int Rest = 10, int Interval = 20, int Micro = 20,
    int Warning = 2, int Dim = 95, int Idle = 5, bool ExcludeIdle = true, bool Autostart = true,
    bool Hints = true, bool Sound = false, bool Soft = false, int SchemaVersion = 1)
{
    public bool Valid() => SchemaVersion == 1 && Work is >= 20 and <= 120 && Work % 5 == 0
        && Rest is >= 5 and <= 30 && Interval is >= 10 and <= 60 && Micro is >= 10 and <= 60
        && Warning is >= 1 and <= 5 && Dim is >= 70 and <= 100 && Idle is >= 1 and <= 30;
}

public enum Phase { Working, IdlePaused, SessionSuspended, BreakWarning, MicroBreak, MandatoryBreak }

public sealed record Snapshot
{
    public int SchemaVersion { get; init; } = 1;
    public Guid Id { get; init; } = Guid.NewGuid();
    public long WorkMs { get; init; }
    public long Remaining { get; init; }
    public bool Mandatory { get; init; }
    public bool Warned { get; init; }
    public long LastMicro { get; init; }
    public bool Interrupted { get; init; }
    public bool Waiting { get; init; }
    public DateTimeOffset Saved { get; init; } = DateTimeOffset.UtcNow;
    public bool Valid() => SchemaVersion == 1 && Id != Guid.Empty && WorkMs is >= 0 and <= 7200000
        && Remaining >= 0 && Remaining <= (Mandatory ? 1800000 : 60000)
        && (!Mandatory || Remaining > 0) && LastMicro >= 0 && LastMicro <= WorkMs;
}

public sealed class Engine(Settings settings, Snapshot initial, bool demo = false)
{
    public Snapshot State { get; private set; } = initial;
    public Settings Options { get; private set; } = settings;
    public long Limit => demo ? 60000 : Options.Work * 60000L;
    public long Left => State.Remaining > 0 ? State.Remaining : Math.Max(0, Limit - State.WorkMs);
    public bool Blocked => locked || sleeping;
    public Phase Current => State.Mandatory ? Phase.MandatoryBreak :
        Blocked ? Phase.SessionSuspended : State.Remaining > 0 ? Phase.MicroBreak :
        idle || State.Waiting ? Phase.IdlePaused : State.Warned ? Phase.BreakWarning : Phase.Working;

    bool locked, sleeping, idle;
    long pending, previousIdle;
    // Called synchronously on the dispatcher. The sink commits before UI presentation.
    public event Action<Snapshot, Snapshot, string>? Changed;
    void Set(Snapshot next, string reason)
    {
        var before = State;
        State = next;
        Changed?.Invoke(before, next, reason);
    }

    public void Configure(Settings options)
    {
        if (!options.Valid() || State.Mandatory) throw new InvalidOperationException();
        Options = options;
        pending = previousIdle = 0;
        idle = false;
        Set(State with { Warned = State.Warned && Limit - State.WorkMs <= options.Warning * 60000L }, "Settings");
    }

    public void SystemEvent(bool power, bool value)
    {
        ref bool flag = ref (power ? ref sleeping : ref locked);
        if (flag == value) return;
        flag = value;
        pending = previousIdle = 0;
        Set(State, power ? (value ? "Sleep" : "Resume") : (value ? "Lock" : "Unlock"));
    }

    public void Override()
    {
        if (State.Mandatory) Finish(true);
    }

    void Finish(bool interrupted)
    {
        pending = previousIdle = 0;
        idle = false;
        Set(new Snapshot { Interrupted = interrupted, Waiting = !interrupted },
            interrupted ? "EmergencyOverride" : "Completed");
    }

    // Both deltas are monotonic milliseconds. Only the second includes system sleep.
    public void Tick(long awake, long elapsed, long idleMs)
    {
        if (awake < 0 || elapsed < 0 || idleMs < 0) throw new ArgumentOutOfRangeException();
        if (State.Remaining > 0)
        {
            if (elapsed < State.Remaining) State = State with { Remaining = State.Remaining - elapsed };
            else if (State.Mandatory) Finish(false);
            else Set(State with { Remaining = 0 }, "MicroCompleted");
            return;
        }
        if (Blocked) return;
        if (State.Waiting)
        {
            if (idleMs > awake) return;
            Set(State with { Waiting = false }, "Active");
            awake = 0;
        }

        // Commit only up to the latest input. A gap crossing the timeout is
        // discarded in full, even when input resumes between timer samples.
        long credit = awake;
        if (Options.ExcludeIdle)
        {
            long threshold = Options.Idle * 60000L;
            bool nowIdle = idleMs >= threshold;
            if (nowIdle != idle)
            {
                idle = nowIdle;
                Set(State, idle ? "Idle" : "Active");
            }
            if (idle) { pending = 0; previousIdle = idleMs; return; }
            long total = pending + awake;
            pending = Math.Min(total, idleMs);
            credit = total - pending;
            if (previousIdle > 0 && previousIdle + awake - idleMs >= threshold && idleMs < awake)
                credit = 0;
            previousIdle = idleMs;
        }
        long work = Math.Min(Limit, State.WorkMs + credit);
        State = State with { WorkMs = work, LastMicro = Math.Min(work, State.LastMicro) };
        if (work >= Limit)
        {
            Set(State with { Mandatory = true, Remaining = demo ? 30000 : Options.Rest * 60000L }, "MandatoryBreak");
            return;
        }
        if (!State.Warned && Left <= (demo ? 10000 : Options.Warning * 60000L))
            Set(State with { Warned = true }, "BreakWarning");
        long interval = Options.Interval * 60000L;
        long marker = work / interval * interval;
        if (marker <= State.LastMicro) return;
        var next = State with { LastMicro = marker };
        if (Left >= (Options.Micro + 60) * 1000L)
            Set(next with { Remaining = Options.Micro * 1000L }, "MicroBreak");
        else State = next;
    }
}
