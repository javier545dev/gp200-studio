using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/main-fidelity.md L7: clicking a block (or the inspector's model selector) opens the effect picker.</summary>
[Collection("UiLanguage")]
public sealed class EffectPickerTests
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

    static EditorWindow Open()
    {
        MacText.SetLanguage("es", persist: false);
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([Chocolate()], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static EditorWorkspace Workspace(Window window) => window.GetVisualDescendants().OfType<EditorWorkspace>().Single();

    /// <summary>A block with several models that is not the selected one.</summary>
    static ChainBlock OtherTile(EditorWorkspace workspace) =>
        workspace.Flow!.Tiles.First(t => t.Module != workspace.SelectedModule && CatalogRuntime.Current.ForModule(t.Module).Length > 3);

    static Point Centre(Control control, Window window, double dx = 0) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2 + dx, Math.Min(40, control.Bounds.Height / 2)), window)!.Value;

    static void PointerClick(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
    }

    static EffectPicker OpenOnTile(EditorWindow window, out byte module)
    {
        var tile = OtherTile(Workspace(window));
        module = tile.Module;
        PointerClick(window, Centre(tile, window));
        return Workspace(window).Picker!;
    }

    static void Key(Control target, Key key) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = target });

    [AvaloniaFact]
    public void Clicking_a_tile_selects_it_and_opens_the_picker_with_its_models_and_the_current_one_marked()
    {
        var window = Open();
        var picker = OpenOnTile(window, out var module);
        var workspace = Workspace(window);

        Assert.Equal(module, workspace.SelectedModule);
        Assert.NotNull(picker);
        Assert.True(picker.IsOpen);
        Assert.Equal(module, picker.Module);
        var models = CatalogRuntime.Current.ForModule(module);
        Assert.Equal(models.Select(a => a.Code), picker.Visible.Select(a => a.Code));
        Assert.Equal($"{PresetDocument.Modules[module]} · {models.Length} modelos", picker.HeaderText);
        Assert.Equal(window.CurrentDocument!.GetEffect(module).Code, picker.MarkedCode);
        Assert.True(picker.Search.IsFocused);
        window.Close();
    }

    [AvaloniaFact]
    public void Dragging_a_tile_does_not_open_the_picker()
    {
        var window = Open();
        var tile = OtherTile(Workspace(window));
        var start = Centre(tile, window);
        var end = Centre(tile, window, 30);

        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        window.UpdateLayout();

        Assert.True(Workspace(window).Picker is not { IsOpen: true });
        window.Close();
    }

    [AvaloniaFact]
    public void The_search_box_filters_by_name_and_the_arrows_move_the_highlight()
    {
        var window = Open();
        var picker = OpenOnTile(window, out var module);
        var models = CatalogRuntime.Current.ForModule(module);
        // The current model starts highlighted; the arrows move one row and stop at the ends.
        int index = Array.FindIndex(models, a => a.Code == picker.MarkedCode);
        Assert.Equal(models[index].Code, picker.Highlighted!.Code);
        Key(picker.Search, Avalonia.Input.Key.Down);
        index = Math.Min(index + 1, models.Length - 1);
        Assert.Equal(models[index].Code, picker.Highlighted!.Code);
        Key(picker.Search, Avalonia.Input.Key.Up);
        Key(picker.Search, Avalonia.Input.Key.Up);
        index = Math.Max(index - 2, 0);
        Assert.Equal(models[index].Code, picker.Highlighted!.Code);

        var term = models[^1].Name[..Math.Min(4, models[^1].Name.Length)];
        picker.Search.Text = term;
        Assert.NotEmpty(picker.Visible);
        Assert.All(picker.Visible, a => Assert.Contains(term, a.Name, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(models.Count(a => a.Name.Contains(term, StringComparison.OrdinalIgnoreCase)), picker.Visible.Count);
        Assert.Equal(picker.Visible[0].Code, picker.Highlighted!.Code);
        window.Close();
    }

    [AvaloniaFact]
    public void Enter_applies_the_highlighted_model_like_the_combo_closes_and_keeps_the_block_selected()
    {
        var window = Open();
        var picker = OpenOnTile(window, out var module);
        var other = CatalogRuntime.Current.ForModule(module).First(a => a.Code != window.CurrentDocument!.GetEffect(module).Code);
        picker.Search.Text = other.Name;
        while (picker.Highlighted!.Code != other.Code) Key(picker.Search, Avalonia.Input.Key.Down);

        Key(picker.Search, Avalonia.Input.Key.Enter);

        Assert.Equal(other.Code, window.CurrentDocument!.GetEffect(module).Code);
        Assert.False(picker.IsOpen);
        Assert.Equal(module, Workspace(window).SelectedModule);
        Assert.True(Workspace(window).Picker is not { IsOpen: true });
        window.Close();
    }

    [AvaloniaFact]
    public void Clicking_a_row_applies_that_model()
    {
        var window = Open();
        var picker = OpenOnTile(window, out var module);
        var other = picker.Visible.First(a => a.Code != window.CurrentDocument!.GetEffect(module).Code);

        picker.Choose(other);

        Assert.Equal(other.Code, window.CurrentDocument!.GetEffect(module).Code);
        Assert.False(picker.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void Escape_closes_the_picker_without_changes()
    {
        var window = Open();
        var picker = OpenOnTile(window, out var module);
        var before = window.CurrentDocument!.GetEffect(module).Code;
        Key(picker.Search, Avalonia.Input.Key.Down);

        Key(picker.Search, Avalonia.Input.Key.Escape);

        Assert.False(picker.IsOpen);
        Assert.Equal(before, window.CurrentDocument!.GetEffect(module).Code);
        Assert.Equal(module, Workspace(window).SelectedModule);
        window.Close();
    }

    [AvaloniaFact]
    public void The_inspector_model_selector_opens_the_same_picker_under_it()
    {
        var window = Open();
        var workspace = Workspace(window);
        var selector = workspace.ModelSelector!;

        PointerClick(window, Centre(selector, window));

        // The window may redraw the workspace on the press: the picker opens under the selector shown now.
        var shown = Workspace(window);
        var picker = shown.Picker;
        Assert.NotNull(picker);
        Assert.True(picker.IsOpen);
        Assert.Same(shown.ModelSelector, picker.Anchor);
        Assert.False(shown.ModelSelector!.IsDropDownOpen);
        Assert.Equal(workspace.SelectedModule, picker.Module);
        Assert.Equal("Modelo", Avalonia.Automation.AutomationProperties.GetName(shown.ModelSelector));
        Assert.Equal(window.CurrentDocument!.GetEffect(picker.Module).Code, picker.MarkedCode);
        window.Close();
    }

    [AvaloniaFact]
    public void Opening_the_selector_from_the_keyboard_shows_the_picker_instead_of_the_list()
    {
        var window = Open();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var workspace = Workspace(window);
        var selector = workspace.ModelSelector!;

        Key(selector, Avalonia.Input.Key.F4);

        Assert.False(selector.IsDropDownOpen);
        Assert.True(workspace.Picker is { IsOpen: true });
        Assert.Same(selector, workspace.Picker!.Anchor);
        window.Close();
    }

    [AvaloniaFact]
    public void A_drop_down_opened_any_other_way_closes_and_shows_the_picker()
    {
        var window = Open();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var workspace = Workspace(window);
        var selector = workspace.ModelSelector!;

        selector.IsDropDownOpen = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Same(workspace, Workspace(window));
        Assert.False(selector.IsDropDownOpen);
        Assert.True(workspace.Picker is { IsOpen: true });
        Assert.Same(selector, workspace.Picker!.Anchor);
        window.Close();
    }

    [AvaloniaFact]
    public void The_picker_speaks_english()
    {
        var window = Open();
        MacText.SetLanguage("en", persist: false);
        try
        {
            var picker = OpenOnTile(window, out var module);
            Assert.Equal($"{PresetDocument.Modules[module]} · {CatalogRuntime.Current.ForModule(module).Length} models", picker.HeaderText);
            Assert.Equal("Search model", picker.Search.Watermark);
        }
        finally
        {
            MacText.SetLanguage("es", persist: false);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Home_End_and_the_page_keys_jump_through_the_list_without_stealing_the_search_caret()
    {
        var window = Open();
        var picker = OpenOnTile(window, out var module);
        var models = CatalogRuntime.Current.ForModule(module);

        Key(picker.Search, Avalonia.Input.Key.End);
        Assert.Equal(models[^1].Code, picker.Highlighted!.Code);
        Key(picker.Search, Avalonia.Input.Key.Home);
        Assert.Equal(models[0].Code, picker.Highlighted!.Code);
        Key(picker.Search, Avalonia.Input.Key.PageDown);
        Assert.Equal(models[Math.Min(EffectPicker.PageStep, models.Length - 1)].Code, picker.Highlighted!.Code);
        Key(picker.Search, Avalonia.Input.Key.PageUp);
        Assert.Equal(models[0].Code, picker.Highlighted!.Code);

        // With text in the search box Home and End belong to the caret: the highlight stays.
        picker.Search.Text = models[0].Name[..1];
        var before = picker.Highlighted!.Code;
        Key(picker.Search, Avalonia.Input.Key.End);
        Assert.Equal(before, picker.Highlighted!.Code);
        window.Close();
    }
}
