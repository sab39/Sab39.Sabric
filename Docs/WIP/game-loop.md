# The game loop: separating simulation time from real time

> **Maintaining this doc.** Record decisions and measured facts — not transient status, not verification
> status, not history. It's re-read by every future agent before any work starts, so everything here
> has to earn that: "we considered X and rejected it" only does when it stops *every* future reader
> asking again.

Covers both repos. The simulation clock and the frame loop are Sabric's; promoting a gap to a real
pause is Sporbits'. Read alongside `Docs/architecture.md` and `Docs/WIP/camera.md`.

The design below is agreed, and so are the names in the table. What is open is marked; nothing else
about the class shapes is settled.

| `Sab39.Sabric.Engine` | `Sab39.Sabric.UI` | |
|---|---|---|
| `GameClock` | `FrameTracker` | the two clocks |
| `RequestStep()` | `RequestFrame()` | one-shot: one more unit of time |
| `StepNeeded` | `FrameNeeded` | heard by the layer that schedules |
| `Stepped` | `Framed` | it happened |

*Needed* rather than *requested*, because the clock raises it while simply running, with nobody
having asked. The three pairs chain: `StepNeeded` → `RequestFrame()` → `FrameNeeded` → whatever the
driver schedules with.

`IsPaused` is on `GameClock` and has no counterpart, deliberately — see
[the clock is one of the frame requesters](#the-simulation-clock-is-one-of-the-frame-requesters).

## Why

**The physics is frame-rate dependent.** `GameSessionBase.Tick` takes the caller's timestamp and the
space advances by whatever delta arrives, so Aether's solver behaves differently at 60, 80 and 144
fps. Sporbits' frame rate already moved once, when the view went full-window, and the levels are
tuned by hand against whatever the current rate happens to be. Making the simulation independent of
the frame rate is the point of this work.

**Pan and zoom while paused is the visible feature it is tied to**, and is the reason to do it now
rather than eventually. It is a demonstration rather than a requirement in its own right.

## Two clocks, not two rates

- **Simulation time** is what `GameSessionBase.Tick` consumes. Pausing stops it. Fixed steps, time
  scale, determinism and replay all live here.
- **Real time** is monotonic and never pauses. Camera behaviours, UI animation and input sampling
  live here.

Pause is what proves these are different *clocks* rather than one clock at two frequencies. It is
also what `SporbitsUI.pausedMillis` is today — the seam, hand-rolled in a game's UI component.

**There is no frame loop today.** rAF is only a tick scheduler: nothing renders because a frame
happened, things render because a tick raised `Changed` and Blazor invalidated the one component that
cares. So this work introduces a frame concept that does not currently exist, rather than splitting
an existing loop in two.

That is also why pan and zoom already *render* while paused — setting `Camera.Position` raises
`Changed` and `CameraLayer` re-renders with no tick involved. What does not work is
`CameraBehaviourBase`, which is driven from `GameSessionBase.Ticked`, so anything that needs elapsed
time — smoothing, inertia, easing, follow — freezes with the simulation.

## rAF stays the single scheduler

Both clocks derive from the `requestAnimationFrame` timestamp.

**Not `setInterval`.** Background tabs throttle it to ≥1s while stopping rAF entirely, and stopping
is the better failure — no time passes, which is a pause, where throttling gives a catch-up storm.
It drifts and jitters, so an accumulator against a real timestamp is needed anyway, at which point
rAF has already done the job. And two independent JS→WASM callbacks interleave unpredictably, which
breaks the ordering `camera.md` depends on: the camera must run after the ticks it is following, or
its target jitters against the parallax background. Under one rAF callback that ordering holds by
construction.

**A Web Worker is the only real decoupling, and is not wanted now**, but the abstraction must not
rule it out. What keeps the door open is that the seam is message-shaped: a real-time budget goes in,
some number of completed ticks comes out, and nothing reads a mid-step world. That is already true.

**What is narrower than it looks:** `Camera` takes a `GameSessionBase`, and `FollowBehaviour` holds a
`GameObjectBase` directly. Across a worker boundary a camera cannot hold a live reference into the
simulation. Not a reason to change either now; recorded because it is the specific thing that would
have to give.

## A fixed absolute tick rate, high enough to make interpolation unnecessary

**The tick rate is an absolute figure, chosen once — never a ratio to the frame rate.** Expressing it
per frame would re-couple the two, which is the thing being escaped. A fast display gets fewer ticks
per frame and a slow one more; the residual left in the accumulator is bounded by one tick either
way.

**Rendering shows the last settled tick, with no interpolation.** The display therefore lags real
time by somewhere in `[0, one tick)`, and the frame-to-frame *variation* in that lag is what would
read as judder. The tick rate is chosen high enough that this is imperceptible — around 8 ticks per
frame at present frame rates puts it under a fifth of a millisecond of positional wobble.

Two reasons the number wants to be high rather than merely fixed. The lag magnitude is one. The other
is beat frequency: near-commensurate rates give a slow 7-7-8-7 cycle, which is invisible at 8:1 and
very visible at 2:1.

**Interpolating between settled states is rejected, and this is the reason** — it is wrong for any
discontinuity. A teleport, a respawn, a wrap across a world boundary, an object removed and replaced:
each needs a per-object "do not interpolate this frame" flag, set by the engine and read by the UI.
That puts a presentation concern into the engine's data model, which is the kind of line this
codebase draws carefully everywhere else. Nothing here forecloses interpolation if profiling ever
forces it.

**A high tick rate is independently better physics for Sporbits.** A tight fast pass between two
planets is exactly where a large timestep integrates badly; `OrbitalSpeed` being measured circular to
0.1% is the easy case, a slow wide orbit.

**The cost is linear and unmeasured.** Aether runs a fixed number of solver iterations per step
regardless of step size, so 8× the steps is ~8× the solver work, with the pairwise gravity effect on
top. Reducing iteration counts at smaller timesteps should recover some of it. Whether the whole
thing is affordable on WASM, on the asteroid stream level, on battery — which the "pausing stops the
loop" decision was protecting — is a measurement nobody has taken. Cranking the tick rate on the
current variable-step loop is the cheap way to take it.

## The layering: simulation in `Engine`, frames in `UI`

- **`Sabric.Engine`** owns the simulation clock — paused, time scale, the accumulator, and turning a
  real-time budget into some number of fixed ticks.
- **`Sabric.UI`** owns the frame loop — real time passed, presentation gets a turn. Camera behaviours
  and input sampling hang off it.
- **`Sabric.UI.BlazorSVG`** owns the driver: rAF, and the browser's visibility signal.

The UI layer drives the engine layer: a frame hands the simulation clock its elapsed real time and
the clock decides what that is worth.

**What justifies the split is that it gives two different headless forms.** A *server*-style run
lives purely in `Engine`, with no pretence of a player or a frontend. An *automation*-style run keeps
the UI layer, so a headless client still "sees" what a player would see and drives fake input through
the same seam a keyboard uses, rather than reaching into the simulation directly.

It also gives `Sabric.UI` a second real tenant beside `Camera`, which bears on the open question in
`architecture.md` about whether that layer pulls its weight.

**`GameSessionBase` does not change.** It still takes the caller's timestamp and measures no time of
its own; the clock is simply what supplies those timestamps, so `Delta` becomes exactly one tick
every time. A headless probe calling `Tick` with stamps of its own choosing — which
`sporbits-revival.md` records as the whole of driving a game headlessly — keeps working, which is
why the clock is a thing beside the session rather than something folded into it.

**Time scale scales how much simulation time a real millisecond buys, not the size of a tick.** That
is what keeps a fixed timestep fixed under slow motion.

## Long gaps become a real pause

A gap is a stretch of real time with no frames in it: a hidden tab, a slept laptop, a long GC, a
breakpoint in the debugger.

**Sabric announces a gap; the game decides what it means. Sporbits promotes it to a real pause**,
needing P to resume. The slept-laptop case is what decides it — the player is not at the keyboard
when the machine wakes, and auto-resuming runs the game while they are still logging in.

**That choice makes the engine's job smaller, not larger.** If a gap never reaches the simulation
clock, the only case the clock ever handles is the ordinary small overrun, which is clamped silently
and needs no policy. There is no path where it has to decide what to do with ninety seconds of owed
time.

**Two thresholds, and only the larger is announced.** The accumulator is clamped to some maximum
number of ticks per frame — the spiral-of-death guard — and a small overrun is discarded in silence,
costing at most a fractionally slow frame nobody can see. A gap is the much larger case, where
something structural happened.

**`document.visibilitychange` is a positive signal and is wanted alongside the threshold, not instead
of it.** The browser will say the tab was hidden, which is precisely the case where a real pause is
the right behaviour. The threshold still has to exist, because visibility does not catch a sleeping
machine, a GC pause or a debugger.

**Gap detection belongs to the frame loop rather than the simulation clock**, because "a long time
passed in the real world" is a real-time fact. The clock never sees the gap, because the loop does
not hand it over.

## Frames only happen when something wants one

Three things are independent: whether the simulation is advancing, whether anything on screen needs
updating, and whether an input event is arriving. Two flags plus ordinary events give every state
with no special-casing — paused with an animating camera runs frames and no ticks, running with a
still camera runs both, paused with nothing moving runs neither and wakes on input.

**The bulk of pan and zoom needs no loop at all.** A drag is a delta per `mousemove` and a zoom a
delta per `wheel`: apply it, `Changed` fires, one component re-renders. What needs frames is
continuation past the last event — hold-to-pan (`keydown` auto-repeats at the OS rate, which is not a
frame rate), momentum after a release, an easing zoom, a follow settling.

**A one-shot request, matching rAF's own semantics, rather than a refcount.** Anything that wants
another frame asks during the current one; nothing asking means the loop stops. This is the failure
mode worth having: something that forgets to ask stops animating, which is visible and debuggable,
where something that forgets to release a refcount pins the loop on forever and drains a battery
invisibly.

**Asking for one more frame is a general rendering concept, not a browser one**, which is what puts it
in `Sabric.UI` rather than in the driver. winit has `request_redraw` beside a wait-or-poll control
flow, Wayland's frame callbacks are one-shot, Win32 is `InvalidateRect`/`WM_PAINT`, WPF has
`InvalidateVisual` beside a continuous rendering event, and egui has `request_repaint` for this exact
case. Game engines are the exception that runs continuously, and have been retrofitting on-demand
rendering for battery reasons.

Two differences from the toolkits' version have to survive the borrowing. They say *redraw* or
*repaint* because they mean a damage region, where a frame here is the whole scene. And theirs means
"the picture is stale" where ours means "time should keep passing" — so **a driver must never skip a
requested frame on the grounds that nothing looks different yet**, since for an easing camera the
request is what makes it become different.

**A stopped loop and a hidden tab pose the identical question** — what is the delta on the first
frame back. So the gap rule is not a special case for background tabs; it is what makes a stoppable
loop safe at all, and having it is a precondition for idling rather than a separate feature.

## The simulation clock is one of the frame requesters

**It votes for frames like anything else**, rather than the frame side special-casing pause: the
frame side asks whether the clock wants time and never learns why. Running, it does; paused, it does
not; paused with a single step pending, it does. Whether that last case exists at all is undecided —
it is named because it is what the mechanism has to accommodate, not because a step control has been
agreed.

That makes the one-shot request the genuinely parallel pair — one more frame on the UI side, one more
tick on the simulation side, each consumed by the next cycle and each failing by stopping rather than
by running forever.

**Pause is what has no counterpart**, and flattening it into request shape would invert all four of
its properties: it is sticky where a request is one-shot, one authority where a request is a vote
among many, on by default where frames are off by default, and displayed where requests are plumbing.

**The vote is pushed, not read, and an event is what makes that legal.** `Sabric.Engine` cannot
reference `Sabric.UI`, but the frame side can subscribe to the clock — the same direction `Camera`
already takes to `GameSessionBase.Ticked`. The clock raises when it wants time and the frame side
turns that into a request for one more frame.

**Polling it per frame instead would hang the game**, which is why this is not a matter of taste: a
poll only happens during a frame, so a loop that has idled out while paused never sees the unpause
and never schedules another frame. Pausing, leaving it alone until nothing is animating, and pressing
resume is the ordinary path, not a corner. The alternative to pushing is every game remembering to
poke the frame side from its own pause handler.

**The event fires on wanting time, not on having spent it.** A past-tense "stepped" cannot carry the
wake case, because the step it would announce cannot happen until a frame runs and no frame will run
until something asks. Raising generously — on resume, on a step request, and after each tick while
still running — costs nothing, because asking for a frame is idempotent.

**The frame side subscribes in its own constructor**, rather than a composition root wiring it, for
the same reason `Camera` owns its subscription to the session: it is what stops every game rewriting
the wiring and having to know why it matters. That makes it `IDisposable` for the unsubscribe.

**The first delta after any gap or pause is zero**, because the simulation clock did not advance.
Nothing has to be synthesised, and `pausedMillis`-style arithmetic on the far side of a pause stops
existing.

## What this replaces in Sporbits

`SporbitsUI` currently owns `pausedMillis`, `lastStamp`, `isResuming`, `isFramePending` and the stamp
arithmetic in `TriggerGameTick`. All of it becomes the loop's, and the component keeps the level, the
camera, key handling and polling `IsOver`.

`sporbits-revival.md` describes the current arrangement, including "pausing stops the loop rather
than idling it, so a paused game costs nothing on a battery". Idling while paused is what pan and
zoom needs, so that property is preserved by the loop stopping when nothing wants frames rather than
by pausing stopping it.

## Open

- **The tick rate itself**, and whether the CPU cost is affordable. Unmeasured; see above.
- **Whether Aether's solver iteration counts should come down** at a smaller timestep.
- **What any of this is called**, and whether the simulation clock and the frame loop are one type or
  two.
- **Everything on `GameSessionBase.Ticked` has to move to the frame event.** At a high tick rate a
  subscriber to `Ticked` runs hundreds of times a second for nothing, so this is forced rather than
  tidying. Both current subscribers were using it as a stand-in for a frame: `Camera`, and the
  game-stats view, which is the one view that derives from `SubscribingViewBase` directly in order to
  attach to it. What the move must preserve is the ordering `camera.md` records — the camera runs
  after the ticks it is following, inside the same callback.

- **The clock announces `Stepped` even though `GameSessionBase.Ticked` already announces the same
  instant.** Kept for the symmetry with the frame side, which is reason enough on its own here — and
  because naming only one of them would quietly decide which survives if either is ever dropped.

  **Which of the two is redundant is open, and it is not settled by which was written first.** The
  case nobody should assume away: `Ticked` sits on the session, and the session does not own time —
  the clock drives it. The clock is in `Sabric.Engine`, so even a headless run has one available.
- **Whether per-tick constants should become per-millisecond.** `AsteroidStreamRule` runs per tick and
  spawns; the on-screen tick counter changes meaning; anything tuned in ticks rescales.
- **Interpolation**, if the tick rate turns out to be unaffordable. Deferred, not ruled out
  permanently.
