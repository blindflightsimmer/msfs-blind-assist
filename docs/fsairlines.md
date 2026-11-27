# FS Airlines support

BA's support for the FSAirlines client (v2.6.2) and the fsairlines.net website. Off by default: Settings → FS Airlines → "Enable FS Airlines support". Code: `MSFSBlindAssist/Services/FsAirlines/`, `Forms/FsAirlinesForm.cs`, `Forms/Settings/FsAirlinesPanel.cs`, `MainForm.FsAirlines.cs`, `SimConnect/SimConnectManager.FsAirlines.cs`. Tests: `tests/MSFSBlindAssist.Tests/FsAirlinesTests.cs`.

## What it does

- **Spoken events** (`FsaLogWatcher` + `FsaLogParser`). These come from the client's live debug log, `%APPDATA%\FSAirlines\fsairlines_debug.v<ver>.<date>.txt`:
  - flight started
  - each phase (`Upload Tracker Data! (<phase>)`)
  - touchdown rate: the AVERAGE of `Touchdown VS: a b c`, which is what the report uses (`VS = ...`)
  - report uploaded or failed
  - penalties (`Penalty - <id>`)
  - aborts (sim rate exceeded too often, lost simulator, overweight, fuel mismatch)
  - in-flight refuelling
  - server trouble

  Spoken through `AnnounceWithQueue`, never interrupting. Attaching starts at the END of the log.
- **Penalty guard** (`FsaPenaltyGuard`, pure). It runs on its own 1 Hz frame, definition and request 395. It has its own frame because base variables are not shared by every aircraft definition. It warns before these client penalties:
  - taxi above 25 kt for a minute: warned at 15 s and 45 s; a roll of 45 kt or more resets it
  - 250 kt below 10,000 ft: a heavy jet (maximum weight 136 t or more) gets 300 kt for its first 30 minutes
  - low altitude: below 500 ft AGL more than 5 nm from both airports; needs the booked flight's airports
  - sim rate above the route's limit
  - fuel rising during the flight
  - parking brake not set after landing

  The rules are from the developer's forum post (t=9618) and the penalty identifiers in FSAirlines.exe.
- **Client window** (`FsaClientWindow`, `FsaOcr`, `FsaPageBuilder`).
  - The client is a 600x380 MFC window: real Win32 controls, every label and value PAINTED.
  - Controls are driven by window messages: BM_CLICK, WM_SETTEXT plus EN_CHANGE/EN_KILLFOCUS, and CB_SETCURSEL plus CBN_SELCHANGE. No focus change, no injection.
  - Painted text is read with Windows.Media.Ocr. It runs in ONE long-lived Windows PowerShell 5.1 helper, because BA's TFM has no WinRT projection.
  - Body text is read grey-level at 3x; the title bar is inverted and binarised; the client's own controls are blanked out first.
  - Titles and labels are snapped to the client's known wording.
  - On the Flying page every figure BA can know comes from the SIM, never OCR. Its small grey font was misread ("Distance 20.8" for 260.8).
  - Dynamic Annotation (`IAccPropServices`) gives the client's own controls proper names and roles.
- **Website** (`FsaApiClient`): the official XML-Interface v2 in JSON mode.
  - A key works ONLY for the airline that created it (measured).
  - `pilotLogin` (POST) gives the token that booking, cancelling, transfers and bookable routes or aircraft need.
  - BA defaults to BVI virtual (47011) and its developer key (`FsaDefaults`); the owner chose to ship it, since reads need no pilot sign-in and the key can be revoked.
  - The password is stored DPAPI-protected (`FsaSecret`).

## Client facts (v2.6.2, measured 2026-11-27)

- The Confirm Flight "Change" buttons OFFLOAD the passengers or cargo to fit the MTOW. They are not dialogs, and nothing undoes them but Back then Fly!. BA names them "Offload ..." and confirms first.
- Fly! on Confirm Flight appears only once the weights fit.
- The Flying page shows debug values in two columns, plus a live "Penalties/Events:" list; BA scans it every 15 s during a flight.
- With fueling method "Read Only", Fly! goes straight to Confirm Flight.
- Control ids: Login 3, Home 4, Options 5, Flight Information 6, Fly! 8, End flight 9, Next 10, Save changes 11, Divert! 14, Fuel Up! 15, Load Initial Fuel! 16, Back 17/18, Show/Upload/Delete Report 21/22/23, Change 24/25/26, High Speed Approved 28, +/- 29/30, Continue/Delete Flight 31/33, Confirm Divert 34.
- Option check boxes 201-210 and combos 301-303; edits 101-117 (101/102 login, 103-113 the eleven FSX tank slots, 116 comment).

