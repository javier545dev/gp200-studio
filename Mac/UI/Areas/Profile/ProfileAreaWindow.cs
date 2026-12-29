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

internal sealed class ProfileAreaWindow : AreaWindow
{
    readonly IProfileHost host;
    readonly ComboBox mode;
    readonly TextBlock status = AreaControls.Status("ProfileStatus");

    internal ProfileAreaWindow(IProfileHost host)
        : base(MacText.T("Perfil del dispositivo"), MacText.T("Qué firmware tiene tu GP-200. No se envía nada a la pedalera."), 560, 380)
    {
        this.host = host;
        Title = MacText.T("GP-200 · Perfil del dispositivo"); // window list name; the header shows the short title
        var preferences = host.Load();
        mode = AreaControls.Combo("ProfileMode", [MacText.T("Stock (firmware de fábrica)"), "Custom (MX42)"], preferences.DeviceProfile == "MX42" ? 1 : 0, 260);
        mode.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        mode.Width = 320;
        mode.Margin = new Thickness(0);
        var save = AreaKit.Primary(AreaControls.Action("SaveProfile", MacText.T("Guardar perfil"), primary: true));
        save.Click += (_, _) => Save();

        var card = new StackPanel { Spacing = 12 };
        card.Children.Add(AreaKit.Field(MacText.T("Firmware instalado"), mode));
        card.Children.Add(AreaKit.Hint(MacText.T("Selecciona el firmware instalado y reinicia tras cambiar de perfil.")));
        card.Children.Add(new TextBlock { Name = "ProfileState", Text = MacText.T("Estado de la pedalera: ") + host.PedalState, FontSize = 12, Foreground = UiTheme.Text3 });
        card.Children.Add(AreaKit.Actions(right: true, save));

        var page = new StackPanel { Spacing = 14 };
        page.Children.Add(AreaKit.Section(MacText.T("Perfil"), card));
        Body = page;
        UseStatus(status);
        SetChip(host.PedalState, live: false);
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
