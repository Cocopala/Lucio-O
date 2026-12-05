# Architecture

## 1. Scene structure

```
Main (Node2D)                       src/app/Main.tscn + Main.cs: composition root, wiring only
├── DesktopWindow (Node)            src/platform/DesktopWindow.cs
│     transparent / topmost / borderless window; reads the usable area; sets the clickable region
├── Pet (Node)                      src/pet/logic/PetController.cs: no drawing at all
│     owns (plain C# objects, not nodes):
│     ├── PetBody                   position, velocity, perimeter coordinate s, rotation, lean/squash springs
│     ├── locomotion states         WallRide / Airborne / Landing / Dragged (later: Dodge)
│     ├── WanderBrain               random timers: jump, turn around, change speed (intents only)
│     └── mode (step 8)             Speed / Heal (orthogonal to the locomotion states)
├── PetView (Node2D)                FrogView : PetView (the base class handles interpolation + clickable region)
├── PetInput (Node)                 src/pet/input/PetInput.cs
│     mouse events → intents: grab, drag, throw, click (jump), double-click (toggle mode), quit
├── FxLayer (Node2D, step 9)        src/pet/fx/FxLayer.cs: sound / heal waves sprayed from the speaker
├── IconPusher (Node)               src/pet/fx/IconPusher.cs: the waves push desktop icons
├── WindowTracker (Node)            src/platform/WindowTracker.cs: other windows as walls
└── PetMenu (Node)                  src/ui/PetMenu.cs: tray icon + the menu (pause icon pushing, hide frog, quit)
```

States and the brain are plain C# objects rather than nodes because they need nothing from the scene
tree; that keeps them light and easy to test on their own later.

The two state machines are orthogonal: locomotion (on a wall / in the air / being dragged…) and mode
(speed / heal) combine freely. A single big state machine would need 5 × 2 = 10 states and would be
hard to extend.

## 2. Logic ↔ presentation contract

This is the most important boundary in the project. The presentation layer (view + fx) learns about
the character **only** through the following two things:

### PetSnapshot (produced by logic every physics frame, read-only)

| Field | Type | Meaning |
|---|---|---|
| Position | Vector2 | usable-area local coordinates |
| Velocity | Vector2 | world velocity |
| Rotation | float | final body rotation (wall alignment + lean / air pose / swinging while held); 0 = standing on the floor |
| Facing | int | +1 = moving towards body-local +X (right), -1 = towards local -X |
| SurfaceNormal | Vector2 | on a wall = the wall's normal; in the air = Vector2.Zero |
| Lean | float | lean towards the direction of travel (already included in Rotation; for art that wants a lean pose) |
| Squash | float | 0 = normal, >0 squashed, <0 stretched (landing compression / rebound) |
| Locomotion | enum | WallRide / Airborne / Landing / Dragged (later: Dodge) |
| Mode | enum | Speed / Heal |
| SpeedRatio | float | 0..1, current speed / mode limit, drives effect intensity |
| Resting | bool | resting in place after being dropped |
| UltCharge | float | 0..1, the ultimate's charge (5d) |
| UltWindUp | float | 0 normally; rises 0..1 during the short warning before the ultimate fires |

### PetEvents (one-off C# events on PetController)

Implemented: `Ticked(snapshot)`, `Jumped(fromNormal)`, `Landed(impactSpeed, normal)`, `Grabbed()`,
`Thrown(velocity)`, `ModeChanged(mode)`, `SkillCast(mode)`, `UltCast(mode)`. Later: `Dodged(dir)`.

### Why this lets the art be swapped

- **Sprite frames**: `SpriteFramesView : PetView` picks the animation from `Locomotion`; `Rotation/Squash`
  are still applied procedurally on top of the sprite, so the art only needs a few loops.
- **Spine**: `SpineView : PetView`, `Locomotion` → animation track, `SpeedRatio` → animation speed / blend weight.
- **Live2D**: not recommended (see the art notes in the roadmap).

## 3. Motion model

### SurfaceWorld: where walls come from (introduced in Phase 1.5)

`src/core/SurfaceWorld.cs` (pure math, unit tested). Motion logic only asks it "what did I hit?":
`FindBlocker` (hitting another surface while riding), `FindContact` (the surface touched while flying),
`CastHorizontal` (aiming a zigzag jump). `WindowTracker` (platform) enumerates windows every 0.1 s and,
when something changed, updates it through `PetController.UpdateObstacles`.

