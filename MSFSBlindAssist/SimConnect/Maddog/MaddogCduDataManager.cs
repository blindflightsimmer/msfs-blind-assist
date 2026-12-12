using System.Runtime.InteropServices;
using Microsoft.FlightSimulator.SimConnect;
using MSFSBlindAssist.Aircraft.Maddog;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.SimConnect.Maddog;

/// <summary>One Maddog CDU area as it arrives: 680 raw bytes (<see cref="MaddogCduText"/>).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1, Size = MaddogCduText.DataSize)]
internal struct MaddogCduRaw
{
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = MaddogCduText.DataSize)]
    public byte[] Bytes;
}

/// <summary>
/// Reads the Maddog X's captain and first officer CDU screens from the client data areas the aircraft publishes
/// (<see cref="MaddogCduText"/>). Lifecycle as the other CDU managers: ONE per SimConnect connection (a second
/// MapClientDataNameToID of the same name is DUPLICATE_ID), reused with its pages forgotten when the aircraft loads again,
/// torn down only when the connection ends; registration resumes after its last good step. Each unit gets an ON_SET +
/// CHANGED subscription PLUS a one-time snapshot on its own request id (the subscription carries only later writes).
/// Ids are namespaced 0x4D58xxxx ('MX').
/// </summary>
internal sealed class MaddogCduDataManager : IDisposable
{
    private enum ClientDataId : uint { Captain = 0x4D584301, FirstOfficer = 0x4D584302 }
    private enum DefineId : uint { Captain = 0x4D584401, FirstOfficer = 0x4D584402 }
    private enum RequestId : uint
    {
        Captain = 0x4D585201, FirstOfficer = 0x4D585202,
        CaptainSnapshot = 0x4D585211, FirstOfficerSnapshot = 0x4D585212,
    }

    private static readonly MaddogCduUnit[] Units = { MaddogCduUnit.Captain, MaddogCduUnit.FirstOfficer };

    /// <summary>Every id this manager issues, for the collision test.</summary>
    internal static IEnumerable<uint> AllIds =>
        Enum.GetValues<ClientDataId>().Select(v => (uint)v)
            .Concat(Enum.GetValues<DefineId>().Select(v => (uint)v))
            .Concat(Enum.GetValues<RequestId>().Select(v => (uint)v));

    private readonly Microsoft.FlightSimulator.SimConnect.SimConnect _simConnect;
    private readonly MaddogCduScreen?[] _screens = new MaddogCduScreen?[3];
    private readonly object _lock = new();
    private int _stepsDone;
    private const int StepCount = 6;

    public MaddogCduDataManager(Microsoft.FlightSimulator.SimConnect.SimConnect simConnect) => _simConnect = simConnect;

    /// <summary>Test seam: no SimConnect handle; only <see cref="Deliver"/>, <see cref="GetScreen"/> and <see cref="Reset"/>.</summary>
#pragma warning disable CS8618
    internal MaddogCduDataManager() { }
#pragma warning restore CS8618

    public bool IsBoundTo(Microsoft.FlightSimulator.SimConnect.SimConnect handle) =>
        handle != null && ReferenceEquals(_simConnect, handle);

    public MaddogCduScreen? GetScreen(MaddogCduUnit unit)
    {
        lock (_lock) return _screens[(int)unit];
    }

    public void Register()
    {
        if (_stepsDone >= StepCount)
            return;
        int marshalled = Marshal.SizeOf<MaddogCduRaw>();
        if (marshalled != MaddogCduText.DataSize)
        {
            Log.Error("MaddogCDU", $"MaddogCduRaw marshals to {marshalled} bytes, expected {MaddogCduText.DataSize}; not registering.");
            return;
        }
        try
        {
            while (_stepsDone < StepCount)
            {
                RunStep(_stepsDone);
                _stepsDone++;
            }
            Log.Info("MaddogCDU", $"CDU client data areas registered ({MaddogCduText.DataSize} bytes x2).");
        }
        catch (Exception ex)
        {
            Log.Error("MaddogCDU", $"Failed to register the CDU client data areas at step {_stepsDone}: {ex.Message}");
        }
    }

