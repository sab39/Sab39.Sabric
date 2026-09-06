using Sab39.Sabric.Engine;

namespace Sab39.Sabric.UI;

/// <summary>
/// Real time: how much of it has passed since the last frame, and what that was worth.
/// </summary>
/// <remarks>
/// The counterpart to <see cref="GameClock"/>, and the other half of the two clocks this design
/// rests on. Real time is monotonic and never pauses, so anything that has to keep moving while the
/// simulation is stopped - a camera easing into place, a zoom settling - is driven from here.
///
/// It tracks frames rather than running a loop. Whatever schedules frames is the loop, and lives in
/// a rendering layer; this says when one is needed and what it was worth when it arrives.
/// </remarks>
public sealed class FrameTracker : IDisposable
{
    /// <summary>
    /// The simulation clock this is spending real time on.
    /// </summary>
    public GameClock Clock { get; }

    /// <remarks>
    /// The clock is subscribed to here rather than by whatever composes the two, for the same reason
    /// a camera owns its own subscription: it is the wiring every game would otherwise rewrite, and
    /// the one nobody can afford to forget - a clock nothing is listening to resumes into silence
    /// and the game never starts again.
    /// </remarks>
    public FrameTracker(GameClock clock)
    {
        Clock = clock;
        clock.StepNeeded += HandleStepNeeded;
    }

    /// <summary>
    /// Ticks per second over the run, discounting pauses. Zero until there is anything to divide.
    /// </summary>
    /// <remarks>
    /// The one figure that says whether the simulation is getting the rate it was promised, and the
    /// only one that can: it should sit flat on <see cref="GameClock.TicksPerSecond"/> however the
    /// frame rate moves, because a slower frame is meant to buy proportionally more ticks. Short of
    /// it means time is being discarded, which happens where a frame exceeds
    /// <see cref="GameClock.MaxTicksPerAdvance"/> ticks' worth of real time and the overflow is
    /// dropped - so the world is running slow rather than merely drawing less often.
    /// </remarks>
    public float AverageTicksPerSecond
        => PlayedMillis == 0 ? 0 : PlayedTicks * 1000f / PlayedMillis;

    /// <summary>
    /// How long a stretch with no frames in it is taken to mean something structural happened.
    /// </summary>
    /// <remarks>
    /// A hidden tab, a slept laptop, a long collection, a breakpoint. Distinct from the ordinary
    /// overrun the clock clamps silently: that one costs a fractionally slow frame nobody can see,
    /// where this is time the game has to be told about because it may want to stop.
    /// </remarks>
    public long GapMillis { get; init; } = 1000;

    /// <summary>
    /// Real milliseconds since the previous frame. Zero on the first, and across a gap.
    /// </summary>
    public long Delta { get; private set; }

    /// <summary>
    /// How many ticks the current frame was worth. Zero while paused.
    /// </summary>
    public int TicksThisFrame { get; private set; }

    /// <summary>
    /// Frames taken while the simulation was running, and the real time and ticks they came to.
    /// </summary>
    /// <remarks>
    /// Totals for the run rather than the frame, so that a rate can be read off a game that has been
    /// stopped to look at it - the instantaneous figures say nothing once frames are no longer
    /// arriving.
    ///
    /// Paused frames are left out, which is the point of them: a pause is arbitrarily long and would
    /// otherwise swamp whatever it was measuring. So is the frame that ends a stretch of not
    /// counting, because its delta reaches back across the pause to a frame on the other side of it.
    /// </remarks>
    public int PlayedFrames { get; private set; }

    /// <inheritdoc cref="PlayedFrames"/>
    public long PlayedMillis { get; private set; }

    /// <inheritdoc cref="PlayedFrames"/>
    public long PlayedTicks { get; private set; }

    /// <summary>
    /// Frames per second over the run, discounting pauses. Zero until there is anything to divide.
    /// </summary>
    public float AverageFramesPerSecond
        => PlayedMillis == 0 ? 0 : PlayedFrames * 1000f / PlayedMillis;

