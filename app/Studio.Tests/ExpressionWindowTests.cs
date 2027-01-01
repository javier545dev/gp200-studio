using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/live-studio-ideas.md T5 / S6 in the editor window (headless, fakes, never MIDI): the "Expresión (EXP)…" entry of the preset header menu and
/// Cmd+Shift+E, the dialog (three banks, three targets each, block + parameter + Min + Max), the refusals on the field, and that "Aplicar" is the same
/// edit as doing it by hand (history, unsaved mark, status line), in both languages.
/// </summary>
[Collection("UiLanguage")]
public sealed class ExpressionWindowTests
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

    static void Press(Window window, Key key, KeyModifiers modifiers) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = window });

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static Catalog Catalog => CatalogRuntime.Current;

    /// <summary>The n-th target of the preset with a free numeric range.</summary>
    static (byte Module, ushort Parameter, ExpressionRange Range) Numeric(PresetDocument document, int skip = 0)
    {
        foreach (var module in ExpressionAssignments.Modules(document, Catalog).Where(m => m.Module != ExpressionAssignments.None))
            foreach (var parameter in ExpressionAssignments.Parameters(document, Catalog, module.Module))
            {
                var range = ExpressionAssignments.RangeOf(document, Catalog, module.Module, parameter.Parameter);
                if (range.HasBounds && !range.IsChoice && range.Low < range.High && skip-- == 0) return (module.Module, parameter.Parameter, range);
            }
        throw new InvalidOperationException("no numeric target");
    }

    static ExpressionWindow OpenDialog(EditorWindow window)
    {
        window.OpenExpressionForTest();
        return Assert.IsType<ExpressionWindow>(window.ExpressionWindowForTest);
    }

    [AvaloniaTheory]
    [InlineData("es", "Expresión (EXP)…", "Opciones del preset")]
    [InlineData("en", "Expression (EXP)…", "Preset options")]
    public void Right_click_on_the_preset_name_opens_the_header_menu_with_the_EXP_entry_in_both_languages(string language, string label, string name)
    {
        var window = Open(language);
        var title = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "PresetTitle");

        title.RaiseEvent(new ContextRequestedEventArgs());
        window.UpdateLayout();

        var menu = Assert.IsType<HeaderMenu>(window.PresetMenuForTest);
        Assert.True(menu.IsOpen);
        Assert.Equal([label], menu.Items.Select(i => i.Label));
        Assert.Equal(["⌘⇧E"], menu.Items.Select(i => i.Hint));
        Assert.Equal(name, Avalonia.Automation.AutomationProperties.GetName(menu.Frame));

        menu.Items[0].Action!();
        Assert.NotNull(window.ExpressionWindowForTest);
        window.ExpressionWindowForTest!.Close();
        MacText.SetLanguage("es", persist: false);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Cmd_Shift_E_opens_the_dialog_and_needs_both_keys_and_is_left_alone_inside_an_area()
    {
        var window = Open();

        Press(window, Key.E, KeyModifiers.Meta);
        Press(window, Key.E, KeyModifiers.Shift);
        Assert.Null(window.ExpressionWindowForTest);

        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        Press(window, Key.E, KeyModifiers.Meta | KeyModifiers.Shift);
        Assert.Null(window.ExpressionWindowForTest);
        Assert.True(await window.NavigateAsync(null));

        Press(window, Key.E, KeyModifiers.Meta | KeyModifiers.Shift);
        Assert.NotNull(window.ExpressionWindowForTest);
        window.ExpressionWindowForTest!.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void The_dialog_shows_the_three_banks_with_three_targets_each_the_stored_values_and_the_offline_hint()
    {
        var window = Open();
        var document = window.CurrentDocument!;
        var dialog = OpenDialog(window);

        Assert.Equal(ExpressionMode.Offline, dialog.Mode);
        Assert.Contains(document.Name, dialog.Title);
        Assert.Equal(9, dialog.Rows.Count);
        Assert.Equal(ExpressionAssignments.Read(document, Catalog).Select(r => r.Slot), dialog.Rows.Select(r => r.Slot));
        foreach (var view in dialog.Rows)
        {
            var stored = view.Source;
            Assert.Equal(stored.Module, view.Module);
            Assert.Equal(stored.IsNone ? "" : ExpressionAssignments.Format(stored.Min), view.MinBox.Text ?? "");
            Assert.Equal(stored.IsNone ? "" : ExpressionAssignments.Format(stored.Max), view.MaxBox.Text ?? "");
            Assert.Equal(!stored.IsNone, view.MinBox.IsEnabled);
        }
        var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("EXP 1 · Modo A", texts);
        Assert.Contains("EXP 1 · Modo B", texts);
        Assert.Contains("EXP 2", texts);
        Assert.Contains("Sin conexión", dialog.HintText.Text);
        Assert.Contains("nada se envía al pedal", dialog.HintText.Text);
        Assert.Equal("Aplicar", (string?)dialog.ApplyButton.GetVisualDescendants().OfType<TextBlock>().First().Text);
        dialog.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void Aplicar_edits_the_local_preset_through_the_normal_edit_path_history_unsaved_mark_and_status()
    {
        var window = Open();
        var document = window.CurrentDocument!;
        var before = document.ToBytes();
        var (module, parameter, range) = Numeric(document);
        var dialog = OpenDialog(window);
        var view = dialog.Rows[0];
        float min = range.Low!.Value, max = range.High!.Value;
        float newMin = min + (max - min) / 4, newMax = min + (max - min) * 3 / 4;
        Assert.False(window.CurrentDirtyForTest);

        view.SelectTarget(module, parameter);
        view.MinText = ExpressionAssignments.Format(newMin);
        view.MaxText = ExpressionAssignments.Format(newMax);
        // Nothing is written before Aplicar.
        Assert.True(window.CurrentDocument!.ToBytes().SequenceEqual(before));
        Click(dialog.ApplyButton);

        var stored = window.CurrentDocument!.Expression.Single(a => a.Slot == view.Slot);
        Assert.Equal((module, parameter), (stored.Module, stored.Parameter));
        Assert.Equal(newMin, stored.End0);
        Assert.Equal(newMax, stored.End1);
        Assert.True(window.CurrentDirtyForTest); // the unsaved-changes mark, as for a hand edit
        Assert.Contains("Asignaciones EXP cambiadas: 1", window.StatusText);
        Assert.Contains("copia local", window.StatusText);
        Assert.Null(window.ExpressionWindowForTest); // applied: the dialog closes
        Assert.True(window.UndoLastChange()); // and it was ONE history step
        Assert.True(window.CurrentDocument!.ToBytes().SequenceEqual(before));
        window.Close();
    }

    [AvaloniaFact]
    public void A_value_outside_the_bounds_keeps_the_dialog_open_flags_the_field_with_the_range_and_changes_nothing()
    {
        var window = Open();
        var before = window.CurrentDocument!.ToBytes();
        var (module, parameter, range) = Numeric(window.CurrentDocument!);
        var dialog = OpenDialog(window);
        var view = dialog.Rows[0];
        view.SelectTarget(module, parameter);
        view.MaxText = ExpressionAssignments.Format(range.High!.Value + 1);
        view.MinText = ExpressionAssignments.Format(range.Low!.Value - 1);

        Click(dialog.ApplyButton);

        Assert.Same(dialog, window.ExpressionWindowForTest); // still open
        Assert.Equal(ExpressionStatus.Invalid, dialog.LastOutcome!.Status);
        Assert.Contains("fuera del rango", dialog.MessageText.Text);
        Assert.Contains(ExpressionAssignments.Format(range.Low.Value) + "…" + ExpressionAssignments.Format(range.High.Value), dialog.MessageText.Text);
        Assert.True(view.IsFlagged(max: true));
        Assert.True(view.IsFlagged(max: false));
        Assert.False(dialog.Rows[1].IsFlagged(max: true));
        Assert.True(window.CurrentDocument!.ToBytes().SequenceEqual(before));
        Assert.False(window.CurrentDirtyForTest);

        // Typing a valid value clears the flag and the same dialog applies.
        view.MaxText = ExpressionAssignments.Format(range.High.Value);
        view.MinText = ExpressionAssignments.Format(range.Low.Value);
        Assert.False(view.IsFlagged(max: true));
        Assert.False(view.IsFlagged(max: false));
        Click(dialog.ApplyButton);
        Assert.Null(window.ExpressionWindowForTest);
        window.Close();
    }

    [AvaloniaFact]
    public void Choosing_Ninguno_clears_the_assignment_and_disables_its_end_points()
    {
        var window = Open();
        var document = window.CurrentDocument!;
        var dialog = OpenDialog(window);
        var view = dialog.Rows.First(r => !r.Source.IsNone);

        view.SelectTarget(ExpressionAssignments.None);
        Assert.False(view.MinBox.IsEnabled);
        Assert.False(view.MaxBox.IsEnabled);
        Assert.False(view.ParameterBox.IsEnabled);
        Click(dialog.ApplyButton);

        var stored = window.CurrentDocument!.Expression.Single(a => a.Slot == view.Slot);
        Assert.Equal(ExpressionAssignments.None, stored.Module);
        Assert.Equal(0, stored.End0);
        Assert.Equal(0, stored.End1);
        Assert.True(window.CurrentDirtyForTest);
        window.Close();
    }

    [AvaloniaFact]
    public void Picking_another_block_in_the_list_refills_the_parameters_and_offers_the_new_range_and_going_back_restores_the_stored_values()
    {
        var window = Open();
        var document = window.CurrentDocument!;
        var dialog = OpenDialog(window);
        var view = dialog.Rows[0];
        var (module, parameter, range) = Numeric(document);
        int moduleIndex = ExpressionAssignments.Modules(document, Catalog, view.Source).ToList().FindIndex(m => m.Module == module);
        string storedMin = view.MinBox.Text ?? "", storedMax = view.MaxBox.Text ?? "";
        byte storedModule = view.Module;

        view.ModuleBox.SelectedIndex = moduleIndex; // as the user picks it in the dropdown
        Assert.Equal(module, view.Module);
        Assert.NotEmpty((IEnumerable<object>)view.ParameterBox.ItemsSource!);
        view.ParameterBox.SelectedIndex = ExpressionAssignments.Parameters(document, Catalog, module, view.Source).ToList().FindIndex(p => p.Parameter == parameter);
        Assert.Equal(parameter, view.Parameter);
        var (lo, hi) = ExpressionAssignments.DefaultEnds(document, Catalog, module, parameter);
        if (module != view.Source.Module || parameter != view.Source.Parameter)
        {
            Assert.Equal(ExpressionAssignments.Format(lo), view.MinBox.Text); // a new target starts on its own range, as SetDestination does
            Assert.Equal(ExpressionAssignments.Format(hi), view.MaxBox.Text);
        }
        Assert.Contains(ExpressionAssignments.Format(range.Low!.Value), view.RangeText.Text);
        Assert.Contains("Rango", view.RangeText.Text);

        view.SelectTarget(storedModule, view.Source.Parameter);
        Assert.Equal(storedMin, view.MinBox.Text ?? "");
        Assert.Equal(storedMax, view.MaxBox.Text ?? "");
        dialog.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void An_unchanged_dialog_says_so_and_sends_nothing()
    {
        var window = Open();
        var before = window.CurrentDocument!.ToBytes();
        var dialog = OpenDialog(window);

        Click(dialog.ApplyButton);

        Assert.Equal(ExpressionStatus.Unchanged, dialog.LastOutcome!.Status);
        Assert.Contains("No hay cambios", dialog.MessageText.Text);
        Assert.True(window.CurrentDocument!.ToBytes().SequenceEqual(before));
        Assert.False(window.CurrentDirtyForTest);
        Assert.False(window.UndoLastChange());
        dialog.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void Cancelar_closes_without_touching_the_preset()
    {
        var window = Open();
        var before = window.CurrentDocument!.ToBytes();
        var (module, parameter, _) = Numeric(window.CurrentDocument!);
        var dialog = OpenDialog(window);
        dialog.Rows[0].SelectTarget(module, parameter);

        Click(dialog.CancelButton);

        Assert.Null(window.ExpressionWindowForTest);
        Assert.True(window.CurrentDocument!.ToBytes().SequenceEqual(before));
        Assert.False(window.CurrentDirtyForTest);
        window.Close();
    }

    [AvaloniaFact]
    public void A_live_dialog_hands_the_change_to_the_live_edit_path_once_and_says_it_goes_to_the_pedal()
    {
        MacText.SetLanguage("es", persist: false);
        var document = new PresetDocument(File.ReadAllBytes(Chocolate()));
        var (module, parameter, range) = Numeric(document);
        int calls = 0;
        PresetDocument? sent = null;
        // The editor's Edit for the live preset: the candidate goes to the pedal's queue (LiveEditing) instead of into the document.
        Action<Action<PresetDocument>> liveEdit = mutate => { calls++; sent = new PresetDocument(document.ToBytes()); mutate(sent); };
        ExpressionOutcome? reported = null;
        var dialog = new ExpressionWindow(document, Catalog, liveEdit, ExpressionMode.Live, document.Name, o => reported = o);
        var view = dialog.Rows[0];
        view.SelectTarget(module, parameter);
        view.MaxText = ExpressionAssignments.Format((range.Low!.Value + range.High!.Value) / 2);

        Assert.Contains("se envía al pedal", dialog.HintText.Text);
        Click(dialog.ApplyButton);

        Assert.Equal(1, calls);
        Assert.NotNull(reported);
        Assert.Equal(ExpressionStatus.Applied, reported!.Status);
        Assert.Equal((module, parameter), (sent!.Expression.Single(a => a.Slot == view.Slot).Module, sent.Expression.Single(a => a.Slot == view.Slot).Parameter));
    }

    [AvaloniaFact]
    public void A_refusal_of_the_live_path_is_shown_in_the_dialog_and_leaves_it_open()
    {
        MacText.SetLanguage("es", persist: false);
        var document = new PresetDocument(File.ReadAllBytes(Chocolate()));
        var (module, parameter, _) = Numeric(document);
        Action<Action<PresetDocument>> refusing = _ => throw new InvalidOperationException("El pedal no acepta este cambio.");
        var dialog = new ExpressionWindow(document, Catalog, refusing, ExpressionMode.Live, document.Name);
        dialog.Rows[0].SelectTarget(module, parameter);

        Click(dialog.ApplyButton);

        Assert.Equal(ExpressionStatus.Failed, dialog.LastOutcome!.Status);
        Assert.Contains("El pedal no acepta este cambio", dialog.MessageText.Text);
        Assert.Contains("No se cambió nada", dialog.MessageText.Text);
    }

    [AvaloniaTheory]
    [InlineData("Live", "Active GP-200 preset", "Preset activo de la GP-200")]
    [InlineData("Local", "local copy", "copia local")]
    [InlineData("Offline", "Not connected to the GP-200", "Sin conexión con la GP-200")]
    public void The_hint_says_where_the_change_goes_in_both_languages(string modeName, string english, string spanish)
    {
        var mode = Enum.Parse<ExpressionMode>(modeName);
        try
        {
            MacText.SetLanguage("es", persist: false);
            Assert.Contains(spanish, ExpressionWindow.Hint(mode));
            MacText.SetLanguage("en", persist: false);
            Assert.Contains(english, ExpressionWindow.Hint(mode));
        }
        finally { MacText.SetLanguage("es", persist: false); }
    }

    [AvaloniaFact]
    public void The_dialog_is_in_English_when_the_app_is()
    {
        var window = Open("en");
        var dialog = OpenDialog(window);

        var texts = dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("EXP 1 · Mode A", texts);
        Assert.Contains("EXP 1 · Mode B", texts);
        Assert.Contains("Target", texts);
        Assert.Contains("Block", texts);
        Assert.Contains("Parameter", texts);
        Assert.Contains("Min", texts);
        Assert.Contains("Max", texts);
        Assert.Contains("Apply", texts);
        Assert.Contains("Cancel", texts);
        Assert.StartsWith("Expression (EXP)", dialog.Title);
        Assert.Contains("Not connected", dialog.HintText.Text);

        var (module, parameter, range) = Numeric(window.CurrentDocument!);
        dialog.Rows[0].SelectTarget(module, parameter);
        dialog.Rows[0].MaxText = ExpressionAssignments.Format(range.High!.Value + 1);
        Click(dialog.ApplyButton);
        Assert.Contains("is outside the range", dialog.MessageText.Text);
        Assert.Contains("Nothing was changed", dialog.MessageText.Text);
        dialog.Close();
        MacText.SetLanguage("es", persist: false);
        window.Close();
    }

    [AvaloniaFact]
    public void A_switch_or_menu_target_shows_its_choices_instead_of_a_number_box_and_applies_the_chosen_value()
    {
        var window = Open();
        var document = window.CurrentDocument!;
        (byte Module, ushort Parameter, ExpressionRange Range)? choice = null;
        foreach (var module in ExpressionAssignments.Modules(document, Catalog).Where(m => m.Module != ExpressionAssignments.None))
            foreach (var parameter in ExpressionAssignments.Parameters(document, Catalog, module.Module))
                if (choice is null && ExpressionAssignments.RangeOf(document, Catalog, module.Module, parameter.Parameter) is { IsChoice: true, Choices.Count: >= 2 } range)
                    choice = (module.Module, parameter.Parameter, range);
        Assert.NotNull(choice);
        var dialog = OpenDialog(window);
        var view = dialog.Rows[0];

        view.SelectTarget(choice.Value.Module, choice.Value.Parameter);

        Assert.True(view.MaxChoice.IsVisible);
        Assert.True(view.MinChoice.IsVisible);
        Assert.False(view.MaxBox.IsVisible);
        Assert.Equal(choice.Value.Range.Choices.Count, ((IEnumerable<object>)view.MaxChoice.ItemsSource!).Count());
        int stored = view.MaxChoice.SelectedIndex; // SetDestination starts on the parameter's maximum
        int other = stored == 0 ? 1 : 0;
        view.MaxChoice.SelectedIndex = other;
        Click(dialog.ApplyButton);

        Assert.Null(window.ExpressionWindowForTest);
        Assert.Equal(choice.Value.Range.Choices[other].Value, window.CurrentDocument!.Expression.Single(a => a.Slot == view.Slot).End1);
        window.Close();
    }
}
