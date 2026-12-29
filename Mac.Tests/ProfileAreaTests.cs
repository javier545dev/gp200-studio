using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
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
        public bool Connected { get; set; }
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
        Assert.Equal(1, Named<ListBox>(window, "ProfileMode").SelectedIndex);
        Assert.NotNull(Named<Button>(window, "SaveProfile"));
        window.Close();

        (window, _) = Open(new Host { Preferences = new() { DeviceProfile = "Stock" } });
        Assert.Equal(0, Named<ListBox>(window, "ProfileMode").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public void Saving_keeps_the_other_preferences_and_clears_the_pending_selection()
    {
        var host = new Host { Preferences = new() { Language = "es", DeviceProfile = "MX42", NeedsProfileSelection = true, ScalePercent = 110 } };
        var (window, _) = Open(host);
        Named<ListBox>(window, "ProfileMode").SelectedIndex = 0;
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
        Named<ListBox>(window, "ProfileMode").SelectedIndex = 0;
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

    // odd/tasks/fable-review-areas.md 2.8 (P1-P7).
    [AvaloniaFact]
    public void Profile_is_one_card_with_a_two_option_control_and_the_save_button_in_the_footer()
    {
        var (window, host) = Open();
        Assert.Equal("Perfil", Named<TextBlock>(window, "AreaTitle").Text);
        Assert.Equal("Qué firmware tiene tu GP-200. No se envía nada a la pedalera.", Named<TextBlock>(window, "AreaSubtitle").Text);
        Assert.NotNull(Named<Viewbox>(window, "AreaIcon"));
        Assert.Equal("GP-200 desconectada", Named<Border>(window, "AreaChip").GetLogicalDescendants().OfType<TextBlock>().Single().Text);
        // P2, P6: no state line, no section label.
        Assert.DoesNotContain(Controls(window), c => c.Name == "ProfileState");
        Assert.DoesNotContain(Controls(window).OfType<TextBlock>(), t => t.Text == "PERFIL");
        // P4: two options, full width, tabs look.
        var mode = Named<ListBox>(window, "ProfileMode");
        Assert.Equal(new[] { "Stock", "Custom (MX42)" }, mode.Items.Cast<object>().Select(i => i is ListBoxItem item ? item.Content : i).Cast<string>());
        Assert.Contains("tabs", mode.Classes);
        Assert.Equal(32, mode.Bounds.Height);
        var card = mode.FindAncestorOfType<Border>()!;
        while (card.Background != UiTheme.Surface1) card = card.FindAncestorOfType<Border>()!;
        Assert.Equal(card.Bounds.Width - 2 * 12 - 2, mode.Bounds.Width, 0.5);
        Assert.Contains(Controls(window).OfType<TextBlock>(), t => t.Text == "Reinicia el editor después de cambiar el perfil.");
        // P5: footer, amber, disabled until the selection changes.
        var save = Named<Button>(window, "SaveProfile");
        Assert.Contains(Named<Border>(window, "AreaFooter").GetLogicalDescendants().OfType<Button>(), b => b == save);
        Assert.Contains("primary", save.Classes);
        Assert.False(save.IsEnabled);
        mode.SelectedIndex = 0;
        Assert.True(save.IsEnabled);
        mode.SelectedIndex = 1;
        Assert.False(save.IsEnabled);
        mode.SelectedIndex = 0;
        Click(window, "SaveProfile");
        Assert.Single(host.Saved);
        Assert.False(save.IsEnabled);
        // P3, P7: default status, fixed size.
        window.Close();
        (window, _) = Open();
        Assert.Equal("No se envía nada a la pedalera.", Status(window));
        Assert.Equal(520, window.Width);
        Assert.Equal(270, window.Height);
        Assert.False(window.CanResize);
        window.Close();
    }

    [AvaloniaFact]
    public void A_live_pedal_turns_the_chip_live()
    {
        var (window, _) = Open(new Host { Connected = true });
        Assert.Equal("GP-200 conectada", Named<Border>(window, "AreaChip").GetLogicalDescendants().OfType<TextBlock>().Single().Text);
        window.Close();
    }
}
