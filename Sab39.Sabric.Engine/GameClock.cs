namespace Sab39.Sabric.Engine;

/// <summary>
/// Simulation time: how much of it a stretch of real time is worth, and how it is spent.
/// </summary>
/// <remarks>
/// The clock is what turns real elapsed time into whole fixed ticks, so that the simulation runs at
/// a rate of its own and stops depending on how fast anything is drawing. A tick is always
/// <see cref="TickMillis"/> of game time, whatever the frame it arrived in was worth.
///
/// It sits beside a session rather than inside one. <see cref="GameSessionBase"/> deliberately
/// measures no time of its own, and driving one by hand with timestamps of your own choosing stays
/// the whole of running a game headlessly; the clock is one thing that can supply those timestamps,
/// not the only way to get them.
/// </remarks>
public sealed class GameClock(GameSessionBase session)
{
    private readonly GameSessionBase session = session;

    /// <summary>
    /// How much simulation time one tick is worth, in milliseconds.
    /// </summary>
    /// <remarks>
    /// Absolute, and never a ratio to anyone's frame rate - expressing it per frame would put back
    /// the coupling this exists to remove. It wants to be small enough that the lag between the last
    /// settled tick and real time is imperceptible, which is what lets a frame render that tick
    /// directly instead of interpolating towards it.
    ///
    /// Milliseconds are integers the whole way down - here, <see cref="GameSpaceBase.Advance"/>, and
    /// Aether's step - so the available rates are 1000/n Hz. 2ms is 500Hz.
    /// </remarks>
    public long TickMillis { get; init; } = 2;

    /// <summary>
    /// The rate <see cref="TickMillis"/> works out to, which is what a measured tick rate is
    /// short of when the simulation is not keeping up.
    /// </summary>
    public float TicksPerSecond => 1000f / TickMillis;

    /// <summary>
    /// The most ticks one <see cref="Advance"/> will run before discarding what it cannot afford.
    /// </summary>
    /// <remarks>
    /// The spiral-of-death guard: without a ceiling, a frame that runs late asks for more ticks,
    /// which makes the next frame later still. What it costs is that above it the world runs slow
    /// rather than merely drawing less often - at the defaults, a frame taking longer than 200ms.
    ///
    /// Generous on purpose, because it is not the only guard. A frame worse than this is still
    /// ordinary jank, and the genuinely structural case - a hidden tab, a sleeping machine - is
    /// caught much further out by whatever is watching for a gap in real time. Set tight enough to
    /// bite ordinary slow frames, all a ceiling buys is silent slow motion where catching up would
    /// have been fine.
    /// </remarks>
    public int MaxTicksPerAdvance { get; init; } = 100;

    /// <summary>
    /// Whether simulation time is stopped. Real time is unaffected, and so is anything driven by it.
    /// </summary>
    /// <remarks>
    /// Sticky, one authority, and on by default, which is why it is a flag and not a request: it is
    /// the opposite of <see cref="RequestStep"/> in every one of those, and nothing else gets a vote
    /// in whether a game is paused.
    ///
    /// Resuming announces itself, because by then there may be nothing left running to notice. A
    /// game that has been left alone long enough for everything to stop asking for frames is exactly
    /// the state a resume has to be able to wake.
    /// </remarks>
    public bool IsPaused
    {
        get;
        set
        {
            if (field == value) return;

            field = value;
            if (!value) StepNeeded?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// How much simulation time a millisecond of real time buys. 1 is real time.
    /// </summary>
    /// <remarks>
    /// Scales how many ticks a stretch of real time is worth, never the size of one, which is what
    /// keeps a fixed timestep fixed under slow motion.
    /// </remarks>
    public float TimeScale { get; set; } = 1;

    /// <summary>
    /// Simulation time run so far, and the stamp the session is ticked with.
    /// </summary>
    public long Elapsed { get; private set; }

    /// <summary>
    /// Simulation time bought but not yet spent, always less than one tick once a step has run.
    /// </summary>
    private float owed;

    private bool isStepPending;

    /// <summary>
    /// Raised when the clock wants time it is not sure is coming.
    /// </summary>
    /// <remarks>
    /// The clock cannot ask for a frame - that would mean this layer knowing about a rendering one -
    /// so it says what it needs and something above turns that into a frame. Raised generously, on
    /// resuming, on a step request, and after every advance that ran while still running, because
    /// asking for a frame is idempotent and missing one stops the game.
    /// </remarks>
    public event EventHandler? StepNeeded;

    /// <summary>
    /// Raised once per tick, after it has been applied.
    /// </summary>
    public event EventHandler? Stepped;

    /// <summary>
    /// Run one tick, whether or not the clock is paused.
    /// </summary>
    /// <remarks>
    /// One-shot, and collapses rather than queues: asking twice before the next advance runs one
    /// tick, matching the frame request it is the counterpart of.
    /// </remarks>
    public void RequestStep()
    {
        this.isStepPending = true;
        StepNeeded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Spend a stretch of real time, running whatever whole ticks it was worth.
    /// </summary>
    /// <returns>How many ticks ran. Zero is ordinary, not a failure.</returns>
    public int Advance(long realDelta)
    {
        var ticks = 0;

        if (this.isStepPending)
        {
            this.isStepPending = false;
            Step();
            ticks++;
        }

        if (IsPaused) return ticks;

        this.owed += realDelta * TimeScale;

        while (this.owed >= TickMillis && ticks < MaxTicksPerAdvance)
        {
            this.owed -= TickMillis;
            Step();
            ticks++;
        }

        // Anything still owed after the ceiling is thrown away rather than carried. Handing an
        // overrun to the next advance is what turns one slow frame into a game that never catches up.
        if (this.owed >= TickMillis) this.owed = 0;

        StepNeeded?.Invoke(this, EventArgs.Empty);

        return ticks;
    }

    private void Step()
    {
        Elapsed += TickMillis;
        this.session.Tick(Elapsed);

        Stepped?.Invoke(this, EventArgs.Empty);
    }
}
