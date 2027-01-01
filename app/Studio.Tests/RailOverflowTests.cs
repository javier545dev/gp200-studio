using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// The rail's "…" overflow menu, pins and user order (odd/tasks/studio-rail-overflow.md S1-S4), measured in a headless window.
/// Every test works on its own rail-layout.json (never the user's); no MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class RailOverflowTests
{
    sealed class FakeArea(string areaId) : AreaView(areaId, "", 600, 400)
    {
        internal string AreaId { get; } = areaId;
    }

    /// <summary>A window over a throwaway layout file; <c>MinHeight</c> is lifted so short screens can be simulated.</summary>
    sealed class Shell : IDisposable
    {
        readonly string folder = Directory.CreateTempSubdirectory("gp200-rail-ui-").FullName;
        readonly string previousPath = RailLayoutStore.DefaultPath;
        internal string LayoutFile => System.IO.Path.Combine(folder, "rail-layout.json");
        internal EditorWindow Window { get; }
        internal List<FakeArea> Created { get; } = [];

        internal Shell(double height = FullHeight, string? savedFile = null, string language = "es")
        {
            RailLayoutStore.DefaultPath = LayoutFile;
            if (savedFile is not null) File.WriteAllText(LayoutFile, savedFile);
            MacText.SetLanguage(language, persist: false);
            EditorWorkspace.ResetRememberedFlowHeights();
            Window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = height, MinHeight = 0 };
            Window.AreaFactoryForTest = area =>
            {
                var view = new FakeArea(area);
                Created.Add(view);
                return view;
            };
            Window.Show();
            Settle();
        }

        internal void Settle()
        {
            for (int i = 0; i < 3; i++)
            {
                Dispatcher.UIThread.RunJobs();
                Window.UpdateLayout();
            }
        }

        internal void Resize(double height)
        {
            Window.Height = height;
            Settle();
        }

        /// <summary>The persisted order and pins, read straight from the file.</summary>
        internal (string[] Order, string[] Pinned) Saved()
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(LayoutFile));
            string[] Read(string name) => [.. doc.RootElement.GetProperty(name).EnumerateArray().Select(e => e.GetString()!)];
            return (Read("order"), Read("pinned"));
        }

        public void Dispose()
        {
            Window.Close();
            RailLayoutStore.DefaultPath = previousPath;
            MacText.SetLanguage("es", persist: false);
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>A window tall enough for all 15 areas with no "…" button (it was 900 for 14 until "Conciertos" joined, odd/tasks/concert-mode.md T3).</summary>
    const double FullHeight = 1000;

    static readonly string[] DefaultTop = ["Editor", "NAM", "IR", "SnapTone", "FX Lab", "Footswitch", "Batería", "Efectos", "IA", "En vivo", "Historial", "Sincronizar", "Conciertos"];
    static readonly string[] Docked = ["Perfil", "Ajustes"];

    static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static Control Rail(Window window) => Named<Control>(window, "AreaRail");

    static string NameOf(Control control) => Avalonia.Automation.AutomationProperties.GetName(control) ?? "";

    /// <summary>Every button in the rail, top to bottom (the "…" button included, named "Más").</summary>
    static string[] RailButtons(Window window) => [.. Rail(window).GetVisualDescendants().OfType<Button>().Select(NameOf)];

    static string[] TopButtons(Window window) => [.. RailButtons(window).Where(name => !Docked.Contains(name))];

    static Button Entry(Window window, string label) =>
        Rail(window).GetVisualDescendants().OfType<Button>().Single(b => NameOf(b) == label);

    static string[] MarkedEntries(Window window) =>
        [.. Rail(window).GetVisualDescendants().OfType<Grid>()
            .Where(g => g.Children.OfType<Border>().Any(b => b.Classes.Contains("rail-bar") && b.IsVisible))
            .Select(g => NameOf(g.Children.OfType<Button>().Single()))];

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static void RightClick(Control control) => control.RaiseEvent(new ContextRequestedEventArgs());

    static void Press(Window window, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = window });

    static void PressOn(Control control, Key key) =>
        control.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = control });

    static string LabelOf(Button row) => NameOf(row);

    static Button MenuRow(HeaderMenu menu, string label) => menu.Rows.Single(row => LabelOf(row) == label);

    /// <summary>The rail label of the area behind a persisted id.</summary>
    static string LabelFor(string id) => id switch
    {
        "Editor" => "Editor", "Mx42NamWindow" => "NAM", "IrWindow" => "IR", "SnapToneImportWindow" => "SnapTone", "FxLabWindow" => "FX Lab",
        "SceneFootswitchSettings" => "Footswitch", "DrumGridWindow" => "Batería", "EffectsWindow" => "Efectos", "AiDraftWindow" => "IA",
        "LiveWindow" => "En vivo", "HistoryWindow" => "Historial", "SyncWindow" => "Sincronizar", "ConcertsWindow" => "Conciertos", _ => id,
    };

    static string IdFor(string label) => label switch
    {
        "Editor" => "Editor", "NAM" => "Mx42NamWindow", "IR" => "IrWindow", "SnapTone" => "SnapToneImportWindow", "FX Lab" => "FxLabWindow",
        "Footswitch" => "SceneFootswitchSettings", "Batería" => "DrumGridWindow", "Efectos" => "EffectsWindow", "IA" => "AiDraftWindow",
        "En vivo" => "LiveWindow", "Historial" => "HistoryWindow", "Sincronizar" => "SyncWindow", "Conciertos" => "ConcertsWindow", _ => label,
    };

    // ---------------------------------------------------------------- S1: overflow

    [AvaloniaFact]
    public void At_the_default_height_every_area_is_in_the_rail_and_there_is_no_more_button()
    {
        using var shell = new Shell(FullHeight);
        Assert.Equal([.. DefaultTop, .. Docked], RailButtons(shell.Window));
        Assert.Null(shell.Window.RailMoreMenu);
        Assert.DoesNotContain(Rail(shell.Window).GetVisualDescendants().OfType<Control>(), c => c.Name == "RailMore");
    }

    [AvaloniaFact]
    public void A_short_window_moves_the_areas_that_do_not_fit_into_the_more_button_and_keeps_the_docked_ones()
    {
        using var shell = new Shell(640);
        var window = shell.Window;
        var buttons = RailButtons(window);
        var shown = buttons.Where(name => name != "Más" && !Docked.Contains(name)).ToArray();
        Assert.NotEmpty(shown);
        Assert.True(shown.Length < DefaultTop.Length, $"nothing overflowed: {string.Join(",", shown)}");
        Assert.Equal(DefaultTop.Take(shown.Length), shown); // a prefix of the user's order
        // "…" closes the top group, Perfil and Ajustes stay docked below it, the logo stays on top.
        Assert.Equal([.. shown, "Más", .. Docked], buttons);
        Assert.NotNull(Named<Control>(window, "AppLogo"));
        var more = Named<Button>(window, "RailMore");
        Assert.Equal("Más", NameOf(more));
        var rail = Rail(window);
        double Top(Control c) => c.TranslatePoint(new Point(0, 0), rail)!.Value.Y;
        Assert.True(Top(more) + more.Bounds.Height <= Top(Entry(window, "Perfil")) + 0.5, "the … button overlaps the docked entries");
        Assert.True(Top(Entry(window, "Perfil")) + 50 + 2 + 50 <= rail.Bounds.Height + 0.5, "the docked entries are clipped");
        // The "…" button looks like the others: full rail width, 50 high, one icon over one label.
        Assert.Equal(50, more.Bounds.Height, 1);
        Assert.True(more.Bounds.Width >= UiTheme.RailWidth - 1);
        Assert.Equal("Más", Assert.Single(more.GetVisualDescendants().OfType<TextBlock>()).Text);
        Assert.Single(more.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
    }

    [AvaloniaFact]
    public void Resizing_recomputes_the_overflow_in_both_directions()
    {
        using var shell = new Shell(FullHeight);
        var window = shell.Window;
        Assert.Null(window.RailMoreMenu);

        shell.Resize(640);
        int small = TopButtons(window).Length;
        Assert.NotNull(window.RailMoreMenu);

        shell.Resize(560);
        Assert.True(TopButtons(window).Length < small, "a shorter window shows fewer areas");
        Assert.Contains("Más", TopButtons(window));

        shell.Resize(780);
        Assert.True(TopButtons(window).Length > small, "a taller window shows more areas");

        shell.Resize(FullHeight);
        Assert.Equal([.. DefaultTop, .. Docked], RailButtons(window));
        Assert.Null(window.RailMoreMenu);
    }

    [AvaloniaFact]
    public void The_more_menu_lists_the_hidden_areas_in_order_and_choosing_one_opens_it()
    {
        using var shell = new Shell(640);
        var window = shell.Window;
        var shown = TopButtons(window).Where(name => name != "Más").ToArray();
        string[] hidden = [.. DefaultTop.Skip(shown.Length)];
        var menu = Assert.IsType<HeaderMenu>(window.RailMoreMenu);
        Assert.Same(Named<Button>(window, "RailMore"), menu.Anchor);
        // Hidden areas first, in the rail's order; then a rule and "Personalizar barra…".
        Assert.Equal([.. hidden, "Personalizar barra…"], menu.Rows.Select(LabelOf));
        Assert.All(menu.Items.Take(hidden.Length), item => Assert.NotNull(item.Icon));

        Click(Named<Button>(window, "RailMore"));
        Assert.True(menu.IsOpen);
        Assert.Equal(0, menu.Highlighted);
        string target = hidden[^1];
        Click(MenuRow(menu, target));
        shell.Settle();
        Assert.False(menu.IsOpen);
        Assert.Equal(IdFor(target), Assert.IsType<FakeArea>(window.ActiveArea).AreaId);
    }

    [AvaloniaFact]
    public async Task A_hidden_selected_area_is_marked_in_the_menu_and_on_the_more_button()
    {
        using var shell = new Shell(640);
        var window = shell.Window;
        Assert.Equal(["Editor"], MarkedEntries(window));
        Assert.True(await window.NavigateAsync("SyncWindow"));
        shell.Settle();
        Assert.Equal(["Más"], MarkedEntries(window)); // Sincronizar is hidden: the marker moves to "…"
        Assert.Same(UiTheme.Text, Named<Button>(window, "RailMore").Foreground);
        var menu = window.RailMoreMenu!;
        var selected = Assert.Single(menu.Items, item => item.Selected);
        Assert.Equal("Sincronizar", selected.Label);
        var row = MenuRow(menu, "Sincronizar");
        Assert.Same(UiTheme.Accent, row.BorderBrush);
        Assert.Same(UiTheme.Text, row.Foreground);

        Assert.True(await window.NavigateAsync(null));
        shell.Settle();
        Assert.Equal(["Editor"], MarkedEntries(window));
        Assert.Same(UiTheme.Text2, Named<Button>(window, "RailMore").Foreground);
        Assert.DoesNotContain(window.RailMoreMenu!.Items, item => item.Selected);
    }

    [AvaloniaFact]
    public void The_more_menu_is_reachable_by_keyboard_like_the_header_menu()
    {
        using var shell = new Shell(640);
        var menu = shell.Window.RailMoreMenu!;
        Click(Named<Button>(shell.Window, "RailMore"));
        Assert.True(menu.IsOpen);
        PressOn(menu.Frame, Key.Down);
        Assert.Equal(1, menu.Highlighted);
        PressOn(menu.Frame, Key.End);
        Assert.Equal(menu.Rows.Count - 1, menu.Highlighted);
        PressOn(menu.Frame, Key.Escape);
        Assert.False(menu.IsOpen);
        Click(Named<Button>(shell.Window, "RailMore"));
        PressOn(menu.Frame, Key.Enter); // first hidden area
        shell.Settle();
        Assert.NotNull(shell.Window.ActiveArea);
    }

    [AvaloniaFact]
    public void The_more_menu_is_the_themed_dropdown_and_opens_beside_the_rail()
    {
        using var shell = new Shell(640);
        var menu = shell.Window.RailMoreMenu!;
        Assert.Equal("HeaderMenuFrame", menu.Frame.Name);
        Assert.Same(UiTheme.Surface1, menu.Frame.Background);
        Assert.Equal(new CornerRadius(10), menu.Frame.CornerRadius);
        Assert.Equal(PlacementMode.RightEdgeAlignedBottom, menu.Popup.Placement);
        Assert.Equal("Más áreas", Avalonia.Automation.AutomationProperties.GetName(menu.Frame));
    }

    // ---------------------------------------------------------------- S2: pins, order, context menu

    [AvaloniaFact]
    public void Right_click_opens_the_themed_menu_with_pin_up_down_and_customize()
    {
        using var shell = new Shell(FullHeight);
        var window = shell.Window;
        RightClick(Entry(window, "NAM"));
        var menu = Assert.IsType<HeaderMenu>(window.RailContextMenu);
        Assert.True(menu.IsOpen);
        Assert.Equal(["Fijar", "Subir", "Bajar", "Personalizar barra…"], menu.Rows.Select(LabelOf));
        Assert.Same(Entry(window, "NAM"), menu.Anchor);
        Assert.Equal("HeaderMenuFrame", menu.Frame.Name);
        menu.Close();

        // The first area cannot go up, the last cannot go down; the docked ones have no menu.
        RightClick(Entry(window, "Editor"));
        Assert.Equal(["Fijar", "Bajar", "Personalizar barra…"], window.RailContextMenu!.Rows.Select(LabelOf));
        window.RailContextMenu.Close();
        RightClick(Entry(window, "Conciertos"));
        Assert.Equal(["Fijar", "Subir", "Personalizar barra…"], window.RailContextMenu!.Rows.Select(LabelOf));
        window.RailContextMenu.Close();
        window.ClearRailContextMenuForTest();
        RightClick(Entry(window, "Ajustes"));
        Assert.Null(window.RailContextMenu);
    }

    [AvaloniaFact]
    public void Bajar_and_Subir_reorder_the_rail_and_persist_the_order()
    {
        using var shell = new Shell(FullHeight);
        var window = shell.Window;
        RightClick(Entry(window, "NAM"));
        Click(MenuRow(window.RailContextMenu!, "Bajar"));
        shell.Settle();
        Assert.Equal(["Editor", "IR", "NAM", "SnapTone"], TopButtons(window).Take(4));
        Assert.Equal(["Editor", "IR", "NAM", "SnapTone"], shell.Saved().Order.Take(4).Select(LabelFor));

        RightClick(Entry(window, "SnapTone"));
        Click(MenuRow(window.RailContextMenu!, "Subir"));
        shell.Settle();
        Assert.Equal(["Editor", "IR", "SnapTone", "NAM"], TopButtons(window).Take(4));
        Assert.Equal(["Editor", "IR", "SnapTone", "NAM"], shell.Saved().Order.Take(4).Select(LabelFor));
        // The order is one list: the whole top group is still there.
        Assert.Equal(DefaultTop.Length, shell.Saved().Order.Length);
    }

    [AvaloniaFact]
    public void A_pinned_area_stays_in_the_rail_and_out_of_the_menu_then_the_context_menu_offers_to_unpin()
    {
        using var shell = new Shell(640);
        var window = shell.Window;
        Assert.Contains("Sincronizar", window.RailMoreMenu!.Items.Select(item => item.Label)); // hidden to begin with
        window.PinForTest("SyncWindow");
        shell.Settle();
        Assert.Contains("Sincronizar", TopButtons(window));
        Assert.DoesNotContain("Sincronizar", window.RailMoreMenu!.Items.Select(item => item.Label));
        Assert.Equal(["SyncWindow"], shell.Saved().Pinned);

        RightClick(Entry(window, "Sincronizar"));
        Assert.Equal("Quitar fijación", LabelOf(window.RailContextMenu!.Rows[0]));
        Click(window.RailContextMenu.Rows[0]);
        shell.Settle();
        Assert.DoesNotContain("Sincronizar", TopButtons(window));
        Assert.Empty(shell.Saved().Pinned);
    }

    [AvaloniaFact]
    public void The_context_menu_pins_and_the_pin_survives_a_resize()
    {
        using var shell = new Shell(FullHeight);
        var window = shell.Window;
        RightClick(Entry(window, "Sincronizar"));
        Click(MenuRow(window.RailContextMenu!, "Fijar"));
        shell.Settle();
        Assert.Equal(["SyncWindow"], shell.Saved().Pinned);
        shell.Resize(560);
        Assert.Contains("Sincronizar", TopButtons(window)); // never moved into "…"
        Assert.Contains("Más", TopButtons(window));
        Assert.DoesNotContain("Sincronizar", window.RailMoreMenu!.Items.Select(item => item.Label));
    }

    // ---------------------------------------------------------------- S2: customize panel

    static List<Button> PanelButtons(RailCustomizePanel panel, string name) =>
        [.. panel.Frame.GetVisualDescendants().OfType<Button>().Where(b => b.Name == name)];

    static Button PanelButton(RailCustomizePanel panel, string name, string id) =>
        PanelButtons(panel, name).Single(b => (string?)b.Tag == id);

    static string[] PanelRows(RailCustomizePanel panel) =>
        [.. panel.Frame.GetVisualDescendants().OfType<Grid>().Where(g => g.Name == "RailCustomizeRow").Select(r => LabelFor((string)r.Tag!))];

    [AvaloniaFact]
    public void Personalizar_barra_opens_a_themed_panel_listing_every_area_in_order()
    {
        using var shell = new Shell(640);
        var window = shell.Window;
        var menu = window.RailMoreMenu!;
        Click(Named<Button>(window, "RailMore"));
        Click(MenuRow(menu, "Personalizar barra…"));
        shell.Settle();
        var panel = Assert.IsType<RailCustomizePanel>(window.RailCustomizer);
        Assert.True(panel.IsOpen);
        Assert.Equal("RailCustomizePanel", panel.Frame.Name);
        Assert.Same(UiTheme.Surface1, panel.Frame.Background);
        Assert.Equal(DefaultTop, PanelRows(panel));
        Assert.Equal(DefaultTop.Length, PanelButtons(panel, "RailPin").Count);
        Assert.False(PanelButtons(panel, "RailUp")[0].IsEnabled);  // Editor is first
        Assert.False(PanelButtons(panel, "RailDown")[^1].IsEnabled); // Sincronizar is last
        Assert.Single(PanelButtons(panel, "RailReset"));
        panel.Close();
    }

    [AvaloniaFact]
    public void The_panel_toggles_pins_moves_areas_and_resets_the_order()
    {
        using var shell = new Shell(640);
        var window = shell.Window;
        window.OpenRailCustomizer();
        var panel = window.RailCustomizer!;

        Click(PanelButton(panel, "RailPin", "SyncWindow"));
        shell.Settle();
        Assert.Contains("Sincronizar", TopButtons(window));
        Assert.Equal(["SyncWindow"], shell.Saved().Pinned);

        Click(PanelButton(panel, "RailDown", "Mx42NamWindow"));
        Click(PanelButton(panel, "RailUp", "FxLabWindow"));
        shell.Settle();
        Assert.Equal(["Editor", "IR", "NAM", "FX Lab", "SnapTone"], shell.Saved().Order.Take(5).Select(LabelFor));
        Assert.Equal(["Editor", "IR", "NAM", "FX Lab", "SnapTone"], TopButtons(window).Take(5)); // the rail follows live
        // The panel redraws in the new order.
        Assert.Equal(["Editor", "IR", "NAM", "FX Lab", "SnapTone"], PanelRows(panel).Take(5));

        Click(Assert.Single(PanelButtons(panel, "RailReset")));
        shell.Settle();
        Assert.Equal(DefaultTop, shell.Saved().Order.Select(LabelFor));
        Assert.Empty(shell.Saved().Pinned);
        Assert.True(window.RailState.IsDefault);
        var shown = TopButtons(window).Where(n => n != "Más").ToArray();
        Assert.Equal(DefaultTop.Take(shown.Length), shown);
        Assert.Equal(DefaultTop, PanelRows(panel));
        panel.Close();
    }

    [AvaloniaFact]
    public void The_customize_panel_is_reachable_from_the_context_menu_even_without_overflow()
    {
        using var shell = new Shell(FullHeight);
        var window = shell.Window;
        RightClick(Entry(window, "IR"));
        Click(MenuRow(window.RailContextMenu!, "Personalizar barra…"));
        shell.Settle();
        Assert.True(window.RailCustomizer!.IsOpen);
        window.RailCustomizer.Close();
        Assert.False(window.RailCustomizer.IsOpen);
    }

    // ---------------------------------------------------------------- S3: shortcuts

    [AvaloniaFact]
    public void Cmd_numbers_keep_pointing_to_the_same_areas_after_a_reorder_and_a_pin()
    {
        using var shell = new Shell(640);
        var window = shell.Window;
        window.MoveRailAreaForTest("Mx42NamWindow", 1);
        window.MoveRailAreaForTest("Mx42NamWindow", 1);
        window.PinForTest("SyncWindow");
        shell.Settle();
        Assert.Equal(["Editor", "IR", "SnapTone", "NAM"], TopButtons(window).Take(4));
        string[] ids = ["Mx42NamWindow", "IrWindow", "SnapToneImportWindow", "FxLabWindow", "SceneFootswitchSettings", "DrumGridWindow", "EffectsWindow", "AiDraftWindow"];
        for (int i = 0; i < ids.Length; i++)
        {
            Press(window, Key.D2 + i, KeyModifiers.Meta);
            Assert.Equal(ids[i], Assert.IsType<FakeArea>(window.ActiveArea).AreaId);
        }
        Press(window, Key.D1, KeyModifiers.Meta);
        Assert.Null(window.ActiveArea);
        // A hidden area still opens by its number.
        Press(window, Key.D9, KeyModifiers.Meta);
        Assert.Equal("AiDraftWindow", Assert.IsType<FakeArea>(window.ActiveArea).AreaId);
    }

    // ---------------------------------------------------------------- persistence

    [AvaloniaFact]
    public void A_saved_layout_is_applied_when_the_window_opens()
    {
        const string saved = "{\"version\":1,\"order\":[\"IrWindow\",\"Editor\"],\"pinned\":[\"AiDraftWindow\"]}";
        using var shell = new Shell(FullHeight, saved);
        // IR and Editor lead; the areas the file does not mention follow in default order.
        Assert.Equal(["IR", "Editor", "NAM", "SnapTone", "FX Lab", "Footswitch", "Batería", "Efectos", "IA", "En vivo", "Historial", "Sincronizar", "Conciertos"], TopButtons(shell.Window));
        Assert.Equal(["AiDraftWindow"], shell.Window.RailState.Pinned);
    }

    [AvaloniaFact]
    public void A_new_area_unknown_to_the_file_is_appended_and_unknown_ids_are_ignored()
    {
        const string saved = "{\"order\":[\"SyncWindow\",\"FutureWindow\",\"Editor\"],\"pinned\":[\"FutureWindow\"],\"extra\":1}";
        using var shell = new Shell(FullHeight, saved);
        Assert.Equal(["Sincronizar", "Editor", "NAM", "IR", "SnapTone", "FX Lab", "Footswitch", "Batería", "Efectos", "IA", "En vivo", "Historial", "Conciertos"], TopButtons(shell.Window));
        Assert.Empty(shell.Window.RailState.Pinned);
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("{{{ not json")]
    [InlineData("{\"order\": \"nope\"}")]
    public void A_corrupt_layout_file_gives_the_default_rail(string content)
    {
        using var shell = new Shell(FullHeight, content);
        Assert.Equal([.. DefaultTop, .. Docked], RailButtons(shell.Window));
        Assert.True(shell.Window.RailState.IsDefault);
        // The window keeps working: the first change replaces the corrupt file.
        shell.Window.MoveRailAreaForTest("Mx42NamWindow", 1);
        Assert.Equal("IrWindow", shell.Saved().Order[1]);
    }

    [AvaloniaFact]
    public void The_layout_persists_across_windows()
    {
        using var shell = new Shell(FullHeight);
        shell.Window.MoveRailAreaForTest("Mx42NamWindow", 1);
        shell.Window.PinForTest("IrWindow");
        shell.Window.Close();

        var reopened = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        reopened.Show();
        reopened.UpdateLayout();
        Assert.Equal(["Editor", "IR", "NAM", "SnapTone"], TopButtons(reopened).Take(4));
        Assert.Equal(["IrWindow"], reopened.RailState.Pinned);
        reopened.Close();
    }

    [AvaloniaFact]
    public void A_failing_save_does_not_break_the_rail()
    {
        using var shell = new Shell(FullHeight);
        // The layout path sits below a plain file: the write fails, the change still applies in memory.
        var dir = System.IO.Path.GetDirectoryName(shell.LayoutFile)!;
        File.WriteAllText(System.IO.Path.Combine(dir, "blocker"), "x");
        shell.Window.UseRailStoreForTest(new RailLayoutStore(System.IO.Path.Combine(dir, "blocker", "sub", "rail.json")));
        shell.Window.MoveRailAreaForTest("Mx42NamWindow", 1);
        shell.Settle();
        Assert.Equal(["Editor", "IR", "NAM"], TopButtons(shell.Window).Take(3));
    }

    // ---------------------------------------------------------------- S4: language

    [AvaloniaFact]
    public void The_overflow_and_context_menus_speak_English_and_the_order_survives_the_language_switch()
    {
        using var shell = new Shell(640, language: "es");
        var window = shell.Window;
        window.MoveRailAreaForTest("Mx42NamWindow", 1);
        window.SwitchLanguageForTest();
        shell.Settle();
        Assert.Equal("en", UiText.Language);
        Assert.Equal("IR", TopButtons(window)[1]); // the order is kept through the shell rebuild
        var more = Named<Button>(window, "RailMore");
        Assert.Equal("More", Assert.Single(more.GetVisualDescendants().OfType<TextBlock>()).Text);
        var menu = window.RailMoreMenu!;
        Assert.Equal("Customize bar…", LabelOf(menu.Rows[^1]));
        Assert.Equal("More areas", Avalonia.Automation.AutomationProperties.GetName(menu.Frame));

        RightClick(Entry(window, "IR"));
        Assert.Equal(["Pin", "Move up", "Move down", "Customize bar…"], window.RailContextMenu!.Rows.Select(LabelOf));
        window.RailContextMenu.Close();
        window.PinForTest("IrWindow");
        RightClick(Entry(window, "IR"));
        Assert.Equal("Unpin", LabelOf(window.RailContextMenu!.Rows[0]));
        window.RailContextMenu.Close();

        window.OpenRailCustomizer();
        var panel = window.RailCustomizer!;
        Assert.Contains("Customize bar", panel.Frame.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        Assert.Contains("Reset order", PanelButtons(panel, "RailReset").Select(NameOf));
        panel.Close();
    }

    [AvaloniaFact]
    public void Spanish_labels_are_the_default()
    {
        using var shell = new Shell(640);
        Assert.Equal("Más", Assert.Single(Named<Button>(shell.Window, "RailMore").GetVisualDescendants().OfType<TextBlock>()).Text);
        RightClick(Entry(shell.Window, "NAM"));
        Assert.Equal(["Fijar", "Subir", "Bajar", "Personalizar barra…"], shell.Window.RailContextMenu!.Rows.Select(LabelOf));
    }

    [AvaloniaFact]
    public void An_area_the_firmware_lacks_is_a_disabled_row_of_the_more_menu_with_its_reason()
    {
        using var shell = new Shell(640);
        var window = shell.Window;
        string profiles = Path.Combine(Path.GetTempPath(), "gp200-rail-fw-" + Guid.NewGuid().ToString("N"));
        try
        {
            window.Firmware = new FirmwareSession(new FirmwareSessionTests.FakeEnvironment { CatalogIsMx42 = false }, new DeviceProfileStore(Path.Combine(profiles, "device-profile.json")));
            for (int i = 0; i < 7; i++) window.MoveRailAreaForTest("FxLabWindow", 1); // FX Lab to the end of the top group: hidden
            shell.Settle();
            Assert.DoesNotContain("FX Lab", TopButtons(window));
            window.ApplyFirmwareForTest(DetectedFirmware.NotDetected("La pedalera no respondió a HELLO.", []));
            shell.Settle();
            var menu = window.RailMoreMenu!;
            var row = MenuRow(menu, "FX Lab");
            Assert.False(row.IsEnabled);
            Assert.Equal("Custom no detectado: no disponible con este firmware.", ToolTip.GetTip(row));
            Click(Named<Button>(window, "RailMore"));
            Click(row);
            Assert.Null(window.ActiveArea);
            Assert.True(menu.IsOpen);
        }
        finally
        {
            if (Directory.Exists(profiles)) Directory.Delete(profiles, true);
        }
    }

    // ---------------------------------------------------------------- HeaderMenu generalization

    [AvaloniaFact]
    public void A_disabled_menu_row_does_not_run_and_the_keyboard_skips_it()
    {
        var anchor = new Button { Content = "anchor" };
        var host = new Grid { Children = { anchor } };
        var window = new Window { Width = 300, Height = 300, Content = host };
        window.Show();
        var ran = new List<string>();
        var menu = new HeaderMenu(anchor,
        [
            new("one", null, () => ran.Add("one")),
            new("two", null, () => ran.Add("two"), Enabled: false, Tooltip: "no"),
            new("three", null, () => ran.Add("three")),
        ], "test");
        host.Children.Add(menu.Popup);
        menu.Open();
        Assert.Equal(0, menu.Highlighted);
        PressOn(menu.Frame, Key.Down);
        Assert.Equal(2, menu.Highlighted); // "two" is skipped
        PressOn(menu.Frame, Key.Up);
        Assert.Equal(0, menu.Highlighted);
        Assert.False(menu.Rows[1].IsEnabled);
        Click(menu.Rows[1]);
        Assert.Empty(ran);
        Assert.True(menu.IsOpen);
        Click(menu.Rows[2]);
        Assert.Equal(["three"], ran);
        window.Close();
    }
}
