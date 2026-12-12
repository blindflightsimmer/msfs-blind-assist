using MSFSBlindAssist.Services;
using MSFSBlindAssist.Settings;
using MSFSBlindAssist.SimConnect;

namespace MSFSBlindAssist.Forms.Maddog;

/// <summary>Per-variable background-announcement manager for the Maddog X (Ctrl+M), on the shared base.</summary>
public sealed class MaddogMonitorManagerForm : MonitorManagerFormBase
{
    public MaddogMonitorManagerForm(Dictionary<string, SimVarDefinition> variables)
        : base("Maddog Monitor Manager", MonitorRowBuilder.Build(variables)) { }

    protected override ICollection<string> DisabledVariables => SettingsManager.Current.MaddogDisabledMonitorVariables;
}
