using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;
using static Gp200.Replica.SceneBarTests;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T2 (S3): the scene bar shows the names the pedal stores (Custom 0.8.5): they take priority over the
/// song spec's labels, the letter stays otherwise, 0.8.4 behaves as before, and the right-click menu sets a name.
/// </summary>
[Collection("UiLanguage")]
public sealed class SceneNameBarTests
{
    static SceneToolbar Connected(int slot = 3, int scenes = 8, int status = 5)
    {
        MacText.SetLanguage("es", persist: false);
        var toolbar = new SceneToolbar();
        toolbar.Session(custom: true, ready: true, slot: slot);
        toolbar.Confirm(status);
        return toolbar;
    }

    static string? ShownName(SceneToolbar toolbar, int scene) => NameBlock(toolbar.Buttons[scene])?.Text;

    [AvaloniaFact]
    public void A_name_stored_on_the_pedal_shows_next_to_its_letter()
    {
        var toolbar = Connected();
        toolbar.SetPedalNames(new PedalSceneNames(3, 8, [0, 1, 0, 0, 15, 0, 0, 0]));
        Assert.Equal("Clean", ShownName(toolbar, 1));
        Assert.Equal("Chorus", ShownName(toolbar, 4));
        Assert.Equal("B", TextOf(toolbar.Buttons[1]));
        Assert.Null(ShownName(toolbar, 0)); // letter only
        Assert.Null(ShownName(toolbar, 7));
        Assert.Contains("Clean", ToolTip.GetTip(toolbar.Buttons[1])?.ToString());
    }

