using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;

namespace Sab39.Sabric.UI.BlazorSVG;

/// <summary>
/// The page a game is hosted on, under whichever engine the address or the configuration asked for.
/// </summary>
/// <remarks>
/// A game's engine can run in the browser on interpreted WebAssembly or on the server in real .NET,
/// and which one is a property of how the app was started rather than of how it was built. A page
/// deriving from this gets three routes' worth of behaviour: <c>/client</c> and <c>/server</c> name
/// a mode outright, so both can be open at once and compared, and anything else - <c>/</c> - follows
/// configuration.
///
/// The page itself is always rendered statically; only the game component below it is interactive.
/// So the decision is made on the server, once per request, and everything injected here resolves
/// from the server's container whichever way it goes.
///
/// The host has to have registered both modes for either to be choosable. Registering one and
/// rendering the other is a runtime error rather than a build one.
/// </remarks>
public abstract class GameHostPageBase : ComponentBase
{
    [Inject]
    private NavigationManager nav { get; set; } = null!;

    [Inject]
    private IConfiguration config { get; set; } = null!;

    /// <summary>
    /// The configuration key naming which engine <c>/</c> means. <c>Server</c> selects the server;
    /// anything else, including nothing at all, selects WebAssembly.
    /// </summary>
    /// <remarks>
    /// A key rather than a value, so that a launch profile or an environment variable can move it
    /// without an edit or a rebuild.
    /// </remarks>
    protected abstract string RenderModeConfigKey { get; }

    /// <remarks>
    /// Prerendering is off for both. A game loop only means anything once something is driving
    /// frames, and a frame-zero snapshot rendered ahead of that just flashes stale numbers.
    /// </remarks>
    private static readonly IComponentRenderMode clientMode = new InteractiveWebAssemblyRenderMode(prerender: false);

    private static readonly IComponentRenderMode serverMode = new InteractiveServerRenderMode(prerender: false);

    /// <summary>
    /// The mode to render the game component in. A page binds this with <c>@rendermode</c>.
    /// </summary>
    protected IComponentRenderMode RenderMode => route switch
    {
        "client" => clientMode,
        "server" => serverMode,
        _ => configured,
    };

    /// <remarks>
    /// WebAssembly when configuration says nothing, because that is the mode a game can be published
    /// in and played from static files. Running the engine on the server is the local convenience,
    /// so it is the one that has to be asked for.
    /// </remarks>
    private IComponentRenderMode configured
        => string.Equals(this.config[RenderModeConfigKey], "Server", StringComparison.OrdinalIgnoreCase)
            ? serverMode
            : clientMode;

    /// <remarks>
    /// Read from the address rather than from a route parameter, because what is wanted is which of
    /// the page's routes was matched and a parameter would only say so by being absent.
    /// </remarks>
    private string route
    {
        get
        {
            var path = this.nav.ToBaseRelativePath(this.nav.Uri);
            var end = path.IndexOfAny(['?', '#']);

            return (end < 0 ? path : path[..end]).Trim('/');
        }
    }
}
