using Microsoft.JSInterop;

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
///
/// Goes through <see cref="IJSRuntime"/> rather than <c>[JSImport]</c>, which is a WebAssembly-only
/// feature: this way one driver serves every render mode, and a server-hosted game keeps the
/// browser's real frame cadence instead of inventing one from a timer.
/// </remarks>
public sealed class BrowserFrameDriver : IAsyncDisposable
{
    /// <remarks>
    /// A static web asset of this project, so the path is the one an RCL's <c>wwwroot</c> is served
    /// under and not something the host has to place.
    /// </remarks>
    private const string ModulePath = "./_content/Sab39.Sabric.UI.BlazorSVG/frameDriver.js";

    private readonly FrameTracker tracker;

    private readonly IJSRuntime js;

    /// <remarks>
    /// Handed to JS once per scheduled frame so the callback has something to call back into. Held
    /// rather than created per frame, because it is the same driver every time and creating one
    /// allocates a registration the runtime keeps until it is disposed.
    /// </remarks>
    private readonly DotNetObjectReference<BrowserFrameDriver> self;

    /// <remarks>
    /// Not there until <see cref="StartAsync"/> has awaited the import, which is the whole reason
    /// the subscription is made there rather than here.
    /// </remarks>
    private IJSObjectReference module = null!;

    public BrowserFrameDriver(FrameTracker tracker, IJSRuntime js)
    {
        this.tracker = tracker;
        this.js = js;
        this.self = DotNetObjectReference.Create(this);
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
    /// Loads the browser side of the loop and takes the first frame, which by definition nothing has
    /// asked for yet.
    /// </summary>
    /// <remarks>
    /// Subscribing here rather than in the constructor is what keeps the import off the critical
    /// path: anything asking for a frame before the module has arrived would have to be remembered
    /// and replayed, or the loop would stall on an ask that was silently dropped. Nothing is missed
    /// by ignoring those asks, because the frame requested on the way out of here serves them all.
    /// </remarks>
    public async Task StartAsync()
    {
        try
        {
            this.module = await this.js.InvokeAsync<IJSObjectReference>("import", ModulePath);
        }
        catch (JSDisconnectedException)
        {
            // The browser went away before the loop could start, so there is none to start.
            return;
        }

        if (this.isDisposed) return;

        this.tracker.FrameNeeded += HandleFrameNeeded;
        this.tracker.RequestFrame();
    }

    private void HandleFrameNeeded(object? sender, EventArgs args)
    {
        if (this.isDisposed || this.isFramePending) return;

        this.isFramePending = true;
        _ = ScheduleFrame();
    }

    /// <remarks>
    /// Deliberately not awaited by the caller: asking the browser for a frame is the whole of what
    /// it does, and the answer comes back through <see cref="OnAnimationFrame"/> rather than through
    /// this task. Awaiting it here instead of discarding the task is only so that a circuit dropping
    /// mid-ask fails quietly rather than as an unobserved exception.
    /// </remarks>
    private async Task ScheduleFrame()
    {
        try
        {
            await this.module.InvokeVoidAsync("requestFrame", this.self);
        }
        catch (JSDisconnectedException)
        {
            // The browser went away between something wanting a frame and this asking for one.
            // There is no loop left to keep running.
        }
    }

    /// <summary>
    /// Called from JS once per scheduled frame, with the frame's timestamp in milliseconds.
    /// </summary>
    /// <remarks>
    /// Public and <c>[JSInvokable]</c> because that is what JS interop can reach; it is not part of
    /// the driver's surface for anything else.
    ///
    /// The pending flag is cleared first, so that anything asking for another frame from inside this
    /// one - which is the ordinary way the loop keeps going - schedules rather than being swallowed.
    /// requestAnimationFrame called during a frame callback schedules the next frame, not this one.
    /// </remarks>
    [JSInvokable]
    public void OnAnimationFrame(double stamp)
    {
        this.isFramePending = false;
        if (this.isDisposed) return;

        this.tracker.Frame((long)stamp);
    }

    /// <remarks>
    /// A scheduled animation frame cannot be cancelled, so the loop is stopped by declining to
    /// schedule the next one and by the callback declining to do anything with the one in flight.
    /// Without it, a driver torn down mid-game goes on ticking a game nothing is rendering.
    ///
    /// The flag is set before the first await, so the loop is stopped the moment this is called
    /// rather than whenever the async teardown gets around to finishing.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        this.isDisposed = true;
        this.tracker.FrameNeeded -= HandleFrameNeeded;

        if (this.module is not null)
        {
            try
            {
                await this.module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // Nothing to release: the browser that held it is already gone.
            }
        }

        this.self.Dispose();
    }
}
