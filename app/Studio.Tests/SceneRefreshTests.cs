using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;
using static Gp200.Replica.SceneBarTests;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T5 (S7b): Custom 0.8.5 lets the user edit and save Scenes on the pedal. The app already polls the bank's names
/// (Scene count and generation included); when the active preset's bank changes there, the scene bar, the scene summary/table and the list
/// badges refresh without a manual reload, but never while the user is editing scenes in the app. No MIDI is opened: the toolbar and the
/// window are driven with hand-built names.
/// </summary>
[Collection("UiLanguage")]
public sealed class SceneRefreshTests
{
    static PedalSceneNames Names(int slot = 3, int count = 8, params byte[] ids) => new(slot, count, [.. ids, .. new byte[8 - ids.Length]]);

    static SceneToolbar Bar(out Func<uint> generation, int slot = 3)
    {
        MacText.SetLanguage("es", persist: false);
        uint current = 10;
        generation = () => current;
        var toolbar = new SceneToolbar { GenerationOf = _ => current };
        toolbar.Session(custom: true, ready: true, slot: slot);
        toolbar.Confirm(5);
        return toolbar;
    }

    // ---------- the pure watch ----------

    [Fact]
    public void The_watch_reports_a_changed_bank_of_the_same_preset_only_once_it_has_a_baseline()
    {
        var watch = new SceneBankWatch();
        Assert.False(watch.Observe(3, 10, 8));            // first sight: the baseline
        Assert.False(watch.Observe(3, 10, 8));            // unchanged
        Assert.True(watch.Observe(3, 11, 8));             // generation moved: the pedal saved the bank
        Assert.False(watch.Observe(3, 11, 8));            // and it is reported once
        Assert.True(watch.Observe(3, 11, 4));             // the Scene count changed (a bank created or cut back)
        Assert.False(watch.Observe(4, 99, 8));            // another preset: a new baseline, never a "change"
        Assert.False(watch.Observe(4, 99, 8));
        watch.Forget();
        Assert.False(watch.Observe(4, 100, 8));           // forgotten: the next sight is a baseline again
    }

    [Fact]
    public void While_the_app_is_busy_the_change_waits_and_is_reported_at_the_next_idle_sight()
    {
        var watch = new SceneBankWatch();
        Assert.False(watch.Observe(3, 10, 8));
        Assert.False(watch.Observe(3, 11, 8, mayRefresh: false)); // the user is editing scenes here: nothing happens, nothing is forgotten
        Assert.False(watch.Observe(3, 11, 8, mayRefresh: false));
        Assert.True(watch.Observe(3, 11, 8));                     // idle again: the change is still news
        Assert.False(watch.Observe(3, 11, 8));
    }

    // ---------- the scene bar ----------

    [AvaloniaFact]
    public void The_bar_raises_BankChanged_when_the_pedal_saves_a_different_bank_and_shows_the_new_names()
    {
        var toolbar = Bar(out _, slot: 3);
        uint generation = 10;
        toolbar.GenerationOf = _ => generation;
        int raised = 0;
        toolbar.BankChanged = () => raised++;

        toolbar.SetPedalNames(Names(3, 8, 1));
        toolbar.SetPedalNames(Names(3, 8, 1));
        Assert.Equal(0, raised);
        Assert.Equal("Clean", NameBlock(toolbar.Buttons[0])?.Text);

        generation = 11;                                      // Scenes edited and saved on the pedal
        toolbar.SetPedalNames(Names(3, 8, 1, 0, 4));
        Assert.Equal(1, raised);
        Assert.Equal("Lead", NameBlock(toolbar.Buttons[2])?.Text);
        toolbar.SetPedalNames(Names(3, 8, 1, 0, 4));
        Assert.Equal(1, raised);
    }

    [AvaloniaFact]
    public void Names_without_a_generation_of_another_preset_or_after_a_disconnect_never_count_as_a_change()
    {
        var toolbar = Bar(out _, slot: 3);
        int raised = 0;
        toolbar.BankChanged = () => raised++;
        toolbar.GenerationOf = _ => null;                      // tests' fakes and 0.8.4 carry none
        toolbar.SetPedalNames(Names(3, 8, 1));
        toolbar.SetPedalNames(Names(3, 4, 1));
        Assert.Equal(0, raised);

        uint generation = 1;
        toolbar.GenerationOf = _ => generation;
        toolbar.SetPedalNames(Names(3, 8, 1));
        generation = 2;
        toolbar.SetPedalNames(Names(9, 8, 1));                 // not this preset's names: ignored
        Assert.Equal(0, raised);

        toolbar.Session(custom: true, ready: true, slot: 4);   // another preset: its bank starts over
        toolbar.Confirm(5);
        generation = 3;
        toolbar.SetPedalNames(Names(4, 8, 1));
        generation = 4;
        toolbar.Session(custom: true, ready: false, slot: 4);  // disconnected: forgotten
        toolbar.Session(custom: true, ready: true, slot: 4);
        toolbar.Confirm(5);
        toolbar.SetPedalNames(Names(4, 8, 1));
        Assert.Equal(0, raised);
    }

