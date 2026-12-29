using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Main window fidelity T1 (odd/tasks/main-fidelity.md S3): the scene bar of artboard 04.</summary>
[Collection("UiLanguage")]
public sealed class SceneBarTests
{
    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>The label of a factory button (REVIEW.md section 10: a centred TextBlock, never a bare string).</summary>
    internal static string? TextOf(Button button) => button.Content as string ?? (button.Content as TextBlock)?.Text;

    [AvaloniaFact]
    public void The_scene_bar_shows_base_and_the_letters_a_to_h_with_base_active()
    {
        MacText.SetLanguage("es", persist: false);
        var toolbar = new SceneToolbar();
        Assert.Equal("BASE", TextOf(toolbar.BaseButton));
        Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "H"], toolbar.Buttons.Select(TextOf));
        Assert.All(toolbar.Buttons, b => Assert.True(b.IsVisible));
        Assert.Same(UiTheme.Accent, toolbar.BaseButton.Background);
        Assert.All(toolbar.Buttons, b => Assert.NotSame(UiTheme.Accent, b.Background));
    }

    [AvaloniaFact]
    public void Letters_with_no_stored_scene_are_dimmed()
    {
        var toolbar = new SceneToolbar();
        toolbar.SetStored(["A", "B", "C", "D"]);
        Assert.Same(UiTheme.Text, toolbar.Buttons[0].Foreground);
        Assert.Same(UiTheme.Text3, toolbar.Buttons[4].Foreground);
        Assert.Same(UiTheme.Text3, toolbar.Buttons[7].Foreground);
    }

    [AvaloniaFact]
    public void Without_a_device_a_letter_previews_its_scene_and_base_returns()
    {
        var toolbar = new SceneToolbar();
        var shown = new List<string?>();
        toolbar.Preview = shown.Add;

        Click(toolbar.Buttons[1]);
        Assert.Same(UiTheme.Accent, toolbar.Buttons[1].Background);
        Assert.NotSame(UiTheme.Accent, toolbar.BaseButton.Background);
        Click(toolbar.BaseButton);

        Assert.Equal(["B", null], shown);
        Assert.Same(UiTheme.Accent, toolbar.BaseButton.Background);
    }

    [AvaloniaFact]
    public void The_enable_toggle_only_shows_with_a_custom_gp200_connected()
    {
        MacText.SetLanguage("es", persist: false);
        var toolbar = new SceneToolbar();
        Assert.False(toolbar.Toggle.IsVisible);
        toolbar.Session(custom: true, ready: true, slot: 0);
        Assert.True(toolbar.Toggle.IsVisible);
        Assert.Equal("Activar escenas", toolbar.Toggle.Content);
    }

    [AvaloniaFact]
    public async Task On_the_device_base_recalls_the_active_scene_again_to_return_to_base()
    {
        var toolbar = new SceneToolbar();
        toolbar.Session(custom: true, ready: true, slot: 0);
        toolbar.Confirm(EditorWindow.SceneStatus(1));
        var commands = new List<int>();
        toolbar.Execute = command => { commands.Add(command); return Task.FromResult(5); };
        Assert.Same(UiTheme.Accent, toolbar.Buttons[1].Background);

        await toolbar.ReturnToBaseForTestAsync();

        Assert.Equal([SceneToolbar.RecallCommandFor(1)], commands);
        Assert.Same(UiTheme.Accent, toolbar.BaseButton.Background);
    }

    [AvaloniaFact]
    public void The_window_scene_bar_has_the_caption_the_buttons_and_the_explanation()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        var bar = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "SceneBar");
        // The summary is one line with a bold lead (Fable review S7): its text lives in the TextBlock's runs.
        var texts = bar.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Inlines is { Count: > 0 } ? string.Concat(t.Inlines.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text).ToList();
        Assert.Contains("ESCENAS", texts);
        Assert.Contains(texts, t => t?.Contains("es el preset guardado") == true);
        Assert.Contains(bar.GetVisualDescendants().OfType<Button>(), b => TextOf(b) == "BASE" && b.IsVisible);
        Assert.Equal(UiTheme.SceneBarHeight, bar.Bounds.Height, 1);
        window.Close();
    }

    // Fable review S3 / section 10: 28 high (Height = MinHeight), horizontal-only padding, centred TextBlock label.
    [AvaloniaFact]
    public void Scene_buttons_follow_the_button_rules_of_the_artboard()
    {
        var toolbar = new SceneToolbar();
        toolbar.SetStored(["A", "B", "C", "D"]);
        foreach (var button in toolbar.Buttons.Prepend(toolbar.BaseButton))
        {
            Assert.Equal(28, button.Height);
            Assert.Equal(28, button.MinHeight);
            Assert.Equal(0, button.Padding.Top);
            Assert.Equal(0, button.Padding.Bottom);
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center, button.HorizontalContentAlignment);
            Assert.Equal(Avalonia.Layout.VerticalAlignment.Center, button.VerticalContentAlignment);
            var label = Assert.IsType<TextBlock>(button.Content);
            Assert.True(double.IsNaN(label.LineHeight) || label.LineHeight == 0, "a LineHeight lifts the label");
            Assert.Equal(Avalonia.Layout.VerticalAlignment.Center, label.VerticalAlignment);
            Assert.Equal(new Avalonia.CornerRadius(7), button.CornerRadius);
        }
        Assert.Equal(10, toolbar.Buttons[0].Padding.Left);
        Assert.Equal(9, toolbar.Buttons[4].Padding.Left);
    }

    // Fable review S5: while the pedal's active scene has uncaptured edits it shows acc-bg, acc text and a dashed border.
    [AvaloniaFact]
    public async Task An_edited_scene_on_the_pedal_shows_the_dashed_editing_state_until_it_is_captured()
    {
        var toolbar = new SceneToolbar();
        toolbar.Session(custom: true, ready: true, slot: 0);
        toolbar.Confirm(EditorWindow.SceneStatus(1));
        Assert.False(toolbar.EditingFrames[1].IsVisible);

        toolbar.MarkEdited();

        Assert.Same(UiTheme.AccentBg, toolbar.Buttons[1].Background);
        Assert.Same(UiTheme.Accent, toolbar.Buttons[1].Foreground);
        var frame = toolbar.EditingFrames[1];
        Assert.True(frame.IsVisible);
        Assert.Equal([3.0, 2.0], frame.StrokeDashArray!);
        Assert.Same(UiTheme.Accent, frame.Stroke);
        Assert.Equal(7, frame.RadiusX);
        Assert.All(toolbar.EditingFrames.Where((_, i) => i != 1), f => Assert.False(f.IsVisible));

        toolbar.Execute = command => Task.FromResult(EditorWindow.SceneStatus(1));
        await toolbar.CaptureForTestAsync(1, releasedInside: true);
        Assert.False(frame.IsVisible);
        Assert.Same(UiTheme.Accent, toolbar.Buttons[1].Background);
    }

    [AvaloniaFact]
    public void Editing_the_preset_without_a_pedal_scene_is_not_a_scene_edit()
    {
        var toolbar = new SceneToolbar();
        toolbar.SetStored(["A"]);
        Click(toolbar.Buttons[0]); // preview only
        toolbar.MarkEdited();
        Assert.False(toolbar.EditingFrames[0].IsVisible);
        Assert.Same(UiTheme.Accent, toolbar.Buttons[0].Background);
    }

    // Artboard 04 .sc: the pressed scene shows <b>letter</b><span>name</span> (gap 6, name 11.5 px / 600 in the button's ink);
    // the other letters stay a bare letter.
    [AvaloniaFact]
    public void The_pressed_scene_shows_its_name_from_the_song_next_to_its_letter()
    {
        MacText.SetLanguage("es", persist: false);
        var toolbar = new SceneToolbar();
        toolbar.SetStored(["A", "B"], new Dictionary<string, string> { ["A"] = "Ritmo seco", ["B"] = "Línea principal" });
        Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "H"], toolbar.Buttons.Select(TextOf));

        Click(toolbar.Buttons[0]);
        var label = Assert.IsType<TextBlock>(toolbar.Buttons[0].Content);
        var runs = label.Inlines!.OfType<Avalonia.Controls.Documents.Run>().ToList();
        Assert.Equal(["A", "Ritmo seco"], runs.Select(r => r.Text));
        Assert.Equal(Avalonia.Media.FontWeight.ExtraBold, runs[0].FontWeight);
        Assert.Equal(11.5, runs[1].FontSize);
        Assert.Equal(Avalonia.Media.FontWeight.SemiBold, runs[1].FontWeight);
        var gap = Assert.IsAssignableFrom<Control>(label.Inlines.OfType<Avalonia.Controls.Documents.InlineUIContainer>().Single().Child);
        Assert.Equal(6, gap.Width);
        Assert.Same(UiTheme.AccentInk, toolbar.Buttons[0].Foreground);
        Assert.Equal("Escena A Ritmo seco", Avalonia.Automation.AutomationProperties.GetName(toolbar.Buttons[0]));
        Assert.Equal("B", TextOf(toolbar.Buttons[1]));
        Assert.Equal(10, toolbar.Buttons[0].Padding.Left);

        // Another scene: the name moves with the pressed letter; BASE: bare letters again.
        Click(toolbar.Buttons[1]);
        Assert.Equal("A", TextOf(toolbar.Buttons[0]));
        Assert.Empty(((TextBlock)toolbar.Buttons[0].Content!).Inlines!);
        Assert.Equal(["B", "Línea principal"], ((TextBlock)toolbar.Buttons[1].Content!).Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text));
        Click(toolbar.BaseButton);
        Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "H"], toolbar.Buttons.Select(TextOf));

        // A scene the song does not name (or does not store) keeps the bare letter when pressed.
        Click(toolbar.Buttons[4]);
        Assert.Equal("E", TextOf(toolbar.Buttons[4]));
    }

    // Artboard .scenes: caption, 10 px, the selector (4 px between buttons), 10 px, the summary; the picked scene's name
    // comes from the song spec and the summary keeps "Escena A · N cambios sobre BASE:" with the chips.
    [AvaloniaFact]
    public void The_window_shows_the_picked_scene_name_and_keeps_the_selector_where_the_artboard_puts_it()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1700, Height = 900 };
        var song = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""
            { "blocks": { "DST": { "on": false, "params": { "Gain": 40 } }, "DLY": { "on": true, "params": { "Mix": 20 } } },
              "scenes": { "A": { "label": "Ritmo seco", "changes": { "DST": { "on": true }, "DLY": { "params": { "Mix": 8 } } } } } }
            """)!;
        window.AddImportedSong(window.ExportCurrentBytes(), "con-escenas.prst", song);
        window.RenderDocumentForTests();
        window.Show();
        window.UpdateLayout();
        var bar = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "SceneBar");
        var toolbar = window.SceneToolbar;
        Assert.Same(UiTheme.Text3, toolbar.Buttons[1].Foreground); // B is not stored: dimmed
        Click(toolbar.Buttons[0]);
        window.UpdateLayout();

        Assert.Equal(["A", "Ritmo seco"], ((TextBlock)toolbar.Buttons[0].Content!).Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text));
        Assert.Contains(Texts(bar), t => t == "Escena A · 2 cambios sobre BASE:");
        Assert.Equal(2, bar.GetLogicalDescendants().OfType<Border>().Count(b => b.Classes.Contains("dchip")));

        double X(Control c) => c.TranslatePoint(default, bar)!.Value.X;
        var caption = bar.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "ESCENAS");
        Assert.Equal(16, X(caption), 0.5);
        Assert.Equal(X(caption) + caption.Bounds.Width + 10, X(toolbar.BaseButton), 0.5);
        Assert.Equal(X(toolbar.BaseButton) + toolbar.BaseButton.Bounds.Width + 4, X(toolbar.Buttons[0]), 0.5);
        Assert.Equal(X(toolbar.Buttons[0]) + toolbar.Buttons[0].Bounds.Width + 4, X(toolbar.Buttons[1]), 0.5);
        var summary = bar.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "SceneSummary");
        Assert.Equal(X(toolbar.Buttons[7]) + toolbar.Buttons[7].Bounds.Width + 10, X(summary), 0.5);
        // 28 px buttons centred in the 45 px row.
        Assert.Equal(28, toolbar.Buttons[0].Bounds.Height);
        Assert.Equal((bar.Bounds.Height - 1 - 28) / 2, toolbar.Buttons[0].TranslatePoint(default, bar)!.Value.Y, 0.75);
        window.Close();
    }

    static SceneSet Song() => SceneSet.FromSong((System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse("""
        { "blocks": { "DST": { "on": false, "params": { "Gain": 40 } }, "DLY": { "on": true, "params": { "Mix": 20, "Time": 400 } } },
          "scenes": { "A": { "label": "Solo", "changes": { "DST": { "on": true, "params": { "Gain": 55 } }, "DLY": { "params": { "Mix": 35, "Time": 500 } } } },
                      "B": { "label": "Clean", "changes": { } } } }
        """)!)!;

    static List<string> Texts(Control control) => control.GetSelfAndLogicalDescendants().OfType<TextBlock>()
        .Select(t => t.Inlines is { Count: > 0 } inlines ? string.Concat(inlines.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text ?? "").ToList();

    // Fable review S7: summary of the selected scene with its change chips (3 roomy, 2 compact, then "+N").
    [AvaloniaFact]
    public void The_scene_summary_lists_the_changes_of_the_selected_scene_as_chips()
    {
        MacText.SetLanguage("es", persist: false);
        var set = Song();
        var roomy = EditorWindow.BuildSceneSummary(set, "A", compact: false);
        var chips = roomy.GetLogicalDescendants().OfType<Border>().Where(b => b.Classes.Contains("dchip")).ToList();
        Assert.Equal(3, chips.Count);
        var texts = Texts(roomy);
        Assert.Contains(texts, t => t == "Escena A · 4 cambios sobre BASE:");
        Assert.Contains("DST se enciende", texts);
        Assert.Contains("DST Gain 40→55", texts);
        Assert.Contains("+1", texts);
        var chip = chips[0];
        Assert.Same(UiTheme.AccentBg, chip.Background);
        Assert.Equal(new Avalonia.Thickness(7, 2), chip.Padding);
        Assert.Equal(new Avalonia.CornerRadius(5), chip.CornerRadius);
        var struck = chips[1].GetLogicalDescendants().OfType<TextBlock>().Single().Inlines!.OfType<Avalonia.Controls.Documents.Run>().Single(r => r.Text == "40");
        Assert.Equal(Avalonia.Media.TextDecorations.Strikethrough, struck.TextDecorations);
        Assert.Same(UiTheme.Text2, struck.Foreground);

        var compact = EditorWindow.BuildSceneSummary(set, "A", compact: true);
        Assert.Equal(2, compact.GetLogicalDescendants().OfType<Border>().Count(b => b.Classes.Contains("dchip")));
        Assert.Contains("+2", Texts(compact));

        Assert.Contains("Escena B vacía: suena igual que BASE.", Texts(EditorWindow.BuildSceneSummary(set, "B", compact: false)));
        Assert.Empty(EditorWindow.BuildSceneSummary(set, null, compact: false).GetLogicalDescendants().OfType<Border>().Where(b => b.Classes.Contains("dchip")));
        Assert.Contains("BASE es el preset guardado. Elige una escena y verás qué cambia.", Texts(EditorWindow.BuildSceneSummary(set, null, compact: false)));
    }

    // Fable review S1 / G1: side padding 16 when the content area is at least 1168 px wide, 12 below.
    [AvaloniaTheory]
    [InlineData(1440, 12)]
    [InlineData(1700, 16)]
    public void The_scene_bar_padding_follows_the_compact_size_set(double width, double padding)
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = width, Height = 900 };
        window.Show();
        window.UpdateLayout();
        var bar = (Border)window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "SceneBar");
        Assert.Equal(padding, ((Control)bar.Child!).Margin.Left);
        Assert.Equal(padding, ((Control)bar.Child!).Margin.Right);
        window.Close();
    }
}
