using MSFSBlindAssist.Aircraft;

namespace MSFSBlindAssist;

/// <summary>The Leonardo Maddog X on the main form: its windows are opened and owned by <see cref="MaddogXDefinition"/>.</summary>
public partial class MainForm
{
    private void MaddogMenuItem_Click(object? sender, EventArgs e)
    {
        SwitchAircraft(new MaddogXDefinition());
    }
}
