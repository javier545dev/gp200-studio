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
    /// A named scene is a row of two TextBlocks (letter, name): its letter is the first one.
    internal static string? TextOf(Button button) => button.Content as string ?? (button.Content as TextBlock)?.Text
        ?? (button.Content as Panel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text;

    /// <summary>The name shown next to a scene letter, or null when the button shows the letter alone.</summary>
    internal static TextBlock? NameBlock(Button button) =>
        (button.Content as Panel)?.Children.OfType<TextBlock>().SingleOrDefault(t => Equals(t.Tag, "scene-name") && t.IsVisible);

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

    // Artboard 04 .sc (L6): every stored scene shows <b>letter</b> 6 px <span>name</span> (name 11.5 px / 600 in the
    // button's ink), pressed or not; letters the song does not store or name stay a bare letter.
    [AvaloniaFact]
    public void Every_stored_scene_shows_its_name_from_the_song_next_to_its_letter()
    {
        MacText.SetLanguage("es", persist: false);
        var toolbar = new SceneToolbar();
        toolbar.SetStored(["A", "B", "C"], new Dictionary<string, string> { ["A"] = "Ritmo seco", ["B"] = "Línea principal", ["D"] = "Sin guardar" });
        Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "H"], toolbar.Buttons.Select(TextOf));
        Assert.Equal(["Ritmo seco", "Línea principal", null, null, null, null, null, null], toolbar.Buttons.Select(b => NameBlock(b)?.Text));

        var row = Assert.IsAssignableFrom<StackPanel>(toolbar.Buttons[0].Content);
        Assert.Equal(6, row.Spacing);
        Assert.Equal(Avalonia.Layout.VerticalAlignment.Center, row.VerticalAlignment);
        var letter = row.Children.OfType<TextBlock>().First();
        Assert.Equal(Avalonia.Media.FontWeight.ExtraBold, letter.FontWeight);
        var name = NameBlock(toolbar.Buttons[0])!;
        Assert.Equal(11.5, name.FontSize);
        Assert.Equal(Avalonia.Media.FontWeight.SemiBold, name.FontWeight);
        Assert.Equal(Avalonia.Media.TextTrimming.CharacterEllipsis, name.TextTrimming);
        Assert.Equal(150, name.MaxWidth);
        Assert.Contains("Ritmo seco", ToolTip.GetTip(toolbar.Buttons[0]) as string);
        Assert.Equal("Escena A Ritmo seco", Avalonia.Automation.AutomationProperties.GetName(toolbar.Buttons[0]));
        // Unstored and unnamed letters: the factory's centred TextBlock, as before.
        Assert.IsType<TextBlock>(toolbar.Buttons[2].Content);
        Assert.IsType<TextBlock>(toolbar.Buttons[3].Content);
        Assert.Equal("Escena D", Avalonia.Automation.AutomationProperties.GetName(toolbar.Buttons[3]));

        // Pressing a scene keeps every name; only the pressed one turns amber.
        Click(toolbar.Buttons[1]);
        Assert.Equal("Ritmo seco", NameBlock(toolbar.Buttons[0])?.Text);
        Assert.Equal("Línea principal", NameBlock(toolbar.Buttons[1])?.Text);
        Assert.Same(UiTheme.AccentInk, toolbar.Buttons[1].Foreground);
        Assert.Same(UiTheme.Text, toolbar.Buttons[0].Foreground);
        Click(toolbar.BaseButton);
        Assert.Equal("Ritmo seco", NameBlock(toolbar.Buttons[0])?.Text);

        // Pedal-only scenes (no song spec): letters only.
        toolbar.SetStored(["A", "B"]);
        Assert.All(toolbar.Buttons, b => Assert.Null(NameBlock(b)));
        Assert.All(toolbar.Buttons, b => Assert.IsType<TextBlock>(b.Content));
    }

    // L6: when the bar is too narrow the names shrink with an ellipsis down to a minimum, then the letters show alone.
    [AvaloniaFact]
    public void Names_shrink_with_an_ellipsis_and_give_way_to_the_letters_alone()
    {
        var toolbar = new SceneToolbar();
        var labels = Enumerable.Range(0, 8).ToDictionary(i => ((char)('A' + i)).ToString(), i => $"Escena número {i} con nombre largo");
        toolbar.SetStored(labels.Keys, labels);
        var host = new Window { Width = 2400, Height = 200, Content = toolbar };
        host.Show();
        host.UpdateLayout();
        toolbar.Measure(Size.Infinity);
        var names = toolbar.Buttons.Select(b => NameBlock(b)!).ToList();
        Assert.All(names, n => Assert.Equal(150, n.MaxWidth));
        double roomy = toolbar.DesiredSize.Width;

        toolbar.Measure(new Size(roomy - 400, 40));
        Assert.True(toolbar.DesiredSize.Width <= roomy - 400 + 0.5, $"desired {toolbar.DesiredSize.Width}, available {roomy - 400}");
        Assert.All(names, n => Assert.True(n.IsVisible && n.MaxWidth < 150 && n.MaxWidth >= SceneToolbar.NameMinWidth, $"name max {n.MaxWidth}"));

        toolbar.Measure(new Size(300, 40));
        Assert.All(toolbar.Buttons, b => Assert.Null(NameBlock(b)));
        Assert.Contains(labels["A"], ToolTip.GetTip(toolbar.Buttons[0]) as string);

        toolbar.Measure(Size.Infinity);
        Assert.All(names, n => Assert.True(n.IsVisible && n.MaxWidth == 150));
        host.Close();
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

        Assert.Equal("A", TextOf(toolbar.Buttons[0]));
        Assert.Equal("Ritmo seco", NameBlock(toolbar.Buttons[0])?.Text);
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
        Assert.DoesNotContain(EditorWindow.BuildSceneSummary(set, null, compact: false).GetLogicalDescendants().OfType<Border>(), b => b.Classes.Contains("dchip"));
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

    // L6: in the window the explanation trims first; only then do the names shrink, and the letters are never pushed.
    [AvaloniaFact]
    public void The_explanation_trims_before_the_names_and_never_pushes_the_buttons()
    {
        MacText.SetLanguage("es", persist: false);
        var scenes = string.Join(",", Enumerable.Range(0, 8).Select(i => $"\"{(char)('A' + i)}\": {{ \"label\": \"Parte {i} con un nombre largo\", \"changes\": {{ }} }}"));
        (EditorWindow Window, SceneToolbar Toolbar, Border Bar, ContentControl Summary, List<TextBlock> Names) Open(double width)
        {
            var window = new EditorWindow([], autoConnect: false) { Width = width, Height = 900 };
            var song = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(
                $"{{ \"blocks\": {{ \"DST\": {{ \"on\": false }} }}, \"scenes\": {{ {scenes} }} }}")!;
            window.AddImportedSong(window.ExportCurrentBytes(), "ocho-escenas.prst", song);
            window.RenderDocumentForTests();
            window.Show();
            window.LibraryPanelForTest!.RequestCollapse();
            window.UpdateLayout();
            var bar = (Border)window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "SceneBar");
            var summary = bar.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "SceneSummary");
            var names = window.SceneToolbar.Buttons.Select(b => NameBlock(b)!).ToList();
            Assert.All(names, n => Assert.NotNull(n));
            return (window, window.SceneToolbar, bar, summary, names);
        }
        double Natural(TextBlock t)
        {
            var probe = new TextBlock { Text = t.Text, FontSize = t.FontSize, FontWeight = t.FontWeight, FontFamily = t.FontFamily };
            probe.Measure(Size.Infinity);
            return Math.Min(150, probe.DesiredSize.Width);
        }
        double X(Control c, Control bar) => c.TranslatePoint(default, bar)!.Value.X;

        var wide = Open(2600);
        Assert.All(wide.Names, n => Assert.Equal(Natural(n), n.Bounds.Width, 1));
        double toolbarRight = X(wide.Toolbar, wide.Bar) + wide.Toolbar.Bounds.Width;
        Assert.True(wide.Summary.Bounds.Width > 100, $"summary {wide.Summary.Bounds.Width}");
        double pad = ((Control)wide.Bar.Child!).Margin.Right;
        double outside = wide.Window.Bounds.Width - wide.Bar.Bounds.Width; // rail and anything else beside the bar
        wide.Window.Close();

        // Room for the buttons and 40 px of explanation: the explanation trims, the names keep their width.
        var roomy = Open(outside + toolbarRight + 10 + 40 + pad);
        Assert.All(roomy.Names, n => Assert.Equal(Natural(n), n.Bounds.Width, 1));
        Assert.True(roomy.Summary.Bounds.Width is > 30 and < 50, $"summary {roomy.Summary.Bounds.Width} at x {X(roomy.Summary, roomy.Bar)}, toolbar right {X(roomy.Toolbar, roomy.Bar) + roomy.Toolbar.Bounds.Width} (wide {toolbarRight}), bar {roomy.Bar.Bounds.Width}, pad {((Control)roomy.Bar.Child!).Margin.Right} (wide {pad}), window {roomy.Window.Bounds.Width}");
        var lead = roomy.Summary.GetVisualDescendants().OfType<TextBlock>().First();
        Assert.Equal(Avalonia.Media.TextTrimming.CharacterEllipsis, lead.TextTrimming);
        roomy.Window.Close();

        // 260 px less: no explanation left, the names shrink and every letter stays inside the bar.
        var narrow = Open(outside + toolbarRight + 10 + 40 + pad - 260);
        var names = narrow.Names;
        Assert.True(narrow.Summary.Bounds.Width <= 1, $"summary {narrow.Summary.Bounds.Width} at {X(narrow.Summary, narrow.Bar)}, toolbar {X(narrow.Toolbar, narrow.Bar)}+{narrow.Toolbar.Bounds.Width} desired {narrow.Toolbar.DesiredSize.Width}, bar {narrow.Bar.Bounds.Width}, names {string.Join(",", names.Select(n => $"{n.Bounds.Width:0.#}/{n.MaxWidth}/{Natural(n):0.#}"))}");
        Assert.True(names.Sum(n => n.Bounds.Width) < names.Sum(Natural) - 150, "names did not shrink");
        Assert.All(names, n => Assert.True(n.IsVisible && n.MaxWidth < 150 && n.TextTrimming == Avalonia.Media.TextTrimming.CharacterEllipsis));
        var last = narrow.Toolbar.Buttons[7];
        pad = ((Control)narrow.Bar.Child!).Margin.Right;
        Assert.True(X(last, narrow.Bar) + last.Bounds.Width <= narrow.Bar.Bounds.Width - pad + 0.5, $"H ends at {X(last, narrow.Bar) + last.Bounds.Width}, bar {narrow.Bar.Bounds.Width}");
        Assert.Contains("Parte 7 con un nombre largo", ToolTip.GetTip(last) as string);
        narrow.Window.Close();
    }

    [Fact]
    public void The_button_shows_the_short_scene_name_and_keeps_the_description_for_the_tooltip()
    {
        Assert.Equal("Dry rhythm", SceneToolbar.ShortName("Dry rhythm: MOD off, DLY mix 8"));
        Assert.Equal("Solo/level boost", SceneToolbar.ShortName("Solo/level boost: VOL Volume 95"));
        Assert.Equal("Big chorus", SceneToolbar.ShortName("Big chorus — MOD Depth 65"));
        Assert.Equal("Ritmo seco", SceneToolbar.ShortName("Ritmo seco"));
    }
}
