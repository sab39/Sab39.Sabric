# Optimizing gravity

> **Maintaining this doc.** Record decisions and measured facts — not transient status, not verification
> status, not history. It's re-read by every future agent before any work starts, so everything here
> has to earn that: "we considered X and rejected it" only does when it stops *every* future reader
> asking again.

The code is Sabric's — `Sab39.Sabric.Engine.Aether.AetherGravityEffect` — and the level it falls over
on is Sporbits' asteroid stream. Read alongside the game loop section of `Docs/architecture.md`:
raising the tick rate is what exposed this.

**Nothing here is agreed.** The options are Claude's, offered in conversation and not chosen; the
question in [What has to be decided first](#what-has-to-be-decided-first) is genuinely open and
decides which of them is even relevant.

## What is established

**Gravity is the cost.** On the asteroid stream the frame rate decays to about 2fps with ticks per
frame pinned at the advance ceiling. Toggling gravity off with `G` restores a smooth frame rate
immediately, and toggling it back on collapses it again immediately. There is no ambiguity left about
where the time goes.

**The fixed timestep did not make gravity slower; it made it run more often.** At 500Hz the effect
updates roughly six times as often per second as it did when a tick was a frame. The cost was always
there and was previously bounded by the display's refresh rate.

**The inner loop is O(n²) interface dispatches rather than O(n²) arithmetic.** Per pair,
`AetherGravityEffect.Attract` makes two `IEffectContext.GetPosition` calls, reads `Mass` twice and
`BodyType` up to three times, and makes up to two `ApplyForce` calls - every one of them through an
interface and into an Aether `Body`. The physics itself is a subtract, a `LengthSquared`, a `sqrt`
and two multiplies. On WASM the dispatch is expected to dominate by a wide margin, so the constant
factor is largely accidental rather than intrinsic to the algorithm.

**`ApplyForce` is the call most worth counting.** It reaches Aether's body and touches its sleep
state, and there are currently two of them per pair.

**`MaxTicksPerAdvance` is in the loop, and moves.** It starts at 64 ticks, so a frame that is already
late can run a great deal of gravity before the rest is discarded, and halves for as long as ticks
cost more than the time they stand for and are most of the frame. Anyone measuring here should hold it
still with `GameClock.IsAdaptive`.

## What has to be decided first

**What N is this meant to hold up at?** It decides whether the work is a constant-factor job or an
algorithmic one, and the options below split cleanly on it. Nothing else about the approach can be
settled before it.

Two quantities that would inform it and are not known: the object count at which the frame rate
starts to go, and what a pair costs once the dispatch is out of the inner loop. The `Objects` readout
in the stats panel gives the first; the second needs the flat-array change to exist before it can be
asked.

## Options, none of them chosen

The first two change no physics at all. The rest do, in ways worth weighing separately.

1. **Snapshot into a flat array.** Once per tick, pull position, mass and movability out into a
   `struct` array and let the pair loop touch nothing else. Turns O(n²) dispatches into O(n) of them,
   with better locality than chasing object references.
2. **Accumulate forces, then apply once per object.** n force applications instead of n², which
   matters most because of what `ApplyForce` costs.
3. **Recompute less often than every tick.** Gravity between distant bodies barely changes in 2ms.
   Caching each object's force and recomputing every k-th tick, re-applying the cached vector in
   between, divides the cost by k. What it trades is accuracy in a fast close pass, which is the
   regime the high tick rate was chosen for.
4. **Split sources from subjects.** Separate "produces gravity" from "feels gravity": an asteroid's
   mass is negligible, so a field of them can feel the sun and the player without attracting each
   other, giving n×m with m small. Fits how objects already register themselves with the effect.
   Asteroids stop perturbing each other, which is a gameplay change as well as a physics one.
5. **Barnes-Hut.** O(n log n), and the actual answer for n-body. Its constant factor is high enough
   that a flat loop is usually faster in the low hundreds, and it pays from roughly the low thousands
   up. It approximates, which is worth thinking about against hand-tuned orbits.

**Options 3, 4 and 5 all want 1 underneath them**, so nothing about choosing between them is
foreclosed by doing the flat array first.

## A second, separate problem in the same place

**The asteroid stream's sweep removes on X alone.** `AsteroidStreamRule` despawns an asteroid once it
is `Lead` behind the player in X, so anything gravity has flung away in Y, or ahead in X, is never
removed - and a player moving left faster than the stream drifts stops the condition firing at all.
Either way the object count grows without bound.

This is Sporbits', not Sabric's, and it is not what makes the frame rate collapse - that happens
early, before the count has had time to climb far. It is recorded here because it is the same
symptom seen from a different cause, and optimizing gravity will not fix it.
