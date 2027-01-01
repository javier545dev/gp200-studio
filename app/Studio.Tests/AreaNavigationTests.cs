using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Rail areas as views inside the main window (odd/tasks/area-navigation.md S1-S6).</summary>
public sealed class AreaNavigationTests
{
    sealed class FakeArea(string key) : AreaView(key, "", 600, 400)
    {
        internal string Key { get; } = key;
        internal bool Busy { get; set; }
        internal bool AllowLeave { get; set; } = true;
        internal int LeaveQuestions { get; private set; }
        internal override bool IsBusy => Busy;
        internal override Task<bool> CanLeaveAsync()
        {
            LeaveQuestions++;
            return Task.FromResult(AllowLeave);
        }
    }

    sealed class Shell
    {
        internal EditorWindow Window { get; }
        internal List<FakeArea> Created { get; } = [];
        internal FakeArea Last => Created[^1];

        internal Shell(double height = 900)
        {
            MacText.SetLanguage("es", persist: false);
            EditorWorkspace.ResetRememberedFlowHeights();
            Window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = height };
            Window.AreaFactoryForTest = key =>
            {
                var view = new FakeArea(key);
                Created.Add(view);
                return view;
            };
            Window.Show();
            Window.UpdateLayout();
        }
    }

    static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static Control Rail(Window window) => Named<Control>(window, "AreaRail");

    static Button Entry(Window window, string label) =>
        Rail(window).GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == label);

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static string[] MarkedEntries(Window window) =>
        [.. Rail(window).GetVisualDescendants().OfType<Grid>()
            .Where(g => g.Children.OfType<Border>().Any(b => b.Classes.Contains("rail-bar") && b.IsVisible))
            .Select(g => Avalonia.Automation.AutomationProperties.GetName(g.Children.OfType<Button>().Single()) ?? "")];

    static void Press(Window window, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = window });

    [AvaloniaFact]
    public void A_rail_click_shows_the_area_view_in_the_content_area_and_marks_its_entry()
    {
        var shell = new Shell();
        var window = shell.Window;
        Assert.Equal(["Editor"], MarkedEntries(window));

        Click(Entry(window, "NAM"));
        window.UpdateLayout();
        var view = Assert.Single(shell.Created);
        Assert.Equal("Mx42NamWindow", view.Key);
        Assert.Same(view, window.ActiveArea);
        var content = Named<ContentControl>(window, "AreaContent");
        Assert.True(content.IsVisible);
        Assert.Same(view, content.Content);
        Assert.True(view.Bounds.Width > 0);
        // The editor (library column, scene bar, flow, inspector) is replaced; header and status bar stay.
        Assert.False(Named<Grid>(window, "MainArea").IsVisible);
        Assert.False(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.True(Named<Grid>(window, "HeaderBar").IsVisible);
        Assert.True(Named<Grid>(window, "StatusBar").IsVisible);
        Assert.False(Named<Control>(window, "LibraryStrip").IsVisible); // no library (nor its strip) outside the editor
        Assert.Equal(["NAM"], MarkedEntries(window));
        Assert.Same(UiTheme.Text, Entry(window, "NAM").Foreground);
        Assert.Same(UiTheme.Text2, Entry(window, "Editor").Foreground);
        Assert.Same(Avalonia.Media.Brushes.Transparent, Entry(window, "NAM").Background);

        Click(Entry(window, "Editor"));
        window.UpdateLayout();
        Assert.Null(window.ActiveArea);
        Assert.False(content.IsVisible);
        Assert.Null(content.Content);
        Assert.True(Named<Grid>(window, "MainArea").IsVisible);
        Assert.True(Named<Control>(window, "LibraryColumn").IsVisible);
        Assert.Equal(["Editor"], MarkedEntries(window));
        Assert.Same(UiTheme.Text, Entry(window, "Editor").Foreground);
        Assert.Same(UiTheme.Text2, Entry(window, "NAM").Foreground);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Coming_back_to_the_editor_keeps_the_preset_selection_zoom_and_splitter()
    {
        var shell = new Shell();
        var window = shell.Window;
        var workspace = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        var document = window.CurrentDocument;
        var module = document!.Chain.Last();
        window.SelectModuleForTest(module);
        workspace = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        workspace.Flow!.ZoomOut();
        workspace.DragSplitter(60);
        window.UpdateLayout();
        int zoom = workspace.Flow.ZoomPercent;
        double flowHeight = workspace.FlowHeight;

        Assert.True(await window.NavigateAsync("IrWindow"));
        window.UpdateLayout();
        Assert.True(await window.NavigateAsync(null));
        window.UpdateLayout();

        var after = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        Assert.Same(workspace, after);
        Assert.Same(document, window.CurrentDocument);
        Assert.Equal(module, window.SelectedModuleForTest);
        Assert.Equal(zoom, after.Flow!.ZoomPercent);
        Assert.Equal(flowHeight, after.FlowHeight, 1);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Navigation_and_live_edits_are_refused_while_the_view_is_busy()
    {
        var shell = new Shell();
        var window = shell.Window;
        Assert.True(await window.NavigateAsync("SettingsWindow"));
        var view = shell.Last;
        Assert.Null(window.LiveEditRefusal());
        Assert.False(((ILibraryHost)window).Busy);

        view.Busy = true;
        Assert.False(await window.NavigateAsync(null));
        Assert.Same(view, window.ActiveArea);
        Assert.Equal(view.BusyMessage, window.StatusText);
        Click(Entry(window, "NAM"));
        Press(window, Key.Escape);
        Press(window, Key.D1, KeyModifiers.Meta);
        Assert.Same(view, window.ActiveArea);
        Assert.Single(shell.Created);
        Assert.Equal(0, view.LeaveQuestions);
        // The editor's live edits wait too, and the library's pedal actions see the busy state.
        Assert.Equal(view.BusyMessage, window.LiveEditRefusal());
        Assert.True(((ILibraryHost)window).Busy);

        view.Busy = false;
        Assert.Null(window.LiveEditRefusal());
        Assert.False(((ILibraryHost)window).Busy);
        Assert.True(await window.NavigateAsync(null));
        Assert.Null(window.ActiveArea);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_view_that_refuses_to_leave_stays_shown()
    {
        var shell = new Shell();
        var window = shell.Window;
        Assert.True(await window.NavigateAsync("DrumGridWindow"));
        var view = shell.Last;
        view.AllowLeave = false;
        Assert.False(await window.NavigateAsync(null));
        Assert.Same(view, window.ActiveArea);
        Assert.Equal(1, view.LeaveQuestions);
        Assert.Equal(["Batería"], MarkedEntries(window));
        view.AllowLeave = true;
        Assert.True(await window.NavigateAsync("FxLabWindow"));
        Assert.Equal(2, view.LeaveQuestions);
        Assert.Equal("FxLabWindow", shell.Last.Key);
        window.Close();
    }

    [AvaloniaFact]
    public void Cmd_number_opens_the_rail_entries_in_order_and_escape_goes_back()
    {
        var shell = new Shell();
        var window = shell.Window;
        string[] order = ["Mx42NamWindow", "IrWindow", "SnapToneImportWindow", "FxLabWindow", "SceneFootswitchSettings", "DrumGridWindow", "EffectsWindow", "AiDraftWindow"];
        // studio-settings-firmware.md S1: Firmware left the rail, so Cmd+9 is the next entry (IA); Perfil and Ajustes have no number.
        for (int i = 0; i < order.Length; i++)
        {
            Press(window, Key.D2 + i, KeyModifiers.Meta);
            Assert.Equal(order[i], Assert.IsType<FakeArea>(window.ActiveArea).Key);
        }
        Press(window, Key.D1, KeyModifiers.Meta);
        Assert.Null(window.ActiveArea);
        Press(window, Key.D3, KeyModifiers.Meta);
        Assert.Equal("IrWindow", shell.Last.Key);
        Press(window, Key.Escape);
        Assert.Null(window.ActiveArea);
        Assert.Equal(["Editor"], MarkedEntries(window));
        // Escape in the editor does nothing; a number without Cmd does not navigate.
        Press(window, Key.Escape);
        Press(window, Key.D2);
        Assert.Null(window.ActiveArea);
        window.Close();
    }

    // roadmap-songs-live.md S3: "En vivo" closes the top group after IA, so it takes no Cmd+number and Cmd+9 stays IA.
    [AvaloniaFact]
    public void The_En_vivo_rail_entry_opens_the_live_area_and_has_no_cmd_number()
    {
        var shell = new Shell();
        var window = shell.Window;
        Click(Entry(window, "En vivo"));
        Assert.Equal("LiveWindow", Assert.IsType<FakeArea>(window.ActiveArea).Key);
        Assert.Equal(["En vivo"], MarkedEntries(window));
        Press(window, Key.Escape);
        Press(window, Key.D9, KeyModifiers.Meta);
        Assert.Equal("AiDraftWindow", Assert.IsType<FakeArea>(window.ActiveArea).Key);
        Press(window, Key.D0, KeyModifiers.Meta);
        Assert.Equal("AiDraftWindow", Assert.IsType<FakeArea>(window.ActiveArea).Key);
        window.Close();
    }

    // roadmap-songs-live.md S5/S6: "Historial" follows "En vivo" (still above Perfil and Ajustes) and takes no Cmd+number either.
    [AvaloniaFact]
    public void The_Historial_rail_entry_opens_the_history_area_and_has_no_cmd_number()
    {
        var shell = new Shell();
        var window = shell.Window;
        Click(Entry(window, "Historial"));
        Assert.Equal("HistoryWindow", Assert.IsType<FakeArea>(window.ActiveArea).Key);
        Assert.Equal(["Historial"], MarkedEntries(window));
        Press(window, Key.Escape);
        Press(window, Key.D9, KeyModifiers.Meta);
        Assert.Equal("AiDraftWindow", Assert.IsType<FakeArea>(window.ActiveArea).Key);
        Press(window, Key.D0, KeyModifiers.Meta);
        Assert.Equal("AiDraftWindow", Assert.IsType<FakeArea>(window.ActiveArea).Key);
        window.Close();
    }

    // roadmap-songs-live.md S9: "Sincronizar" follows "Historial" (still above Perfil and Ajustes) and takes no Cmd+number either.
    [AvaloniaFact]
    public void The_Sincronizar_rail_entry_opens_the_sync_area_after_Historial_and_has_no_cmd_number()
    {
        var shell = new Shell(1000);   // 15 areas (Conciertos closes the group): tall enough that Sincronizar is not in the "…" menu
        var window = shell.Window;
        Click(Entry(window, "Sincronizar"));
        Assert.Equal("SyncWindow", Assert.IsType<FakeArea>(window.ActiveArea).Key);
        Assert.Equal(["Sincronizar"], MarkedEntries(window));
        Press(window, Key.Escape);
        Press(window, Key.D9, KeyModifiers.Meta);
        Assert.Equal("AiDraftWindow", Assert.IsType<FakeArea>(window.ActiveArea).Key);
        Press(window, Key.D0, KeyModifiers.Meta);
        Assert.Equal("AiDraftWindow", Assert.IsType<FakeArea>(window.ActiveArea).Key);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Each_area_has_one_view_at_a_time_and_a_fresh_one_each_visit()
    {
        var shell = new Shell();
        var window = shell.Window;
        Click(Entry(window, "NAM"));
        Click(Entry(window, "NAM"));
        Assert.True(await window.NavigateAsync("Mx42NamWindow"));
        var first = Assert.Single(shell.Created);
        window.UpdateLayout();
        Assert.Same(first, Assert.Single(Named<ContentControl>(window, "AreaContent").GetVisualDescendants().OfType<AreaView>()));

        Click(Entry(window, "Editor"));
        Click(Entry(window, "NAM"));
        Assert.Equal(2, shell.Created.Count);
        Assert.NotSame(first, window.ActiveArea);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_language_switch_keeps_the_shown_view_and_its_rail_mark()
    {
        var shell = new Shell();
        var window = shell.Window;
        Assert.True(await window.NavigateAsync("SettingsWindow"));
        var view = shell.Last;
        window.SwitchLanguageForTest();
        window.UpdateLayout();
        try
        {
            Assert.Same(view, window.ActiveArea);
            Assert.Same(view, Named<ContentControl>(window, "AreaContent").Content);
            Assert.False(Named<Grid>(window, "MainArea").IsVisible);
            Assert.Equal(["Ajustes"], MarkedEntries(window));
        }
        finally { window.SwitchLanguageForTest(); }
        window.Close();
    }
}