    [AvaloniaFact]
    public void A_bank_change_is_not_applied_while_the_user_edits_a_scene_or_a_command_runs_and_comes_after()
    {
        var toolbar = Bar(out _, slot: 3);
        uint generation = 10;
        toolbar.GenerationOf = _ => generation;
        int raised = 0;
        toolbar.BankChanged = () => raised++;
        toolbar.SetPedalNames(Names(3, 8, 1));

        // Scene B is active with parameter edits that were not captured yet: they are the user's, not the pedal's.
        toolbar.Confirm(EditorWindow.SceneStatus(1));
        toolbar.MarkEdited();
        Assert.True(toolbar.Editing);
        generation = 11;
        toolbar.SetPedalNames(Names(3, 8, 1));
        Assert.Equal(0, raised);

        toolbar.Confirm(5);                                   // back to BASE: nothing is being edited
        Assert.False(toolbar.Editing);
        toolbar.SetPedalNames(Names(3, 8, 1));
        Assert.Equal(1, raised);                              // the change is still reported

        generation = 12;
        toolbar.Pause(true);                                  // the window is sending something to the pedal
        toolbar.SetPedalNames(Names(3, 8, 1));
        Assert.Equal(1, raised);
        toolbar.Pause(false);
        toolbar.SetPedalNames(Names(3, 8, 1));
        Assert.Equal(2, raised);
    }

    [AvaloniaFact]
    public async Task Names_the_app_itself_just_wrote_are_a_baseline_not_a_pedal_change()
    {
        var toolbar = Bar(out _, slot: 3);
        uint generation = 10;
        toolbar.GenerationOf = _ => generation;
        int raised = 0;
        toolbar.BankChanged = () => raised++;
        toolbar.SetPedalNames(Names(3, 8, 1));
        toolbar.Rename = (_, _) =>
        {
            generation = 11;                                   // the rename's persisting step stored the bank: a new generation
            toolbar.SetPedalNames(Names(3, 8, 1, 2));          // the verified names, read while the rename runs
            return Task.CompletedTask;
        };
        toolbar.BuildNamePickerForTest(1).Items.Single(i => i.Label == "Crunch").Action!();
        await Task.Delay(50);
        toolbar.SetPedalNames(Names(3, 8, 1, 2));              // the next poll sees the same bank
        Assert.Equal(0, raised);
        Assert.Equal("Crunch", NameBlock(toolbar.Buttons[1])?.Text);
    }

    // ---------- the window ----------

    [AvaloniaFact]
    public async Task The_window_refreshes_its_badge_summary_and_status_when_the_pedal_changes_the_bank()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        var bar = window.GetVisualDescendants().OfType<SceneToolbar>().Single();
        uint generation = 10;
        bar.GenerationOf = _ => generation;
        bar.Session(custom: true, ready: true, slot: 3);
        bar.Confirm(5);
        // The badge of slot 3 was read and is fresh.
        await window.SceneBadgesForTest.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(3, 4)));
        Assert.False(window.SceneBadgesForTest.NeedsProbe(3));

        bar.SetPedalNames(Names(3, 8, 1));                    // the first sight is only the baseline
        Assert.False(window.SceneBadgesForTest.NeedsProbe(3));
        Assert.Equal(0, window.SceneBankRefreshCount);

        generation = 11;                                      // Scenes E-H were added and saved on the pedal
        bar.SetPedalNames(Names(3, 8, 1));
        Assert.True(window.SceneBadgesForTest.NeedsProbe(3)); // the count is read again at the next poll
        Assert.Equal(1, window.SceneBankRefreshCount);
        Assert.Equal("Escenas actualizadas desde la GP-200.", window.SceneRenameStatusForTest);

        // While the user has uncaptured scene edits in the app nothing is refreshed.
        await window.SceneBadgesForTest.ProbeAsync(() => Task.FromResult<SceneHead?>(new SceneHead(3, 8)));
        bar.Confirm(EditorWindow.SceneStatus(2));
        bar.MarkEdited();
        generation = 12;
        bar.SetPedalNames(Names(3, 8, 1));
        Assert.False(window.SceneBadgesForTest.NeedsProbe(3));
        Assert.Equal(1, window.SceneBankRefreshCount);
        window.Close();
    }
}
