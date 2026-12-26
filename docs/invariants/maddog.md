# Leonardo Maddog X — rules in full

Each section is the complete text of one rule. Its one-line form, under the same ID, is in `.claude/rules/maddog.md`, which Claude Code loads when it reads the Maddog's code. Background: [docs/maddog.md](../maddog.md).

## MDX-1

- Write the Maddog only through `MaddogRpn` + `SendAsync`, one event per variable per frame, 130 ms apart (knob notches 90) and sequence-prefixed; a command parameter is 0-127 only. Judge a control by the variable it moves (`MoveAsync`), never by the write.
- The module consumes one event per frame from `L:maddogEventIDParam` and from each `*_event` variable, so two writes in one frame are one write. On the CDU a release sent 60 ms after its press lost letters; `MaddogCduTyper` holds a key until its letter shows. A command is `16777216 * parameter + id`; above 127 the product leaves the signed 32-bit range and the command is lost. Nothing is echoed for a command that did nothing (an unpowered or guarded switch), so `MoveAsync` reads the control back and says when it did not move. The sequence prefix is there because two identical calculator strings in a row are dropped by MobiFlight. Measured live on the MD-82, 2026-12-12. → [maddog.md](../maddog.md)

## MDX-2

- Give a button a release ONLY when it is a hold-to-test button (`MaddogControl.Hold`): parameter 0 is a second press on every other Maddog button.
- The terrain display went on and straight off again until the release was dropped. The hold-to-test buttons (fire loop test, annunciator test and others) are marked in the generated map. → [maddog.md](../maddog.md)

## MDX-3

- Never move the Maddog's parking brake, gear lever, fire handles, CSD disconnects, cargo discharge or trim stop switches from the First Officer or a probe: released, the aircraft rolls at idle.
- Releasing the parking brake rolled the parked aircraft even with the engines at idle. The others cannot be undone in flight (a disconnected CSD stays disconnected, a fire handle shuts the engine down). `MaddogFoTests` pins the list the First Officer never writes. → [maddog.md](../maddog.md)

## MDX-4

- The Maddog's ignition selector reads 0 on SYSTEM A and 1 on OFF, and its starter does not turn on OFF: picking a starter there warns. Its EGT limits (`MaddogStartLaw`) are the simulator's measured ones, not the book's.
- The knob goes SYS A, OFF, SYS B, BOTH, OVRD, values 0 to 4: drawn from the interior model, its pointer and the panel lettering together (2026-12-23). Until then the app had 0 and 1 the wrong way round, so "system A does not start" was really OFF, and the First Officer's OFF left system A on. Measured on builds 283 and 293: at 1 the start valve light comes on and N2 stays at zero; the other four turn. The aircraft exports no EGT, so the stock figure is read: a normal start peaked at 567 and idled at 538, above the book's 475 and 480, and the book's limits aborted a healthy start. Service Pack 1 (MD-83, 2026-12-21) reads hotter: from an engine at 27 degrees the peak was 622 and idle 595, and from 41.5 degrees (28 outside) both engines peaked near 661 and idled at 632, so the first fixed limit of 625 cut off three healthy starts. `MaddogStartLaw` uses 680 and 650, plus 2.7 for each degree the engine is above 27 just before the fuel, up to 60. → [maddog.md](../maddog.md)

## MDX-5

- Altitude SELECTED is not altitude ARMED on the Maddog: turning the knob disarms it. Every altitude readout says "armed" or "not armed", and the altitude entry arms it and reads that back.
- Only an armed altitude is captured. The armed window is the flight mode annunciator's own (`FmaArmPitch` 5 or 6). In the same way VERT SPD is engaged before a value is turned, because the wheel sets whatever pitch mode is flying, and in IAS or MACH the autopilot holds its own speed, not the autothrottle's. → [maddog.md](../maddog.md)

## MDX-6

- Read the Maddog's altimeters from their own digit drums (`HgStrip`), never `KOHLSMAN SETTING HG:2` or `:3`, which are dead. Its knobs and the takeoff computer's wheels accelerate, so turn them slowly and read back after each burst (`TurnBaroAsync`, `KnobNotches`, `ComputerWheelAsync`).
- Slow altimeter notches (about 220 ms apart) move 0.005 inches, quick ones 0.04. Light knobs: 1.5 for the first notch, 12 for each one 90 ms behind it, about 2 at 160 ms; the EFIS brightness knobs stop at 75. Picks on one control run one at a time and the latest wins (`LatestAsync`), because arrowing through a list picks every position on the way. The takeoff computer's wheels go one notch per 280 ms with a read-back after each: a burst at 90 ms ran the flap wheel from 24 past 15 to 1.3 (2026-12-21). → [maddog.md](../maddog.md)

## MDX-7

- The Maddog tablet never says which page it shows: `MaddogEfbBridge` navigates itself, from home. Command 70111 (power) is a TOGGLE whatever its parameter: send it only while `IsAwake` reads the tablet dark, and wait for `IsReady` before pressing again: it takes seconds to start.
- While it starts, the lit tablet draws ONE picture for about 2.5 s, as many calls as the dark tablet's black rectangle, so `TabletRank` puts a lit tablet first and the number of calls second. Judged by calls alone after 2 s, the dark tablet was read and each new press switched the lit one off again (MD-83, 2026-12-26: five failures in a row, across a simulator restart).
- The tablet is read from the module's NanoVG context (`NvgContextReader`, read-only). Captions are part of page pictures, only values are text, so each page is a table of places (`MaddogEfbPages`). It is pressed through the tablet canvas's own mouse handlers in the Coherent view, and typed into with command 70113. Pressed at a bad moment the tablet stays black with its tiles drawn and dead to touch; the same press recovers it. → [maddog.md](../maddog.md)

## MDX-8

- Find the Maddog's annunciator messages by structure (`MaddogMemory`), read-only, never at a fixed address: the MD-82, MD-83 and MD-88 are three modules and every update moves them.
- The messages are not exported. The table is found by its first text and its record shape (85 messages; 87 on the MD-83). Not found after an update means no messages are spoken; everything else keeps working. `NvgContextReader` finds the simulator's drawing contexts the same way. → [maddog.md](../maddog.md)

## MDX-9

- Move the Maddog's flap lever only through `FlapLeverAsync` and its takeoff selector only through `DialFlapAsync`: a dialled angle adds a lever stop and renumbers the fixed detents above it (`MaddogFlaps`). Never change the selector with the lever past slats only: the flaps would move.
- The lever command (70002) takes stop numbers. Stowed: 0 up, 1 slats only, 2 to 5 for 11, 15, 28 and 40. With an angle dialled there are seven stops, the dialled one at 2 (below 11 degrees), 3 (below 15) or 4, so stop 5 is then 28, not 40. The selector is the one Maddog control written as a numbered simulator event (`#69997`, degrees * 100 + 500, 0 to stow) instead of through `MaddogRpn`: its value does not fit the 127 of the calculator channel, and until 2026-12-22 the app's writes left it stowed while the read-back claimed the angle. `SendEvent` belongs on the UI thread (SIM-20). Where the lever stands is read from its own animation, because the simulator's flap index has no known value for a dialled angle; the First Officer counts such a lever as 11 up to that angle and as 15 above it (`MaddogFlaps.Position`), so flaps 5 never pass for flaps up. Read from the module and measured on the MD-83, SP1, parked without hydraulic pressure. → [maddog.md](../maddog.md)
