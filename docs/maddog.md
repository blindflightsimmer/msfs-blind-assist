# Leonardo Fly the Maddog X 20th (MD-82, MD-83, MD-88) - developer notes

Aircraft code `LSH_MADDOG`, menu "Leonardo Maddog X (MD-82, MD-83, MD-88)". MSFS 2024 Community package
`lsh-maddogx-aircraft`. Everything below was measured live on 2026-12-12 on the MD-82, v2.1.283, unless marked otherwise.
The MD-83 and MD-88 have not been flown with it. Their modules were compared offline with the MD-82's: the same variable names and every command id,
the same engine and system files, the same 85 annunciator messages. The MD-83 adds four auxiliary tank pumps (commands 70003-70006) and two messages;
the pumps answer "not fitted on the MD-82" (`NotFitted`) on the other two. Nothing is read at a fixed address, so each module is located for itself.

Rules in full: [invariants/maddog.md](invariants/maddog.md).

## What the aircraft is

One WASM per variant runs the whole aircraft. Switch positions, lamps and gauges are plain L:vars; the autopilot windows, flight modes,
radios, fuel and weight are exported as `md_ipc_*`; the variant is `L:vc_md_variant` (0 MD-82, 1 MD-83, 2 MD-88). Nothing has a DOM: displays
and tablets are drawn with NanoVG by the module.

## Writing (`MaddogRpn`)

- SET COMMAND: `16777216 <param> * <id> + (>L:maddogEventIDParam,number)`, ids from Leonardo's List of Commands. The parameter is 0-127 only:
  above it the product leaves the signed 32-bit range.
- CLICK: `<mouse flag> <event> + (>L:<group>_event,number)`, what the cockpit model itself sends. LeftPress 536870912, RightPress 2147483648,
  LeftRelease 131072, RightRelease 524288, WheelUp 16384, WheelDown 8192.
- The module consumes one event per frame from each variable, so every write goes through `SendAsync`, one at a time, 90 ms apart, sequence-prefixed.
- Every control is judged by the variable it should move (`MoveAsync`), never by the write.
- Releasing the parking brake rolls the aircraft even at idle: never cycle it in a probe.
- A button gets a release ONLY when it is a hold-to-test button (`Hold`). Parameter 0 is a second press on every other one: the terrain display went on and off again.
- Some commands do not count like their switch: mach trim compensator 1 = normal (reads 0), 2 = override (reads 1), and 0 also reads 0 but lights MACH TRIM INOP.
- Light knobs speed up as well: 1.5 for the first notch, 12 for each one 90 ms behind it, about 2 at 160 ms (`KnobNotches`). The EFIS brightness knobs stop at 75.
- Picks on one control run one at a time, the latest wins (`LatestAsync`): arrowing through a list picks every position on the way.
- The engine start command does the guard as well: 0 guard closed, 1 guard open, 2 switch on.
- The altimeter knobs accelerate: slow notches (about 220 ms apart) move 0.005, quick ones 0.04. `TurnBaroAsync` reads the window back after each burst.
- The takeoff computer's wheels accelerate too: a burst at the knob pace (90 ms) ran the flap wheel from 24 past 15 to 1.3 and on to 20.6 (SP1, 2026-12-21).
  `ComputerWheelAsync` sends ONE notch, waits `ComputerNotchGapMs` (280 ms), reads back, and stops on the value or the closer side of it (120 notches at most).
- The altimeter command (`BAROMETRIC`) rolls the drums over a second or more. `LocalPressureAsync` reads the captain's until two reads agree within 0.002;
  `SettleWindowsAsync` then reads the first officer's and standby up to 6 times 500 ms apart and turns any still more than 0.015 off on its own knob.
  Read straight after the command, a window caught mid-roll failed the First Officer's local-altimeter step (2026-12-21).

`tools/maddog-gen` builds `Resources/maddog_control_map.json` (451 rows). Regenerate, never hand-edit. `tools/MaddogProbe` is the live harness.

## Things that are easy to get wrong

