using Sab39.Sabric.Engine;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace Sab39.Sabric.UI.BlazorSVG;

/// <summary>
/// A component that is one game being played: the session, the two clocks, the loop that drives
/// them, and the keys the player is holding.
/// </summary>
/// <remarks>
/// Rendering one of these is what starts a game and dropping it out of the tree is what ends one -
/// Blazor's component lifetime is the entire mechanism, and there is deliberately no reset path.
///
/// What a game supplies is the session and what being over means. What it gets is everything
/// between a browser frame and a tick, which is the part every game was otherwise going to rewrite
/// the same way. Wiring of its own - a camera, extra input sources, keys that do something - goes in
/// an <see cref="OnInitialized"/> override after the base call, by which point the session is built
/// and initialised and <see cref="Frames"/> is there to hang things off.
/// </remarks>
public abstract class GameUIBase<TSession> : ComponentBase, IAsyncDisposable
    where TSession : GameSessionBase
{
    /// <summary>
    /// The element the keys are read from. A game's markup binds this with <c>@ref</c>.
    /// </summary>
    /// <remarks>
    /// Focused on the first render, because a keydown handler on an element nothing has focused is
    /// never reached at all. The element needs a tabindex for that to be possible.
    /// </remarks>
    protected ElementReference ContainerDiv;

    /// <remarks>
    /// Only ever handed to the frame driver, which is the one thing here that has to reach the
    /// browser for something Blazor does not surface itself.
    /// </remarks>
    [Inject]
    private IJSRuntime js { get; set; } = null!;

    /// <summary>
    /// The game being played.
    /// </summary>
    protected TSession Session { get; private set; } = null!;

    /// <summary>
    /// Simulation time: paused, scaled, and spent in fixed ticks.
    /// </summary>
    protected GameClock Clock { get; private set; } = null!;

    /// <summary>
    /// Real time, and the frames it arrives in.
    /// </summary>
    protected FrameTracker Frames { get; private set; } = null!;

    /// <summary>
    /// Which keys are down right now, for an input source to reduce into whatever the game does
    /// with them.
    /// </summary>
    protected PressedKeys PressedKeys { get; } = new();

    private BrowserFrameDriver driver = null!;

    /// <summary>
    /// Builds the session this component is a game of.
    /// </summary>
    /// <remarks>
    /// A factory rather than a parameter, because a session is built from whatever the game was
    /// handed - a level, a difficulty, nothing at all - and only the game knows what that is.
    /// <see cref="GameSessionBase.Init"/> is called on the result here, so an override may read a
    /// populated space straight afterwards.
    /// </remarks>
    protected abstract TSession CreateSession();

    /// <summary>
    /// Whether the game has finished. Polled once a frame.
    /// </summary>
    /// <remarks>
    /// Polled rather than subscribed to, because being over is a property of the space and an event
    /// would have to be raised from inside the tick that set it. Abstract because what finishes a
    /// game differs by game, and there is nothing on <see cref="GameSessionBase"/> to read.
    /// </remarks>
    protected abstract bool IsGameOver { get; }

    /// <summary>
    /// Says the game is over, once, to whatever is listening.
    /// </summary>
    /// <remarks>
    /// Called from inside a frame with nothing to await it with, which is why it returns nothing:
    /// raising an EventCallback and dropping the task is the expected implementation.
    /// </remarks>
    protected abstract void NotifyGameOver();

    protected override void OnInitialized()
    {
        Session = CreateSession();
        Session.Init();

        Clock = new(Session);
        Frames = new(Clock);
        this.driver = new(Frames, this.js);

        Frames.Framed += HandleFramed;
    }

    /// <remarks>
    /// The root renders once and then holds still, for good. Every part of it that changes is a
    /// child component that invalidates itself - the object list included, which is why this can be
    /// a flat false rather than something that has to notice a spawn. What it suppresses is the
    /// render Blazor raises automatically after the key handlers below, which would otherwise take
    /// the whole tree down with it at the OS key-repeat rate.
    /// </remarks>
    protected override bool ShouldRender() => false;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender);

        if (!firstRender) return;

        await this.ContainerDiv.FocusAsync();
        await this.driver.StartAsync();
    }

    /// <remarks>
    /// The gate is here rather than in each game because it is the subtle half: keydown auto-repeats
    /// while a key is held, and Add returning false is exactly "this is a repeat". Anything that
    /// should happen once per press rather than for as long as a key is down goes in
    /// <see cref="OnKeyPressed"/> and gets that for free.
    /// </remarks>
    protected void OnKeyDown(KeyboardEventArgs args)
    {
        if (!PressedKeys.Add(args.Code)) return;

        OnKeyPressed(args.Code);
    }

    protected void OnKeyUp(KeyboardEventArgs args) => PressedKeys.Remove(args.Code);

    /// <summary>
    /// A key going down for the first time, auto-repeats already filtered out.
    /// </summary>
    /// <remarks>
    /// For keys that do something once. A key that does something for as long as it is held wants
    /// an input source over <see cref="PressedKeys"/> instead, and nothing here.
    /// </remarks>
    protected virtual void OnKeyPressed(string code) { }

    private bool isOver;

    /// <remarks>
    /// Pausing the clock is what stops the loop: nothing else is asking for frames, so declining to
    /// buy any more simulation time is enough to wind it down - and what stays on screen is the
    /// frame the game ended on.
    /// </remarks>
    private void HandleFramed(object? sender, EventArgs args)
    {
        if (this.isOver || !IsGameOver) return;

        this.isOver = true;
        Clock.IsPaused = true;

        NotifyGameOver();
    }

    /// <remarks>
    /// The driver stops the loop, and the tracker releases the subscription it holds to the clock.
    /// Without this, a component torn down mid-game would go on ticking a game nothing is rendering.
    ///
    /// Asynchronous only because the driver holds a JS module to hand back. The loop itself is
    /// stopped synchronously, before the first await inside it. An override releasing things of its
    /// own should call this first for that reason.
    /// </remarks>
    public virtual async ValueTask DisposeAsync()
    {
        Frames.Framed -= HandleFramed;

        await this.driver.DisposeAsync();
        Frames.Dispose();
    }
}
