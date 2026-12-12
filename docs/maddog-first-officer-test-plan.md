# Leonardo Maddog X First Officer - in-sim test plan

Aircraft: **Leonardo Fly the Maddog X 20th** (MSFS 2024), MD-82, MD-83 or MD-88. In MSFSBA choose **Leonardo Maddog X** from the Aircraft menu.
Code: `FirstOfficer/Maddog/`, `Aircraft/MaddogXDefinition.FirstOfficer.cs`. Background: [first-officer.md](first-officer.md), [maddog.md](maddog.md).

## Done on 2026-12-12 (MD-82, v2.1.283, parked at EGLL)

Every ground flow ran through the real flow runner against the live aircraft, from cold and dark and back: Power Up, Cockpit Preparation, Before
Start, Engine Start, After Start, Taxi, Before Takeoff, Line Up, After Landing, Parking, Secure. Both engines started (fuel on at 24 percent N2,
starter off at 40, stable at 57). The parking brake stayed set throughout, so nothing was done rolling.

## Still to do

1. **In the air**: After Takeoff, Climb, Cruise, Descent, Approach, Landing, Go Around. On the ground they only prove that they refuse to run.
2. **Takeoff**: V1, Rotate, V2 from the FMS takeoff page; gear up (the Captain's) is read, not moved.
3. **Flaps** in flight: the lever refuses a speed above the detent's limit.
4. **Landing**: localizer and glideslope alive, autoland modes, flare and rollout call-outs, ground spoilers, After Landing on the taxiway.
5. **MD-83**: Before Start and Parking must switch the auxiliary tank pumps when the center tank has fuel; on the MD-82 and MD-88 those steps are skipped.
6. **MD-88**: one full ground cycle.
7. A start on ground air or crossbleed.

Report every "Skipping", every "Timed out waiting for" and every switch that reads one thing and shows another.
Logs: `%APPDATA%\MSFSBlindAssist\logs`, `debug.log` (category `FO` and `maddog`) and `fma.log`.
