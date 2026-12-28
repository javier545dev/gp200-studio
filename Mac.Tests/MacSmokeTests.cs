using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Xunit;

namespace Gp200.Replica;

public sealed class MacSmokeTests
{
    [AvaloniaFact]
    public void Disconnected_editor_window_opens_with_the_eleven_block_chain()
    {
        Assert.IsType<App>(Application.Current);
        var window = new EditorWindow([], autoConnect: false);

        Assert.Equal("GP200 Replica · Editor local", window.Title);
        Assert.Contains(MacText.T("Sin dispositivo conectado. ").Trim(), window.StatusText);
        Assert.NotNull(window.Content);
        Assert.Equal(11, window.ChainBlockCount);
        Assert.NotNull(window.CurrentDocument);
        Render(window);
    }

    [AvaloniaFact]
    public void Scene_toolbar_maps_recall_and_capture_commands_for_eight_scenes()
    {
        Assert.Equal(new[] { 3, 4, 5, 6, 11, 12, 13, 14 }, Enumerable.Range(0, 8).Select(SceneToolbar.RecallCommandFor));
        Assert.Equal(new[] { 7, 8, 9, 10, 15, 16, 17, 18 }, Enumerable.Range(0, 8).Select(SceneToolbar.CaptureCommandFor));
    }

    [AvaloniaFact]
    public void Exported_prst_bytes_can_be_imported_as_the_same_document()
    {
        var window = new EditorWindow([], autoConnect: false);
        var bytes = window.ExportCurrentBytes();

        window.AddImportedBytes(bytes, "round-trip.prst");

        Assert.Equal(bytes, window.CurrentDocument!.ToBytes());
    }

    [AvaloniaFact]
    public void Drag_reorder_changes_the_document_chain_order()
    {
        var window = new EditorWindow([], autoConnect: false);
        var first = window.CurrentDocument!.Chain[0];

        window.RequestDragReorderForTest(first, 10);

        Assert.Equal(first, window.CurrentDocument!.Chain[10]);
    }

    [AvaloniaFact]
    public void Drop_handler_moves_the_dragged_source_by_chain_position_not_module_id()
    {
        var chain = new StackPanel();
        var source = new ChainBlock(9, "source", false, true);
        chain.Children.Add(source);
        chain.Children.Add(new ChainBlock(1, "middle", false, true));
        var target = new ChainBlock(3, "target", false, true);
        chain.Children.Add(target);
        int? movedTo = null;
        byte? moved = null;
        target.MoveRequested += (module, position) => { moved = module; movedTo = position; };

        Assert.True(target.Drop("9"));
        Assert.Equal((byte)9, moved); // the dragged block, not the drop target
        Assert.Equal(1, movedTo); // [9, 1, 3] -> [1, 9, 3]
    }

    [AvaloniaFact]
    public void Bypass_checkbox_state_matches_the_effect_enabled_state()
    {
        var window = new EditorWindow([], autoConnect: false);
        var module = window.CurrentDocument!.Chain[0];
        var effect = window.CurrentDocument.GetEffect(module);
        var block = new ChainBlock(module, "effect", false, effect.Enabled);

        Assert.Equal(effect.Enabled, block.BypassChecked);
    }

    [AvaloniaFact]
    public void Combox_parameter_renders_a_combo_with_its_catalog_options()
    {
        var window = new EditorWindow([], autoConnect: false);
        var catalog = CatalogRuntime.Current;
        var found = Enumerable.Range(0, 11)
            .SelectMany(module => catalog.ForModule(module)
                .SelectMany(algorithm => algorithm.Parameters.Where(parameter => parameter.Kind == "Combox" && parameter.Menus.Count > 0)
                    .Select(parameter => (module, algorithm, parameter))))
            .First();
        var document = new PresetDocument(window.CurrentDocument!.ToBytes());
        document.SetAlgorithm(found.module, found.algorithm);
        var workspace = new EditorWorkspace(document, catalog, (byte)found.module, _ => { }, (_, _, _) => { }, (_, _) => { }, (_, _) => { }, (_, _) => { });

        var combo = Assert.IsType<ComboBox>(workspace.ParameterControlForTest(found.parameter.Slot));
        Assert.Equal(found.parameter.Menus.Select(option => option.Name), combo.ItemsSource!.Cast<ParameterMenu>().Select(option => option.Name));
    }