- Altitude selected is not altitude ARMED. Turning the knob disarms it; the armed window is `FmaArmPitch` 5/6.
- The pitch wheel sets whatever pitch mode is flying, so VERT SPD is engaged before a value is turned. `MaddogXDefinition.PitchWheel`: 70122/70128 step the vertical speed, 70123/70129 the speed the nose holds in IAS or MACH (nose up is slower). An IAS step is 1 knot, measured in flight 2026-12-13 (200 to 180, read back each time); the Mach step is unmeasured and walks by read-back.
- In IAS or MACH the autopilot's pitch holds its own speed, not the autothrottle's.
- VNAV does not engage while the thrust rating is takeoff, flex or go-around.
- Flap lever, flap angle, slats and the takeoff flap selector (dial-a-flap) are four readings.
- Dial-a-flap (`MaddogFlaps`, measured on the MD-83 parked without hydraulics, SP1, 2026-12-22): the selector is the numbered simulator event `#69997` with degrees * 100 + 500, 0 to
  stow. The calculator channel carries no more than 127, which left it stowed. Its drum (`L:ped_flap_to_readout1`) reads the angle itself, and 25 when stowed.
  A dialled angle adds a SEVENTH stop to the lever command (70002): stop 2 below 11 degrees, 3 below 15, else 4, and the fixed detents from there on move up one.
  `L:ped_flap_lever1` reads 0 up, 44 slats only, else 44.207 + 1.3932 per degree. Not known: what `FLAPS HANDLE INDEX` reads at a dialled angle.
- Speed bugs turn 2 knots a notch and the wheel turns DOWN for a higher speed.
- Decision height: command 69748/69749 up to 127 ft, then one wheel notch a foot.
- Autoland wants frequency AND course on both receivers. NO AUTOLAND flashes in the ground test.
- Altimeters: read the windows' own digit drums (`HgStrip`). `KOHLSMAN SETTING HG:2` and `:3` are dead on this aircraft.
- The engine starter does not turn with the ignition selector on SYSTEM A (start valve light on, N2 stays at zero; measured twice on build 283). OFF, B,
  BOTH and OVERRIDE do. The same on the MD-83 with SP1 (2026-12-22): 84 s with the start switch on and SYSTEM A, no N2 and no "Right start valve open"; the message came within
  a second of selecting B, went on A and came back on OFF, and the engine then started on B. Leonardo's own procedure allows A, so it is the aircraft's fault: its module (MD-83, SP1) skips the starter
  and the start valve messages of both engines whenever the selector's value is exactly 1, before it looks at power or air, and tests for no other position. Nothing the pilot sets makes A work. The First Officer uses SYSTEM B and the panel says so when a starter is picked on A.
- EGT has no export. The stock figure peaks at 622 and idles at 595 on a normal start on Service Pack 1, above the book's 475 and 480, and higher on a warm engine, so `MaddogStartLaw` uses 680 and 650 plus 2.7 for each degree the engine is above 27 before the fuel.
- EXEC light = a change not yet active. Small print on LEGS is a prediction, not a restriction.
- Center tank pumps: the MD-82 rests OFF at 0 and its commands 69843/69849 work; the MD-83 and MD-88 rest OFF at 1 and only the click spot
  (`overhead:12` aft, `overhead:9` forward) moves them, left 1 to 2, right 2 to 1 (MD-88, SP1, 2026-12-21). `MaddogXDefinition.VariantTarget` sends a pick of
  Off to 1 on those two, and the First Officer counts anything below 1.5 as off.
- Two 1024 x 768 NanoVG contexts are the two tablets. After a panel-state load the lit one can be the OTHER one, so a remembered context that has gone dark
  (4 calls or fewer) is looked for again; holding on to it made every press "the tablet was off" and toggled the real tablet's power (2026-12-21).
- `MaddogMemory` picks the module whose memory holds the annunciator table, not just the `CM1_FMS_event` name: MobiFlight's module holds every L:var name
  written through it.

- A picked list keeps the pick until the move ends (`PickOpen`), then shows what the aircraft reports. The read before a move delivers the OLD position;
  written into the list before the screen reader looked, it read as no change and nothing was spoken (center pumps under NVDA, 2026-12-21).

## CDU

Client data `MaddogX CDU1/CDU2 Data Atrb`, 680 bytes: unit type, lights, 14 x 24 characters from 8, attributes from 344 (`MaddogCduText`). One
`MaddogCduDataManager` per connection. Keys are `CM1_FMS_event` clicks; the Honeywell and Canadian Marconi units put different page keys on some numbers.

## Overhead annunciator

Its messages are not exported. `MaddogMemory` finds the module's message table by its first text and structure (85 messages) and reads the "active" word
of each record, read-only. Not found after an update = no messages, everything else keeps working.

## Tablet

