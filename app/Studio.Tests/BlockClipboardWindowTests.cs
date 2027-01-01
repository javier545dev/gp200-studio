using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/live-studio-ideas.md T4 / S5 in the editor window (headless, never MIDI): the block's right-click menu, Cmd+Shift+C / Cmd+Shift+V, and
/// that a paste is the same edit as doing it by hand: history, unsaved-changes indicator, status line.
/// </summary>
[Collection("UiLanguage")]
public sealed class BlockClipboardWindowTests
{
    static string Chocolate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "presets", "the-1975", "01-Chocolate.prst");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("presets/the-1975/01-Chocolate.prst");
    }

    static EditorWindow Open(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([Chocolate()], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static EditorWorkspace Workspace(Window window) => window.GetVisualDescendants().OfType<EditorWorkspace>().Single();

    /// <summary>A block of the preset that has another model to switch to.</summary>
    static byte BlockWithModels(EditorWindow window) =>
        Workspace(window).Flow!.Tiles.First(t => CatalogRuntime.Current.ForModule(t.Module).Count(a => a.ParametersKnown && !a.IsNone && a.Code >> 24 != 0xeb) > 3
            && CatalogRuntime.Current.Find(t.Module, window.CurrentDocument!.GetEffect(t.Module).Code) is { IsNone: false }).Module;

    static AlgorithmInfo AnotherModel(EditorWindow window, byte module) =>
        CatalogRuntime.Current.ForModule(module).First(a => a.Code != window.CurrentDocument!.GetEffect(module).Code && a.ParametersKnown && !a.IsNone && a.Code >> 24 != 0xeb && BlockClipboard.Unsupported(module, a.Code, CatalogRuntime.Current) is null);

    static void Press(Window window, Key key, KeyModifiers modifiers) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = window });

    static bool SameBits(float[] a, float[] b) => a.Length == b.Length && a.Zip(b).All(p => BitConverter.SingleToInt32Bits(p.First) == BitConverter.SingleToInt32Bits(p.Second));

    [AvaloniaFact]
    public void Cmd_Shift_C_copies_the_selected_block_and_Cmd_Shift_V_pastes_it_after_a_hand_edit_as_one_undoable_change()
    {
        var window = Open();
        byte module = BlockWithModels(window);
        window.SelectModuleForTest(module);
        var original = window.CurrentDocument!.GetEffect(module);

        Press(window, Key.C, KeyModifiers.Meta | KeyModifiers.Shift);
        Assert.Equal(module, window.BlockClipboardForTest.Clip?.Module);
        Assert.Equal(original.Code, window.BlockClipboardForTest.Clip!.Code);
        Assert.Contains(PresetDocument.Modules[module], window.StatusText);
        Assert.False(window.CurrentDirtyForTest); // copying edits nothing

        // By hand: another model and the block off, through the editor's own edit path.
        window.EditForTest(document => { document.SetAlgorithm(module, AnotherModel(window, module)); document.SetEffect(module, !original.Enabled, document.GetEffect(module).Parameters); });
        Assert.NotEqual(original.Code, window.CurrentDocument!.GetEffect(module).Code);
        byte[] edited = window.CurrentDocument!.ToBytes();

        Press(window, Key.V, KeyModifiers.Meta | KeyModifiers.Shift);

        var pasted = window.CurrentDocument!.GetEffect(module);
        Assert.Equal(original.Code, pasted.Code);
        Assert.Equal(original.Enabled, pasted.Enabled);
        Assert.True(SameBits(original.Parameters, pasted.Parameters));
        Assert.True(window.CurrentDirtyForTest || !window.CurrentDocument.ToBytes().SequenceEqual(edited));
        // One history step for the paste: undo goes back to the hand edit, not further.
        Assert.True(window.UndoLastChange());
        Assert.True(window.CurrentDocument!.ToBytes().SequenceEqual(edited));
        window.Close();
    }

    [AvaloniaFact]
    public void Paste_is_the_same_edit_path_as_a_hand_edit_unsaved_indicator_and_status_included()
    {
        var window = Open();
        byte module = BlockWithModels(window);
        window.SelectModuleForTest(module);
        var original = window.CurrentDocument!.GetEffect(module);
        Assert.False(window.CurrentDirtyForTest);
        // A clip of this block with another on/off state and another first value, as if copied from another preset.
        var values = original.Parameters.ToArray();
        values[0] = float.IsFinite(values[0]) ? values[0] + 1 : 1;
        window.BlockClipboardForTest.Set(new BlockClip(module, original.Code, "x", !original.Enabled, values));
        var beforePaste = window.CurrentDocument!.ToBytes();

        window.PasteBlockForTest();

        Assert.False(window.CurrentDocument!.ToBytes().SequenceEqual(beforePaste));
        Assert.Equal(!original.Enabled, window.CurrentDocument.GetEffect(module).Enabled);
        Assert.Equal(values[0], window.CurrentDocument.GetEffect(module).Parameters[0]);
        Assert.True(window.CurrentDirtyForTest); // the unsaved-changes indicator, as for a hand edit
        Assert.Contains("Bloque", window.StatusText);
        Assert.True(window.UndoLastChange()); // and one history step
        Assert.True(window.CurrentDocument!.ToBytes().SequenceEqual(beforePaste));
        window.Close();
    }

    [AvaloniaFact]
    public void Paste_on_another_module_is_refused_with_a_message_and_changes_nothing()
    {
        var window = Open();
        byte module = BlockWithModels(window);
        window.SelectModuleForTest(module);
        window.CopyBlockForTest();
        byte other = window.CurrentDocument!.Chain.First(m => m != module);
        window.SelectModuleForTest(other);
        var before = window.CurrentDocument!.ToBytes();

        window.PasteBlockForTest();

        Assert.True(window.CurrentDocument!.ToBytes().SequenceEqual(before));
        Assert.Contains(PresetDocument.Modules[module], window.StatusText);
        Assert.Contains(PresetDocument.Modules[other], window.StatusText);
        Assert.False(window.UndoLastChange());
        window.Close();
    }

    [AvaloniaFact]
    public void Paste_with_nothing_copied_says_so_and_changes_nothing()
    {
        var window = Open();
        window.SelectModuleForTest(BlockWithModels(window));
        var before = window.CurrentDocument!.ToBytes();

        Press(window, Key.V, KeyModifiers.Meta | KeyModifiers.Shift);

        Assert.Contains("No hay ningún bloque copiado", window.StatusText);
        Assert.True(window.CurrentDocument!.ToBytes().SequenceEqual(before));
        Assert.False(window.CurrentDirtyForTest);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_shortcuts_need_both_the_command_key_and_shift_and_are_left_alone_inside_an_area()
    {
        var window = Open();
        window.SelectModuleForTest(BlockWithModels(window));

        Press(window, Key.C, KeyModifiers.Meta);
        Press(window, Key.C, KeyModifiers.Shift);
        Assert.Null(window.BlockClipboardForTest.Clip);

        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        Press(window, Key.C, KeyModifiers.Meta | KeyModifiers.Shift);
        Assert.Null(window.BlockClipboardForTest.Clip);
        Assert.True(await window.NavigateAsync(null));

        Press(window, Key.C, KeyModifiers.Meta | KeyModifiers.Shift);
        Assert.NotNull(window.BlockClipboardForTest.Clip);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("es", "Copiar bloque", "Pegar bloque", "Opciones del bloque")]
    [InlineData("en", "Copy block", "Paste block", "Block options")]
    public void Right_click_on_a_block_opens_the_custom_menu_with_both_entries_in_both_languages(string language, string copy, string paste, string name)
    {
        var window = Open(language);
        byte module = BlockWithModels(window);
        var tile = Workspace(window).Flow!.Tiles.First(t => t.Module == module);

        tile.RaiseEvent(new ContextRequestedEventArgs());
        window.UpdateLayout();

        var menu = Assert.IsType<HeaderMenu>(window.BlockMenuForTest);
        Assert.True(menu.IsOpen);
        Assert.Equal([copy, paste], menu.Items.Select(i => i.Label));
        Assert.Equal(["⌘⇧C", "⌘⇧V"], menu.Items.Select(i => i.Hint));
        Assert.Equal(name, Avalonia.Automation.AutomationProperties.GetName(menu.Frame));

        menu.Items[0].Action!();
        Assert.Equal(module, window.BlockClipboardForTest.Clip?.Module); // the menu acts on the block it was opened on
        MacText.SetLanguage("es", persist: false);
        window.Close();
    }

    [AvaloniaFact]
    public void The_menu_paste_entry_runs_the_same_paste_and_a_preset_with_scenes_says_its_scene_values_follow_the_model_change_behaviour()
    {
        var window = Open();
        byte module = BlockWithModels(window);
        window.SelectModuleForTest(module);
        var original = window.CurrentDocument!.GetEffect(module);
        window.CopyBlockForTest();
        window.EditForTest(document => document.SetAlgorithm(module, AnotherModel(window, module)));
        window.HasScenesForTest = true;
        var tile = Workspace(window).Flow!.Tiles.First(t => t.Module == module);

        tile.RaiseEvent(new ContextRequestedEventArgs());
        window.BlockMenuForTest!.Items[1].Action!();

        Assert.Equal(original.Code, window.CurrentDocument!.GetEffect(module).Code);
        Assert.Contains("escenas", window.StatusText);
        Assert.Contains("cambiar el modelo", window.StatusText);
        window.Close();
    }
}