    [AvaloniaFact]
    public async Task Right_click_released_outside_scene_button_does_not_capture()
    {
        var toolbar = new SceneToolbar();
        toolbar.Session(custom: true, ready: true, slot: 0);
        toolbar.Confirm(5);
        var calls = 0;
        toolbar.Execute = _ => { calls++; return Task.FromResult(5); };

        await toolbar.CaptureForTestAsync(0, releasedInside: false);

        Assert.Equal(0, calls);
    }

    [AvaloniaFact]
    public async Task Enable_scenes_toggle_sends_the_upstream_enable_or_disable_command()
    {
        var toolbar = new SceneToolbar();
        toolbar.Session(custom: true, ready: true, slot: 0);
        var commands = new List<int>();
        toolbar.Execute = command => { commands.Add(command); return Task.FromResult(command == 2 ? 5 : SceneToolbar.ScenesOff); };

        toolbar.Confirm(SceneToolbar.ScenesOff);
        await toolbar.ToggleForTestAsync();
        toolbar.Confirm(5);
        await toolbar.ToggleForTestAsync();

        Assert.Equal(new[] { 2, 1 }, commands);
    }

    [AvaloniaFact]
    public void Synchronous_handler_exception_is_reported_without_escaping()
    {
        var window = new EditorWindow([], autoConnect: false);

        window.InvokeGuardForTest(() => throw new InvalidOperationException("bad edit"));

        Assert.Contains("bad edit", window.StatusText);
    }

    [AvaloniaFact]
    public async Task Saving_a_bundled_preset_uses_a_new_path_and_does_not_modify_the_source()
    {
        var data = Path.Combine(AppContext.BaseDirectory, "Data");
        Directory.CreateDirectory(data);
        var source = Path.Combine(data, $"bundled-{Guid.NewGuid():N}.prst");
        var destination = Path.Combine(Path.GetTempPath(), $"gp200-save-{Guid.NewGuid():N}.prst");
        var bytes = new EditorWindow([], autoConnect: false).ExportCurrentBytes();
        File.WriteAllBytes(source, bytes);
        var window = new EditorWindow([source], autoConnect: false);

        await window.SaveCurrentForTestAsync(destination);

        Assert.True(EditorWindow.IsBundledPresetPathForTest(source));
        Assert.Equal(bytes, File.ReadAllBytes(source));
        Assert.Equal(bytes, File.ReadAllBytes(destination));
    }

    [AvaloniaFact]
    public async Task Scene_status_poll_does_not_overlap_a_slow_execute()
    {
        var window = new EditorWindow([], autoConnect: false);
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource<int>();
        var calls = 0;
        Task<int> Poll()
        {
            calls++;
            started.SetResult();
            return release.Task;
        }

        var first = window.PollSceneStatusForTestAsync(Poll);
        await started.Task;
        var second = await window.PollSceneStatusForTestAsync(Poll);
        release.SetResult(5);

        Assert.Null(second);
        Assert.Equal(5, await first);
        Assert.Equal(1, calls);
    }

    [AvaloniaFact]
    public void Knob_keyboard_steps_respect_tick_frequency_and_bounds()
    {
        var knob = new RotaryKnob { Minimum = 0, Maximum = 10, Value = 5, TickFrequency = 2, IsSnapToTickEnabled = true };

        Assert.True(knob.KeyStep(Key.Right));
        Assert.Equal(8, knob.Value);
        Assert.True(knob.KeyStep(Key.Left));
        Assert.Equal(6, knob.Value);
        Assert.True(knob.KeyStep(Key.Home));
        Assert.Equal(0, knob.Value);
        Assert.True(knob.KeyStep(Key.End));
        Assert.Equal(10, knob.Value);
    }

