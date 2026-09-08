# Minimap: a second view seam over the same objects

A minimap draws the same game objects as the main display, differently: a planet is a full sprite on
one and a coloured dot on the other. Both halves do the identical job - produce a render fragment for
one object and keep it updated as that object's state changes - so they share implementation and are
held apart only where it matters, which is which view the container hands back for a given object.

Typed dispatch already supports this: the registration sweep is keyed on the handler type named in
`[RegisterDispatch]`, so a second handler hierarchy over the same subject root is an independent
sweep with independent winners. See `Sab39.Core/Docs/typed-dispatch.md`.

## The shape

Three existing types each split into a shared base plus two sibling markers, and the seams line up
level for level:

| Shared | Main display | Minimap |
|---|---|---|
| `SubscribingItemViewBase<TItem>` | `GameObjectMainViewBase<TObject>` | `GameObjectMiniMapViewBase<TObject>` |
| `IItemView<in TItem>` | `IItemMainView<in TItem>` | `IItemMiniMapView<in TItem>` |
| `ComponentView<TComponent, TItem>` | one sealed subclass each, adding only the interface | |

The component half is already this shape: `GameObjectViewBase<TObject>` derives from
`SubscribingItemViewBase<TObject>` and adds nothing but a name, precisely so the generator has
something to match on. It is renamed to `GameObjectMainViewBase` and gains a sibling.

`ComponentView` is currently `sealed` and implements `IItemView` directly. Its render logic moves to
a shared base; each subclass adds its seam's interface and nothing else.

The derived interfaces keep `in` - variance is what lets a base-typed resolver convert, and SAB0216
fires on a handler type that could be contravariant and isn't.

Names are verbose deliberately. These are base classes, written once per view rather than read in
markup, and "which seam is this" is the whole of what distinguishes them.

## Siblings, never a chain

`GameObjectMiniMapViewBase` must not derive from `GameObjectMainViewBase`. The sweep filter is
"derives from the named handler type", so a chain would put every minimap view into the main-display
sweep as well, describing the same subject as that object's main view - a tie neither side dominates,
which is SAB0215 at build time. As siblings each sweep sees only its own family.

## What each layer writes

Sabric gains a second `[DispatchRegistration]` method alongside `AddGameObjectView`, constrained to
`GameObjectMiniMapViewBase<TObject>` and registering against `IItemMiniMapView<TItem>`; a second
resolver, differing from `GameObjectViewResolver` only in the interface `Dispatch<T>` asks the
container for; and a second `Add...Resolver` line.

A host that wants a minimap adds one more partial:

```csharp
[RegisterDispatch(typeof(GameObjectMiniMapViewBase<>))]
public static partial IServiceCollection AddGameObjectMiniMapViews(this IServiceCollection services);
```

An object with no minimap view registered throws at resolution time, exactly as on the main display,
so a game covering every object wants an open-generic fallback view per seam.

## Open

- **Which seam the list host asks for.** `GameObjectsView` injects `IItemView<GameObjectBase>`. With
  two seams there are two resolvers and it has to name one.
- **Rename scope.** `GameObjectViewBase` -> `GameObjectMainViewBase` touches every view in Sporbits
  and SabbyBird.
- A shared base for the two resolvers *is* expressible, unlike the `DispatcherBase` typed-dispatch.md
  rejects: what varies is `IItemView<T> Resolve<T>(...)`, an ordinary generic method, not the
  higher-kinded hole. Worth a few lines at most; not settled either way.
