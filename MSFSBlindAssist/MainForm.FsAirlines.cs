using MSFSBlindAssist.Forms;
using MSFSBlindAssist.Services.FsAirlines;

namespace MSFSBlindAssist;

/// <summary>FS Airlines support (Services/FsAirlines): the background service, the window and the status hotkey.</summary>
public partial class MainForm
{
    private FsAirlinesService? fsAirlinesService;
    private FsAirlinesForm? fsAirlinesForm;

    private void InitFsAirlines()
    {
        fsAirlinesService = new FsAirlinesService(announcer, simConnectManager, () => airportDataProvider);
        fsAirlinesService.Start();
        // a started FS Airlines flight sets BA's destination runway itself (unless it is already at that airport)
        fsAirlinesService.FlightDestinationKnown += icao =>
        {
            if (!string.Equals(_rolloutCueDestination?.Icao, icao, StringComparison.OrdinalIgnoreCase))
                _ = SetFsAirlinesDestinationAsync(icao, automatic: true);
        };

        // File menu, beside the First Officer: the window is reachable without the output-mode chord.
        var item = new ToolStripMenuItem("FS &Airlines…")
        {
            AccessibleName = "FS Airlines",
            AccessibleDescription = "Open the FS Airlines window: the client's pages, your booked flight, booking, fleet and reports",
        };
        item.Click += (_, _) => ShowFsAirlinesWindow();
        int at = fileMenuItem.DropDownItems.IndexOf(firstOfficerMenuItem);
        fileMenuItem.DropDownItems.Insert(at >= 0 ? at + 1 : fileMenuItem.DropDownItems.Count, item);
    }

    /// <summary>Output key, then Ctrl+Shift+A. Works without the simulator (the website tabs need none).</summary>
    private void ShowFsAirlinesWindow()
    {
        if (fsAirlinesService == null) return;
        if (!FsAirlinesService.Enabled)
        {
            announcer.AnnounceImmediate("FS Airlines support is off. Turn it on in Settings, FS Airlines tab.");
            return;
        }
        if (fsAirlinesForm is { IsDisposed: false })
        {
            fsAirlinesForm.Activate();
            fsAirlinesForm.BringToFront();
            return;
        }
        fsAirlinesForm = new FsAirlinesForm(fsAirlinesService, announcer, icao => _ = SetFsAirlinesDestinationAsync(icao));
        fsAirlinesForm.FormClosed += (_, _) => fsAirlinesForm = null;
        fsAirlinesForm.Show();
        fsAirlinesForm.Activate();
    }

    /// <summary>BA's destination runway from the FS Airlines destination, chosen from its METAR wind — no dialog.</summary>
    /// <param name="automatic">Set by a flight starting (no key pressed): everything it says is queued, never
    /// interrupting taxi or landing guidance (FSA-5). The button's result may interrupt.</param>
    private async Task SetFsAirlinesDestinationAsync(string icao, bool automatic = false)
    {
        if (fsAirlinesService == null) return;
        void Say(string text) { if (automatic) announcer.AnnounceWithQueue(text); else announcer.AnnounceImmediate(text); }
        if (airportDataProvider == null || !airportDataProvider.DatabaseExists)
        {
            Say("Airport database not found, so the destination runway was not set.");
            return;
        }
        var pick = await fsAirlinesService.PickDestinationRunwayAsync(icao);
        if (pick is not { } p)
        {
            Say($"{icao} is not in your navigation database, so the destination runway was not set.");
            return;
        }
        ApplyDestinationRunway(p.runway, p.airport, manualLandingAssist: false, note: p.reason, queued: automatic);
    }

    /// <summary>Output key, then Alt+A: one sentence — client state, the booked flight, the flight's phase.</summary>
    private async Task AnnounceFsAirlinesStatusAsync()
    {
        if (fsAirlinesService == null) return;
        if (!FsAirlinesService.Enabled)
        {
            announcer.AnnounceImmediate("FS Airlines support is off. Turn it on in Settings, FS Airlines tab.");
            return;
        }
        var parts = new List<string>
        {
            fsAirlinesService.ClientRunning ? "FS Airlines client running" : "FS Airlines client not running",
        };
        if (fsAirlinesService.ClientRunning)
        {
            var page = await fsAirlinesService.ReadPageAsync(3000);
            if (page != null && page.Title.Length > 0) parts.Add($"page {page.Title}");
            if (page?.Title == "Flying")
            {
                string? state = page.Lines.FirstOrDefault(l => l.Label == "Flight State")?.Text;
                if (state != null) parts.Add(state);
                if (page.PenaltyLines.Count > 0) parts.Add("penalties: " + string.Join(", ", page.PenaltyLines));
            }
        }
        if (fsAirlinesService.HasLogin)
        {
            var booked = fsAirlinesService.Booked != null
                ? new FsaResult<FsaBookedFlight>("SUCCESS", fsAirlinesService.Booked)
                : await fsAirlinesService.LoadBookedFlightAsync();
            parts.Add(booked.Ok && booked.Data is { } b ? $"booked {b.Number}, {b.Dep} to {b.Arr}" : booked.Explain().ToLowerInvariant());
        }
        announcer.AnnounceImmediate(string.Join(". ", parts) + ".");
    }
}