- **Screen**: one rectangle; the character rides its **inside** (normals point inwards)
- **Other windows**: one rectangle each; the character rides their **outside** (normals point outwards).
  Same perimeter code, normals flipped
- Replaceable sources: `ScreenSurfaceSource` (Phase 1), `Win32WindowSource` (Phase 1.5)
- Each surface has a stable id; when a window moves the character moves with it (inherits the window's
  velocity); when a window closes or is minimized the character falls
- Riding into another surface (floor → window side, window top → screen edge) "transfers" onto it; at
  an inner corner it turns away from the old surface (starts climbing)
- Riding under a window (normal pointing down beyond `UndersideFallThreshold`) makes it fall: it never
  hangs upside down under a window
- Occlusion: a window covered ≥35% by higher windows is ignored entirely (coarse, see roadmap 13)

### Zigzag jumps (WanderBrain + PetBody.JumpAcross)

- On a side wall, `CastHorizontal` looks for the wall straight across (screen edge or window side);
  it only jumps if the distance is within `ZigzagDistance`
- `JumpAcross(distance, rise)` solves the trajectory: flight time = max(distance / `WallJumpSpeed`,
  `MinHopTime`), vertical launch speed chosen so the landing point is `rise` above the takeoff point →
  it lands slightly higher on the opposite wall
- A run of 2–6 hops with a `ZigzagDelay` pause between them; ends near the ceiling (`CeilingMargin`);
  followed by a `ZigzagCooldown`
- Triggers: the jump timer fires while on a side wall (`ZigzagStartChance`), or it just arrived on a
  side wall (`ZigzagOnArrivalChance`)
- Clicking the character while it is on a side wall also makes it zigzag towards the opposite wall

### Perimeter parameterization (src/core/PerimeterPath.cs)

The usable-area rectangle → one closed route, addressed by a 1D coordinate `s ∈ [0, P)`, positive
clockwise. Corners are not right angles but quarter circles of radius `CornerRadius`, so speed stays
continuous and rotation smooth through corners.

```
SurfacePoint Sample(float s)   // position, tangent, normal; pure function, testable
float Project(Vector2 point)  // snap to the nearest wall on landing / drag release
```

### On a wall (WallRide)

- State: `s`, `v_s` (signed velocity along the perimeter)
- `v_s` approaches the target speed: `Acceleration` to speed up, `Braking` to slow down / turn around;
  never assigned directly
- Target speed = cruise speed × the brain's multiplier × slope factor (climbing is slower by
  `SlopeSpeedFactor`, going down is faster); 0 while resting
- `lean` = f(v_s, acceleration), smoothed by a spring (wobbles once, then settles)

### In the air (Airborne)

- 2D ballistics: `velocity += gravity * delta`, gravity points down (the bottom of the screen is the "floor")
- Launch velocity = wall normal × jump force (floor `FloorJumpSpeed`, side wall `WallJumpSpeed` plus
  upward `WallJumpLift`) + tangential velocity × `JumpTangentKeep` → it can jump from the left wall to the right wall
- **No flipping** (character trait: no backflips). In the air the body smoothly rights itself
  (`AirAlignRate`) and tilts forward slightly with horizontal speed (`AirTiltPerSpeed`); after landing it
  aligns to the wall along the shortest path
- Only "moving towards an edge and crossing it" counts as contact (the takeoff edge does not) →
  snap (`Project`) → Landing

### Landing

- `squash` is a damped spring: the harder the impact, the larger the initial compression, then it
  overshoots and settles
- Lasts ~0.15–0.25 s, then back to WallRide keeping the tangential speed

### Frame-rate independence

Damping always uses `Smoothing.ExpDecay` (src/core/Smoothing.cs); springs use semi-implicit Euler.

## 4. Input intents (src/pet/input)

| Mouse action | Detection | Intent |
|---|---|---|
| Press on the character | left button down | `GrabStarted` → grabbed immediately (works on a moving character too); the window takes all mouse input |
| Drag | mouse motion | `DragMoved` → the character follows the cursor and swings with horizontal hand speed |
| Quick click | released within 0.25 s and moved < 6 px | `Released(wasClick: true)` → put back where it was and jump (if it was on a wall) |
| Throw / let go | any other release | `Released(false)` → thrown with the smoothed hand speed (capped by `MaxThrowSpeed`); letting go slowly = falls. After landing it rests in place for `RestAfterDrop` (1–2 s; `WanderBrain.BeginRest`, `PetBody.Resting` sets the target speed to 0 and it brakes normally); a click wakes it |
| Switch away | focus lost during a drag | treated as a release, so it never "sticks to the hand" |
| Double-click the character (step 8) | `InputEventMouseButton.DoubleClick` | toggle mode |
| Right-click the character | `InputEventMouseButton` right | `MenuRequested(screenPos)` → the same menu as the tray icon |
| Cursor approaches (step 7) | polling `DisplayServer.MouseGetPosition()` | Dodge (with cooldown) |