## Not done / unverified

- The fuel pages for fueling methods Simple and Standard, the report page and the divert page have not been captured yet. Their edit boxes are named from the line they sit on.
- Whether the debug log carries `Penalty - ...` lines is unconfirmed: none of 35 sessions had one. The Flying-page scan covers penalties either way.
- `days` digits are assumed ISO (1 = Monday).

## Website-only features (read with the pilot's sign-in; `FsaWebsite`)

- **Briefing** (My flight): `status=book_flight` shows the booked or in-progress flight's briefing. `FsaBriefingParser` reads its `<h4>` sections and table rows, and takes FS Airlines' own SimBrief dispatch link. With no flight, that page is the route list instead.
- **Aircraft types**: `status=db_ac_types` lists about 1,100 types; its cells are unclosed, so the parser splits on `<td`. It is cached for a week in `%APPDATA%\MSFSBlindAssist\fsairlines_types.json`. `acdb_id` gives the exact variant ("A350-900ULR"; 747-400 vs 400F vs 400ERF).
- **Type specs**: `status=aircraft_info_n&id=<acdb>`. The website writes thousands with a full stop; BA converts them (`FsaTypeParser.Figures`).
- **Charters** (`status=book_charter`), a wizard:
  - Step 1 is a radio `ac` per aircraft at the pilot's airport, then `aircraft=Continue`.
  - Step 2 is a POST of `arr`, `limit_pax_ch=on` (no passenger limit) or `limit_pax=N`, the same for cargo, hidden `ac`, and `route=Submit`.
  - MEASURED 2026-11-27 with a live charter (EIDW-EGKK, G-ADSV, booked through BA's own code): step 2 answers a short "Flight booked / continue" page, which BA reads as booked. A briefing also means booked. Another form is a confirmation, submitted only on the pilot's Yes. Step 2 again (a visible `arr` text box) or any other page gives the page's own message. Since the pilot's own charters through BA worked, the old "Book a charter on the website" browser button is gone.
  - The Book tab loads the step-1 aircraft list with the tab. `FsaCharterPick` chooses the starting row: the aircraft asked for from Fleet, then the one already selected before a refresh, then the first of the simulator's ICAO type, else NO row. Never default to row 0: a refresh that jumped to row 0 booked a pilot flying an A350-900 onto the A320-200 listed above it. The confirmation names the type as well as the registration.
- **Packages**:
  - The summary by destination comes from the API (`getAirportPackageSummary`: data.arr is an object keyed by ICAO, with counts per size bucket).
  - Pay, priority and loading are the website's Packages page (`status=va_packages`). Its `action` select is `a_<aircraft id>` per aircraft at the airport ("Available: N kg (Max: M kg)"). Its rows are `packages[]` tick boxes with unclosed cells (tick box, destination, size, priority, pay, date). Its search is a POST of to_ap / to_dist / size_min / size_max / search.
  - Loading is a POST of action + packages[]... + load_packages=Load Selected. The result is verified through the API (`getAircraftPackages`), never trusted from the page.
  - `FsaPackagePicker`: priority first, then pay, within the free payload and the aircraft's largest package.
  - Packages are NOT loaded automatically by booking (measured: 13,000 kg was waiting at EIDW for EGKK and the booked charter carried none).
- **Ready check** (`FsaReadyCheck`): runs before BA's Fly! press.
  - It checks: booked type against the sim's ATC model ICAO; more than 3 nm from departure; fuel below the briefing's estimate; zero fuel weight off by more than max(1,500 kg, 5%); over the type's MTOW (the client aborts overweight flights).
  - Silent when it matches, or when there is nothing to compare.
- **Career**: `getPilotData` plus `getRankList`. The profile's `rating` is the SUM of flight ratings (86,950 over 873 flights = 99.6, matching the reports), so BA shows rating / flights.
- **Divert helper**: on the client's divert page (Confirm Divert, id 34), the nearest airports from the nav database (`GetNearbyAirportICAOs`, 150 nm) go into the page's edit box.
- **Releasing packages**: the same Packages form with action=release and the packages ticked. Each loaded package shows a Release Value (0 v$ straight after loading) and the pilot who loaded it. BA offers to release the pilot's OWN packages on the booked aircraft before Cancel (Yes / No / Cancel) and from My flight's 'Unload my packages'. Measured live 2026-11-27: book, load 2, release (API confirms 0 on board), cancel (fine 0).
