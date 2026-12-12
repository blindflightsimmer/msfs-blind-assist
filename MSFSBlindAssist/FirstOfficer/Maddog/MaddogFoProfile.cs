using System.Collections.Generic;
using MSFSBlindAssist.Accessibility;
using MSFSBlindAssist.Aircraft;
using MSFSBlindAssist.FirstOfficer.Models;
using MSFSBlindAssist.Settings;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.FirstOfficer.Maddog;

/// <summary>The Leonardo Maddog X First Officer. The executor works the cockpit through the live definition, and hands its
/// test results to the evaluator.</summary>
public sealed class MaddogFoProfile : IFoProfile<MaddogActionExecutor, MaddogStateEvaluator>
{
    private readonly MaddogXDefinition _def;
    private readonly ScreenReaderAnnouncer _announcer;
    private MaddogStateEvaluator? _state;

    public MaddogFoProfile(MaddogXDefinition def, ScreenReaderAnnouncer announcer) => (_def, _announcer) = (def, announcer);

    public string Title => "First Officer — Leonardo Maddog X MD-80";

    public MaddogActionExecutor CreateExecutor() => new();
    public MaddogStateEvaluator CreateEvaluator() => _state = new MaddogStateEvaluator { Speeds = () => _def.TakeoffSpeeds };

    public void BindDataManager(MaddogStateEvaluator state, SimConnectManager sc) => state.SetSimConnect(sc);

    public void SetExecutorSimConnect(MaddogActionExecutor exec, SimConnectManager? sc)
    {
        exec.SetAircraft(_def, _state, _announcer);
        exec.SetSimConnect(sc);
    }

    public List<FlowDefinition<MaddogStateEvaluator>> BuildFlows() => MaddogFlowDefinitions.Build();
    public List<ChecklistGroup<MaddogActionExecutor, MaddogStateEvaluator>> BuildChecklists() => MaddogChecklistDefinitions.Build();

    public IFoAutoManager CreateAutoManager(MaddogActionExecutor exec, MaddogStateEvaluator state, ScreenReaderAnnouncer a, UserSettings s) =>
        new MaddogFOAutoManager { AutoFlapsEnabled = s.FOAutoFlapsEnabled };

    public IFoPhaseMonitor CreatePhaseMonitor(MaddogActionExecutor exec, MaddogStateEvaluator state, ScreenReaderAnnouncer a) => new MaddogFlightPhaseMonitor(exec, state, a);
}

/// <summary>No automation beside the flows: the flaps and slats move in the flows the pilot starts, at their own speeds
/// (FO-15). The setting is stored and not acted on.</summary>
public sealed class MaddogFOAutoManager : IFoAutoManager
{
    public bool AutoFlapsEnabled { get; set; }
    public void Reset() { }
    public void Update(double altitudeMsl, double verticalSpeedFpm, double altitudeAgl, double airspeedKts, bool onGround) { }
}
