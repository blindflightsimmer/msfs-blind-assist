# FS Airlines — rules in full

Each section is the complete text of one rule. Its one-line form, under the same ID, is in `.claude/rules/fsairlines.md`, which Claude Code loads when it reads matching code. Background: [fsairlines.md](../fsairlines.md).

## FSA-1

Never patch, inject into or replay the FSAirlines client (`FSAirlines.exe`, a native MFC program), and never send its uploads ourselves. The client runs an anti-cheat checker (`CCheatDetector` in its own log: fuel, position, surface) and FS Airlines takes the revenue away from confirmed cheat flights, so anything that could look like tampering puts the pilot's account at risk. BA only reads the client's window (window messages, a `PrintWindow` capture read with Windows OCR) and its debug log, and works the client's own controls with the same messages a mouse click or a keystroke would send. Accessibility labels are corrected through Windows' documented Dynamic Annotation (`IAccPropServices`), which leaves the program untouched.

## FSA-2

Every message to the client is either POSTED or sent with a timeout. Presses (`BM_CLICK`, the change notifications of an edit box or a dropdown) are posted, so BA never waits for the client's handler. Reads (`WM_GETTEXT`, `BM_GETCHECK`, the dropdown's items) use `SendMessageTimeout` with a 250 ms limit and `SMTO_ABORTIFHUNG`. Finding the client, listing its controls, capturing it and reading it all run on worker threads; only the results come back to the UI thread.

Measured 2026-11-27: pressing Exit through a plain `SendMessage(BM_CLICK)` made the client open its own "Abort flight?" box from inside the handler. BA's UI thread waited for the handler, the handler waited for someone to answer the box, and both programs stopped responding. The client's message boxes are now found (a visible `#32770` window of its process), spoken once, and answered from BA's Client tab.

## FSA-3

The Flying page lays its debug values out in a small grey font that Windows OCR misreads even after the contrast step: "Distance 20.8" for 260.8, "87400" for 67400, a lost minus sign (captures of 2026-11-27). Every figure BA can know is therefore taken from the simulator (`FsAirlinesService.WithSimFigures`, fed by the guard's 1 Hz frame): speeds, altitudes, fuel, weight, gear, parking brake and sim rate, and distance and bearing are worked out to the destination the page names. A figure BA cannot know (the client's landing weight) stays as read and is marked "read from the screen, may be misread". The larger bold figures of Confirm Flight read exactly and are shown as read.

## FSA-4

On Confirm Flight, the "Change" buttons beside Passengers and Cargo are not dialogs: they OFFLOAD the passengers or the cargo to fit the maximum take-off weight (measured 2026-11-27: on an aircraft 40,912 kg over, passengers went from 161 to 0 and cargo from 3,238 kg to 0, and a second press did not restore them). Only Back, then Fly! again, reloads the booking. BA names them "Offload passengers to fit maximum take-off weight" and "Offload cargo to fit maximum take-off weight" and asks before pressing them (`FsaPageBuilder.Present`).

## FSA-5

Events from the client's log, penalty warnings, client message boxes and the report after landing are spoken through the announcer's queue, never interrupting: taxi guidance, landing guidance and every safety callout outrank them. Only the result of something the pilot just pressed (a hotkey, a button in the FS Airlines window) is spoken at once.

## FSA-6

FS Airlines support is OFF by default (`UserSettings.FsAirlinesEnabled`, owner ruling 2026-11-27). Until the pilot turns it on in Settings, BA does not look for the client's process, read its log, request the guard's sim frame or call FS Airlines. The service's timer keeps ticking but returns at once.

## FSA-7

An FS Airlines API key works only for the airline that created it (measured: BVI virtual's key against another airline's `va_id` answers "INVALID API KEY"). BA ships with BVI virtual (47011) and its developer key (`FsaDefaults`) by the airline owner's decision: the key alone only reads the airline's data, booking or moving a pilot also needs the pilot's own sign-in, and the key can be revoked on the website at any time and replaced in Settings without a new build. Never write the key or the pilot's password to a log. The password is stored only DPAPI-protected for the current Windows user (`FsaSecret`).

## FSA-8

The website's crew-centre pages leave their table cells unclosed (`<td>A<td>B`), add columns from table to table (an aircraft's loaded packages add Distance, Release Value and Pilot), and are read by each table's OWN header row (`FsaPackageParser`): reading by position mixed loaded packages into the available ones and shifted their figures. A package load or release is a form post whose answer is a whole page, not a verdict, so BA asks the API what the aircraft carries afterwards (`FsaApiClient.GetAircraftPackagesAsync`) and reports that. A charter is booked when the wizard answers "Flight booked" or a briefing; anything else is shown to the pilot.

## FSA-9

The ready check before Fly! (`FsaReadyCheck`, from the booking, the website's briefing, the type's maximum take-off weight and the simulator) says nothing when everything matches, and nothing when there is nothing to compare (no sign-in, no booking, no sim frame). Only a real mismatch raises its box, with OK to press Fly! anyway. A box shown on every flight trains the pilot to dismiss it unread, which defeats it.
