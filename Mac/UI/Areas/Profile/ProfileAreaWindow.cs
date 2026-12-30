// Ported from Editor/Source/UI/DeviceProfilePanel.cs (Goaltoday, WPF): choose the installed firmware profile and save it.
// Nothing is sent to the pedal. Layout: odd/tasks/fable-review-areas.md 2.8 (one card, tabs, save in the footer).
// odd/tasks/firmware-detection.md S5: "Automático" (default, the connection's HELLO decides), Stock or Custom as manual
// overrides, a read-only "Detectado" card, and the change applies on the next connection.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Gp200.Replica;

/// <summary>What the Profile window needs from the app (and tests replace).</summary>
internal interface IProfileHost
{
    AppPreferences Load();
    void Save(AppPreferences preferences);
    /// <summary>The Mac profile choice (Automático / Stock / Custom), stored apart from the upstream preferences.</summary>
    DeviceProfileMode LoadMode();
    void SaveMode(DeviceProfileMode mode);
    /// <summary>Whether a GP-200 is connected (header chip).</summary>
    bool Connected { get; }
    /// <summary>Why a profile must be chosen before connecting (upstream AppPreferences.LoadWarning), or null.</summary>
    string? Warning { get; }
    /// <summary>What the current connection detected, or null before a connection.</summary>
    DetectedFirmware? Detected { get; }
    /// <summary>Custom was not detected while the Custom (MX42) catalog is loaded (usb-fixes S1).</summary>
    bool SuggestStock { get; }
    /// <summary>"Pasar a Stock y reiniciar": the editor's guarded restart path (confirmation, idle check).</summary>
    Task SwitchToStockAsync();
}

internal sealed class ProfileAreaWindow : AreaView
{
    static readonly DeviceProfileMode[] Modes = [DeviceProfileMode.Auto, DeviceProfileMode.Stock, DeviceProfileMode.Custom];
    readonly IProfileHost host;
    readonly ListBox mode;
    readonly Button save;
    readonly TextBlock status = AreaControls.Status("ProfileStatus");
    int savedIndex;

    internal ProfileAreaWindow(IProfileHost host)
        : base(MacText.T("Perfil"), MacText.T("Qué firmware tiene tu GP-200. No se envía nada a la pedalera."), 520, 470, Icons.Profile)
    {
        this.host = host;
        Title = MacText.T("GP-200 · Perfil del dispositivo"); // window list name; the header shows the short title
        savedIndex = Array.IndexOf(Modes, host.LoadMode());
        mode = AreaKit.Tabs("ProfileMode", [MacText.T("Automático"), "Stock", "Custom (MX42)"], savedIndex);
        save = AreaKit.Primary(new Button { Name = "SaveProfile", Content = MacText.T("Guardar perfil") });
        save.Click += (_, _) => Save();
        mode.SelectionChanged += (_, _) => UpdateSave();

        var card = new StackPanel { Spacing = 10 };
        card.Children.Add(AreaKit.Field(MacText.T("Firmware instalado"), mode));
        card.Children.Add(AreaKit.Hint(MacText.T("Automático usa lo que responde la pedalera al conectar.")));
        card.Children.Add(AreaKit.Hint(MacText.T("Se aplica al reconectar.")));
        if (host.SuggestStock) card.Children.Add(StockBanner());
        card.Children.Add(DetectedCard(host.Detected));
        Body = AreaKit.Panel(card);
        SetFooter(null, save);
        UseStatus(status);
        status.Text = host.Warning ?? MacText.T("No se envía nada a la pedalera.");
        SetConnection(host.Connected);
        UpdateSave();
    }