    [AvaloniaFact]
    public void The_pedal_name_takes_priority_over_the_song_spec_label_and_the_letter_is_the_fallback()
    {
        var toolbar = Connected();
        toolbar.SetStored(["A", "B", "C"], new Dictionary<string, string> { ["A"] = "Ritmo seco", ["B"] = "Solo: DST on", ["C"] = "Coro" });
        Assert.Equal("Ritmo seco", ShownName(toolbar, 0));

        toolbar.SetPedalNames(new PedalSceneNames(3, 8, [4, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal("Lead", ShownName(toolbar, 0));          // pedal wins over "Ritmo seco"
        Assert.Equal("Solo", ShownName(toolbar, 1));          // letter alone on the pedal: the spec still names it
        Assert.Equal("Coro", ShownName(toolbar, 2));
        Assert.Null(ShownName(toolbar, 3));                   // neither: the bare letter
        Assert.Equal("D", TextOf(toolbar.Buttons[3]));

        toolbar.SetPedalNames(null);
        Assert.Equal("Ritmo seco", ShownName(toolbar, 0));    // names gone: back to the spec
    }

    [AvaloniaFact]
    public void Names_of_another_preset_are_ignored_and_disconnecting_forgets_them()
    {
        var toolbar = Connected(slot: 3);
        toolbar.SetPedalNames(new PedalSceneNames(9, 8, [1, 1, 1, 1, 1, 1, 1, 1]));
        Assert.All(Enumerable.Range(0, 8), i => Assert.Null(ShownName(toolbar, i)));

        toolbar.SetPedalNames(new PedalSceneNames(3, 8, [1, 1, 1, 1, 1, 1, 1, 1]));
        Assert.Equal("Clean", ShownName(toolbar, 0));
        toolbar.Session(custom: true, ready: true, slot: 4); // another preset: its names are not these
        Assert.Null(ShownName(toolbar, 0));
        toolbar.Session(custom: true, ready: true, slot: 3);
        toolbar.Confirm(5);
        Assert.Null(ShownName(toolbar, 0));
    }

    [AvaloniaFact]
    public void Without_a_pedal_driving_the_bar_the_song_spec_labels_stay_and_no_pedal_name_shows()
    {
        MacText.SetLanguage("es", persist: false);
        var toolbar = new SceneToolbar();
        toolbar.SetStored(["A"], new Dictionary<string, string> { ["A"] = "Estrofa" });
        toolbar.SetPedalNames(new PedalSceneNames(3, 8, [1, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Equal("Estrofa", ShownName(toolbar, 0));
    }

    [AvaloniaFact]
    public void A_four_scene_bank_names_only_a_to_d()
    {
        var toolbar = Connected();
        toolbar.SetPedalNames(new PedalSceneNames(3, 4, [1, 1, 1, 1, 9, 9, 9, 9]));
        Assert.Equal("Clean", ShownName(toolbar, 3));
        Assert.Null(ShownName(toolbar, 4));
    }

    static async Task<Window> InWindow(SceneToolbar toolbar)
    {
        var window = new Window { Content = toolbar, Width = 900, Height = 200 };
        window.Show();
        window.UpdateLayout();
        await Task.Yield();
        return window;
    }

    [AvaloniaFact]
    public async Task On_0_8_4_right_click_still_captures_the_scene_and_no_menu_opens()
    {
        var toolbar = Connected();
        var sent = new List<int>();
        toolbar.Execute = command => { sent.Add(command); return Task.FromResult(EditorWindow.SceneStatus(1)); };
        var window = await InWindow(toolbar);
        toolbar.NamesSupported = false;

        await toolbar.SceneContextForTestAsync(1);

        Assert.Equal([SceneToolbar.CaptureCommandFor(1)], sent);
        Assert.Null(toolbar.OpenMenuForTest);
        window.Close();
    }

    [AvaloniaFact]
    public async Task On_0_8_5_right_click_opens_a_menu_with_capture_and_the_name_and_sends_nothing_yet()
    {
        var toolbar = Connected();
        var sent = new List<int>();
        toolbar.Execute = command => { sent.Add(command); return Task.FromResult(EditorWindow.SceneStatus(1)); };
        var window = await InWindow(toolbar);
        toolbar.NamesSupported = true;
        toolbar.SetPedalNames(new PedalSceneNames(3, 8, new byte[8]));

        await toolbar.SceneContextForTestAsync(1);

        Assert.Empty(sent);
        var menu = Assert.IsType<HeaderMenu>(toolbar.OpenMenuForTest);
        Assert.Equal(["Capturar escena B", "Nombre de escena…"], menu.Items.Select(i => i.Label));
        Assert.All(menu.Items, i => Assert.True(i.Enabled));

        menu.Items[0].Action!(); // "Capturar escena B" is the old right-click, one click further
        await Task.Delay(50);
        Assert.Equal([SceneToolbar.CaptureCommandFor(1)], sent);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_name_entry_is_disabled_with_a_reason_until_the_scene_bank_and_its_names_are_known()
    {
        var toolbar = Connected();
        var window = await InWindow(toolbar);
        toolbar.NamesSupported = true;

        var unknown = toolbar.BuildSceneMenuForTest(1);
        Assert.False(unknown.Items[1].Enabled);
        Assert.NotNull(unknown.Items[1].Tooltip);

        toolbar.SetPedalNames(new PedalSceneNames(3, 0, new byte[8])); // no Scene bank yet
        Assert.False(toolbar.BuildSceneMenuForTest(1).Items[1].Enabled);

        toolbar.SetPedalNames(new PedalSceneNames(3, 4, new byte[8]));
        Assert.False(toolbar.BuildSceneMenuForTest(5).Items[1].Enabled); // F is not in a four-scene bank
        Assert.True(toolbar.BuildSceneMenuForTest(2).Items[1].Enabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_name_picker_lists_the_letter_and_the_31_names_and_marks_the_current_one()
    {
        var toolbar = Connected();
        var window = await InWindow(toolbar);
        toolbar.NamesSupported = true;
        toolbar.SetPedalNames(new PedalSceneNames(3, 8, [0, 2, 0, 0, 0, 0, 0, 0]));

        var picker = toolbar.BuildNamePickerForTest(1);

        Assert.Equal(32, picker.Items.Count);
        Assert.Equal("Solo la letra", picker.Items[0].Label);
        Assert.Equal(SceneNameCatalog.Names, picker.Items.Skip(1).Select(i => i.Label));
        Assert.Equal("Crunch", picker.Items.Single(i => i.Selected).Label);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Picking_a_name_asks_the_window_to_rename_that_scene_and_reports_a_failure()
    {
        var toolbar = Connected();
        var window = await InWindow(toolbar);
        toolbar.NamesSupported = true;
        toolbar.SetPedalNames(new PedalSceneNames(3, 8, new byte[8]));
        var requests = new List<(int Scene, byte Id)>();
        toolbar.Rename = (scene, id) => { requests.Add((scene, id)); return Task.CompletedTask; };

        var picker = toolbar.BuildNamePickerForTest(2);
        picker.Items.Single(i => i.Label == "Drive").Action!();
        picker.Items[0].Action!(); // "Solo la letra"
        await Task.Delay(50);
        Assert.Equal([(2, (byte)3), (2, (byte)0)], requests);

        var failures = new List<Exception>();
        toolbar.Failed = failures.Add;
        toolbar.Rename = (_, _) => throw new IOException("Scene names changed.");
        toolbar.BuildNamePickerForTest(2).Items[5].Action!();
        await Task.Delay(50);
        Assert.Equal("Scene names changed.", Assert.Single(failures).Message);
        window.Close();
    }

    [AvaloniaFact]
    public void The_scene_tooltip_tells_where_the_name_is_set_only_when_the_firmware_has_names()
    {
        var toolbar = Connected();
        toolbar.NamesSupported = false;
        Assert.Contains("Clic derecho para capturar", ToolTip.GetTip(toolbar.Buttons[0])?.ToString());
        toolbar.NamesSupported = true;
        string tip = ToolTip.GetTip(toolbar.Buttons[0])?.ToString() ?? "";
        Assert.Contains("Clic derecho", tip);
        Assert.Contains("nombre", tip);
    }
}
