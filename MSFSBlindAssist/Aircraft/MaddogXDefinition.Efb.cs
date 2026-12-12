using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Services;
using MSFSBlindAssist.SimConnect;
using MSFSBlindAssist.SimConnect.Maddog;

namespace MSFSBlindAssist.Aircraft;

/// <summary>The tablet window (Shift+T): the shared accessible EFB window over <see cref="MaddogEfbBridge"/>.</summary>
public sealed partial class MaddogXDefinition
{
    private MaddogEfbBridge? _efbBridge;

    private void ShowEfb(SimConnectManager sim, ScreenReaderAnnouncer announcer)
    {
        ShowTrackedWindow(() =>
        {
            _efbBridge?.Dispose();
            var bridge = _efbBridge = new MaddogEfbBridge
            {
                Send = rpns => SendAsync(sim, rpns),
                FetchSimBrief = MaddogSimBrief.FetchAsync,
                UseSpeeds = (calls, bugs) => UseEfbSpeedsAsync(sim, calls, bugs),
            };
            var f = new Forms.FBWA380.FbwEfbForm(bridge, announcer, "Maddog EFB", "EFB", "EFB");
            f.VisibleChanged += (_, _) => bridge.SetActive(!f.IsDisposed && f.Visible);
            f.Disposed += (_, _) => { bridge.Dispose(); if (ReferenceEquals(_efbBridge, bridge)) _efbBridge = null; };
            return f;
        }, f => { _efbBridge?.SetActive(true); f.ShowForm(); });
    }

    private async Task<string> UseEfbSpeedsAsync(SimConnectManager sim, double[] calls, double[] bugs)
    {
        if (calls.Length == 3) SetTakeoffSpeeds(calls[0], calls[1], calls[2]);
        var set = new List<string>();
        for (int i = 0; i < bugs.Length; i++)
            if (bugs[i] > 0) set.Add(await SetBugAsync(sim, i, bugs[i]) is double got ? $"{got:0}" : "not reported");
        return (calls.Length == 3 ? $"Takeoff call-outs V1 {calls[0]:0}, VR {calls[1]:0}, V2 {calls[2]:0}. " : "") + $"Speed bugs {string.Join(", ", set)}.";
    }
}
