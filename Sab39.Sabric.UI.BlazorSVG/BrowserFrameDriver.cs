namespace Sab39.Sabric.UI.BlazorSVG;

/// <summary>
/// Drives a <see cref="FrameTracker"/> from the browser's animation frames.
/// </summary>
/// <remarks>
/// This is where the loop actually is. The tracker says when a frame is wanted and what one was
/// worth; scheduling is entirely here, which is what lets the same tracker sit under a driver that
/// is not a browser at all.
///
/// The loop stops by simply not being asked for another frame, and starts again the moment anything
/// asks - a resumed clock, a camera still easing, an input handler. There is no separate idle state
/// to get into or out of.
/// </remarks>
public sealed class BrowserFrameDriver : IDisposable
{
    private readonly FrameTracker tracker;

    public BrowserFrameDriver(FrameTracker tracker)
    {
        this.tracker = tracker;
        tracker.FrameNeeded += HandleFrameNeeded;
    }

    /// <summary>
    /// Whether a frame has been asked for and not yet arrived.
    /// </summary>
    /// <remarks>
    /// What makes asking for a frame idempotent, so that the clock, a camera and an input handler
    /// may all ask within one frame without coordinating. Without it every asker would schedule its
    /// own callback and the loop would multiply with each round trip.
    /// </remarks>
    private bool isFramePending;

    private bool isDisposed;

    /// <summary>
    /// Takes the first frame, which by definition nothing has asked for yet.
    /// </summary>
    public void Start() => this.tracker.RequestFrame();

    private void HandleFrameNeeded(object? sender, EventArgs args)
    {
        if (this.isDisposed || this.isFramePending) return;

        this.isFramePending = true;
        BrowserEnvironment.RequestAnimationFrame(HandleAnimationFrame);
    }

    /// <remarks>
    /// The pending flag is cleared first, so that anything asking for another frame from inside this
    /// one - which is the ordinary way the loop keeps going - schedules rather than being swallowed.
    /// requestAnimationFrame called during a frame callback schedules the next frame, not this one.
    /// </remarks>
    private void HandleAnimationFrame(double stamp)
    {
        this.isFramePending = false;
        if (this.isDisposed) return;

        this.tracker.Frame((long)stamp);
    }

    /// <remarks>
    /// A scheduled animation frame cannot be cancelled, so the loop is stopped by declining to
    /// schedule the next one and by the callback declining to do anything with the one in flight.
    /// Without it, a driver torn down mid-game goes on ticking a game nothing is rendering.
    /// </remarks>
    public void Dispose()
    {
        this.isDisposed = true;
        this.tracker.FrameNeeded -= HandleFrameNeeded;
    }
}