    /// <summary>Read-only summary of the last detection. "Custom no detectado" is never presented as proven stock.</summary>
    static Border DetectedCard(DetectedFirmware? detected)
    {
        string kind = detected switch
        {
            null => MacText.T("Sin detectar · conecta la GP-200"),
            { IsCustom: true } => MacText.T("Custom (interfaz MX42)"),
            _ => MacText.T("Custom no detectado"),
        };
        string functions = detected switch
        {
            null => "—",
            { IsCustom: true } => FirmwareFlags.Names(detected.Flags) is { Count: > 0 } names ? string.Join(", ", names) : MacText.T("ninguna"),
            _ => MacText.T("Solo funciones nativas") + (detected.Reason is { } reason ? " · " + MacText.T(reason) : ""),
        };
        string scenes = detected is { IsCustom: true } ? detected.Scenes.ToString() : "—";
        string fxLab = detected is null ? "—" : detected.FxLab ? MacText.T("Sí") : "No";
        string eq = detected is { IsCustom: true } ? FirmwareSession.EqText(detected.EqModels, prefix: false) : "—";
        string identity = detected is null ? "—" : detected.IdentityHex;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto") };
        void Row(int row, string label, string name, string value)
        {
            var key = new TextBlock { Text = label, FontSize = 11.5, Foreground = UiTheme.Text2, Margin = new Thickness(0, 2, 12, 2) };
            var shown = new TextBlock { Name = name, Text = value, FontSize = 11.5, Foreground = UiTheme.Text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 2) };
            Grid.SetRow(key, row);
            Grid.SetRow(shown, row);
            Grid.SetColumn(shown, 1);
            grid.Children.Add(key);
            grid.Children.Add(shown);
        }
        var title = new TextBlock { Text = MacText.T("Detectado"), FontSize = 11, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = UiTheme.Text2, Margin = new Thickness(0, 0, 0, 4) };
        grid.Children.Add(title);
        Row(1, MacText.T("Tipo"), "DetectedKind", kind);
        Row(2, MacText.T("Funciones"), "DetectedFunctions", functions);
        Row(3, MacText.T("Escenas"), "DetectedScenes", scenes);
        Row(4, "FX Lab", "DetectedFxLab", fxLab);
        Row(5, MacText.T("Modelos de EQ"), "DetectedEq", eq);
        Row(6, MacText.T("Identidad"), "DetectedIdentity", identity);
        return new Border
        {
            Name = "DetectedCard", Child = grid, Padding = new Thickness(10, 8), CornerRadius = UiTheme.Radius,
            Background = UiTheme.Surface2, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Stretch,
        };
    }

    /// <summary>usb-fixes S1: why bank operations fail on this pedal, with the action that fixes it.</summary>
    Border StockBanner()
    {
        var action = AreaKit.Primary(new Button { Name = "SwitchToStock", Content = MacText.T(FirmwareSession.StockActionText) });
        action.HorizontalAlignment = HorizontalAlignment.Left;
        action.Click += async (_, _) =>
        {
            try { await host.SwitchToStockAsync(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { SetStatus(ex.Message, error: true); }
        };
        var text = new TextBlock { Name = "StockBannerText", Text = MacText.T(FirmwareSession.StockBannerText), FontSize = 11.5, Foreground = UiTheme.Text, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        return new Border
        {
            Name = "StockBanner", Padding = new Thickness(10, 8), CornerRadius = UiTheme.Radius, Background = UiTheme.Surface2,
            BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1), Child = new StackPanel { Spacing = 8, Children = { text, action } },
        };
    }

    void UpdateSave() => save.IsEnabled = mode.SelectedIndex != savedIndex;

    void Save()
    {
        try
        {
            var index = mode.SelectedIndex;
            var chosen = Modes[index];
            host.SaveMode(chosen);
            // A manual profile also becomes the upstream catalog profile; Automático keeps it until a detection writes it.
            var preferences = host.Load() with { NeedsProfileSelection = false };
            if (chosen != DeviceProfileMode.Auto) preferences = preferences with { DeviceProfile = chosen == DeviceProfileMode.Custom ? "MX42" : "Stock" };
            host.Save(preferences);
            savedIndex = index;
            UpdateSave();
            SetStatus(MacText.T("Perfil guardado. Se aplica al reconectar."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
        {
            SetStatus(ex.Message, error: true);
        }
    }
}
