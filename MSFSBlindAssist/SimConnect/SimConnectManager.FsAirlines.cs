using System.Runtime.InteropServices;
using Microsoft.FlightSimulator.SimConnect;
using static Microsoft.FlightSimulator.SimConnect.SimConnect;
using MSFSBlindAssist.Utils.Logging;

namespace MSFSBlindAssist.SimConnect;

/// <summary>
/// The FS Airlines penalty guard's own 1 Hz frame (<c>DEF_FSA_GUARD</c> / <c>REQUEST_FSA_GUARD</c>, 395 in both enums). Its own definition because the base variables are not shared by
/// every aircraft definition, and the guard must work in all of them. Started only while FS Airlines support is on
/// and the client is running.
/// </summary>
public partial class SimConnectManager
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
    public struct FsaGuardData
    {
        public double OnGround;
        public double GroundSpeedKts;
        public double IasKts;
        public double IndicatedAltitudeFt;
        public double AglFt;
        public double ParkingBrake;
        public double SimRate;
        public double Latitude;
        public double Longitude;
        public double FuelLbs;
        public double MaxGrossWeightLbs;
        public double TotalWeightLbs;
        public double GearHandle;
        public double PressureAltitudeFt;
    }

    public event EventHandler<FsaGuardData>? FsaGuardDataReceived;

    private void RegisterFsaGuardDefinition(Microsoft.FlightSimulator.SimConnect.SimConnect sc)
    {
        var def = DATA_DEFINITIONS.DEF_FSA_GUARD;
        (string name, string units)[] fields =
        {
            ("SIM ON GROUND", "Bool"), ("GROUND VELOCITY", "knots"), ("AIRSPEED INDICATED", "knots"),
            ("INDICATED ALTITUDE", "feet"), ("PLANE ALT ABOVE GROUND", "feet"), ("BRAKE PARKING POSITION", "Bool"),
            ("SIMULATION RATE", "number"), ("PLANE LATITUDE", "degrees"), ("PLANE LONGITUDE", "degrees"),
            ("FUEL TOTAL QUANTITY WEIGHT", "pounds"), ("MAX GROSS WEIGHT", "pounds"),
            ("TOTAL WEIGHT", "pounds"), ("GEAR HANDLE POSITION", "Bool"), ("PRESSURE ALTITUDE", "feet"),
        };
        for (int i = 0; i < fields.Length; i++)
            sc.AddToDataDefinition(def, fields[i].name, fields[i].units, SIMCONNECT_DATATYPE.FLOAT64, 0.0f, (uint)i);
        sc.RegisterDataDefineStruct<FsaGuardData>(def);
    }

    public void StartFsaGuardMonitoring() => SetFsaGuardPeriod(SIMCONNECT_PERIOD.SECOND);

    public void StopFsaGuardMonitoring() => SetFsaGuardPeriod(SIMCONNECT_PERIOD.NEVER);

    private void SetFsaGuardPeriod(SIMCONNECT_PERIOD period)
    {
        if (!IsConnected || simConnect == null) return;
        try
        {
            simConnect.RequestDataOnSimObject(DATA_REQUESTS.REQUEST_FSA_GUARD, DATA_DEFINITIONS.DEF_FSA_GUARD,
                SIMCONNECT_OBJECT_ID_USER, period, SIMCONNECT_DATA_REQUEST_FLAG.DEFAULT, 0, 0, 0);
        }
        catch (Exception ex)
        {
            Log.Debug("SimConnect", $"FS Airlines guard request ({period}) failed: {ex.Message}");
        }
    }

    private void DispatchFsaGuardData(SIMCONNECT_RECV_SIMOBJECT_DATA data) =>
        FsaGuardDataReceived?.Invoke(this, (FsaGuardData)data.dwData[0]);
}
