---
paths:
  - "MSFSBlindAssist/Aircraft/MaddogX*.cs"
  - "MSFSBlindAssist/Aircraft/Maddog/**"
  - "MSFSBlindAssist/Forms/Maddog/**"
  - "MSFSBlindAssist/MainForm.Maddog.cs"
  - "MSFSBlindAssist/SimConnect/Maddog/**"
  - "MSFSBlindAssist/Services/MaddogSimBrief.cs"
  - "MSFSBlindAssist/Services/NanoVg/**"
  - "MSFSBlindAssist/FirstOfficer/Maddog/**"
  - "MSFSBlindAssist/Resources/maddog_control_map.json"
  - "tests/MSFSBlindAssist.Tests/**/*Maddog*.cs"
  - "tools/maddog-gen/**"
  - "tools/MaddogProbe/**"
---
# Leonardo Maddog X rules

Loaded when Claude reads matching code. Background: docs/maddog.md. Full text: docs/invariants/maddog.md.

- [MDX-1] Write the Maddog only through `MaddogRpn` + `SendAsync`, one event per variable per frame, 130 ms apart (knob notches 90) and sequence-prefixed; a command parameter is 0-127 only. Judge a control by the variable it moves (`MoveAsync`), never by the write. Full: docs/invariants/maddog.md#mdx-1
- [MDX-2] Give a button a release ONLY when it is a hold-to-test button (`MaddogControl.Hold`): parameter 0 is a second press on every other Maddog button. Full: docs/invariants/maddog.md#mdx-2
- [MDX-3] Never move the Maddog's parking brake, gear lever, fire handles, CSD disconnects, cargo discharge or trim stop switches from the First Officer or a probe: released, the aircraft rolls at idle. Full: docs/invariants/maddog.md#mdx-3
- [MDX-4] The Maddog's ignition selector reads 0 on SYSTEM A and 1 on OFF, and its starter does not turn on OFF: picking a starter there warns. Its EGT limits (`MaddogStartLaw`) are the simulator's measured ones, not the book's. Full: docs/invariants/maddog.md#mdx-4
- [MDX-5] Altitude SELECTED is not altitude ARMED on the Maddog: turning the knob disarms it. Every altitude readout says "armed" or "not armed", and the altitude entry arms it and reads that back. Full: docs/invariants/maddog.md#mdx-5
- [MDX-6] Read the Maddog's altimeters from their own digit drums (`HgStrip`), never `KOHLSMAN SETTING HG:2` or `:3`, which are dead. Its knobs and the takeoff computer's wheels accelerate, so turn them slowly and read back after each burst (`TurnBaroAsync`, `KnobNotches`, `ComputerWheelAsync`). Full: docs/invariants/maddog.md#mdx-6
- [MDX-7] The Maddog tablet never says which page it shows: `MaddogEfbBridge` navigates itself, from home. Command 70111 (power) is a TOGGLE whatever its parameter: send it only while `IsAwake` reads the tablet dark, and wait for `IsReady` before pressing again: it takes seconds to start. Full: docs/invariants/maddog.md#mdx-7
- [MDX-8] Find the Maddog's annunciator messages by structure (`MaddogMemory`), read-only, never at a fixed address: the MD-82, MD-83 and MD-88 are three modules and every update moves them. Full: docs/invariants/maddog.md#mdx-8
- [MDX-9] Move the Maddog's flap lever only through `FlapLeverAsync` and its takeoff selector only through `DialFlapAsync`: a dialled angle adds a lever stop and renumbers the fixed detents above it (`MaddogFlaps`). Never change the selector with the lever past slats only: the flaps would move. Full: docs/invariants/maddog.md#mdx-9
