// Our own (odd/tasks/agent-gateway.md S16): Ajustes -> Agentes. The "Modo agente" switch, the four action groups the
// human allows and the preset positions; the choices survive page rebuilds and are locked while the mode is on.
using Avalonia.Controls;
using Avalonia.Layout;

namespace Gp200.Replica;

internal sealed partial class SettingsAreaWindow
{
    readonly IAgentModeHost? agents;
    readonly HashSet<string> agentGroups = [.. AgentActions.All];
    string agentSlots = "01-A..64-D";
    ToggleSwitch? agentSwitch;
    TextBox? agentSlotsBox;
    readonly List<Control> agentChoices = [];

    static readonly Dictionary<string, string> GroupNames = new()
    {
        [AgentActions.Edit] = "AgentAllowEdit", [AgentActions.Write] = "AgentAllowWrite",
        [AgentActions.Bank] = "AgentAllowBank", [AgentActions.Resources] = "AgentAllowResources",
    };

    void AgentsPage(StackPanel panel, Func<StackPanel, string, StackPanel> card)
    {
        bool on = agents!.IsOn;
        agentChoices.Clear();
        // No Content: a ToggleSwitch header sits above the switch and overflowed the card (screenshot 2026-12-30).
        agentSwitch = new ToggleSwitch { Name = "AgentModeSwitch", IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
        agentSwitch.IsCheckedChanged += (_, _) => ToggleAgentMode(agentSwitch.IsChecked == true);
        var mode = card(panel, MacText.T("Modo agente"));
        mode.Children.Add(AreaControls.Row(MacText.T("Modo agente"), agentSwitch));
        panel.Children.Add(AreaKit.Hint(MacText.T("Mientras está activo, la app suelta la pedalera y un agente puede escribir sin el diálogo de cada escritura, solo con lo que permitas aquí. El permiso termina al apagar el modo o al cerrar la app.")));
        // Threat model (odd/tasks/agent-gateway.md L18): a convenience guard, not a security boundary.
        var threat = AreaKit.Hint(MacText.T("Evita escrituras por error; no protege contra un programa malicioso en tu Mac."));
        threat.Name = "AgentThreatModel";
        panel.Children.Add(threat);

        var allowed = card(panel, MacText.T("Acciones permitidas"));
        foreach (string group in AgentActions.All)
        {
            var box = new CheckBox { Name = GroupNames[group], Content = MacText.T(AgentActions.Label(group)), IsChecked = agentGroups.Contains(group), IsEnabled = !on, Margin = new Avalonia.Thickness(0, 6) };
            box.IsCheckedChanged += (_, _) => { if (box.IsChecked == true) agentGroups.Add(group); else agentGroups.Remove(group); };
            agentChoices.Add(box);
            allowed.Children.Add(box);
        }

        var where = card(panel, MacText.T("Posiciones permitidas"));
        var slots = new TextBox { Name = "AgentSlots", Text = agentSlots, Width = 260, IsEnabled = !on, HorizontalAlignment = HorizontalAlignment.Left };
        slots.TextChanged += (_, _) => agentSlots = slots.Text ?? "";
        agentSlotsBox = slots;
        agentChoices.Add(slots);
        where.Children.Add(AreaControls.Row(MacText.T("Posiciones"), slots));
        panel.Children.Add(AreaKit.Hint(MacText.T("Formato: 01-A..64-D, separadas por comas (por ejemplo 01-A..10-D, 20-B).")));
        panel.Children.Add(AreaKit.Hint(MacText.T("Siempre piden confirmación en el diálogo: sobrescribir un IR ocupado, subir un SnapTone, deshacer y todo lo que no se puede deshacer.")));
    }

    void ToggleAgentMode(bool on)
    {
        if (agents is null || on == agents.IsOn) return;
        if (!on)
        {
            agents.Stop();
            LockAgentChoices(false);
            Say(MacText.T("Modo agente terminado."));
            return;
        }
        agentSlots = agentSlotsBox?.Text ?? agentSlots;
        string? refusal = null;
        IReadOnlyList<SlotRange> ranges = [];
        if (agentGroups.Count == 0) refusal = MacText.T("Elige al menos un grupo de acciones.");
        else
        {
            try { ranges = AgentGrants.ParseRanges(agentSlots); }
            catch (FormatException error) { refusal = MacText.T("Posiciones no válidas: ") + error.Message; }
        }
        refusal ??= agents.Start([.. AgentActions.All.Where(agentGroups.Contains)], ranges);
        if (refusal is not null)
        {
            agentSwitch!.IsChecked = false; // re-entry sees the mode off and returns
            Say(refusal, error: true);
            return;
        }
        LockAgentChoices(true);
        Say(MacText.T("Modo agente activo: la app soltó la pedalera."));
    }

    void LockAgentChoices(bool on)
    {
        foreach (var control in agentChoices) control.IsEnabled = !on;
    }
}
