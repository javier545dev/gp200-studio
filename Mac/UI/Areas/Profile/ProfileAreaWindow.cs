// Ported from Editor/Source/UI/DeviceProfilePanel.cs (Goaltoday, WPF): choose the installed firmware profile (Stock or
// Custom/MX42) and save it in the editor preferences; it takes effect after restarting the editor. Nothing is sent to
// the pedal.
using Avalonia;
using Avalonia.Controls;

namespace Gp200.Replica;

/// <summary>What the Profile window needs from the app (and tests replace).</summary>
internal interface IProfileHost
{
    AppPreferences Load();
    void Save(AppPreferences preferences);
    /// <summary>One localized line: connected or not, and which profile answers.</summary>
    string PedalState { get; }
    /// <summary>Why a profile must be chosen before connecting (upstream AppPreferences.LoadWarning), or null.</summary>
    string? Warning { get; }
}

internal sealed class ProfileAreaWindow : Window
{
    readonly IProfileHost host;
    readonly ComboBox mode;
    readonly TextBlock status = AreaControls.Status("ProfileStatus");

    internal ProfileAreaWindow(IProfileHost host)
    {
        this.host = host;
        AreaControls.Style(this, 520, 360);
        Title = MacText.T("GP-200 · Perfil del dispositivo");
        status.Margin = new Thickness(0, 8, 0, 0);
        var preferences = host.Load();
        mode = AreaControls.Combo("ProfileMode", [MacText.T("Stock (firmware de fábrica)"), "Custom (MX42)"], preferences.DeviceProfile == "MX42" ? 1 : 0, 240);
        var save = AreaControls.Action("SaveProfile", MacText.T("Guardar perfil"), primary: true);
        save.Margin = new Thickness(0, 12, 0, 0);
        save.Click += (_, _) => Save();

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(AreaControls.Heading(MacText.T("Perfil del dispositivo")));
        panel.Children.Add(AreaControls.Row(MacText.T("Firmware instalado"), mode, 140));
        panel.Children.Add(AreaControls.Note(MacText.T("Selecciona el firmware instalado y reinicia tras cambiar de perfil.")));
        panel.Children.Add(new TextBlock { Name = "ProfileState", Text = MacText.T("Estado de la pedalera: ") + host.PedalState, FontSize = 12, Foreground = UiTheme.Text3 });
        panel.Children.Add(save);
        panel.Children.Add(status);
        Content = panel;
        if (host.Warning is { } warning) status.Text = warning;
    }

    void Save()
    {
        try
        {
            host.Save(host.Load() with { DeviceProfile = mode.SelectedIndex == 1 ? "MX42" : "Stock", NeedsProfileSelection = false });
            status.Text = MacText.T("Perfil guardado. Reinicia el editor para conectar.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            status.Text = ex.Message;
        }
    }
}
