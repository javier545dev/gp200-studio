using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/live-studio-ideas.md T2, S1: the "Nivelar volumen" dialog over a session, headless, with fakes (no pedal, no MIDI, no real result dialog).</summary>
[Collection("UiLanguage")]
public sealed class LevelerDialogTests
{
    const int Bank5 = 16;

    static FakeLevelHost BankHost()
    {
        var host = new FakeLevelHost();
        host.DeviceFake.Put(Bank5, "Chocolate", 70);
        host.DeviceFake.Put(Bank5 + 1, "Robbers", 55);
        host.DeviceFake.Put(Bank5 + 2, "Sex", 80);
        // Bank5 + 3 stays empty
        return host;
    }

    static async Task<(LevelerDialog Dialog, LevelSession Session, List<(string Title, string Text)> Results)> Shown(FakeLevelHost host, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var session = new LevelSession(host, "Banco 05", [Bank5, Bank5 + 1, Bank5 + 2, Bank5 + 3]);
        await session.LoadAsync();
        var results = new List<(string, string)>();
        var dialog = new LevelerDialog(session) { Info = (title, text) => { results.Add((title, text)); return Task.CompletedTask; } };
        dialog.Show();
        dialog.UpdateLayout();
        return (dialog, session, results);
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static T? Find<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().SingleOrDefault(c => c.Name == name);

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public async Task The_dialog_lists_one_row_per_preset_with_its_level_and_says_why_a_slot_is_skipped()
    {
        var host = BankHost();
        var (dialog, _, _) = await Shown(host);

        Assert.Equal("Nivelar volumen · Banco 05", dialog.Title);
        Assert.Equal("70", Named<TextBlock>(dialog, $"LevelNow{Bank5}").Text);
        Assert.Equal(70, Named<Slider>(dialog, $"LevelSlider{Bank5}").Value);
        Assert.Equal("55", Named<TextBlock>(dialog, $"LevelNow{Bank5 + 1}").Text);
        Assert.Equal(80, Named<Slider>(dialog, $"LevelSlider{Bank5 + 2}").Value);
        var skip = Named<TextBlock>(dialog, $"LevelSkip{Bank5 + 3}");
        Assert.Equal("vacío: no hay preset que nivelar", skip.Text);
        Assert.Null(Find<Slider>(dialog, $"LevelSlider{Bank5 + 3}"));
        // Without a meter the manual adjustment is all there is: no "Medir", no suggestion.
        Assert.Null(Find<Button>(dialog, $"LevelMeasure{Bank5}"));
        Assert.False(Named<Button>(dialog, "LevelSuggest").IsVisible);
        Assert.False(Named<Button>(dialog, "LevelApply").IsEnabled); // nothing changed yet
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task Moving_a_slider_sets_the_level_and_enables_Apply_and_Apply_writes_only_that_preset_after_one_confirmation()
    {
        var host = BankHost();
        var (dialog, session, results) = await Shown(host);
        host.Log.Clear();

        Named<Slider>(dialog, $"LevelSlider{Bank5}").Value = 64;
        Assert.Equal(64, session.Rows[0].Level);
        Assert.Equal("64", Named<TextBlock>(dialog, $"LevelValue{Bank5}").Text);
        var apply = Named<Button>(dialog, "LevelApply");
        Assert.True(apply.IsEnabled);

        Click(apply);
        await dialog.IdleForTest;

        Assert.Equal([$"write {Bank5} 64"], host.Log.Where(e => e.StartsWith("write", StringComparison.Ordinal)));
        Assert.Contains("05-A «Chocolate»: 70 -> 64", Assert.Single(host.Confirmations));
        Assert.Equal(64, host.DeviceFake.LevelAt(Bank5));
        var result = Assert.Single(results);
        Assert.Equal("Nivelar volumen", result.Title);
        Assert.Contains("1 de 1 presets escritos y leídos de vuelta", result.Text);
        // The rows are read again: the pedal's level is now 64 and nothing is pending; the run can be undone.
        Assert.Equal("64", Named<TextBlock>(dialog, $"LevelNow{Bank5}").Text);
        Assert.False(Named<Button>(dialog, "LevelApply").IsEnabled);
        Assert.True(Named<Button>(dialog, "LevelUndo").IsEnabled);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task Undo_puts_the_level_back_through_the_same_guarded_run()
    {
        var host = BankHost();
        var (dialog, _, results) = await Shown(host);
        Assert.False(Named<Button>(dialog, "LevelUndo").IsEnabled);
        Named<Slider>(dialog, $"LevelSlider{Bank5 + 1}").Value = 40;
        Click(Named<Button>(dialog, "LevelApply"));
        await dialog.IdleForTest;
        host.Confirmations.Clear();

        Click(Named<Button>(dialog, "LevelUndo"));
        await dialog.IdleForTest;

        Assert.Contains("05-B «Robbers»: 40 -> 55", Assert.Single(host.Confirmations));
        Assert.Equal(55, host.DeviceFake.LevelAt(Bank5 + 1));
        Assert.Contains("Deshecho: 1 de 1", results[^1].Text);
        Assert.False(Named<Button>(dialog, "LevelUndo").IsEnabled);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task Listen_selects_the_slot_and_never_writes()
    {
        var host = BankHost();
        var (dialog, _, _) = await Shown(host);
        host.Log.Clear();

        Click(Named<Button>(dialog, $"LevelListen{Bank5 + 1}"));
        await dialog.IdleForTest;

        Assert.Equal([$"select {Bank5 + 1}"], host.Log);
        Assert.Equal("05-B «Robbers» está activo en la GP-200.", Named<TextBlock>(dialog, "LevelStatus").Text);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task A_declined_confirmation_leaves_the_sliders_and_writes_nothing()
    {
        var host = BankHost();
        host.ConfirmAnswer = false;
        var (dialog, session, results) = await Shown(host);
        Named<Slider>(dialog, $"LevelSlider{Bank5}").Value = 64;

        Click(Named<Button>(dialog, "LevelApply"));
        await dialog.IdleForTest;

        Assert.Equal(70, host.DeviceFake.LevelAt(Bank5));
        Assert.Equal(64, session.Rows[0].Level);
        Assert.Empty(results);
        Assert.True(Named<Button>(dialog, "LevelApply").IsEnabled);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task Offline_everything_is_disabled_with_the_hint()
    {
        var host = BankHost();
        host.Connected = false;
        var (dialog, _, _) = await Shown(host);

        var hint = Named<TextBlock>(dialog, "LevelHint");
        Assert.True(hint.IsVisible);
        Assert.Equal("Conecta la GP-200 para nivelar el volumen.", hint.Text);
        Assert.False(Named<Button>(dialog, "LevelApply").IsEnabled);
        Assert.Equal("Conecta la GP-200 para nivelar el volumen.", ToolTip.GetTip(Named<Button>(dialog, "LevelApply")));
        Assert.False(Named<Button>(dialog, "LevelUndo").IsEnabled);
        Assert.Null(Find<Slider>(dialog, $"LevelSlider{Bank5}"));
        Assert.Equal("Conecta la GP-200 para nivelar el volumen.", Named<TextBlock>(dialog, $"LevelSkip{Bank5}").Text);
        Assert.True(Named<Button>(dialog, "LevelClose").IsEnabled);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task With_a_meter_each_row_can_be_measured_and_the_suggestion_moves_the_sliders_without_writing()
    {
        var host = BankHost();
        host.MeterFake = new FakeLevelMeter();
        host.MeterFake.Answers.Enqueue(new LevelMeasure(-6, null));
        host.MeterFake.Answers.Enqueue(new LevelMeasure(-12, null));
        var (dialog, session, _) = await Shown(host);
        var suggest = Named<Button>(dialog, "LevelSuggest");
        Assert.True(suggest.IsVisible);
        Assert.False(suggest.IsEnabled); // needs two measurements

        Click(Named<Button>(dialog, $"LevelMeasure{Bank5}"));
        await dialog.IdleForTest;
        Assert.Equal("-6.0 dB", Named<TextBlock>(dialog, $"LevelMeasured{Bank5}").Text);
        Click(Named<Button>(dialog, $"LevelMeasure{Bank5 + 1}"));
        await dialog.IdleForTest;
        Assert.Equal("-12.0 dB", Named<TextBlock>(dialog, $"LevelMeasured{Bank5 + 1}").Text);
        Assert.True(suggest.IsEnabled);
        host.Log.Clear();

        Click(suggest);

        Assert.Equal(35, Named<Slider>(dialog, $"LevelSlider{Bank5}").Value); // 70 at -6 dB down to the quietest (-12)
        Assert.Equal(55, Named<Slider>(dialog, $"LevelSlider{Bank5 + 1}").Value);
        Assert.Equal(35, session.Rows[0].Level);
        Assert.True(Named<Button>(dialog, "LevelApply").IsEnabled);
        Assert.DoesNotContain(host.Log, e => e.StartsWith("write", StringComparison.Ordinal));
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task A_measurement_without_signal_reports_why_and_keeps_the_row_unmeasured()
    {
        var host = BankHost();
        host.MeterFake = new FakeLevelMeter();
        host.MeterFake.Answers.Enqueue(new LevelMeasure(null, "No se oyó señal: toca la guitarra mientras se mide."));
        var (dialog, session, _) = await Shown(host);

        Click(Named<Button>(dialog, $"LevelMeasure{Bank5}"));
        await dialog.IdleForTest;

        Assert.Equal("No se oyó señal: toca la guitarra mientras se mide.", Named<TextBlock>(dialog, "LevelStatus").Text);
        Assert.Null(session.Rows[0].MeasuredDb);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task The_dialog_speaks_English_in_English()
    {
        var host = BankHost();
        host.MeterFake = new FakeLevelMeter();
        try
        {
            var (dialog, _, _) = await Shown(host, "en");

            Assert.Equal("Level volume · Banco 05", dialog.Title);
            Assert.Equal("Apply", Named<Button>(dialog, "LevelApply").Content);
            Assert.Equal("Undo leveling", Named<Button>(dialog, "LevelUndo").Content);
            Assert.Equal("Close", Named<Button>(dialog, "LevelClose").Content);
            Assert.Equal("Listen", Named<Button>(dialog, $"LevelListen{Bank5}").Content);
            Assert.Equal("Measure", Named<Button>(dialog, $"LevelMeasure{Bank5}").Content);
            Assert.Equal("Suggest levels", Named<Button>(dialog, "LevelSuggest").Content);
            Assert.Equal("empty: no preset to level", Named<TextBlock>(dialog, $"LevelSkip{Bank5 + 3}").Text);
            dialog.Close();
        }
        finally { MacText.SetLanguage("es", persist: false); }
    }
}
