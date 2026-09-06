using System.Diagnostics;

namespace Sab39.Sabric.Engine;

/// <summary>
/// Something ongoing in a space, applied every tick: gravity, a thruster, a status effect.
/// </summary>
/// <remarks>
/// The pair to an event, on the axis that actually distinguishes them - an event is something that
/// happens once, discretely; an effect is something ongoing, applying every tick. Abstractly it runs
/// during the advance, before events; anything finer is engine-dependent, and
/// <see cref="IEffectContext"/> is what papers over the difference.
///
/// An effect is not a game object: it has no position and is never rendered, which is why a space
/// lists the two separately. See Docs/WIP/effects-and-rectro.md.
/// </remarks>
public abstract class GameEffectBase
{
    private GameSpaceBase? space;

    /// <remarks>
    /// Typed non-null, narrowed by covariant override, and null outside the effect's live period,
    /// exactly as <see cref="GameObjectBase.Space"/> is and for the same reasons.
    /// </remarks>
    public virtual GameSpaceBase Space => this.space!;

    public bool IsAttached => this.space is not null;

    /// <summary>
    /// Whether this effect applies. A disabled effect stays attached and simply does not run.
    /// </summary>
    /// <remarks>
    /// Disabled rather than removed, because the two are different things: removing an effect runs
    /// its detach hook and gives up whatever it had registered, where disabling one is expected to be
    /// temporary and to cost nothing to undo.
    ///
    /// Virtual because an effect whose work is done by something other than a call to
    /// <see cref="Update"/> has to forward this to whatever actually runs it, or it would be a switch
    /// wired to nothing.
    /// </remarks>
    public virtual bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Applies this effect for a tick of <paramref name="delta"/> milliseconds.
    /// </summary>
    /// <remarks>
    /// Milliseconds, matching <see cref="GameSpaceBase.Advance"/>, rather than whatever unit the
    /// engine underneath happens to step in.
    ///
    /// The contract is that the engine calls this and the game implements it. Game code has no
    /// context to pass, so it cannot call this at all - which is what makes it legitimate for an
    /// effect that the engine is known never to call to throw here.
    /// </remarks>
    public abstract void Update(long delta, IEffectContext context);

    /// <summary>
    /// Runs this effect for a tick, and times how long it took.
    /// </summary>
    /// <remarks>
    /// What an engine calls, where <see cref="Update"/> is what a game writes. The split is what
    /// keeps the timing out of every effect: an effect that measured itself would be every effect
    /// carrying the same block, and an engine that measured them would be every engine carrying it.
    ///
    /// The enabled check is here rather than at each call site for the same reason, and it means a
    /// disabled effect is not timed at all rather than timed as taking nothing - so a window's figure
    /// is about the effect and not about how much of the window it was switched on for.
    /// </remarks>
    public void Run(long delta, IEffectContext context)
    {
        if (!IsEnabled) return;

        var started = Stopwatch.GetTimestamp();

        Update(delta, context);

        Record(started, Stopwatch.GetTimestamp());
    }

    /// <summary>
    /// Microseconds one <see cref="Update"/> took, averaged over the last completed window. Zero
    /// until the first one closes.
    /// </summary>
    /// <remarks>
    /// A window rather than an average over the whole run, because what this is read for is whether
    /// the cost is *changing*: a lifetime average blends the moment being asked about with everything
    /// before it, so a cost that is climbing reads as lower than it currently is by an amount that
    /// depends only on how long ago the last reset was.
    ///
    /// Five seconds of it, which is far longer than watching a number move needs and is chosen for
    /// the statistics instead. A browser's clock has millisecond granularity, so a single call
    /// measures as either nothing or a whole millisecond and a window is only as fine as 1000us over
    /// the number of calls in it - at half a second of frames that quantum was 26us, which is coarser
    /// than most of what is worth seeing.
    /// </remarks>
    public double MicrosecondsPerUpdate { get; private set; }

    /// <summary>
    /// How many times <see cref="Update"/> has been timed since the last reset.
    /// </summary>
    public long TimedUpdates { get; private set; }

    /// <summary>
    /// Milliseconds spent in <see cref="Update"/> altogether since the last reset.
    /// </summary>
    /// <remarks>
    /// The pair to <see cref="MicrosecondsPerUpdate"/> and the one that answers a different question:
    /// what share of the time this effect is actually taking, rather than what one call costs.
    /// </remarks>
    public double TotalUpdateMillis => this.updateTimestamps * 1000d / Stopwatch.Frequency;

    /// <inheritdoc cref="MicrosecondsPerUpdate" path="/remarks"/>
    private static readonly long windowLength = Stopwatch.Frequency * 5;

    private long updateTimestamps;
    private long windowStarted;
    private long windowElapsed;
    private long windowUpdates;

    /// <remarks>
    /// Both ends rather than the difference, so the window can be closed on a timestamp the caller
    /// already holds. Asking the clock a third time would cost more than the thing being timed on a
    /// runtime where a timestamp is an interop call.
    /// </remarks>
    private void Record(long started, long finished)
    {
        var elapsed = finished - started;

        this.updateTimestamps += elapsed;
        TimedUpdates++;

        // The first call after a reset, which has no window open to belong to yet.
        if (this.windowUpdates == 0) this.windowStarted = started;

        this.windowElapsed += elapsed;
        this.windowUpdates++;

        if (finished - this.windowStarted < windowLength) return;

        MicrosecondsPerUpdate = this.windowElapsed * 1_000_000d / (Stopwatch.Frequency * this.windowUpdates);

        this.windowStarted = finished;
        this.windowElapsed = 0;
        this.windowUpdates = 0;
    }

    /// <summary>
    /// Forgets the timings, so that they measure from now rather than from the start.
    /// </summary>
    public void ResetTimings()
    {
        this.updateTimestamps = 0;
        TimedUpdates = 0;

        this.windowElapsed = 0;
        this.windowUpdates = 0;
        MicrosecondsPerUpdate = 0;
    }

    internal void Attach(GameSpaceBase space)
    {
        this.space = space;
        OnAttached();
    }

    internal void Detach()
    {
        OnDetached();
        this.space = null;
    }

    /// <remarks>
    /// <see cref="Space"/> is set before OnAttached runs and still set while OnDetached does, so
    /// both can reach whatever the space provides. Between them is the effect's whole live period.
    /// </remarks>
    protected virtual void OnAttached() { }
    protected virtual void OnDetached() { }
}