    /// <summary>
    /// Ticks per frame over the run, discounting pauses. Zero until there is anything to divide.
    /// </summary>
    /// <remarks>
    /// What says whether the tick rate is being achieved. It is the simulation's rate divided by the
    /// frame rate, so it falls when frames slow down and not when they speed up - until the ceiling
    /// on an advance is reached, at which point it stops rising and the world starts running slow.
    /// </remarks>
    public float AverageTicksPerFrame
        => PlayedFrames == 0 ? 0 : (float)PlayedTicks / PlayedFrames;

    /// <summary>
    /// Forgets the totals, so that the averages measure from now rather than from the start.
    /// </summary>
    /// <remarks>
    /// Nothing to do with pausing, which discounts time without discarding what came before it. This
    /// is for when the thing being measured has changed and the run so far is about something else.
    /// </remarks>
    public void ResetAverages()
    {
        PlayedFrames = 0;
        PlayedMillis = 0;
        PlayedTicks = 0;

        // As after a pause: the next frame's delta reaches back before the reset, so it is not an
        // interval this measurement gets to count.
        this.wasCounted = false;
    }

    private long lastStamp;
    private bool hasFramed;
    private bool wasCounted;

    /// <summary>
    /// Raised when a frame is wanted. Whatever schedules frames listens to this.
    /// </summary>
    public event EventHandler? FrameNeeded;

    /// <summary>
    /// Raised once per frame, after the ticks it was worth have run.
    /// </summary>
    /// <remarks>
    /// After the ticks, and in the same callback as them, which is what keeps a camera from lagging
    /// a frame behind whatever it is following.
    /// </remarks>
    public event EventHandler? Framed;

    /// <summary>
    /// Raised when a gap is noticed, before the frame it was noticed on does anything.
    /// </summary>
    /// <remarks>
    /// What it means is the game's to decide - the time is already discarded either way. Sporbits
    /// turns it into a real pause, on the grounds that a machine waking from sleep is one whose
    /// player is not at the keyboard yet.
    /// </remarks>
    public event EventHandler? GapDetected;

    /// <summary>
    /// Ask for one more frame after the current one. One-shot: ask again to keep going.
    /// </summary>
    /// <remarks>
    /// One-shot rather than something held, so that forgetting stops the animation - visible, and
    /// easy to chase - instead of pinning the loop on for the life of the app, which is invisible
    /// and costs a battery.
    ///
    /// Idempotent within a frame, so anything may ask without coordinating with anything else. Note
    /// what this asks for is <em>time</em>, not a redraw: a driver must never decline a requested
    /// frame because nothing looks different yet, since for anything easing towards a target the
    /// frame is what makes it become different.
    /// </remarks>
    public void RequestFrame() => FrameNeeded?.Invoke(this, EventArgs.Empty);

    private void HandleStepNeeded(object? sender, EventArgs args) => RequestFrame();

    /// <summary>
    /// Take a frame at <paramref name="stamp"/>: spend the time since the last one, then let
    /// everything driven by real time have its turn.
    /// </summary>
    public void Frame(long stamp)
    {
        Delta = this.hasFramed ? stamp - this.lastStamp : 0;
        this.hasFramed = true;
        this.lastStamp = stamp;

        // Announced before the clock is handed anything, so that a game reacting by pausing has
        // already done so by the time the time would have been spent.
        if (Delta > GapMillis)
        {
            Delta = 0;
            GapDetected?.Invoke(this, EventArgs.Empty);
        }

        TicksThisFrame = Clock.Advance(Delta);

        // Only once two counted frames in a row have a real interval between them. The frame that
        // ends a pause is not one: its delta measures the pause, and the ticks it ran were clamped.
        if (this.wasCounted && !Clock.IsPaused)
        {
            PlayedFrames++;
            PlayedMillis += Delta;
            PlayedTicks += TicksThisFrame;
        }

        this.wasCounted = !Clock.IsPaused;

        Framed?.Invoke(this, EventArgs.Empty);
    }

    /// <remarks>
    /// Only the clock subscription, which is the one thing here that outlives a dropped reference.
    /// </remarks>
    public void Dispose() => Clock.StepNeeded -= HandleStepNeeded;
}
