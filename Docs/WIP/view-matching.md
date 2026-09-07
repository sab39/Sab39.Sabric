# View matching

> **Maintaining this doc.** Record decisions and measured facts — not transient status, not verification
> status, not history. It's re-read by every future agent before any work starts, so everything here
> has to earn that: "we considered X and rejected it" only does when it stops *every* future reader
> asking again.

How `Sab39.Sabric.UI.BlazorSVG.CodeGen` decides which view renders which game object. Today it matches
only on a view's own `GameObjectViewBase<T>` type argument; this replaces that with a specificity
ranking that can also close an open generic fallback view over the objects it admits.

Read `Docs/architecture.md`'s rendering-seam section first. The seam, the visitor, and the reasons the
generator runs in the app host rather than the class library are all settled there and unchanged by
this.

**Designed, not built.** The ruling in [Ruled](#ruled) and the ranking in
[The matching rule](#the-matching-rule) are Stuart's and are agreed; everything under
[Not decided](#not-decided) is not.

## The gap

`PlayerPlanetView : PlanetViewBase<PlayerPlanet>` names its planet, so the generator finds it.
`ObstaclePlanet` and `Asteroid` have no view of their own — they use `PlainPlanetView<TPlanet>`, which
is open generic and names no planet. `PlainPlanetView<ObstaclePlanet>` is a constructed type that
exists nowhere in source or metadata until something writes it down, which is what Sporbits'
composition root does today with an `AddPlanetView<ObstaclePlanet>()` line per planet.

Relaxing the generator's `IsGenericType: false` check on its own does not close this. The generator
sweeps *views* and asks each one what it renders, and an open generic view has no answer to give. It
has to sweep game objects as well and ask, per object, which views admit it.

## Ruled

- **A concrete game object with no view is allowed**, and is not a build error. Rendering one is what
  makes it an error, and that stays the resolution-time `InvalidOperationException` it already is.
- **Two equally specific views for one game object is a build error.** Ambiguity is the only thing the
  generator refuses.

## The matching rule

For each concrete game object, rank every view that admits it and take the winner. A view's target is
the type it *describes* — a class, plus a set of interfaces:

- `<Target>` describes `Target`, and every interface `Target` implements.
- `<T> where T : Target, IFoo` describes `Target` plus `IFoo`, and everything each of those implies.

Rank on two keys, in order.

1. **Described type specificity.** A is more specific than B when A's class is B's class or derived
   from it, **and** A's interface set is a superset of B's — each closed over inheritance, so `IFoo`
   deriving from `IBar` makes `{IFoo}` a superset of `{IBar}`. This is a partial order: where neither
   side dominates, the two are *equally specific*, and that is the ambiguity error.
2. **Direct beats constraint**, between two views describing the same type. `<Target>` beats
   `<T> where T : Target`.

Key 2 is key 1 applied one rung further down. `<T> where T : Target, IFoo` is the constraint form of a
notional `<Target, IFoo>` that C# cannot express, so it beats the next expressible thing below it —
`<Target>` — while `<Target>` still beats its own constraint form.

**This is not set inclusion over the types a view admits**, and the two come apart on the first
example that matters: `<Target>` admits exactly `{Target}`, while `<T> where T : Target, IFoo` admits
`Target` and every `IFoo` subclass of it — a strictly larger set, and the one that wins. Rank the
described type, not the admitted set. Reaching for "smallest admitted set" gets the interface rule
backwards.

### Worked

For a concrete `FooPlanet : PlanetBase, IFoo`, where `PlanetBase` does not itself implement `IFoo`:

| Candidates | Winner |
|---|---|
| `<FooPlanet>` vs `<T> where T : FooPlanet` | `<FooPlanet>` — same described type, so key 2 decides |
| `<T> where T : PlanetBase, IFoo` vs `<PlanetBase>` | the constraint — same class, strict superset of interfaces |
| `<FooPlanet>` vs `<T> where T : PlanetBase` | `<FooPlanet>` — nearer class, and no interface on the other side to offset it |
| `<PlanetBase>` vs `<T> where T : GameObjectBase, IFoo` | **ambiguity error** — nearer class against a superset interface set, neither dominates |

The last row flips if `PlanetBase` does implement `IFoo`: `<PlanetBase>` then dominates on both halves
of key 1 and wins outright.

## What it takes

- **The assembly sweep has to widen.** `Assemblies()` keeps `Sab39.Sabric.UI.BlazorSVG` and whatever
  references it. Game objects live in a game's Engine project, which references `Sabric.Engine` and
  not the view layer — `Sab39.Sporbits.Engine` is exactly this shape — so the generator has never
  looked at a game object at all. It needs both layer names, and `GameObjectBase` as a second base
  type to recognise.
- **Constraint satisfaction is hand-rolled.** Roslyn exposes the pieces — `ConstraintTypes`,
  `HasReferenceTypeConstraint`, `HasConstructorConstraint` and the rest — but nothing that answers
  "does `O` satisfy `T`". For this shape it is mostly walking base types and interfaces.
- **SBR0101 changes meaning.** It becomes an error and narrows to genuine ties. Its current job —
  picking a winner by ordinal name order — disappears, because ordering is what the ranking now
  decides; the message has to name both views and the object.
- **A diagnostic has nowhere to point.** Game objects reach the generator as metadata symbols from
  another assembly, so `Locations` is empty and the diagnostic lands on the project rather than on a
  line. The message has to name the type rather than rely on a squiggle.

## Not decided

- Whether to restrict matching to views with a single type parameter. Nothing closes a second one, but
  no rule has been agreed.
- Whether `AddPlanetView` survives as a manual hatch once nothing in Sporbits calls it.
- Diagnostic numbering, if SBR0101 changing meaning is judged worse than retiring it for a new id.

## Not the thing that was rejected

`Docs/architecture.md`'s roads-not-taken records that open generic *DI* registration is a trap:
`typeof(IItemView<>) -> typeof(PlanetViewBase<>)` throws `ArgumentException` from `MakeGenericType`
for anything the constraint excludes. That stands, and this does not touch it. The generator closes
every generic at compile time and emits
`AddGameObjectView<ObstaclePlanet, PlainPlanetView<ObstaclePlanet>>()`, so the container still sees
only closed registrations and the seam stays reflection-free end to end.

## On landing

- The `AddPlanetView` lines come out of Sporbits' `Program.cs`, and `AddGeneratedViews()` covers those
  planets.
- `Docs/architecture.md`'s generic-fallback paragraph and its SBR0101 entry both point here, and fold
  back in.
- `Docs/WIP/sabric.ideas.txt`'s view-generator bullet points here.
