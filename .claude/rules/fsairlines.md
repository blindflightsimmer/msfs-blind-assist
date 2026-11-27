---
paths:
  - "MSFSBlindAssist/Services/FsAirlines/**"
  - "MSFSBlindAssist/Forms/FsAirlinesForm*.cs"
  - "MSFSBlindAssist/Forms/Settings/FsAirlinesPanel.cs"
  - "MSFSBlindAssist/MainForm.FsAirlines.cs"
  - "MSFSBlindAssist/SimConnect/SimConnectManager.FsAirlines.cs"
  - "tests/MSFSBlindAssist.Tests/FsAirlinesTests.cs"
---
# FS Airlines rules

Loaded when Claude reads matching code. Background: docs/fsairlines.md. Full text of each rule: docs/invariants/fsairlines.md.

- [FSA-1] Never patch, inject into or replay the FSAirlines client, and never send its uploads ourselves: it runs an anti-cheat checker and confirmed cheat flights lose their revenue. BA only reads its window and log and works its own controls (`FsaClientWindow`). Full: docs/invariants/fsairlines.md#fsa-1
- [FSA-2] Every message to the client is POSTED (presses) or sent with a timeout (reads), and all window work runs off the UI thread: a press that opened the client's own message box once froze both programs on Exit. Full: docs/invariants/fsairlines.md#fsa-2
- [FSA-3] The Flying page's figures come from the simulator (`WithSimFigures`), never from OCR: Windows OCR misreads that small grey font ("Distance 20.8" for 260.8), and a wrong number is worse than none. A figure BA cannot know is marked as read from the screen. Full: docs/invariants/fsairlines.md#fsa-3
- [FSA-4] The Confirm Flight "Change" buttons OFFLOAD passengers or cargo to fit the maximum take-off weight, and only Back then Fly! undoes it: they keep their "Offload ..." names and their confirmation (`FsaPageBuilder`). Full: docs/invariants/fsairlines.md#fsa-4
- [FSA-5] What FS Airlines support says on its own is queued, never interrupting; only the result of the pilot's own key or button may interrupt. Taxi and landing guidance outrank it. Full: docs/invariants/fsairlines.md#fsa-5
- [FSA-6] FS Airlines support is OFF by default: no process scan, log read or sim request until the pilot turns it on in Settings. Full: docs/invariants/fsairlines.md#fsa-6
- [FSA-7] An FS Airlines API key works only for the airline that made it. Never log the key or the password; the password is stored only DPAPI-protected (`FsaSecret`). Full: docs/invariants/fsairlines.md#fsa-7
- [FSA-8] Website pages are read by their own column headings (`FsaPackageParser`), and a package load or release is confirmed through the API, never trusted from the page's answer. Full: docs/invariants/fsairlines.md#fsa-8
- [FSA-9] The ready check before Fly! is silent when everything matches or nothing can be compared (`FsaReadyCheck`): a box the pilot sees on every flight teaches them to press OK without reading it. Full: docs/invariants/fsairlines.md#fsa-9
