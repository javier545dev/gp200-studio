using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;
using static Gp200.Replica.SettingsAreaTests;

namespace Gp200.Replica;

/// <summary>odd/tasks/visual-close.md T5 (S1-S4): the device profile (Stock or Custom MX42), saved to the preferences.</summary>
[Collection("UiLanguage")]
public sealed class ProfileAreaTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    sealed class Host : IProfileHost
    {
        public AppPreferences Preferences { get; set; } = new() { Language = "es", DeviceProfile = "MX42" };
        public List<AppPreferences> Saved { get; } = [];
        public Exception? FailWith { get; set; }
        public string? Warning { get; set; }
        public string PedalState => "No conectada";
        public AppPreferences Load() => Preferences;
        public void Save(AppPreferences preferences)
        {
            if (FailWith is not null) throw FailWith;
            Saved.Add(preferences);
        }
    }

    static (ProfileAreaWindow Window, Host Host) Open(Host? host = null, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        host ??= new Host();
        var window = new ProfileAreaWindow(host);
        window.Show();
        return (window, host);
    }

    static string Status(Window window) => Named<TextBlock>(window, "ProfileStatus").Text ?? "";

    [AvaloniaFact]
    public void Opens_with_the_saved_profile_selected()
    {
        var (window, _) = Open();
        Assert.Equal("GP-200 · Perfil del dispositivo", window.Title);
        Assert.Equal(1, Named<ComboBox>(window, "ProfileMode").SelectedIndex);
        Assert.Equal("Estado de la pedalera: No conectada", Named<TextBlock>(window, "ProfileState").Text);
        Assert.NotNull(Named<Button>(window, "SaveProfile"));
        window.Close();

        (window, _) = Open(new Host { Preferences = new() { DeviceProfile = "Stock" } });
        Assert.Equal(0, Named<ComboBox>(window, "ProfileMode").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public void Saving_keeps_the_other_preferences_and_clears_the_pending_selection()
    {
        var host = new Host { Preferences = new() { Language = "es", DeviceProfile = "MX42", NeedsProfileSelection = true, ScalePercent = 110 } };
        var (window, _) = Open(host);
        Named<ComboBox>(window, "ProfileMode").SelectedIndex = 0;
        Assert.Empty(host.Saved);
        Click(window, "SaveProfile");
        var saved = Assert.Single(host.Saved);
        Assert.Equal("Stock", saved.DeviceProfile);
        Assert.False(saved.NeedsProfileSelection);
        Assert.Equal("es", saved.Language);
        Assert.Equal(110, saved.ScalePercent);
        Assert.Equal("Perfil guardado. Reinicia el editor para conectar.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public void A_failed_save_is_shown()
    {
        var (window, host) = Open(new Host { FailWith = new UnauthorizedAccessException("Acceso denegado") });
        Click(window, "SaveProfile");
        Assert.Empty(host.Saved);
        Assert.Equal("Acceso denegado", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public void A_pending_profile_selection_is_announced()
    {
        var (window, _) = Open(new Host { Warning = "Select Stock or Custom in Settings > Device profile, then restart." });
        Assert.Equal("Select Stock or Custom in Settings > Device profile, then restart.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public void Shows_english_text_when_the_editor_is_in_english()
    {
        var (window, _) = Open(language: "en");
        Assert.Equal("GP-200 · Device profile", window.Title);
        Assert.Equal("Save profile", Named<Button>(window, "SaveProfile").Content);
        window.Close();
    }
}
