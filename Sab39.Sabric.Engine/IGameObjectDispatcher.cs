using Sab39.Core.TypedDispatch;

namespace Sab39.Sabric.Engine;

/// <summary>
/// Recovers a game object's own static type from a reference typed as <see cref="GameObjectBase"/>.
/// </summary>
/// <remarks>
/// The engine learns nothing about what a dispatcher is for, because the result type belongs to the
/// dispatcher rather than to this interface. The UI layer's implementation returns a render
/// fragment; nothing here knows that.
///
/// A readable alias and nothing more - it adds no members. The mechanism is
/// <see cref="IDispatcher{TRoot, TResult}"/>, which is why an explicit implementation has to name
/// that rather than this: <c>Dispatch</c> is declared there and merely inherited here.
/// </remarks>
public interface IGameObjectDispatcher<out TResult> : IDispatcher<GameObjectBase, TResult>;
