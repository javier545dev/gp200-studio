// Ported from Editor/Source/UI/DeviceProfilePanel.cs (Goaltoday, WPF): choose the installed firmware profile (Stock or
// Custom/MX42) and save it in the editor preferences; it takes effect after restarting the editor. Nothing is sent to
// the pedal. Layout: odd/tasks/fable-review-areas.md 2.8 (one card, two-option control, save in the footer).
using Avalonia.Controls;

namespace Gp200.Replica;

/// <summary>What the Profile window needs from the app (and tests replace).</summary>
internal interface IProfileHost
{
    AppPreferences Load();
    void Save(AppPreferences preferences);
    /// <summary>Whether a GP-200 is connected (header chip).</summary>
    bool Connected { get; }
    /// <summary>Why a profile must be chosen before connecting (upstream AppPreferences.LoadWarning), or null.</summary>
    string? Warning { get; }
}

internal sealed class ProfileAreaWindow : AreaWindow
{
    readonly IProfileHost host;
    readonly ListBox mode;
    readonly Button save;
    readonly TextBlock status = AreaControls.Status("ProfileStatus");
    int savedIndex;

    internal ProfileAreaWindow(IProfileHost host)
        : base(MacText.T("Perfil"), MacText.T("Qué firmware tiene tu GP-200. No se envía nada a la pedalera."), 520, 270, Icons.Profile)
    {
        this.host = host;
        Title = MacText.T("GP-200 · Perfil del dispositivo"); // window list name; the header shows the short title
        CanResize = false;
        savedIndex = host.Load().DeviceProfile == "MX42" ? 1 : 0;
        mode = AreaKit.Tabs("ProfileMode", ["Stock", "Custom (MX42)"], savedIndex);
        save = AreaKit.Primary(new Button { Name = "SaveProfile", Content = MacText.T("Guardar perfil") });
        save.Click += (_, _) => Save();
        mode.SelectionChanged += (_, _) => UpdateSave();

        var card = new StackPanel { Spacing = 10 };
        card.Children.Add(AreaKit.Field(MacText.T("Firmware instalado"), mode));
        card.Children.Add(AreaKit.Hint(MacText.T("Reinicia el editor después de cambiar el perfil.")));
        Body = AreaKit.Panel(card);
        SetFooter(null, save);
        UseStatus(status);
        status.Text = host.Warning ?? MacText.T("No se envía nada a la pedalera.");
        SetConnection(host.Connected);
        UpdateSave();
    }

    void UpdateSave() => save.IsEnabled = mode.SelectedIndex != savedIndex;

    void Save()
    {
        try
        {
            var index = mode.SelectedIndex;
            host.Save(host.Load() with { DeviceProfile = index == 1 ? "MX42" : "Stock", NeedsProfileSelection = false });
            savedIndex = index;
            UpdateSave();
            SetStatus(MacText.T("Perfil guardado. Reinicia el editor para conectar."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            SetStatus(ex.Message, error: true);
        }
    }
}