    [AvaloniaFact]
    public void Knob_change_updates_the_document_and_undo_restores_it()
    {
        var window = new EditorWindow([], autoConnect: false);
        var before = window.CurrentDocument!.ToBytes();
        var knob = Assert.IsType<RotaryKnob>(window.FirstKnob);
        var step = knob.TickFrequency > 0 ? knob.TickFrequency : 1;
        var next = knob.Value + step <= knob.Maximum ? knob.Value + step : knob.Value - step;

        knob.Value = next;

        Assert.False(before.SequenceEqual(window.CurrentDocument!.ToBytes()));
        Assert.True(window.UndoLastChange());
        Assert.Equal(before, window.CurrentDocument!.ToBytes());
    }

    [AvaloniaFact]
    public void Custom_controls_render_a_frame()
    {
        Render(new EqGraph());
        Render(new RotaryKnob { Minimum = 0, Maximum = 100, Value = 50 });
    }

    static void Render(Control control)
    {
        control.Measure(new Size(1380, 930));
        control.Arrange(new Rect(0, 0, 1380, 930));
        var target = new RenderTargetBitmap(new PixelSize(1380, 930));
        target.Render(control);
    }

    [AvaloniaFact]
    public void Window_without_auto_connect_does_not_reconnect_on_refresh()
    {
        Assert.False(new EditorWindow([], autoConnect: false).AutoReconnectEnabled);
        Assert.True(new EditorWindow([], autoConnect: true).AutoReconnectEnabled);
    }

    [AvaloniaFact]
    public void Scene_buttons_stay_enabled_at_base_and_disable_when_scenes_are_off()
    {
        var toolbar = new SceneToolbar();
        toolbar.Session(custom: true, ready: true, slot: 0);
        toolbar.Confirm(5); // BASE
        Assert.True(toolbar.Buttons[0].IsEnabled);
        toolbar.Confirm(SceneToolbar.ScenesOff);
        Assert.False(toolbar.Buttons[0].IsEnabled);
    }

    [AvaloniaFact]
    public async Task Save_as_adopts_the_new_file_so_a_later_save_does_not_touch_the_old_one()
    {
        var dir = Directory.CreateTempSubdirectory("gp200-saveas-");
        try
        {
            var bytes = new EditorWindow([], autoConnect: false).ExportCurrentBytes();
            var oldPath = Path.Combine(dir.FullName, "old.prst");
            var newPath = Path.Combine(dir.FullName, "new.prst");
            File.WriteAllBytes(oldPath, bytes);
            File.WriteAllBytes(newPath, []);
            var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(oldPath, stamp);
            var window = new EditorWindow([oldPath], autoConnect: false);

            window.AdoptSavedPath(newPath);
            await window.SaveCurrentForTestAsync();

            Assert.Equal(Path.GetFullPath(newPath), window.CurrentPath);
            Assert.Equal(bytes, File.ReadAllBytes(newPath));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(oldPath));
        }
        finally { dir.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public void Save_never_overwrites_a_scene_file_in_place()
    {
        var dir = Directory.CreateTempSubdirectory("gp200-scene-");
        try
        {
            var scene = Path.Combine(dir.FullName, "song.gpscene");
            var preset = Path.Combine(dir.FullName, "song.prst");
            File.WriteAllBytes(scene, [1, 2, 3]);
            File.WriteAllBytes(preset, [1, 2, 3]);
            Assert.False(EditorWindow.CanOverwrite(scene));
            Assert.True(EditorWindow.CanOverwrite(preset));
        }
        finally { dir.Delete(recursive: true); }
    }
}
