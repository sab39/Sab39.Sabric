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
    /// Aether's step - so the available rates are 1000/n Hz. 4ms is 250Hz.
    ///
    /// 250Hz is a compromise, not a resolution. 500Hz was picked for close fast passes and every
    /// per-tick cost in the game is multiplied by this rate - which bites hardest in a browser, where
    /// the same code was measured at around 330x what it costs on a JIT, because Blazor WASM runs on
    /// the Mono interpreter unless a publish AOT-compiles it.
    /// </remarks>
    public long TickMillis { get; init; } = 4;

    /// <summary>
    /// The rate <see cref="TickMillis"/> works out to, which is what a measured tick rate is
    /// short of when the simulation is not keeping up.
    /// </summary>
    public float TicksPerSecond => 1000f / TickMillis;

    /// <summary>
    /// The most ticks one <see cref="Advance"/> may ever run, and what
    /// <see cref="MaxTicksPerAdvance"/> starts at and recovers towards.
    /// </summary>
    /// <remarks>
    /// The spiral-of-death guard. Without a ceiling a frame that runs late asks for more ticks, which
    /// makes the next frame later still: writing F for the frame, T for what a tick really costs and
    /// R for everything a frame does besides ticking, F = (F/TickMillis)*T + R, so F settles at
    /// R / (1 - T/TickMillis). That has no positive answer once a tick costs more real time than the
    /// simulation time it stands for, and the runaway is what this stops.
    ///
    /// Generous on purpose, because what it buys is absorbing a transient without losing time -
    /// leftover is discarded rather than carried, so a ceiling that bites during a GC pause throws
    /// that pause away instead of catching up through it. The cost of that generosity is paid only in
    /// the runaway case, which is what the adapting is for.
    ///
    /// A power of two, because the way out of a runaway is to halve.
    /// </remarks>
    public int TickCeiling { get; init; } = 64;

    /// <summary>
    /// The most ticks an <see cref="Advance"/> will run right now: <see cref="TickCeiling"/> unless
    /// ticks cost more than the time they stand for, and less while they do. Never below one.
    /// </summary>
    /// <remarks>
    /// Once the clock is pinned against its limit, the simulation delivered per second of real time
    /// is M*TickMillis / (M*T + R), which tends to TickMillis/T as M grows - so past the first few
    /// ticks a higher limit buys almost no extra simulation speed while making every frame
    /// proportionally longer. Coming down that far is nearly free in world time and pays for itself
    /// in frame rate, which is what makes adapting worth doing rather than a wash.
    ///
    /// Only while M*T is most of the frame, though. Below that it is R that sets the frame rate, so
    /// a lower limit gives up simulation speed and gets nothing for it - and a limit small enough
    /// that ordinary frames overrun it would, if every overrun brought it down, hold itself there for
    /// good. So a frame that is late for any other reason, however late, never lowers it.
    ///
    /// Halving down and stepping up: an overload is escaped in a handful of frames, where climbing
    /// out one at a time keeps a recovered clock from falling straight back in. A transient hits the
    /// limit once and barely moves it.
    ///
    /// Zero stands for <see cref="TickCeiling"/> rather than an initializer taking it, because an
    /// init property is not set until the field initializers have already run - so one taken here
    /// would capture the default instead of whatever the clock was built with.
    /// </remarks>
    public int MaxTicksPerAdvance
    {
        get => field == 0 ? TickCeiling : field;
        private set;
    }

    /// <summary>
    /// Whether <see cref="MaxTicksPerAdvance"/> moves. Held at <see cref="TickCeiling"/> when not.
    /// </summary>
    /// <remarks>
    /// A switch because a limit that moves is one more thing changing underneath anything being
    /// measured, and a fixed one is easier to reason about while doing that.
    /// </remarks>
    public bool IsAdaptive { get; init; } = true;

    /// <summary>
    /// What ticks are timed with, to tell whether they are what is making frames late.
    /// </summary>
    /// <remarks>
    /// Only ever how long ticks took to run, which decides how many a late frame may have. What the
    /// time between frames was worth still comes from whoever calls <see cref="Advance"/>.
    /// </remarks>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// How much simulation time is being delivered per unit of the real time asked for, over the last
    /// completed window. One is keeping up; a half is the world running at half speed.
    /// </summary>
    /// <remarks>
    /// Against <see cref="TimeScale"/> rather than against real time flat, so that deliberate slow
    /// motion reads as keeping up rather than as a failure to.
    ///
    /// The one figure that says a slowdown is happening at all. Frame rate cannot: a game drawing
    /// less often while the world keeps time is fine, and one drawing smoothly while the world runs
    /// at a third speed is not, and those look the same from the frame rate alone.
    /// </remarks>
    public float SimulationSpeed { get; private set; } = 1;

    /// <remarks>
    /// Half a second, so the figure is steady enough to read while still moving when something
    /// changes. Measured in the real time asked for rather than in frames, so an irregular frame rate
    /// does not weight some advances more than others.
    /// </remarks>
    private const float SpeedWindowMillis = 500;

    private float windowRequested;
    private float windowDelivered;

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

        var requested = realDelta * TimeScale;
        this.owed += requested;

        var limit = MaxTicksPerAdvance;
        var spent = 0;
        var started = TimeProvider.GetTimestamp();

        while (this.owed >= TickMillis && spent < limit)
        {
            this.owed -= TickMillis;
            Step();
            ticks++;
            spent++;
        }

        // Anything still owed after the ceiling is thrown away rather than carried. Handing an
        // overrun to the next advance is what turns one slow frame into a game that never catches up.
        var overran = this.owed >= TickMillis;
        if (overran) this.owed = 0;

        Adapt(spent >= limit && overran, realDelta);
        this.lastSpent = spent;
        this.lastTickingMillis = TimeProvider.GetElapsedTime(started).TotalMilliseconds;

        RecordSpeed(requested, spent * TickMillis);

        StepNeeded?.Invoke(this, EventArgs.Empty);

        return ticks;
    }

    // The ticks the previous advance ran, and how long they took: part of the real time that has
    // passed since, which is what the next advance is handed.
    private int lastSpent;
    private double lastTickingMillis;

    /// <summary>
    /// Moves <see cref="MaxTicksPerAdvance"/> after an advance, given whether that advance ran out of
    /// ticks with time still owed, and how much real time it was for.
    /// </summary>
    /// <remarks>
    /// Running out of ticks only says a frame was late. It takes <see cref="IsOverloaded"/> as well
    /// to say that fewer ticks would help.
    /// </remarks>
    private void Adapt(bool wasCapped, long realDelta)
    {
        if (!IsAdaptive) return;

        MaxTicksPerAdvance = wasCapped && IsOverloaded(realDelta)
            ? int.Max(1, MaxTicksPerAdvance / 2)
            : int.Min(TickCeiling, MaxTicksPerAdvance + 1);
    }

    /// <summary>
    /// Whether the last <paramref name="realDelta"/> milliseconds went mostly on ticks that cost more
    /// real time than they were worth.
    /// </summary>
    /// <remarks>
    /// Cost alone, because a tick that costs less than it is worth can always be caught up with, at
    /// some frame rate. And most of the frame, because otherwise it is something other than ticks
    /// that fewer of them would leave just as slow.
    /// </remarks>
    private bool IsOverloaded(long realDelta)
    {
        var worthMillis = this.lastSpent * TickMillis / TimeScale;

        return this.lastSpent > 0 && this.lastTickingMillis > worthMillis && this.lastTickingMillis * 2 > realDelta;
    }

    /// <remarks>
    /// Accumulated across advances and divided once a window's worth of real time has been asked for,
    /// rather than a ratio per advance: a single advance is a small number of whole ticks against an
    /// arbitrary stretch of real time, so its ratio is mostly rounding.
    /// </remarks>
    private void RecordSpeed(float requested, float delivered)
    {
        this.windowRequested += requested;
        this.windowDelivered += delivered;

        if (this.windowRequested < SpeedWindowMillis) return;

        SimulationSpeed = this.windowDelivered / this.windowRequested;

        this.windowRequested = 0;
        this.windowDelivered = 0;
    }

    private void Step()
    {
        Elapsed += TickMillis;
        this.session.Tick(Elapsed);

        Stepped?.Invoke(this, EventArgs.Empty);
    }
}