"Grab on press" turns a click into "pick up and put down": on a quick click the character is put back
on the wall and then jumps, which looks the same as jumping directly. On a double-click the first click
jumps once; that trade-off is intentional.

## 5. Modes

A mode is just `PetController.Mode` + the `ModeChanged` event, orthogonal to locomotion (no separate
state machine class).

| | Speed (green) | Heal (yellow) |
|---|---|---|
| Target speed | cruise speed ×1 | ×`HealSpeedFactor` (0.55) |
| Effect (`FxLayer`, three waves per `SkillCast`, every 5 s) | narrow, fast green sound-wave arcs from the speaker | wide, slow yellow heal-wave arcs + glow |
| Shoe glow (`FrogView`) | green, longer trail the faster it goes | yellow |
| Switching | `PetBody.ModeSpeedFactor` changes → the existing acceleration/braking smooths it; speaker color changes at once; the next skill uses the new color | same |

- Automatic switching: `WanderBrain.ShouldSwitchMode`, every `ModeSwitchInterval` (15–40 s)
- Manual switching: double-click. After one click the character is "held" for `DoubleClickWindow`
  (0.25 s) waiting for the second, so the second click always lands; only on timeout is it a single
  click → jump
- The skill beat is a logic event, `PetController.SkillCast` (every `SkillInterval`): FxLayer sprays
  the waves and PetView's `OnSkillCast` plays the raise-the-speaker pose, in sync

## 5a. Ultimate charge (src/core/UltMeter.cs)

- `UltMeter` (core, pure, unit tested) fills with **riding time**: only while riding a surface and not
  resting, not while airborne, held or resting. `UltChargeSeconds` (MotionTuning, 300 s) from empty to full
- When full and auto-release is on, it winds up for `UltWindUpSeconds` (1.2 s), then `PetController.UltCast`
  fires and the charge empties. A wind-up pauses while the frog is held or resting and carries on after,
  so being picked up mid-flash delays the ultimate instead of losing it
- With "Auto ultimate" unchecked in the menu (7) a full charge just waits; checking it again releases it
- `FrogView` shows the charge on the speaker's indicator light: dim when empty, brighter with a growing
  halo as it fills, a slow breathing glow when full, a flash that speeds up during the wind-up. The
  "Ultimate light" export group tunes it. The light and halo use the mode accent, so the look stays the
  frog's own
- `UltCast` releases the sound barrier: a full green ring over the whole screen (5b) that pushes every
  icon it reaches (5c)
- `-- --ult-seconds N` fills it in N seconds to try it quickly; `-- --debug-motion` prints `[ult]` lines

## 5b. Effects layer (src/pet/fx/FxLayer.cs)

- Drawn behind the character (before PetView in the scene tree), but `ProcessPriority = 1` makes it use
  this frame's character position
- Fixed-size object pool (12 waves); when full the oldest is reused: no GC while running
- Waves spray from `PetView.MuzzlePosition` along `MuzzleDirection` and follow the speaker (the character
  is faster than the waves and would catch up otherwise). A new view for different art only needs to
  override `MuzzleLocal` to point at its horn
- No afterimages or speed lines (user feedback: too dizzying); motion is conveyed only by the shoe glow
- All sizes are multiples of `BodyRadius`
- **Sound barrier** (on `UltCast`): one full ring, always green (`BarrierColor`) whatever the mode, grows at
  `BarrierSpeed` from the speaker's position at the moment of casting. Unlike the skill waves its origin
  stays put, so the ring reads as a shockwave rather than a spray. Two fainter echo rings follow behind
  the front; it ends once the echoes have left the window (`SoundBarrier.CoverRadius`, core). Tuned in
  the "Sound barrier (ultimate)" export group

## 5c. Pushing desktop icons (src/pet/fx/IconPusher.cs + src/platform/DesktopIcons.cs)

- On every `SkillCast`: read the desktop icons (explorer's SysListView32, positions read through a
  cross-process buffer), keeping only those not covered by a window. Icons inside the speaker's fan are
  pushed along the wave direction (the way the frog faces) when the waves reach them. Hits are tested
  every frame against the real waves from `FxLayer.TryGetWaveFront` (the waves follow the speaker and
  sweep an area), so they match what is on screen. Distance is `PushDistance`, less farther away; green
  speed waves push twice as far (`SpeedPushMultiplier`). Icons **stay in their new position**