    private void RunStep(int step)
    {
        switch (step)
        {
            case 0: _simConnect.MapClientDataNameToID(MaddogCduText.AreaName(1), ClientDataId.Captain); break;
            case 1: _simConnect.MapClientDataNameToID(MaddogCduText.AreaName(2), ClientDataId.FirstOfficer); break;
            case 2: _simConnect.AddToClientDataDefinition(DefineId.Captain, 0, MaddogCduText.DataSize, 0, 0); break;
            case 3: _simConnect.AddToClientDataDefinition(DefineId.FirstOfficer, 0, MaddogCduText.DataSize, 0, 0); break;
            case 4: _simConnect.RegisterStruct<SIMCONNECT_RECV_CLIENT_DATA, MaddogCduRaw>(DefineId.Captain); break;
            case 5: _simConnect.RegisterStruct<SIMCONNECT_RECV_CLIENT_DATA, MaddogCduRaw>(DefineId.FirstOfficer); break;
        }
    }

    /// <summary>Subscribes to both CDUs and reads each once. Re-issuing it replaces the subscription and takes a
    /// fresh snapshot. UI thread only.</summary>
    public void RequestAll()
    {
        if (_stepsDone < StepCount)
            return;
        foreach (var unit in Units)
        {
            bool capt = unit == MaddogCduUnit.Captain;
            var area = capt ? ClientDataId.Captain : ClientDataId.FirstOfficer;
            var define = capt ? DefineId.Captain : DefineId.FirstOfficer;
            Request(unit, area, capt ? RequestId.Captain : RequestId.FirstOfficer, define,
                SIMCONNECT_CLIENT_DATA_PERIOD.ON_SET, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG.CHANGED);
            Request(unit, area, capt ? RequestId.CaptainSnapshot : RequestId.FirstOfficerSnapshot, define,
                SIMCONNECT_CLIENT_DATA_PERIOD.ONCE, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG.DEFAULT);
        }
    }

    private void Request(MaddogCduUnit unit, ClientDataId area, RequestId request, DefineId define,
        SIMCONNECT_CLIENT_DATA_PERIOD period, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG flag)
    {
        try { _simConnect.RequestClientData(area, request, define, period, flag, 0, 0, 0); }
        catch (Exception ex) { Log.Debug("MaddogCDU", $"CDU RequestClientData({unit}, {period}) failed: {ex.Message}"); }
    }

    public static MaddogCduUnit? UnitForRequest(uint requestId) => (RequestId)requestId switch
    {
        RequestId.Captain or RequestId.CaptainSnapshot => MaddogCduUnit.Captain,
        RequestId.FirstOfficer or RequestId.FirstOfficerSnapshot => MaddogCduUnit.FirstOfficer,
        _ => null,
    };

    /// <summary>Handles a client data delivery; true when it was one of ours.</summary>
    public bool HandleClientData(SIMCONNECT_RECV_CLIENT_DATA data)
    {
        var unit = UnitForRequest(data.dwRequestID);
        if (unit == null)
            return false;
        if (data.dwData is { Length: > 0 } && data.dwData[0] is MaddogCduRaw raw && raw.Bytes != null)
            Deliver(unit.Value, raw.Bytes);
        return true;
    }

    internal void Deliver(MaddogCduUnit unit, byte[] bytes)
    {
        try
        {
            var screen = MaddogCduText.Decode(unit, bytes);
            if (screen == null)
                return;
            bool first;
            lock (_lock)
            {
                var previous = _screens[(int)unit];
                first = previous == null;
                if (previous == null || !previous.SameContent(screen))
                    _screens[(int)unit] = screen;
            }
            if (first)
                Log.Info("MaddogCDU", $"CDU {unit} first delivery: blank={screen.IsBlank}, title='{screen.Title}'.");
        }
        catch (Exception ex)
        {
            Log.Debug("MaddogCDU", $"Failed to decode CDU {unit}: {ex.Message}");
        }
    }

    public void Reset()
    {
        lock (_lock) Array.Clear(_screens);
    }

    public void Dispose() => Reset();
}