`MaddogEfbBridge` + `MaddogEfbPages`, shown in the shared `FbwEfbForm`.

- READ from the module's NanoVG context (1024 x 768, `NvgContextReader`). Captions are part of page PICTURES (`Resources\EFB\*.png`), only values are text,
  so each page is a table of places. Fonts come from the module's memory and are read again when an unknown glyph appears.
- PRESSED through the tablet canvas's own mouse handlers in the cockpit's Coherent view (`wasm_gauge=SCREEN8`). No real mouse, no camera.
- TYPED with command 70113 and the character code, after clicking the field; a click beside it takes the value.
  Codes 8 and 13 are not backspace and Enter: they type a character.
- Command 70111 (power) is a TOGGLE whatever its parameter. Send it only while the tablet is dark: `IsAwake` = the backmost full-screen fill is a picture.
  Pressed at a bad moment the tablet stays black with its tiles drawn and dead to touch; the same press recovers it.
- The tablet never says which page it shows: the bridge always navigates itself, from home (70112).
- A switch is on while its small picture is drawn over its place; a door or service while its frame is filled.
- SimBrief: `MaddogSimBrief` saves the plan's `mdr` and `mda` files as `ORIGDEST.mdr` and `ORIGDEST_ACARS.txt` in `%LOCALAPPDATA%\Maddog X Files\Routes`.
  https on simbrief.com only. Parsing is tested; the download itself has not been run against a real plan.
- Not covered: Navigraph charts (a separate web view). Not seen live: the technical log (realistic mode only) and the GSX menu's rows.

## Spoken by itself

`MaddogXDefinition.Warnings.cs`: one timer, started by `StartDisplayMonitoring` (MainForm calls it at startup and on a switch to the Maddog; until
2026-12-21 nothing did, so none of this ran), polls the flight modes (two agreeing looks) and the messages; lamps speak as they light. Everything is in
`fma.log`. The first look after a load is silent. A mode said twice in 15 s is then held until the windows have been still for 5 s, when what they settled on is said
(Speed low and Vertical speed swapped every second for half a minute on Daniel's flight). `.Advisories.cs`: the thrust rating as it changes (one lamp lit;
the panel test lights all and says nothing), a landing autobrake with a setting but not armed once the gear is down in the air, the autopilot still in
Rollout below 30 knots on the ground, and why SPD SEL, MACH SEL or VNAV did not take while a takeoff or go-around rating is lit. The speed window's
confirmation adds that the FMS has the speed when the thrust is in an FMS mode or the pitch in VNAV or performance, but never in FMS OVRD (Override speed or limit), where the window's speed holds. Localizer and glideslope alive are in `.Approach.cs`, because the Immersive Audio pack has no sound for them.

## First Officer

Test plan: [maddog-first-officer-test-plan.md](maddog-first-officer-test-plan.md). `FirstOfficer/Maddog`, from Leonardo's normal procedures and expanded checklist. See [first-officer.md](first-officer.md).

Line Up checks that the pitch mode says Takeoff and asks for TO/GA when it does not. On the ground the aircraft rests in Altitude hold, and an autopilot engaged in that mode after takeoff trims nose down until the aircraft descends (MD-83, twice on 2026-12-21). The app's TO/GA (69778) puts pitch and roll in Takeoff within about a second; the pilot's own simulator TO/GA binding did nothing. The First Officer never presses it: what it does to the thrust levers with the autothrottle on is not measured.

## Unmeasured

Flare and glidepath figures in `GetVisualGuidanceProfile` are estimates, except the 9.3 ft height reference on the ground (measured) and the 11 ft wheel offset (read from flight_model.cfg). Autoland modes, flare
and rollout have been read from the module's tables, not seen in flight.

## Typing on the CDU

The aircraft reads `CM1_FMS_event` once a frame, so a release written 60 ms after its press often replaced the press before it was read: "BIKFEGGW" came out as "BKEGW" (reproduced on the first officer's CDU, 2026-12-12). A letter shows 120 to 185 ms after its press. `MaddogCduTyper` therefore holds each key until its letter shows in the scratchpad, presses again when it does not, and names a letter the CDU will not take. With it 17 of 17 entries were right, at about a quarter of a second a letter. Page and line select keys are held for 250 ms. Presses in general are now 130 ms apart (`MaddogRpn.GapAfter`): at 90 ms one in 24 was lost, at 110 none. Knob notches stay at 90 ms, the pace their turning speed was measured at.