- On `UltCast` the same icon read is done once, then every frame each icon the barrier ring touches
  (`SoundBarrier.Reaches`, core) is pushed `UltPushDistance` (360 px) straight away from the ring's origin,
  slower (`UltSlideDuration`) than a skill push, clamped so the whole icon stays on the primary monitor's
  usable area (`SoundBarrier.Shift`). While the ring runs, skill casts do not push, and a skill push
  still sliding an icon gives way to the barrier
- **Shields**: each icon the barrier reaches gets a green shield bubble when it lands (`ShieldLayer`, a
  Node2D IconPusher creates; fades in 0.2 s, out over the last 1 s) and is locked there for
  `ShieldSeconds` (5 s): every `ShieldCheckInterval` (0.1 s) IconPusher reads its position through the
  shell view and, if it was dragged more than `ShieldTolerance` px away, places it back. Skill waves skip
  shielded icons. "Pause icon pushing" also stops the lock. `IconShields` (core, unit tested) keeps the
  timing and the lock rule
- Intermediate slide frames use `LVM_SETITEMPOSITION` (cheap); **the final position must go through the
  shell's `IFolderView::SelectAndPositionItems`** (`src/platform/win32/ShellInterop.cs`): changing only
  the list-view control leaves explorer's own layout unchanged, and the next desktop refresh puts the
  icons back
- Does nothing when "Auto arrange icons" is on (explorer would rearrange them at once); with "Align icons
  to grid" they may snap to the grid
- Every SendMessage has a timeout, so a hung explorer never hangs the pet
- `-- --debug-icons` prints the icons read and every push

## 6. Platform layer (src/platform/DesktopWindow.cs)

- On startup: take the primary monitor's `screen_get_usable_rect()` and cover the usable area
- Every frame: cursor inside the character's clickable region → the window takes mouse input; otherwise
  the window has `WS_EX_TRANSPARENT` (layered) and clicks pass through to the desktop. Godot's
  passthrough polygon is not used because on Windows it clips rendering
- While dragging (`BeginCapture`/`EndCapture`) the whole window takes the mouse, so a fast drag cannot
  slip off the small region and lose the release
- The window never takes focus (`no_focus`), and once a second it restores its rectangle if a fullscreen
  game's resolution switch changed it
- Phase 1 supports the primary monitor only; multiple monitors, resolution changes and taskbar moves come later.
  On a multi-monitor desktop the pet, its walls, the windows it rides and the icons it pushes are all limited
  to the primary monitor's usable area: windows mostly on other monitors are ignored, and icons on other
  monitors are never pushed
- Coordinates: Godot's screen origin is the top-left of all monitors together, Win32's is the primary
  monitor's top-left. `NativeOffset` (the primary monitor's position in Godot coordinates) converts
  between them through `ScreenSpace` (core); `DesktopIcons` and `WindowTracker` convert every Win32
  position they read or write, so the rest of the code only sees Godot coordinates. The Win32 values used
  (DWM frame bounds, icon positions, the icon view's origin read in a per-monitor-DPI scope) are physical
  pixels, which equal Godot's pixels on the primary monitor

## 7. Tray icon and menu (src/ui/PetMenu.cs)

- `StatusIndicator` puts a small frog in the notification area. The icon is drawn pixel by pixel at
  startup (`FrogIcon`, FrogView's palette), so there is no icon file
- One `PopupMenu` serves both the tray icon (either button) and a right-click on the pet: "Pause icon
  pushing", "Hide frog", "Auto ultimate" (on by default, 5a), "Quit". It only reports choices; `Main`
  wires them up
- The menu is the native Windows popup menu (`PreferNativeMenu`): the pet window never takes focus, and a
  native menu tracks the mouse and closes on an outside click without it
- Godot's screen coordinates start at the top-left of all monitors together; the native menu uses
  Windows' coordinates (origin at the primary monitor). `PopupAt` converts, otherwise the menu opens on
  another monitor when there are monitors left of or above the primary one
- Hide freezes the pet in place (PetController, PetView, FxLayer, PetInput disabled: no motion, no skill
  casts, so no pushing) and clears the clickable region so the whole window clicks through.
  IconPusher keeps running so a slide already under way still ends with a real placement. Show resumes
  exactly where it stopped
