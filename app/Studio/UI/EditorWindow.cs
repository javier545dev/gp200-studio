// Ported from Editor/Source/UI/EditorWindow.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Gp200.Replica;

/// <summary>macOS composition root for the shared Core document and device services.</summary>
public sealed partial class EditorWindow : Window, IFlowActions, ILibraryHost
{
    static readonly IBrush BackgroundBrush = UiTheme.Bg;
    static readonly IBrush PanelBrush = UiTheme.Surface2;
    static readonly IBrush TextBrush = UiTheme.Text;
    static readonly IBrush Muted = UiTheme.Text2; // G0: only artboard tokens
    readonly List<LibraryEntry> entries = [];
    // Presets added from the AI panel ("Borradores de IA" in the library) and when each entry without a file was added.
    readonly HashSet<LibraryEntry> aiDrafts = [];
    readonly Dictionary<LibraryEntry, DateTime> addedAt = [];
    readonly TextBlock status = CreateStatus();

    /// <summary>The status line is a polite live region: screen readers announce each message without interrupting.</summary>
    static TextBlock CreateStatus()
    {
        var text = new TextBlock { Name = "StatusText", Foreground = Muted, TextWrapping = TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetLiveSetting(text, Avalonia.Automation.AutomationLiveSetting.Polite);
        return text;
    }
    readonly TextBlock title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock subtitle = new() { FontSize = 11, Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    readonly SceneToolbar sceneToolbar = new();
    readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly LiveEditCoordinator liveEdits = new();
    readonly DevicePollSchedule devicePollSchedule = new();
    EditorWorkspace? workspace;
    LibraryEntry? current;
    LiveEditing? live;
    LibraryEntry? liveEntry;
    byte selectedModule;
    bool rendering;
    bool liveBusy;
    bool polling;
    bool sceneStatusPolling;
    DateTime nextConnect;
    DateTime nextSceneStatus;
    DateTime lastSceneCommand;
    internal string? SavePathForTest { get; set; }
    /// <summary>Replaces the Import file picker in tests (the picker is a native dialog).</summary>
    internal Func<Task>? ImportOverrideForTest { get; set; }
    /// <summary>The custom dropdown behind the header's "…" button (odd/tasks/studio-header-polish.md S4).</summary>
    internal HeaderMenu? MoreMenuControl { get; private set; }

    public EditorWindow(string[] paths, bool autoConnect = true)
    {
        Title = MacText.T("GP200 Studio");
        // No grey macOS title bar: the dark header extends under it and keeps the traffic lights (user request).
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.PreferSystemChrome;
        ExtendClientAreaTitleBarHeightHint = UiTheme.HeaderHeight;
        // Fluent's checked toggle is system blue; the design uses the amber accent.
        Resources["ToggleButtonBackgroundChecked"] = UiTheme.Accent;
        Resources["ToggleButtonBackgroundCheckedPointerOver"] = UiTheme.Accent;
        Resources["ToggleButtonBackgroundCheckedPressed"] = UiTheme.Accent;
        Resources["ToggleButtonForegroundChecked"] = UiTheme.AccentInk;
        Resources["ToggleButtonForegroundCheckedPointerOver"] = UiTheme.AccentInk;
        Resources["ToggleButtonForegroundCheckedPressed"] = UiTheme.AccentInk;
        Resources["ToggleSwitchFillOn"] = UiTheme.Accent;
        Resources["ToggleSwitchFillOnPointerOver"] = UiTheme.Accent;
        Resources["ToggleSwitchFillOnPressed"] = UiTheme.Accent;
        Resources["ToggleSwitchKnobFillOn"] = UiTheme.AccentInk;
        Resources["ToggleSwitchKnobFillOnPointerOver"] = UiTheme.AccentInk;
        Resources["CheckBoxCheckBackgroundFillChecked"] = UiTheme.Accent;
        Resources["CheckBoxCheckBackgroundFillCheckedPointerOver"] = UiTheme.Accent;
        Resources["CheckBoxCheckBackgroundStrokeChecked"] = UiTheme.Accent;
        Resources["CheckBoxCheckGlyphForegroundChecked"] = UiTheme.AccentInk;
        Width = 1380;
        Height = 930;
        MinWidth = 1080;
        MinHeight = 760;
        Background = BackgroundBrush;
        Foreground = TextBrush;

        foreach (var path in paths.Where(path => path.EndsWith(".prst", StringComparison.OrdinalIgnoreCase)))
            TryLoad(path);
        if (entries.Count == 0)
            LoadBundledPreset();

        HookUsbMeter();
        HookUpdateBanner();
        HookSyncQueue();
        if (autoConnect) Opened += (_, _) => _ = CheckForUpdatesAsync();
        // Cmd +/−/0 zoom the signal flow from anywhere in the window.
        AddHandler(KeyDownEvent, (_, e) => { if (activeArea is null && workspace?.Flow?.HandleZoomKey(e.Key, e.KeyModifiers) == true) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // S5: Cmd+1 editor, Cmd+2.. the areas in rail order, Escape back to the editor.
        AddHandler(KeyDownEvent, OnNavigationKey, Avalonia.Interactivity.RoutingStrategies.Bubble);
        // roadmap-songs-live.md S3: the live view's shortcuts (1-8 / A-H, 0, Left / Right, F11) run on the way down, before the
        // arrow keys can move focus between buttons.
        AddHandler(KeyDownEvent, OnLiveKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Content = BuildModernShell();
        if (current is not null)
            RenderDocument();
        else
            RenderEmpty();
        SetDisconnected();

        autoReconnect = autoConnect;
        refreshTimer.Tick += async (_, _) => await RefreshDeviceAsync();
        // S16: a socket left by an app that crashed (and the legacy grant file) is deleted as soon as this one opens.
        Opened += (_, _) => ClearStaleAgentGrant();
        Loaded += async (_, _) =>
        {
            refreshTimer.Start();
            if (autoReconnect)
                await TryAutoConnectAsync();
        };
        Closed += (_, _) =>
        {
            refreshTimer.Stop();
            EndAgentModeOnClose();
            PedalLock.Release();
        };
    }

    internal int ChainBlockCount => workspace?.ChainBlockCount ?? 0;
    internal SceneToolbar SceneToolbar => sceneToolbar;
    internal PresetDocument? CurrentDocument => current?.Document;
    internal RotaryKnob? FirstKnob => workspace?.FirstKnob;
    internal Control? ParameterControlForTest(int slot) => workspace?.ParameterControlForTest(slot);
    internal string StatusText => status.Text ?? string.Empty;
    internal byte SelectedModuleForTest => selectedModule;
    internal Func<string, AreaView?>? AreaFactoryForTest { get; set; }
    Catalog Catalog => current?.SceneFile?.Catalog ?? current?.PresetCatalog ?? CatalogRuntime.Current;

    internal bool UndoLastChange() => History(redo: false);
    internal bool RedoLastChange() => History(redo: true);

    bool History(bool redo)
    {
        if (current is null)
            return false;
        var from = redo ? current.Redo : current.Undo;
        var to = redo ? current.Undo : current.Redo;
        if (from.Count == 0)
            return false;
        var candidate = new PresetDocument(from.Peek());
        if (current == liveEntry && live is not null)
        {
            _ = CommitLiveAsync(current, candidate, redo);
            return true;
        }
        to.Push(current.Document.ToBytes());
        current.Document = new PresetDocument(from.Pop());
        RenderDocument();
        status.Text = UiText.T(redo ? "Cambio rehecho." : "Cambio deshecho.");
        return true;
    }

    void TryLoad(string path, bool reportFailure = false)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            if (entries.Any(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.Path, fullPath)))
                return;
            var bytes = File.ReadAllBytes(fullPath);
            var document = new PresetDocument(bytes);
            entries.Add(new LibraryEntry { Path = fullPath, Original = bytes, Document = document, PresetCatalog = Catalog.LocalInputCatalog(document) });
            current ??= entries[^1];
        }
        catch (Exception error)
        {
            if (reportFailure)
                ReportError(error, MacText.T("Importar preset"));
            else
                status.Text = error.Message;
        }
    }

    void LoadBundledPreset()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "clear-default-gp200-1.8.2.prst");
        if (File.Exists(path))
            TryLoad(path);
    }

    // Redesign shell (odd/tasks/ui-redesign.md T1): header over the full width; icon rail | library | main; status bar.
    internal readonly ToggleButton LibraryToggle = new() { Name = "LibraryToggle", IsChecked = true };
    // studio-header-polish S6: the parts of the one connection button (dot + plug icon + label), see PaintConnection.
    readonly Avalonia.Controls.Shapes.Ellipse connectionDot = new() { Name = "ConnectionDot", Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock connectionLabel = UiButtons.Label("", 12.5, FontWeight.SemiBold);
    readonly TextBlock statusRight = new() { Name = "StatusRight", Foreground = UiTheme.Text2, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap };
    Border? libraryColumn;
    ContentControl? workspaceHost;
    Grid? body;
    bool libraryHooked;
    LibrarySplitter? librarySplitter;
    // Width chosen with the library splitter (main-fidelity L6); kept for the session (shell rebuilds, toggle, areas).
    double libraryWidth = LibrarySplitter.DefaultWidth;

    /// <summary>The library column's chosen width (240-480 px).</summary>
    internal double LibraryWidth => libraryWidth;

    Control BuildModernShell()
    {
        Background = UiTheme.Bg;
        var root = new Grid { RowDefinitions = new RowDefinitions($"{UiTheme.HeaderHeight},*,{UiTheme.StatusHeight}") };
        root.Children.Add(BuildHeader());

        body = new Grid { ColumnDefinitions = new ColumnDefinitions($"{UiTheme.RailWidth},{libraryWidth},*") };
        Grid.SetRow(body, 1);
        body.Children.Add(BuildRail());
        libraryColumn = (Border)BuildLibrarySidebar();
        libraryColumn.Name ??= "LibraryColumn";
        Grid.SetColumn(libraryColumn, 1);
        body.Children.Add(libraryColumn);
        // L6: the splitter bar closes the library column (its width includes the bar), so the content keeps its room.
        libraryColumn.Margin = new Thickness(0, 0, LibrarySplitter.BarWidth, 0);
        librarySplitter = new LibrarySplitter(() => libraryWidth, ResizeLibrary);
        foreach (var part in new Control[] { librarySplitter.Bar, librarySplitter.Hit })
        {
            part.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(part, 1);
            body.Children.Add(part);
        }

        var main = new Grid { Name = "MainArea", RowDefinitions = new RowDefinitions($"{UiTheme.SceneBarHeight},*") };
        mainArea = main;
        main.SizeChanged += (_, e) => ApplyCompact(e.NewSize.Width);
        SizeChanged += (_, _) => ApplyNarrowHeader(EffectiveWidth);
        PropertyChanged += (_, e) => { if (e.Property == WidthProperty || e.Property == ClientSizeProperty) ApplyNarrowHeader(EffectiveWidth); };
        main.Children.Add(BuildSceneBar());
        workspaceHost = new ContentControl { Tag = "workspace-host", Margin = new Thickness(16, 10, 16, 8) };
        Grid.SetRow(workspaceHost, 1);
        main.Children.Add(workspaceHost);
        Grid.SetColumn(main, 2);
        body.Children.Add(main);
        // The current area view replaces the library column and the main area (odd/tasks/area-navigation.md S1).
        areaContent = new ContentControl { Name = "AreaContent", Content = activeArea, IsVisible = false, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        Grid.SetColumn(areaContent, 1);
        Grid.SetColumnSpan(areaContent, 2);
        body.Children.Add(areaContent);
        root.Children.Add(body);

        var statusBar = new Grid { Name = "StatusBar", ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Background = UiTheme.Surface1 };
        (UpdateBanner.Parent as Panel)?.Children.Remove(UpdateBanner); // reused across shell rebuilds
        Grid.SetColumn(UpdateBanner, 1);
        statusBar.Children.Add(UpdateBanner);
        status.Margin = new Thickness(16, 0);
        status.VerticalAlignment = VerticalAlignment.Center;
        status.FontSize = 11.5;
        status.Foreground = UiTheme.Text2;
        status.TextWrapping = TextWrapping.NoWrap;
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        statusBar.Children.Add(status);
        // Artboard 04 .status: message left; DSP load, firmware profile and chain mode right (S7).
        Detached(statusRight);
        statusRight.Margin = new Thickness(16, 0);
        Grid.SetColumn(statusRight, 2);
        statusBar.Children.Add(statusRight);
        UpdateStatusRight();
        var statusBorder = new Border { BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = statusBar };
        Grid.SetRow(statusBorder, 2);
        root.Children.Add(statusBorder);
        root.Children.Add(BuildAgentBanner());

        HookLibraryToggle();
        ApplyView();
        return root;
    }

    void HookLibraryToggle()
    {
        if (libraryHooked) return;
        libraryHooked = true;
        // The real window size is only known once it opens (an object initializer sets Width after the constructor).
        Opened += (_, _) => LibraryToggle.IsChecked = (double.IsNaN(Width) ? ClientSize.Width : Width) >= UiTheme.LibraryAutoHideWidth;
        Avalonia.Automation.AutomationProperties.SetName(LibraryToggle, MacText.T("Mostrar u ocultar la lista de presets"));
        LibraryToggle.IsCheckedChanged += (_, _) => { ApplyLibraryVisibility(); PaintLibraryIcon(); };
    }

    void ApplyLibraryVisibility()
    {
        if (body is null || libraryColumn is null) return;
        bool open = LibraryToggle.IsChecked == true && activeArea is null;
        libraryColumn.IsVisible = open;
        body.ColumnDefinitions[1].Width = open ? new GridLength(libraryWidth) : new GridLength(0);
        if (librarySplitter is not null) librarySplitter.IsVisible = open;
    }

    void ResizeLibrary(double width)
    {
        libraryWidth = LibrarySplitter.Clamp(width);
        ApplyLibraryVisibility();
    }

    // Fable review R6: the artboard's order, all stacked from the top; a rule follows Editor, FX Lab and Batería.
    // Firmware left the rail (odd/tasks/studio-settings-firmware.md S1): it is the last page of Ajustes -> Pedalera.
    static readonly (string Label, string Icon, string? Window)[] Areas =
    [
        ("Editor", Icons.Editor, null), ("NAM", Icons.Nam, "Mx42NamWindow"), ("IR", Icons.Ir, "IrWindow"), ("SnapTone", Icons.SnapTone, "SnapToneImportWindow"),
        ("FX Lab", Icons.FxLab, "FxLabWindow"), ("Footswitch", Icons.Footswitch, "SceneFootswitchSettings"), ("Batería", Icons.Drums, "DrumGridWindow"),
        ("Efectos", Icons.Effects, EffectsAreaWindow.WindowKey),
        // odd/tasks/studio-ai-area.md S1: the AI draft is an area (it was the header button "Preset con IA"). It closes the
        // editing group without taking a Cmd+number: Cmd+1..9 keep the order they had.
        ("IA", Icons.Ai, AiDraftWindow.WindowKey),
        // odd/tasks/roadmap-songs-live.md S3: the stage view closes the top group after IA; like IA it takes no Cmd+number.
        ("En vivo", Icons.Live, LiveStageView.WindowKey),
        // odd/tasks/roadmap-songs-live.md S5/S6: backups and the agent journal close the top group after En vivo, no Cmd+number either.
        ("Historial", Icons.History, HistoryAreaView.WindowKey),
        // odd/tasks/roadmap-songs-live.md S9: changes prepared offline wait here for the pedal; closes the top group after Historial, no Cmd+number.
        ("Sincronizar", Icons.Sync, SyncAreaView.WindowKey),
        // User request (visual-close L7, repeated 2026-12-29): Perfil and Ajustes docked at the bottom, Ajustes last.
        ("Perfil", Icons.Profile, "DeviceProfilePanel"), ("Ajustes", Icons.Settings, SettingsArea),
    ];
    static readonly HashSet<string> BottomAreas = ["Perfil", "Ajustes"];
    static readonly HashSet<string> RuleAfter = ["Editor", "FX Lab", "Batería"];
    const string SettingsArea = "SettingsWindow";

    Control BuildRail()
    {
        // Fable review section 1: .rail is one column, padding 6 0, gap 2, nothing docked at the bottom.
        var rail = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6), VerticalAlignment = VerticalAlignment.Top };
        var bottom = new StackPanel { Spacing = 2, Margin = new Thickness(0, 6), VerticalAlignment = VerticalAlignment.Bottom };
        railEntries.Clear();
        foreach (var (label, icon, window) in Areas)
        {
            bool selected = window == activeAreaKey; // null: the Editor
            var button = RailButton(label, icon, selected);
            button.Click += async (_, _) => await NavigateAsync(window);
            // R2: the selected item is marked by a 3 px amber bar on the rail's very left edge, 8 px inset.
            var bar = new Border
            {
                Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8), CornerRadius = new CornerRadius(0, 3, 3, 0),
                Background = UiTheme.Accent, IsVisible = selected, IsHitTestVisible = false,
            };
            bar.Classes.Add("rail-bar");
            railEntries.Add((window, button, bar));
            if (RailGate(window) is { } gate)
            {
                // firmware-detection S3: an area the detected firmware lacks is disabled and says why.
                button.IsEnabled = gate.Enabled;
                ToolTip.SetTip(button, gate.Reason is { } reason ? MacText.T(reason) : MacText.T(label));
                ToolTip.SetShowOnDisabled(button, true);
            }
            (BottomAreas.Contains(label) ? bottom : rail).Children.Add(new Grid { Children = { button, bar } });
            if (RuleAfter.Contains(label))
            {
                // R5: hr, 36 x 1 px line, centred, margin 4 auto.
                var rule = new Border { Width = 36, Height = 1, Background = UiTheme.Line, Margin = new Thickness(0, 4), HorizontalAlignment = HorizontalAlignment.Center };
                rule.Classes.Add("rail-rule");
                rail.Children.Add(rule);
            }
        }
        var column = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        column.Children.Add(rail);
        Grid.SetRow(bottom, 1);
        column.Children.Add(bottom);
        return new Border { Name = "AreaRail", Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = column, ClipToBounds = true };
    }

    /// <summary>
    /// Rail item (Fable review R1-R4, R8): full rail width, 50 high (Height = MinHeight), padding 7 2, a 20 px line icon,
    /// gap 3 and a 10 px SemiBold label; transparent at rest and on hover, text tx2 (tx when selected or hovered).
    /// </summary>
    static Button RailButton(string label, string icon, bool selected)
    {
        string shown = MacText.T(label);
        var content = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(Icons.Rail(icon));
        content.Children.Add(new TextBlock
        {
            Text = shown, FontSize = 10, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var foreground = selected ? UiTheme.Text : UiTheme.Text2;
        var button = new Button
        {
            Content = content, Height = 50, MinHeight = 50, MinWidth = 0, Padding = new Thickness(2, 7), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, Foreground = foreground, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
        };
        button.Resources["ButtonBackgroundPointerOver"] = Brushes.Transparent;
        button.Resources["ButtonBackgroundPressed"] = Brushes.Transparent;
        button.Resources["ButtonForegroundPointerOver"] = UiTheme.Text;
        button.Resources["ButtonForegroundPressed"] = UiTheme.Text;
        button.Resources["ButtonBorderBrushPointerOver"] = Brushes.Transparent;
        button.Resources["ButtonBorderBrushPressed"] = Brushes.Transparent;
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, shown);
        return button;
    }

    // Main window fidelity T1 (odd/tasks/main-fidelity.md S2): the header of artboard 04 (.top).
    readonly TextBlock slotChip = new() { Name = "SlotChip", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock saveChipText = new() { Name = "SaveChip", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
    readonly Avalonia.Controls.Shapes.Ellipse saveDot = new() { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
    readonly Border saveChip = new() { Height = 24, Padding = new Thickness(9, 0), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
    Control? libraryPane;
    Button? connectButton;

    /// <summary>Artboard 04 .btn through the button factory (Fable review H7, section 10); primary = amber.</summary>
    Button HeaderButton(string label, Action action, bool primary = false)
    {
        var button = UiButtons.Text(ButtonKind.Header, label, primary);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Click += (_, _) => Guard(action);
        return button;
    }

    static T Detached<T>(T control) where T : Control
    {
        // The header reuses controls kept in fields across shell rebuilds (language switch).
        switch (control.Parent)
        {
            case Panel panel: panel.Children.Remove(control); break;
            case Decorator decorator: decorator.Child = null; break;
            case ContentControl host: host.Content = null; break;
        }
        return control;
    }

    Control BuildHeader()
    {
        var header = new Grid { Name = "HeaderBar", ColumnDefinitions = new ColumnDefinitions($"{UiTheme.TrafficLightsWidth},*,Auto"), Background = UiTheme.Surface1 };
        // The first column is left free for the macOS traffic lights, which now sit inside the header. H1: it takes the
        // artboard's 72 px brand block, with its right border continuing the rail's edge up to the top.
        header.Children.Add(new Border { BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 1, 0), IsHitTestVisible = false });

        var preset = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0), ClipToBounds = true };
        StyleLibraryToggle();
        var logo = Icons.Logo(22);
        appLogo = logo;
        logo.Margin = new Thickness(0, 0, 10 - preset.Spacing, 0); // 10 px to the Presets button
        Avalonia.Automation.AutomationProperties.SetName(logo, "GP-200 Editor");
        ToolTip.SetTip(logo, "GP-200 Editor");
        preset.Children.Add(logo);
        preset.Children.Add(Detached(LibraryToggle));
        ApplyNarrowHeader(EffectiveWidth);
        preset.Children.Add(new Border
        {
            Padding = new Thickness(8, 4), CornerRadius = UiTheme.RadiusSmall, Background = UiTheme.Surface3, BorderBrush = UiTheme.Line2,
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Child = Detached(slotChip),
        });
        ToolTip.SetTip(slotChip.Parent as Control ?? slotChip, MacText.T("Slot del preset en la GP-200"));
        slotChip.FontFeatures = [FontFeature.Parse("tnum")]; // H3: tabular figures
        var names = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        title.Name = "PresetTitle";
        title.FontSize = 19; // H4: 19 px / 22 line, 700, letter-spacing .1
        title.FontWeight = FontWeight.Bold;
        title.LetterSpacing = 0.1;
        title.LineHeight = 22;
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.MaxWidth = 340; // a StackPanel gives its children unlimited width: keep long names off the actions
        subtitle.MaxWidth = 340;
        subtitle.Name = "PresetSubtitle";
        subtitle.FontSize = 11.5;
        subtitle.Foreground = UiTheme.Text2;
        subtitle.TextWrapping = TextWrapping.NoWrap;
        subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(Detached(title));
        names.Children.Add(Detached(subtitle));
        preset.Children.Add(names);
        var save = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        save.Children.Add(Detached(saveDot));
        save.Children.Add(Detached(saveChipText));
        Detached(saveChip).Child = save;
        preset.Children.Add(saveChip);
        preset.Children.Add(Detached(abSwitch)); // roadmap-songs-live.md S5: visible only while an A/B comparison is open
        preset.Children.Add(BuildSyncBadge()); // roadmap-songs-live.md S9: "N cambios pendientes", visible while the sync queue is not empty
        Grid.SetColumn(preset, 1);
        header.Children.Add(preset);

        // studio-header-polish S1: two groups split by one rule, 8 px inside a group and 12 px around the separator, all
        // controls 30 high on one centre line: connection (pill, Conectar, Reiniciar ahora) | document (Guardar, "…").
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var connection = new StackPanel { Name = "HeaderConnectionGroup", Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        // S6: ONE control (status dot + plug icon + label) replaces the status chip and the Conectar/Desconectar button.
        var connectContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        connectContent.Children.Add(Detached(connectionDot));
        connectContent.Children.Add(Icons.Make(Icons.Plug, 16));
        connectContent.Children.Add(Detached(connectionLabel));
        connectButton = UiButtons.Shape(new Button { Content = connectContent, Name = "ConnectButton", VerticalAlignment = VerticalAlignment.Center }, ButtonKind.Header);
        connectButton.Click += (_, _) =>
        {
            connectHover = false;
            Guard(() => _ = GuardAsync(() => ToggleLiveAsync(), UiText.T("Conexión GP-200")));
        };
        connectButton.PointerEntered += (_, _) => { connectHover = true; PaintConnection(CurrentConnectionState); };
        connectButton.PointerExited += (_, _) => { connectHover = false; PaintConnection(CurrentConnectionState); };
        connection.Children.Add(connectButton);
        // S2: after a profile change the upstream catalog needs a new process.
        restartButton = HeaderButton(MacText.T("Reiniciar ahora"), () => _ = GuardAsync(RestartAsync, MacText.T("Reiniciar ahora")), primary: true);
        restartButton.Name = "RestartNow";
        restartButton.IsVisible = Firmware.RestartPending;
        if (Firmware.RestartMessage is { } restartTip) ToolTip.SetTip(restartButton, restartTip);
        connection.Children.Add(restartButton);
        actions.Children.Add(connection);
        actions.Children.Add(new Border { Name = "HeaderSeparator", Width = 1, Height = 22, Background = UiTheme.Line, VerticalAlignment = VerticalAlignment.Center });

        var document = new StackPanel { Name = "HeaderDocumentGroup", Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        // S2: a 16 px save line icon before the label (icon + text button, gap 6 in the header).
        var saveButton = UiButtons.IconText(ButtonKind.Header, Icons.Save, UiText.T("Guardar"), iconSize: 16, gap: 6);
        saveButton.Name = "SaveButton";
        saveButton.VerticalAlignment = VerticalAlignment.Center;
        saveButton.Click += (_, _) => Guard(() => _ = GuardAsync(() => SaveAsync(SaveMode.Save), UiText.T("Guardar")));
        document.Children.Add(saveButton);

        // File and undo/redo leave the header (S2): same operations, in the More menu. H10: a 30x30 icon button with a
        // 16 px three-dot vector. S4: it opens a custom themed dropdown (HeaderMenu), never the native MenuFlyout.
        var more = UiButtons.IconOnly(ButtonKind.Header, Icons.More, 16, filled: true);
        more.Width = more.MinWidth = 30;
        more.Padding = new Thickness(0);
        more.VerticalAlignment = VerticalAlignment.Center;
        more.Name = "MoreMenu";
        Avalonia.Automation.AutomationProperties.SetName(more, MacText.T("Más acciones"));
        ToolTip.SetTip(more, MacText.T("Más acciones: archivo, deshacer y rehacer"));
        MoreMenuControl = new HeaderMenu(more,
        [
            new(MacText.T("Importar"), Icons.Import, () => _ = GuardAsync(() => ImportOverrideForTest?.Invoke() ?? ImportAsync(), MacText.T("Importar"))),
            new(UiText.T("Guardar como"), Icons.Save, () => _ = GuardAsync(() => SaveAsync(SaveMode.SaveAs), UiText.T("Guardar"))),
            new(MacText.T("Exportar"), Icons.Export, () => _ = GuardAsync(() => SaveAsync(SaveMode.Export), MacText.T("Exportar"))),
            HeaderMenuItem.Separator,
            new(UiText.T("Deshacer"), Icons.Undo, () => Guard(() => UndoLastChange())),
            new(UiText.T("Rehacer"), Icons.Redo, () => Guard(() => RedoLastChange())),
        ], MacText.T("Más acciones"));
        var menu = MoreMenuControl;
        more.Click += (_, _) => menu.Toggle();
        // The popup is a logical child next to its button (it takes no layout space).
        document.Children.Add(new Grid { Name = "MoreMenuHost", Children = { more, menu.Popup } });
        actions.Children.Add(document);
        Grid.SetColumn(actions, 2);
        header.Children.Add(actions);
        PaintSaveChip(current?.Dirty == true);
        PaintAbSwitch();
        PaintConnection(live is not null);
        return new Border { BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
    }

    /// <summary>Artboard 04 .libtog: icon and label; raised with a filled pane while the library shows.</summary>
    TextBlock? libraryLabel;
    Control? appLogo;
    // design/app-logo/01-cable-onda.html, compact variant: narrow windows keep a 20 px mark and an icon-only "Presets".
    internal const double NarrowHeaderWidth = UiTheme.LibraryAutoHideWidth; // where the library already hides itself

    // The narrower of the requested width and the client area (the user can shrink below a width set in code).
    double EffectiveWidth => double.IsNaN(Width) ? ClientSize.Width : ClientSize.Width > 0 ? Math.Min(Width, ClientSize.Width) : Width;

    void ApplyNarrowHeader(double width)
    {
        bool narrow = width < NarrowHeaderWidth;
        if (appLogo is not null) appLogo.Width = appLogo.Height = narrow ? 20 : 22;
        if (libraryLabel is not null) libraryLabel.IsVisible = !narrow;
        LibraryToggle.Padding = narrow ? new Thickness(8, 0) : new Thickness(8, 0, 10, 0);
    }

    void StyleLibraryToggle()
    {
        // H2: 16 px vector icon (viewBox 16, stroke 1.5); its left pane is a second, filled path shown with the library.
        libraryPane = Icons.Make(Icons.PresetsPane, 16, filled: true);
        libraryPane.Name = "LibraryPane";
        var icon = new Grid { Name = "LibraryIcon", Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, Children = { Icons.Make(Icons.PresetsToggle, 16), libraryPane } };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(icon);
        libraryLabel = UiButtons.Label(MacText.T("Presets"), 12.5, FontWeight.SemiBold);
        libraryLabel.Name = "LibraryLabel";
        content.Children.Add(libraryLabel);
        LibraryToggle.Content = content;
        // Section 10 rules through the factory, then the .libtog padding 0 10 0 8. ToggleButton is not matched by the
        // "ui" colour styles (exact type), so its two states keep the resources below.
        UiButtons.Shape(LibraryToggle, ButtonKind.Header);
        LibraryToggle.Padding = new Thickness(8, 0, 10, 0);
        LibraryToggle.VerticalAlignment = VerticalAlignment.Center;
        var resources = LibraryToggle.Resources;
        resources["ToggleButtonBackground"] = UiTheme.Surface2;
        resources["ToggleButtonBackgroundPointerOver"] = UiTheme.Surface3;
        resources["ToggleButtonBackgroundPressed"] = UiTheme.Surface3;
        resources["ToggleButtonBorderBrush"] = UiTheme.Line2;
        resources["ToggleButtonBorderBrushPointerOver"] = UiTheme.Line2;
        resources["ToggleButtonBorderBrushPressed"] = UiTheme.Line2;
        resources["ToggleButtonForeground"] = UiTheme.Text2;
        resources["ToggleButtonForegroundPointerOver"] = UiTheme.Text;
        resources["ToggleButtonForegroundPressed"] = UiTheme.Text;
        resources["ToggleButtonBackgroundChecked"] = UiTheme.Surface3;
        resources["ToggleButtonBackgroundCheckedPointerOver"] = UiTheme.Surface3;
        resources["ToggleButtonBackgroundCheckedPressed"] = UiTheme.Surface3;
        resources["ToggleButtonBorderBrushChecked"] = UiTheme.Text2;
        resources["ToggleButtonBorderBrushCheckedPointerOver"] = UiTheme.Text2;
        resources["ToggleButtonBorderBrushCheckedPressed"] = UiTheme.Text2;
        resources["ToggleButtonForegroundChecked"] = UiTheme.Text;
        resources["ToggleButtonForegroundCheckedPointerOver"] = UiTheme.Text;
        resources["ToggleButtonForegroundCheckedPressed"] = UiTheme.Text;
        PaintLibraryIcon();
    }

    void PaintLibraryIcon()
    {
        bool open = LibraryToggle.IsChecked == true;
        if (libraryPane is not null) libraryPane.IsVisible = open;
        ToolTip.SetTip(LibraryToggle, open ? MacText.T("Ocultar la lista de presets") : MacText.T("Mostrar la lista de presets"));
    }

    /// <summary>Artboard 04 .savechip: grey when saved, amber while there are unsaved changes.</summary>
    /// <summary>Highlights the active preset's pedal slot (when it was read from the pedal) and its unsaved dot in the library.</summary>
    void SyncLibraryMarks()
    {
        if (libraryPanel is null) return;
        libraryPanel.CurrentSlot = current is not null && current == liveEntry && live is not null ? current.Document.Index : null;
        libraryPanel.Unsaved = current?.Dirty == true;
    }

    void PaintSaveChip(bool unsaved)
    {
        SyncLibraryMarks();
        saveChipText.Text = unsaved ? MacText.T("Sin guardar") : MacText.T("Guardado");
        saveChipText.Foreground = unsaved ? UiTheme.Accent : UiTheme.Text2;
        saveDot.Fill = unsaved ? UiTheme.Accent : UiTheme.Text3;
        saveChip.BorderBrush = unsaved ? UiTheme.Accent : UiTheme.Line;
        saveChip.Background = unsaved ? UiTheme.AccentBg : Brushes.Transparent;
    }


    // Main window fidelity T1 (S3): artboard 04 .scenes: caption, BASE / A-H, then the one-line explanation.
    // Fable review G1: compact size set when the content area (window - rail - docked library) is under 1168 px.
    bool compact;
    DockPanel? sceneBarRow;
    readonly ContentControl sceneSummary = new() { Name = "SceneSummary", VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };

    void ApplyCompact(double contentWidth)
    {
        bool value = contentWidth < UiTheme.CompactWidth;
        bool changed = value != compact;
        compact = value;
        if (sceneBarRow is not null) sceneBarRow.Margin = new Thickness(UiTheme.Pad(compact), 0);
        if (changed) UpdateSceneSummary();
    }

    void UpdateSceneSummary() => sceneSummary.Content = BuildSceneSummary(workspace?.Scenes, sceneToolbar.ShownScene, compact);

    // Main window fidelity T1 (S3), Fable review section 3: .scenes: caption, BASE / A-H, then the one-line summary
    // (flex 1, single line), padding 0 --pad, gap 10, 46 px including the 1 px bottom border.
    Control BuildSceneBar()
    {
        // L6: docked left to right, so the buttons get the room left by the caption (their names trim in it) and the
        // explanation only what the buttons leave: it trims first and never pushes them.
        var bar = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(UiTheme.Pad(compact), 0) };
        sceneBarRow = bar;
        var caption = new TextBlock { Text = MacText.T("ESCENAS"), Foreground = UiTheme.Text2, FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = 0.9, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(caption, Dock.Left);
        bar.Children.Add(caption);
        Detached(sceneToolbar);
        sceneToolbar.Execute = ExecuteToolbarSceneAsync;
        sceneToolbar.Failed = error => ReportError(error, MacText.T("Escenas"));
        sceneToolbar.Preview = id => workspace?.PreviewScene(id);
        sceneToolbar.ShownChanged = _ => UpdateSceneSummary();
        sceneToolbar.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(sceneToolbar, Dock.Left);
        bar.Children.Add(sceneToolbar);
        Detached(sceneSummary).Margin = new Thickness(10, 0, 0, 0);
        bar.Children.Add(sceneSummary);
        UpdateSceneSummary();
        return new Border { Name = "SceneBar", BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar, ClipToBounds = true };
    }

    static readonly IBrush ChipBorder = new SolidColorBrush(Color.FromArgb(0x73, 0xF5, 0xB9, 0x42)); // rgba(245,185,66,.45)

    /// <summary>
    /// Scene summary of artboard 04 (.sc-sum, Fable review S7): 12 px tx2 with the bold part in tx, one line; for a scene
    /// with changes, its change chips (.dchip): 3 in the roomy size set, 2 in compact, then "+N".
    /// </summary>
    internal static Control BuildSceneSummary(SceneSet? set, string? scene, bool compact)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        TextBlock Lead(string bold, string rest, bool trim)
        {
            var text = new TextBlock { FontSize = 12, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap };
            if (trim) text.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Inlines!.Add(new Run(bold) { Foreground = UiTheme.Text, FontWeight = FontWeight.Bold });
            text.Inlines.Add(new Run(rest));
            return text;
        }
        if (scene is null)
        {
            return Lead("BASE", " " + MacText.T("es el preset guardado. Elige una escena y verás qué cambia."), trim: true);
        }
        string name = MacText.T("Escena") + " " + scene;
        if (set is null || set.Scenes.All(s => s.Id != scene))
        {
            return Lead(name, " " + MacText.T("activa: sus cambios están en la GP-200."), trim: true);
        }
        var changes = set.Rows.Where(r => r.Values.TryGetValue(scene, out var value) && value != r.Base).ToList();
        if (changes.Count == 0)
        {
            return Lead(name, " " + MacText.T("vacía: suena igual que BASE."), trim: true);
        }
        string count = changes.Count == 1 ? MacText.T("cambio sobre BASE:") : MacText.T("cambios sobre BASE:");
        row.Children.Add(Lead(name, $" · {changes.Count} {count}", trim: false));
        int max = compact ? 2 : 3;
        foreach (var change in changes.Take(max)) row.Children.Add(ChangeChip(change, scene));
        if (changes.Count > max)
            row.Children.Add(new TextBlock { Text = $"+{changes.Count - max}", FontSize = 12, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    static Border ChangeChip(SceneRow change, string scene)
    {
        string block = PresetDocument.Modules[change.Module];
        string value = change.Values[scene];
        var text = new TextBlock { FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Accent, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap };
        if (change.Base is "ON" or "OFF" && value is "ON" or "OFF")
            text.Inlines!.Add(new Run($"{block} " + (value == "ON" ? MacText.T("se enciende") : MacText.T("se apaga"))));
        else
        {
            int dot = change.Label.IndexOf(" · ", StringComparison.Ordinal);
            string param = dot >= 0 ? change.Label[(dot + 3)..] : change.Label;
            text.Inlines!.Add(new Run($"{block} {param} "));
            text.Inlines.Add(new Run(change.Base) { TextDecorations = TextDecorations.Strikethrough, Foreground = UiTheme.Text2, FontWeight = FontWeight.Medium });
            text.Inlines.Add(new Run("→" + value));
        }
        var chip = new Border
        {
            Padding = new Thickness(7, 2), CornerRadius = new CornerRadius(5), Background = UiTheme.AccentBg, BorderBrush = ChipBorder,
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Child = text,
        };
        chip.Classes.Add("dchip");
        return chip;
    }

    LibraryPanel? libraryPanel;

    internal const string SelectNeedsPedalText = "Conecta la GP-200 para seleccionar este preset.";

    /// <summary>
    /// A click (or Enter, or an arrow) on a pedal row of the library: the pedal switches to that slot through the one selection
    /// primitive the upstream editor uses (<see cref="BankService.SelectAsync"/>: it keeps unsaved pedal state in a backup, sends
    /// the selection and reads the slot back), then the window follows it exactly as it does when the pedal changes preset by
    /// itself (<see cref="ApplyPedalStateAsync"/>: an unsaved working copy is kept apart, the new preset opens).
    /// </summary>
    async Task SelectPedalSlotAsync(int slot)
    {
        if (live is not { } session || liveEntry is not { } entry)
        {
            status.Text = MacText.T(SelectNeedsPedalText);
            libraryPanel?.ClearPicked();
            return;
        }
        if (liveBusy || polling || sceneStatusPolling || liveEdits.Running || liveEdits.Pending is not null || LiveEditRefusal() is not null)
        {
            status.Text = MacText.T("Espera a que termine la operación en curso con la GP-200.");
            libraryPanel?.ClearPicked();
            return;
        }
        if (entry.DeviceSlot == slot)
        {
            // Already the pedal's preset: show it if a file of this Mac was open instead.
            if (current != entry) { current = entry; RenderDocument(); }
            return;
        }
        liveBusy = true;
        try
        {
            var actual = await new BankService().SelectAsync(slot);
            if (live != session) return;
            session.AcceptSnapshot(actual);
            await ApplyPedalStateAsync(entry, actual);
            devicePollSchedule.Complete(DateTime.UtcNow, true);
            status.Text = UiText.T("Preset activo · cambios directos, guardar es una acción separada.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Like the upstream editor: a selection that was not confirmed is reported, the session stays (the next poll
            // reports a real disconnection).
            ConnectionLog.Write("select preset failed", error);
            status.Text = error.Message;
            libraryPanel?.ClearPicked();
        }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
    }

    internal Task SelectPedalSlotForTestAsync(int slot) => SelectPedalSlotAsync(slot);

    Control BuildLibrarySidebar()
    {
        libraryPanel = new LibraryPanel(this);
        HookSceneBadges();
        libraryPanel.CollapseRequested += () => LibraryToggle.IsChecked = false;
        libraryPanel.PedalSlotSelected += slot => _ = SelectPedalSlotAsync(slot);
        SyncLibraryMarks();
        libraryPanel.LocalOpened += opened => { if (!rendering && opened is LibraryEntry entry) OpenLocal(entry); };
        libraryPanel.LocalMenu = item => item is LibraryEntry entry ? LocalActions(entry) : [];
        libraryPanel.LocalBytes = items => items.OfType<LibraryEntry>().Select(entry => entry.Document.ToBytes()).ToList();
        libraryPanel.LocalExport = items => ExportLocalAsync(items.OfType<LibraryEntry>().ToList());
        SyncLocalList();
        return new Border { Name = "LibraryColumn", Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = libraryPanel };
    }

    // ---------- USB audio level (redesign T7) ----------
    UsbAudioMeter? usbMeter;
    SignalFlowView? meteredFlow;
    bool usbHooked;

    void HookUsbMeter()
    {
        if (usbHooked) return;
        usbHooked = true;
        Closed += (_, _) => usbMeter?.Dispose();
    }

    /// <summary>Starts measuring the GP-200 USB audio when the pedal is connected; stops when it disconnects.</summary>
    void AttachFlow(SignalFlowView flow)
    {
        meteredFlow = flow;
        flow.SetUsbAudio(usbMeter is not null);
    }

    void UpdateUsbMeter(bool connected)
    {
        PaintConnection(connected);
        if (connected && usbMeter is null)
        {
            // Device discovery runs ffmpeg: never on the UI thread.
            var meter = new UsbAudioMeter();
            usbMeter = meter;
            if (libraryPanel is not null) _ = libraryPanel.RefreshPedalSafeAsync();
            _ = Task.Run(() => meter.Start(
                (l, r) => Avalonia.Threading.Dispatcher.UIThread.Post(() => meteredFlow?.Meter.SetLevels(l, r)),
                () => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (usbMeter != meter) return;
                    usbMeter = null;
                    meter.Dispose();
                    meteredFlow?.Meter.Reset();
                    meteredFlow?.SetUsbAudio(false);
                }))).ContinueWith(started => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (usbMeter != meter) { meter.Dispose(); return; } // superseded or disconnected meanwhile
                    if (started.IsCompletedSuccessfully && started.Result) meteredFlow?.SetUsbAudio(true);
                    else { usbMeter = null; meter.Dispose(); meteredFlow?.SetUsbAudio(false); }
                }));
            return;
        }
        else if (!connected && usbMeter is not null)
        {
            usbMeter.Dispose();
            usbMeter = null;
            meteredFlow?.Meter.Reset();
        }
        meteredFlow?.SetUsbAudio(false);
        if (libraryPanel is not null) _ = libraryPanel.RefreshPedalSafeAsync();
    }

    // ---------- Firmware and update notices ----------
    internal readonly Button UpdateBanner = new()
    {
        Name = "UpdateBanner", IsVisible = false, FontSize = 12, Padding = new Thickness(10, 2), Margin = new Thickness(8, 0),
        VerticalAlignment = VerticalAlignment.Center, Background = UiTheme.AccentBg, Foreground = UiTheme.Accent,
    };
    UpdateChecker? updates;
    UpdateNotice? notice;
    UpdateChecker Updates => updates ??= new UpdateChecker();

    void OpenFirmware() => _ = OpenFirmwareAsync();

    /// <summary>Shows Ajustes on its Firmware page: the one place the install assistant lives (studio-settings-firmware.md S1).</summary>
    internal async Task<bool> OpenFirmwareAsync()
    {
        if (!await NavigateAsync(SettingsArea)) return false;
        (activeArea as SettingsAreaWindow)?.ShowFirmware();
        return true;
    }
    internal UpdateChecker UpdateCheckerForTest { set => updates = value; }

    FirmwareWindow CreateFirmwareArea()
    {
        var view = new FirmwareWindow(new FirmwareHost(this));
        view.AutoCheckChanged += ApplyAutoCheck;
        return view;
    }

    /// <summary>Off hides the update button; on checks again right away.</summary>
    internal void ApplyAutoCheck(bool on)
    {
        if (!on)
        {
            notice = null;
            UpdateBanner.IsVisible = false;
        }
        else _ = CheckForUpdatesAsync(force: true);
    }

    /// <summary>Checks Goaltoday's firmware and editor releases at launch (at most once a day), off the UI thread.</summary>
    async Task CheckForUpdatesAsync(bool force = false)
    {
        var found = await Task.Run(() => Updates.CheckAsync(force));
        if (found is not null) ShowUpdateNotice(found);
    }

    internal void ShowUpdateNotice(UpdateNotice found)
    {
        notice = found;
        string? text = found.Firmware is { } firmware ? $"{MacText.T("Nuevo firmware disponible:")} {firmware.Label}"
            : found.Editor is { } editor ? $"{MacText.T("Nueva versión del editor de Goaltoday:")} {editor.Tag}" : null;
        UpdateBanner.Content = text;
        UpdateBanner.IsVisible = text is not null;
        if (found.NotifyFirmware && found.Firmware is not null) Notify($"{MacText.T("Nuevo firmware disponible:")} {found.Firmware.Label}");
        if (found.NotifyEditor && found.Editor is not null) Notify($"{MacText.T("Nueva versión del editor de Goaltoday:")} {found.Editor.Tag}");
    }

    void HookUpdateBanner() => UpdateBanner.Click += (_, _) =>
    {
        if (notice?.Firmware is not null) OpenFirmware();
        else if (notice?.Editor is { } editor) Launch(editor.Url);
    };

    /// <summary>macOS notification; the text travels as an argument, never inside the script.</summary>
    static void Notify(string text)
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            var info = new System.Diagnostics.ProcessStartInfo("osascript") { UseShellExecute = false };
            foreach (var a in new[] { "-e", "on run argv", "-e", "display notification (item 1 of argv) with title \"GP-200\"", "-e", "end run", text }) info.ArgumentList.Add(a);
            System.Diagnostics.Process.Start(info)?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception) { /* no notification */ }
    }

    static void Launch(string target, string? application = null)
    {
        var info = new System.Diagnostics.ProcessStartInfo("open") { UseShellExecute = false };
        if (application is not null) { info.ArgumentList.Add("-a"); info.ArgumentList.Add(application); }
        info.ArgumentList.Add(target);
        try
        {
            using var process = System.Diagnostics.Process.Start(info)!;
            process.WaitForExit(5000);
            // Chrome missing: fall back to the default browser.
            if (application is not null && process.ExitCode != 0) Launch(target);
        }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// <summary>Valeton's official GP-200 software in /Applications or ~/Applications, if installed.</summary>
    static string? FindValetonApp()
    {
        string[] roots = ["/Applications", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications")];
        return roots.Where(Directory.Exists)
            .SelectMany(r => Directory.EnumerateDirectories(r, "*.app", new EnumerationOptions { IgnoreInaccessible = true }))
            .FirstOrDefault(app =>
            {
                string name = Path.GetFileNameWithoutExtension(app).Replace(" ", "", StringComparison.Ordinal);
                return (name.Contains("GP-200", StringComparison.OrdinalIgnoreCase) || name.Contains("GP200", StringComparison.OrdinalIgnoreCase) || name.Contains("Valeton", StringComparison.OrdinalIgnoreCase))
                    && !name.Contains("Replica", StringComparison.OrdinalIgnoreCase) && !name.Contains("Mac", StringComparison.Ordinal) && !name.Contains("Studio", StringComparison.Ordinal);
            });
    }

    sealed class FirmwareHost(EditorWindow window) : IFirmwareHost
    {
        public UpdateChecker Updates => window.Updates;
        public string PedalState => window.live is null ? MacText.T("No conectada") : window.Firmware.PedalState;
        public string DownloadRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 Firmware");
        public string? ValetonApp { get; } = FindValetonApp();
        public Task<string> GetAsync(Uri uri, CancellationToken token) => UpdateFeed.GetAsync(uri, token);
        // usb-fixes S5: the assistant's backup goes to its own "antes de actualizar" folder.
        public async Task<string?> BackupAllAsync() => window.libraryPanel is { } panel ? await panel.BackupAsync(beforeFirmware: true) : null;
        public void Launch(string target, string? application = null) => EditorWindow.Launch(target, application);
    }

    // ---------- ILibraryHost ----------
    IPedalBank? ILibraryHost.Pedal => live is null ? null : new BankPedal();
    string ILibraryHost.AutomaticBackupFolder => AppPaths.Backups;
    bool ILibraryHost.Busy => liveBusy || liveEdits.Running || liveEdits.Pending is not null || activeArea?.IsBusy == true;
    bool ILibraryHost.SupportsBankMove => Firmware.MoveBank.Enabled;
    internal bool SupportsBankMoveForTest => Firmware.MoveBank.Enabled;
    async Task ILibraryHost.AfterPedalWriteAsync()
    {
        // A write can create, move or drop Scene banks anywhere: what the list knew about scenes is stale (S2).
        sceneBadges.Forget();
        // A bank write can touch the active preset: reread it so the editor never shows stale values.
        if (live is not null) await RefreshDeviceAsync();
    }
    string ILibraryHost.BackupRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 Respaldos");
    Task<bool> ILibraryHost.ConfirmAsync(string message) => LibraryDialogs.ConfirmAsync(this, message);
    // A history restore (odd/tasks/roadmap-songs-live.md S6) answers the slot question itself, once; any other caller is asked as usual.
    Task<int?> ILibraryHost.AskSlotAsync(string title) => historySlotAnswer.Take() is int restoreSlot ? Task.FromResult<int?>(restoreSlot) : LibraryDialogs.AskSlotAsync(this, title);
    void ILibraryHost.Announce(string message) => status.Text = message;
    bool ILibraryHost.SuggestStock => Firmware.SuggestStock;
    Task ILibraryHost.SwitchToStockAsync() => SwitchToStockAsync();
    Task<string?> ILibraryHost.ChooseBackupAsync(IReadOnlyList<BackupChoice> choices) => LibraryDialogs.ChooseBackupAsync(this, choices);

    /// <summary>
    /// Identity from this connection's detection, the state records (globals, EQ, footswitch) and the IR and SnapTone
    /// catalogs read now, through the same catalog reads the IR and SnapTone areas use. Each read fails on its own.
    /// </summary>
    Task<DeviceBackupParts> ILibraryHost.ReadDevicePartsAsync() =>
        PedalDevice.ReadPartsAsync(Firmware.Detected?.Identity is { Length: > 0 } read ? read : null);

    // ---------- presets on this Mac ----------
    async Task RenameLocalAsync()
    {
        if (current is null || await LibraryDialogs.AskNameAsync(this, current.Document.Name) is not { } name) return;
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[\\x20-\\x7e]{1,16}$"))
        {
            status.Text = MacText.T("El nombre debe tener de 1 a 16 caracteres ASCII imprimibles.");
            return;
        }
        // Upstream BankService.RenamedCopy writes the 16-byte name field; the previous state goes to Undo.
        current.Undo.Push(current.Document.ToBytes());
        current.Redo.Clear();
        current.Document = BankService.RenamedCopy(current.Document, name);
        RenderDocument();
    }

    void DuplicateLocal()
    {
        if (current is null) return;
        var bytes = current.Document.ToBytes();
        AddImportedBytes(bytes, Path.GetFileNameWithoutExtension(current.Path) + " " + MacText.T("copia") + ".prst");
        RenderDocument();
    }

    void RemoveLocal()
    {
        if (current is null) return;
        if (entries.Count <= 1)
        {
            status.Text = MacText.T("La lista necesita al menos un preset abierto.");
            return;
        }
        int index = entries.IndexOf(current);
        entries.Remove(current);
        current = entries[Math.Clamp(index, 0, entries.Count - 1)];
        RenderDocument();
    }

    async Task TrashLocalAsync()
    {
        if (current is null || !File.Exists(current.Path)) return;
        if (IsBundledPresetPath(current.Path))
        {
            status.Text = MacText.T("Los presets que trae la app no se pueden mover a la papelera.");
            return;
        }
        if (!await LibraryDialogs.ConfirmAsync(this, $"{MacText.T("Se moverá a la papelera el archivo")} {Path.GetFileName(current.Path)}.")) return;
        // Finder's delete keeps "Put Back"; the path is passed as an argument, never inside the script text.
        var info = new System.Diagnostics.ProcessStartInfo("osascript") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var a in new[] { "-e", "on run argv", "-e", "tell application \"Finder\" to delete (POSIX file (item 1 of argv) as alias)", "-e", "end run", current.Path }) info.ArgumentList.Add(a);
        using (var process = System.Diagnostics.Process.Start(info)!)
        {
            string error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0 || File.Exists(current.Path))
            {
                status.Text = MacText.T("No se pudo mover a la papelera:") + $" {error.Trim()}";
                return;
            }
        }
        RemoveLocal();
    }

    /// <summary>Sends the open preset; several at once go through the library's select mode.</summary>
    async Task SendSelectedToPedalAsync()
    {
        if (current is not null && libraryPanel is not null) await libraryPanel.SendToPedalAsync([current.Document.ToBytes()]);
    }

    void OpenLocal(LibraryEntry entry)
    {
        if (entry == current || !entries.Contains(entry)) return;
        current = entry;
        RenderDocument();
    }

    /// <summary>The "⋯" menu of a preset on this Mac: each operation runs on that preset (it is opened first).</summary>
    IReadOnlyList<(string Header, Action Run)> LocalActions(LibraryEntry entry)
    {
        (string, Action) On(string header, Action action) => (header, () => { OpenLocal(entry); action(); });
        return
        [
            On(MacText.T("Renombrar"), () => _ = GuardAsync(RenameLocalAsync, MacText.T("Renombrar"))),
            On(MacText.T("Duplicar"), () => Guard(DuplicateLocal)),
            On(MacText.T("Enviar a la GP-200…"), () => _ = GuardAsync(SendSelectedToPedalAsync, MacText.T("Enviar a la GP-200…"))),
            // roadmap-songs-live.md S9: no pedal needed; the preset waits in the sync queue until the user confirms it in "Sincronizar".
            On(MacText.T("Enviar a la GP-200 al conectar…"), () => QueueForSyncFromMenu(entry)),
            On(MacText.T("Quitar de la lista"), () => Guard(RemoveLocal)),
            On(MacText.T("Mover el archivo a la papelera"), () => _ = GuardAsync(TrashLocalAsync, MacText.T("Mover el archivo a la papelera"))),
        ];
    }

    /// <summary>Writes the chosen presets as .prst files into a folder the user picks.</summary>
    async Task ExportLocalAsync(IReadOnlyList<LibraryEntry> chosen)
    {
        if (chosen.Count == 0) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = MacText.T("Exportar presets"), AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } folder) return;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in chosen)
        {
            string name = System.Text.RegularExpressions.Regex.Replace(entry.LibraryName, "[^A-Za-z0-9 _-]", "_").Trim();
            if (name.Length == 0) name = "preset";
            string file = name;
            for (int copy = 2; !used.Add(file); copy++) file = $"{name} {copy}";
            await File.WriteAllBytesAsync(Path.Combine(folder, file + ".prst"), entry.Document.ToBytes());
        }
        status.Text = $"{chosen.Count} {MacText.T("exportados en")} {folder}";
    }

    /// <summary>
    /// The library's list for this Mac (artboard 04 src=mac): files first, then the drafts added from the AI panel; a
    /// preset read from the pedal shows its position instead of ".prst". The date is the file's, or when it was added.
    /// </summary>
    void SyncLocalList()
    {
        if (libraryPanel is null) return;
        LocalPreset Row(LibraryEntry entry)
        {
            bool draft = aiDrafts.Contains(entry);
            DateTime? modified = null;
            try { if (File.Exists(entry.Path)) modified = File.GetLastWriteTime(entry.Path); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            if (modified is null)
            {
                if (!addedAt.TryGetValue(entry, out var added)) addedAt[entry] = added = DateTime.Now;
                modified = added;
            }
            string kind = draft ? MacText.T("IA") : entry.DeviceSlot is int slot ? BankService.Position(slot) : ".prst";
            return new LocalPreset(entry, kind, entry.LibraryName, draft, modified, entry.Dirty, LocalSceneCount(entry));
        }
        libraryPanel.SetLocal([.. entries.Select(Row).OrderBy(row => row.Draft)], current);
    }

    /// <summary>Adds a preset built in the AI panel: it is listed under "Borradores de IA", with its scenes when it has them.</summary>
    internal void AddAiDraft(byte[] bytes, string name, System.Text.Json.Nodes.JsonObject? song = null)
    {
        if (song is null) AddImportedBytes(bytes, name); else AddImportedSong(bytes, name, song);
        if (current is not null) aiDrafts.Add(current);
    }

    Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Background = UiTheme.Surface2, Foreground = UiTheme.Text, Padding = new Thickness(12, 7), BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = UiTheme.Radius };
        button.Click += (_, _) => Guard(action);
        return button;
    }

    void Guard(Action action)
    {
        try { action(); }
        catch (Exception error) { ReportError(error, MacText.T("GP200 Studio")); }
    }

    async Task GuardAsync(Func<Task> action, string caption)
    {
        try { await action(); }
        catch (Exception error) { ReportError(error, caption); }
    }

    internal void InvokeGuardForTest(Action action) => Guard(action);

    internal void ReportError(Exception error, string caption)
    {
        ConnectionLog.Write("error shown: " + caption, error);
        status.Text = error.Message;
        if (IsVisible)
            _ = UiDialogs.ShowAsync(this, error.Message, caption);
    }

    void RenderEmpty()
    {
        title.Text = UiText.T("Un espacio para tu sonido");
        subtitle.Text = MacText.T("Abre un preset para explorar bloques, parámetros y asignaciones.");
        saveChip.IsVisible = false;
        if (slotChip.Parent is Control slotBox) slotBox.IsVisible = false;
        UpdateStatusRight();
    }

    /// <summary>Language switch (Ajustes → Idioma, studio-header-polish S3): saves the choice and rebuilds the shell in the new language.</summary>
    void SwitchLanguage(bool persist)
    {
        MacText.SetLanguage(UiText.Language == "en" ? "es" : "en", persist);
        var keepStatus = status.Text;
        // The shell reuses controls kept in fields (status, library, toolbar...): take the old tree apart first.
        if (areaContent is not null) areaContent.Content = null; // the shown view survives the rebuild
        Dismantle(Content as Control);
        Content = BuildModernShell();
        if (current is not null) RenderDocument(); else RenderEmpty();
        if (live is null) SetDisconnected();
        else status.Text = keepStatus;
    }

    static void Dismantle(Control? control)
    {
        switch (control)
        {
            case Panel panel:
                var children = panel.Children.ToList();
                panel.Children.Clear();
                foreach (var child in children) Dismantle(child);
                break;
            case Decorator decorator:
                var inner = decorator.Child;
                decorator.Child = null;
                Dismantle(inner);
                break;
            case ContentControl host:
                var content = host.Content as Control;
                host.Content = null;
                Dismantle(content);
                break;
        }
    }

    internal void SwitchLanguageForTest() => SwitchLanguage(persist: false);

    internal void RenderDocumentForTests() => RenderDocument();

    void RenderDocument()
    {
        if (current is null || Content is not Grid root)
            return;
        rendering = true;
        try
        {
            var document = current.Document;
            var catalog = Catalog;
            selectedModule = document.Chain.Contains(selectedModule) ? selectedModule : document.Chain[0];
            if (catalog.Find(selectedModule, document.GetEffect(selectedModule).Code)?.Parameters.Count == 0)
                selectedModule = document.Chain.FirstOrDefault(module => catalog.Find(module, document.GetEffect(module).Code)?.Parameters.Count > 0);
            string slot = $"{document.Index / 4 + 1:00}-{(char)('A' + document.Index % 4)}";
            title.Text = document.Name;
            slotChip.Text = slot;
            saveChip.IsVisible = true;
            (slotChip.Parent as Control)!.IsVisible = true;
            PaintSaveChip(current.Dirty);
            PaintAbSwitch();
            // S2: "<artist> · <song> · <bpm> BPM" from the song spec when known, else where the preset lives.
            subtitle.Text = songCaptions.GetValueOrDefault(current)
                ?? $"{(current == liveEntry && live is not null ? MacText.T("EN VIVO") : MacText.T("LOCAL"))} · {slot} · {document.Tempo} BPM";
            PaintConnection(live is not null);
            SyncLocalList();
            workspace = new EditorWorkspace(document, catalog, selectedModule,
                module => Guard(() => SelectModule(module)),
                (module, slot, value) => Guard(() => SetParameter(module, slot, value)),
                (module, slot) => Guard(() => ResetParameter(module, slot)),
                (module, enabled) => Guard(() => SetBypass(module, enabled)),
                (module, target) => Guard(() => MoveBlock(module, target)),
                this,
                ScenesFor(current),
                SetModel);
            workspace.Firmware = Firmware;
            workspace.FlowCreated += AttachFlow;
            // The chain was rebuilt: show the scene the bar has selected again, or go back to BASE for another preset.
            if (sceneBarEntry != current) sceneToolbar.ResetPreview();
            sceneBarEntry = current;
            var songScenes = ScenesFor(current)?.Scenes ?? [];
            sceneToolbar.SetStored(songScenes.Select(scene => scene.Id), songScenes.GroupBy(scene => scene.Id).ToDictionary(group => group.Key, group => group.First().Label));
            if (sceneToolbar.ShownScene is { } shownScene) workspace.PreviewScene(shownScene);
            UpdateSceneSummary();
            UpdateStatusRight();
            if (workspace.Flow is { } createdFlow) AttachFlow(createdFlow);
            if (workspaceHost is not null) workspaceHost.Content = workspace;
        }
        finally
        {
            rendering = false;
        }
    }

    void SelectModule(byte module) { selectedModule = module; RenderDocument(); }

    /// <summary>The model change path of the effect picker and the "Efectos" area: one undoable (or live) edit.</summary>
    void SetModel(byte module, AlgorithmInfo algorithm) => Guard(() => Edit(document => document.SetAlgorithm(module, algorithm)));

    void SetParameter(byte module, int slot, float value)
    {
        if (rendering || current is null)
            return;
        var source = current == liveEntry && liveEdits.Desired is not null ? liveEdits.Desired : current.Document;
        if (BitConverter.SingleToInt32Bits(source.GetEffect(module).Parameters[slot]) != BitConverter.SingleToInt32Bits(value))
            Edit(document => document.SetParameter(module, slot, value, Catalog));
    }

    void ResetParameter(byte module, int slot)
    {
        if (current is null)
            return;
        var parameter = Catalog.Find(module, current.Document.GetEffect(module).Code)?.Parameters.FirstOrDefault(item => item.Slot == slot);
        if (parameter is not null)
            Edit(document =>
            {
                var active = document.GetEffect(module);
                var value = !parameter.Power && parameter.Bind is >= 0 and < 15 && active.Parameters[parameter.Bind] > 0
                    ? 4 : Catalog.DefaultValue(parameter.Default);
                document.SetParameter(module, slot, value, Catalog);
            });
    }

    void SetBypass(byte module, bool enabled) => Edit(document =>
    {
        var effect = document.GetEffect(module);
        document.SetEffect(module, enabled, effect.Parameters);
    });

    // Scene data from our song specs (gp-200-presets songs/*.json, AI drafts), looked up once per library entry.
    readonly Dictionary<LibraryEntry, SceneSet?> sceneSets = [];

    Task sceneLookup = Task.CompletedTask;

    /// <summary>Completes when the scene lookup started for the shown preset has finished (tests await it).</summary>
    internal Task SceneLookupIdle() => sceneLookup;

    /// <summary>
    /// Cached scenes for an entry. The first time, the song JSON lookup (reading and parsing files up to four folders up)
    /// runs off the UI thread and the preset is redrawn when it finishes; meanwhile it shows without scenes.
    /// </summary>
    SceneSet? ScenesFor(LibraryEntry entry)
    {
        if (sceneSets.TryGetValue(entry, out var scenes)) return scenes;
        sceneSets[entry] = null; // looked up once
        string path = entry.Path;
        sceneLookup = Task.Run(() => File.Exists(path) ? (Scenes: SceneSet.ForPresetFile(path), Caption: SongCaptionFor(path)) : (null, null)).ContinueWith(found =>
        {
            if (!found.IsCompletedSuccessfully || (found.Result.Scenes is null && found.Result.Caption is null)) return;
            sceneSets[entry] = found.Result.Scenes;
            if (found.Result.Caption is { } caption) songCaptions[entry] = caption;
            if (current == entry) RenderDocument();
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return null;
    }

    /// <summary>Adds a preset built elsewhere (AI panel) together with its scenes.</summary>
    internal void AddImportedSong(byte[] bytes, string name, System.Text.Json.Nodes.JsonObject song)
    {
        AddImportedBytes(bytes, name);
        if (current is null) return;
        sceneSets[current] = SceneSet.FromSong(song);
        if (SongCaption(song["artist"]?.ToString(), song) is { } caption) songCaptions[current] = caption;
    }

    // Header subtitle (S2): artist, song and tempo of the song spec that describes the preset.
    readonly Dictionary<LibraryEntry, string> songCaptions = [];
    LibraryEntry? sceneBarEntry;

    static string? SongCaption(string? artist, System.Text.Json.Nodes.JsonObject song)
    {
        string? name = song["song"]?.ToString();
        string? bpm = song["bpm"] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<double>(out var tempo) ? $"{tempo:0} BPM" : null;
        var parts = new[] { artist, name, bpm }.Where(part => !string.IsNullOrWhiteSpace(part)).ToList();
        return parts.Count == 0 || name is null ? null : string.Join(" · ", parts);
    }

    /// <summary>Finds the song spec of a preset file (same search as SceneSet.ForPresetFile) and returns its caption.</summary>
    static string? SongCaptionFor(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        var candidates = new List<string>();
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 2 };
        for (int level = 0; dir is not null && level < 4; level++, dir = Path.GetDirectoryName(dir))
        {
            try
            {
                candidates.AddRange(Directory.EnumerateFiles(dir, "*.json", new EnumerationOptions { IgnoreInaccessible = true }));
                var songs = Path.Combine(dir, "songs");
                if (Directory.Exists(songs)) candidates.AddRange(Directory.EnumerateFiles(songs, "*.json", options));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Unreadable folder: keep looking higher up.
            }
        }
        foreach (var file in candidates.Distinct())
        {
            try
            {
                if (new FileInfo(file).Length > 2_000_000) continue;
                if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file)) is not System.Text.Json.Nodes.JsonObject root || root["songs"] is not System.Text.Json.Nodes.JsonArray songs) continue;
                foreach (var song in songs.OfType<System.Text.Json.Nodes.JsonObject>())
                    if (song["file"]?.ToString() == stem)
                        return SongCaption(root["artist"]?.ToString(), song);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                // Not a song spec: keep looking.
            }
        }
        return null;
    }

    /// <summary>Status bar right side (S7): DSP load hint, firmware profile and chain mode.</summary>
    void UpdateStatusRight()
    {
        var parts = new List<string> { MacText.T("Carga de DSP: en la pantalla de la GP-200"), Firmware.StatusChip };
        if (current is not null)
            parts.Add(FlowRouting.From(current.Document).Dual ? MacText.T("cadena doble") : MacText.T("cadena en serie"));
        statusRight.Text = string.Join(" · ", parts);
    }

    // ---------- IFlowActions: chain edits requested by the signal flow ----------
    // ChainRouting.MoveBlock keeps the routing cuts (FX loop groups); it takes the insertion index before removal.
    void IFlowActions.Move(byte module, int destination) => Guard(() =>
    {
        if (current is null) return;
        int from = Array.IndexOf(current.Document.Chain.ToArray(), module);
        if (from < 0 || destination == from) return;
        Edit(document => ChainRouting.MoveBlock(document, module, from < destination ? destination + 1 : destination));
    });
    void IFlowActions.MoveToGroup(byte module, int group, int rank) => Guard(() => Edit(document => ChainRouting.MoveToGroup(document, module, group, rank)));
    // Native FX loop mode each preset had before Dual Chain was switched on, restored when it is switched off (as upstream).
    readonly Dictionary<LibraryEntry, int> nativeChainModes = [];

    /// <summary>The flow's "Cadena doble" switch: upstream ChainControls' enable-chain behaviour.</summary>
    // Live: the pedal must route CHAIN words itself (Custom capability); offline the preset file can still be edited.
    string? IFlowActions.DualUnavailableReason =>
        live is not null && !Mx42Integration.Supports(Mx42Capability.Chain)
            ? MacText.T("Esta pedalera no permite cambiar la cadena doble en vivo. Desconéctate para editar el archivo del preset.")
            : null;

    void IFlowActions.SetDual(bool on) => Guard(() =>
    {
        if (current is null) return;
        var document = current.Document;
        if (ChainRouting.Enabled(document.FxLoopMode) == on) return;
        if (on) nativeChainModes[current] = document.FxLoopMode;
        int split = Math.Clamp(ChainRouting.Boundary(document), document.RoutingRaw[0], document.RoutingRaw[1]);
        int native = nativeChainModes.GetValueOrDefault(current, 0);
        Edit(d => ChainRouting.SetEnabled(d, on, split, native));
    });

    void IFlowActions.MoveEndpoint(bool send, int group, int position) => Guard(() =>
    {
        if (live is not null)
        {
            status.Text = MacText.T("Mover SEND/RETURN con la GP-200 conectada todavía no está disponible.");
            return;
        }
        Edit(document =>
        {
            uint word = document.RoutingWord(1);
            byte point = (byte)(group << 4 | position);
            uint updated = send ? (word & ~0xFFu) | point : (word & ~0xFF00u) | (uint)point << 8;
            document.SetRoutingWord(1, updated);
        });
    });
    void IFlowActions.Announce(string message) => status.Text = message;

    void MoveBlock(byte module, int target)
    {
        if (current is null)
            return;
        var order = current.Document.Chain.ToList();
        var from = order.IndexOf(module);
        if (from < 0 || target < 0 || target >= order.Count || from == target)
            return;
        order.RemoveAt(from);
        order.Insert(target, module);
        Edit(document => document.SetChain(order.ToArray()));
    }

    void Edit(Action<PresetDocument> action)
    {
        if (current is null)
            return;
        var before = (current == liveEntry && liveEdits.Desired is not null ? liveEdits.Desired : current.Document).ToBytes();
        var candidate = new PresetDocument(before);
        action(candidate);
        if (candidate.ToBytes().SequenceEqual(before))
            return;
        if (current == liveEntry && live is not null)
        {
            QueueLive(candidate);
            return;
        }
        current.Undo.Push(before);
        current.Redo.Clear();
        current.Document = candidate;
        status.Text = UiText.T("Cambio aplicado a la copia local. Puedes deshacerlo o exportar otro archivo.");
        RenderDocument();
    }

    async Task TryAutoConnectAsync()
    {
        if (ProfileBlocksConnect || live is not null || DateTime.UtcNow < nextConnect)
            return;
        nextConnect = DateTime.UtcNow.AddSeconds(3);
        if (PedalBusy() is { } busy)
        {
            status.Text = busy;
            return;
        }
        if (ReadOnlyMidi.IsDeviceAvailable())
            await ToggleLiveAsync(automatic: true);
        else
            SetDisconnected();
    }

    async Task ToggleLiveAsync(bool automatic = false)
    {
        if (liveBusy)
            return;
        if (LiveEditRefusal() is { } refused)
        {
            status.Text = refused;
            return;
        }
        if (live is null && PedalBusy() is { } busy)
        {
            status.Text = busy;
            return;
        }
        if (ProfileBlocksConnect)
        {
            var error = new InvalidOperationException(AppPreferences.LoadWarning ?? "Select device profile before connecting.");
            status.Text = error.Message;
            if (!automatic)
                ReportError(error, MacText.T("Perfil de dispositivo"));
            return;
        }
        if (live is not null)
        {
            if (!automatic)
                autoReconnect = false;
            DeviceSession.Current.Reset();
            live = null;
            liveEntry = null;
            liveEdits.Clear();
            SetDisconnected();
            RenderDocument();
            return;
        }
        if (AcquirePedal() is { } taken)
        {
            status.Text = taken;
            return;
        }
        liveBusy = true;
        connecting = true;
        PaintConnection(false);
        status.Text = UiText.T("Conectando y leyendo el preset activo…");
        try
        {
            var connected = await PedalDevice.ConnectAsync();
            live = connected;
            sceneBadges.Forget();
            sceneBadges.Restore(); // S5: the remembered counts wait for the list read to say which slots are unchanged
            if (!automatic)
                autoReconnect = true;
            OpenSnapshot(connected.Baseline);
            UpdateUsbMeter(connected: true);
            // odd/tasks/firmware-detection.md S1-S3: ask the pedal itself (HELLO), whatever profile the catalog uses.
            // Never claims Custom on an unexpected failure; native features keep working.
            var detected = await PedalDevice.DetectAsync(connected, FirmwareDetectorFactory);
            if (live == connected)
            {
                Firmware.Apply(detected);
                ApplyFirmwareUi();
                status.Text = Firmware.ConnectStatus;
                OnSyncConnected();
            }
            await RefreshSceneToolbarAsync(force: true);
        }
        catch (Exception error)
        {
            ConnectionLog.Write("connect failed", error);
            live = null;
            liveEntry = null;
            connecting = false;
            SetDisconnected(error.Message);
            if (!automatic)
                await UiDialogs.ShowAsync(this, error.Message, UiText.T("Conexión GP-200"));
        }
        finally
        {
            liveBusy = false;
            connecting = false;
            PaintConnection(live is not null);
            PumpQueuedLive();
        }
    }

    void OpenSnapshot(PresetDocument document)
    {
        var entry = entries.FirstOrDefault(item => item.DeviceSlot == document.Index);
        if (entry is null)
        {
            var bytes = document.ToBytes();
            entry = new LibraryEntry
            {
                Path = $"GP-200 · {BankService.Position(document.Index)}",
                Original = bytes,
                Document = document,
                EditingBaseline = bytes,
                DeviceSnapshot = true,
                DeviceSlot = document.Index
            };
            entries.Add(entry);
        }
        else
        {
            entry.Document = document;
            entry.EditingBaseline = document.ToBytes();
        }
        current = liveEntry = entry;
        current.Undo.Clear();
        current.Redo.Clear();
        RenderDocument();
    }

    void QueueLive(PresetDocument candidate)
    {
        if (live is null || liveEntry is null)
            return;
        liveEdits.Validate(live, candidate);
        devicePollSchedule.Activity(DateTime.UtcNow);
        liveEdits.Queue(candidate);
        sceneToolbar.MarkEdited(); // an edit on the pedal while one of its scenes is active is not in that scene yet
        if (!liveEdits.Running)
            _ = PumpLiveAsync(live, liveEntry);
    }

    void PumpQueuedLive()
    {
        if (!liveBusy && live is { } session && liveEntry is { } entry && liveEdits.Pending is not null && !liveEdits.Running)
            _ = PumpLiveAsync(session, entry);
    }

    async Task PumpLiveAsync(LiveEditing session, LibraryEntry entry)
    {
        if (liveBusy || liveEdits.Running)
            return;
        if (LiveEditRefusal() is { } refused)
        {
            status.Text = refused; // the edit stays pending and is sent when the editor is shown again
            return;
        }
        liveBusy = true;
        try
        {
            await liveEdits.RunAsync(session, entry,
                () => status.Text = UiText.T("Enviando edición en tiempo real…"),
                () => status.Text = MacText.T("GP-200 · Edición confirmada por lectura. Pendiente de guardar."));
            if (live == session && current == entry)
                RenderDocument();
        }
        catch (Exception error)
        {
            await OnLiveFailureAsync(session, error);
        }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
    }

    void HandleLiveFailure(LiveEditing session, Exception error, string caption)
    {
        // A policy rejection means nothing was sent; keep the verified session connected.
        if (error is NotSupportedException)
        {
            ReportError(error, caption);
            return;
        }
        if (live == session)
        {
            ConnectionLog.Write("live session dropped", error);
            live = null;
            liveEntry = null;
            SetDisconnected(error.Message);
        }
    }

    async Task CommitLiveAsync(LibraryEntry entry, PresetDocument candidate, bool redo)
    {
        if (live is null || liveBusy)
            return;
        if (LiveEditRefusal() is { } refused)
        {
            status.Text = refused;
            return;
        }
        var session = live;
        liveBusy = true;
        try
        {
            await liveEdits.CommitAsync(session, entry, candidate, redo);
            if (live == session && current == entry)
                RenderDocument();
        }
        catch (Exception error)
        {
            await OnLiveFailureAsync(session, error);
        }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
    }

    /// <summary>Shows what the pedal holds now: another slot opens it (unsaved work kept apart), the same slot is replaced.</summary>
    async Task ApplyPedalStateAsync(LibraryEntry entry, PresetDocument actual)
    {
        // The NAM list caches which slot the active preset uses (studio-ir-snaptone-lists.md T2): drop it on a pedal change.
        namSlots.Forget();
        if (actual.Index != entry.DeviceSlot)
        {
            if (entry.Dirty)
            {
                var backup = Path.Combine(AppPaths.Backups, "departed-working");
                Directory.CreateDirectory(backup);
                await File.WriteAllBytesAsync(Path.Combine(backup, $"{BankService.Position(entry.Document.Index)}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.prst"), entry.WorkingCopy().ToBytes());
            }
            entry.DiscardSceneChanges();
            entry.Document = new PresetDocument(entry.Original);
            entry.EditingBaseline = null;
            entry.Undo.Clear();
            entry.Redo.Clear();
            OpenSnapshot(actual);
        }
        else
        {
            entry.Document = actual;
            if (current == entry)
                RenderDocument();
        }
    }

    // ---------- usb-fixes S3: the pedal changed under a live edit ----------

    internal const string PedalChangedReloadedText = "El preset cambió en la pedalera; se recargó. Vuelve a aplicar tu cambio.";

    /// <summary>LiveEditing refused before sending because the active preset differs from the last read (nothing was sent).</summary>
    internal static bool IsPedalChangedConflict(Exception error) =>
        error is IOException && error.Message == UiText.T("El preset de la pedalera ha cambiado. Vuelve a conectar para leer su estado actual; no se ha enviado la edición.");

    /// <summary>
    /// A live edit failed. The "pedal changed" refusal sent nothing: reread the pedal, show its state and keep the session
    /// (the refused edit is dropped; the user applies it again). Everything else keeps the previous handling.
    /// </summary>
    async Task OnLiveFailureAsync(LiveEditing session, Exception error)
    {
        if (live == session && liveEntry is { } entry && IsPedalChangedConflict(error))
        {
            try
            {
                liveEdits.Clear();
                var actual = await session.ReadCurrentAsync();
                if (live != session || liveEntry != entry) return;
                session.AcceptSnapshot(actual);
                await ReloadAfterConflictAsync(entry, actual);
                return;
            }
            catch (Exception reread)
            {
                error = reread;
            }
        }
        HandleLiveFailure(session, error, UiText.T("Edición en vivo"));
    }

    async Task ReloadAfterConflictAsync(LibraryEntry entry, PresetDocument actual)
    {
        await ApplyPedalStateAsync(entry, actual);
        devicePollSchedule.Complete(DateTime.UtcNow, true);
        ConnectionLog.Write("live edit refused: pedal changed; reloaded", null);
        status.Text = MacText.T(PedalChangedReloadedText);
    }

    internal Task ReloadAfterConflictForTestAsync(PresetDocument actual) => ReloadAfterConflictAsync(current!, actual);

    // ---------- usb-fixes S4: the 256 list follows saves, renames and moves made on the pedal ----------

    readonly PedalListWatch pedalList = new(TimeSpan.FromSeconds(1.5));

    void ObservePedalList(PresetDocument actual, bool editedOnPedal)
    {
        pedalList.ObserveActive(actual.Index, actual.Name, editedOnPedal, DateTime.UtcNow);
        if (pedalList.Stale) libraryPanel?.MarkPedalStale();
    }

    /// <summary>
    /// Between polls, when idle: the debounced full read of the list, or the spaced check of whether the active preset was
    /// saved on the pedal (its stored copy now equals it). Returns true when it used the pedal this tick.
    /// </summary>
    async Task<bool> RefreshPedalListIfDueAsync()
    {
        if (live is not { } session || liveEntry is not { } entry || liveEdits.Running || liveEdits.Pending is not null)
            return false;
        var now = DateTime.UtcNow;
        bool list = pedalList.TakeDue(now);
        bool saved = !list && pedalList.SavedCheckDue(now);
        if (!list && !saved) return false;
        polling = true;
        try
        {
            if (list)
            {
                if (libraryPanel is { } panel) await panel.RefreshPedalSafeAsync();
            }
            else if (entry.DeviceSlot is int slot)
            {
                var stored = await new BankService().ReadAsync(slot);
                if (live == session && liveEntry == entry)
                {
                    pedalList.ObserveSaved(PresetComparison.EquivalentFunctional(stored, entry.Document, Catalog), DateTime.UtcNow);
                    if (pedalList.Stale) libraryPanel?.MarkPedalStale();
                }
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A failed list read is not a live failure: the next poll reports a real disconnection.
            ConnectionLog.Write("pedal list refresh failed", error);
        }
        finally
        {
            polling = false;
        }
        return true;
    }

    // Off when the window was created without auto-connect or the user disconnected; a manual Connect turns it back on.
    bool autoReconnect;
    internal bool AutoReconnectEnabled => autoReconnect;

    async Task RefreshDeviceAsync()
    {
        if (live is null)
        {
            if (autoReconnect)
                await TryAutoConnectAsync();
            return;
        }
        await RefreshSceneToolbarAsync();
        if (polling || liveBusy || activeArea?.IsBusy == true || liveEntry is null)
            return;
        if (await RefreshPedalListIfDueAsync() || !devicePollSchedule.Due(DateTime.UtcNow))
            return;
        polling = true;
        var session = live;
        var entry = liveEntry;
        try
        {
            var actual = await session.ReadCurrentAsync();
            // The read may have yielded to a queued edit; do not apply stale data over it.
            if (live != session || liveEntry != entry || liveBusy || liveEdits.Running || liveEdits.Pending is not null)
                return;
            var changed = actual.Index != entry.DeviceSlot || !PresetComparison.EquivalentFunctional(actual, entry.Document, Catalog);
            bool editedOnPedal = changed && actual.Index == entry.DeviceSlot;
            if (changed)
            {
                session.AcceptSnapshot(actual);
                await ApplyPedalStateAsync(entry, actual);
                status.Text = UiText.T("GP-200 · Estado actualizado desde la pedalera.");
            }
            devicePollSchedule.Complete(DateTime.UtcNow, changed);
            ObservePedalList(actual, editedOnPedal);
        }
        catch (Exception error)
        {
            HandleLiveFailure(session, error, MacText.T("Lectura GP-200"));
        }
        finally
        {
            polling = false;
            PumpQueuedLive();
        }
    }

    async Task<int?> PollSceneStatusAsync(Func<Task<int>> read)
    {
        if (sceneStatusPolling)
            return null;
        sceneStatusPolling = true;
        try { return await read(); }
        finally { sceneStatusPolling = false; }
    }

    /// <summary>Whether the scene status may be polled: a live session on a device slot and the Scenes capability.</summary>
    internal static bool ShouldPollScenes(FirmwareSession firmware, bool hasSession, int? slot) =>
        hasSession && slot is not null && firmware.Scenes.Enabled;

    internal Task<int?> PollSceneStatusForTestAsync(Func<Task<int>> read) => PollSceneStatusAsync(read);

    async Task RefreshSceneToolbarAsync(bool force = false)
    {
        var session = live;
        var entry = liveEntry;
        // Scenes and their mailbox polling only with SceneSnapshot on a detected Custom pedal (S2, S3): the polling sends
        // the legacy scene mailbox write, which a pedal without Custom must never receive.
        sceneToolbar.Session(Firmware.Scenes.Enabled, session is not null && entry is not null, entry?.DeviceSlot);
        sceneToolbar.Pause(liveBusy || liveEdits.Running || polling || current != entry);
        if (!ShouldPollScenes(Firmware, session is not null, entry?.DeviceSlot) || session is null || entry?.DeviceSlot is not int slot
            || sceneStatusPolling || (!force && DateTime.UtcNow < nextSceneStatus))
            return;
        try
        {
            var result = await PollSceneStatusAsync(() => SceneMailbox.Command(slot, session.Baseline.GetEffect(10).Code, 0, null));
            if (result.HasValue && live == session && liveEntry == entry && !liveBusy && !liveEdits.Running)
            {
                sceneToolbar.Confirm(result);
                await ProbeSceneBadgeAsync(session, entry, slot);
            }
        }
        catch { sceneToolbar.Confirm(null); }
        finally { nextSceneStatus = DateTime.UtcNow.AddSeconds(2); }
    }

    /// <summary>The scene letter for a mailbox status (A-H), or null for BASE / scenes off.</summary>
    internal static int SceneStatus(int index) => SceneMailbox.StatusFor(index);

    internal static string? SceneIdForStatus(int status)
    {
        for (int i = 0; i < 8; i++)
            if (SceneMailbox.StatusFor(i) == status) return ((char)('A' + i)).ToString();
        return null;
    }

    async Task<int> ExecuteToolbarSceneAsync(int command)
    {
        Mx42Policy.RequireScenes();
        if (live is null || liveEntry is null || current != liveEntry || liveBusy || liveEdits.Running || liveEdits.Pending is not null)
            throw new InvalidOperationException(UiText.T("Espera a que termine la edición pendiente."));
        if (LiveEditRefusal() is { } refused)
            throw new InvalidOperationException(refused);
        liveBusy = true;
        var session = live;
        var entry = liveEntry;
        try
        {
            var pollDeadline = DateTime.UtcNow.AddSeconds(5);
            while (polling || sceneStatusPolling)
            {
                if (DateTime.UtcNow > pollDeadline)
                    throw new TimeoutException(MacText.T("La GP-200 no respondió a tiempo. No se envió el comando de escena."));
                await Task.Delay(15);
            }
            var wait = lastSceneCommand.AddMilliseconds(500) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait);
            var before = await session.ReadCurrentAsync();
            if (before.Index != entry.DeviceSlot)
                throw new IOException("Active preset changed. No Scene command sent.");
            var evidence = Path.Combine(AppPaths.Evidence, $"scene-toolbar-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.json");
            lastSceneCommand = DateTime.UtcNow;
            var (actual, returnedToBase) = await SceneMailbox.ToolbarCommand(before, command, evidence);
            var after = await session.ReadCurrentAsync();
            if (after.Index != before.Index)
                throw new IOException("Active preset changed during Scene command. No command was repeated.");
            if ((command >= 3 && !returnedToBase && actual != SceneMailbox.StatusFor(SceneMailbox.Index(command))) ||
                (command == 1 && actual != SceneToolbar.ScenesOff) || (command == 2 && actual == SceneToolbar.ScenesOff))
                throw new IOException("The GP-200 did not confirm the requested Scene operation. No command was repeated.");
            session.AcceptSnapshot(after);
            entry.Document = after;
            sceneBadges.MarkDirty(); // a capture may have created the bank: the list badge is read again at the next poll
            if (SceneMailbox.IsCapture(command))
                entry.MarkSceneCaptured();
            liveEdits.Clear();
            RenderDocument();
            status.Text = returnedToBase ? "BASE" : SceneMailbox.IsCapture(command)
                ? UiText.T($"Escena {(char)('A' + SceneMailbox.Index(command))} capturada. Guardar conserva las escenas.")
                : actual == SceneToolbar.ScenesOff ? "Scenes OFF" : "Scenes ON";
            workspace?.PreviewScene(SceneIdForStatus(actual));
            return actual;
        }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
    }

    async Task ImportAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = MacText.T("Importar preset"), AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("GP-200 preset") { Patterns = ["*.prst"] }]
            });
            foreach (var file in files)
            {
                var path = file.TryGetLocalPath();
                if (path is not null)
                    TryLoad(path, reportFailure: true);
                else
                    await using (var stream = await file.OpenReadAsync())
                        AddImportedBytes(await ReadAllBytesAsync(stream), file.Name);
            }
            RenderDocument();
        }
        catch (Exception error) { ReportError(error, MacText.T("Importar preset")); }
    }

    internal enum SaveMode { Save, SaveAs, Export }

    static bool IsBundledPresetPath(string path)
    {
        var data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Data")) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(data, StringComparison.OrdinalIgnoreCase);
    }

    // Only a .prst holds exactly PresetDocument bytes; a .gpscene container must never be overwritten by Save.
    internal static bool CanOverwrite(string path) => path.EndsWith(".prst", StringComparison.OrdinalIgnoreCase) &&
        !IsBundledPresetPath(path) && File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) == 0;

    static async Task WriteNewAsync(string path, byte[] bytes)
    {
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true);
        await stream.WriteAsync(bytes);
    }

    async Task SaveAsync(SaveMode mode)
    {
        if (current is null)
            return;
        var bytes = current.Document.ToBytes();
        if (mode == SaveMode.Save && CanOverwrite(current.Path))
        {
            await File.WriteAllBytesAsync(current.Path, bytes);
            current.Original = bytes;
            status.Text = MacText.T("Preset guardado.");
            RenderDocument();
            return;
        }
        // Bundled/read-only files always take the Save As path and are never overwritten.
        if (SavePathForTest is { } testPath)
        {
            await WriteNewAsync(testPath, bytes);
            if (mode != SaveMode.Export)
                AdoptSavedPath(testPath);
            status.Text = MacText.T("Preset guardado como: ") + Path.GetFileName(testPath);
            RenderDocument();
            return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = mode == SaveMode.Export ? MacText.T("Exportar preset") : MacText.T("Guardar preset como"),
            SuggestedFileName = Path.GetFileNameWithoutExtension(current.Path) + "-replica.prst", DefaultExtension = "prst",
            FileTypeChoices = [new FilePickerFileType("GP-200 preset") { Patterns = ["*.prst"] }]
        });
        if (file is null)
            return;
        if (file.TryGetLocalPath() is { } local)
            await WriteNewAsync(local, bytes);
        else
            await using (var stream = await file.OpenWriteAsync())
                await stream.WriteAsync(bytes);
        if (mode == SaveMode.Export || file.TryGetLocalPath() is not { } saved)
        {
            status.Text = UiText.T("Copia exportada: ") + file.Name;
            return;
        }
        AdoptSavedPath(saved);
        status.Text = MacText.T("Preset guardado como: ") + file.Name;
        RenderDocument();
    }

    // Save As makes the new file the current entry, so a later Save writes there and not to the old source.
    internal void AdoptSavedPath(string path)
    {
        if (current is null)
            return;
        var prior = current;
        var bytes = prior.Document.ToBytes();
        var adopted = new LibraryEntry
        {
            Path = Path.GetFullPath(path), Original = bytes, Document = new PresetDocument(bytes), PresetCatalog = prior.PresetCatalog,
            DeviceSnapshot = prior.DeviceSnapshot, DeviceSlot = prior.DeviceSlot, EditingBaseline = prior.EditingBaseline
        };
        int index = entries.IndexOf(prior);
        if (index >= 0)
            entries[index] = adopted;
        else
            entries.Add(adopted);
        current = adopted;
        if (liveEntry == prior)
            liveEntry = adopted;
    }

    internal string? CurrentPath => current?.Path;
    internal Task SaveCurrentForTestAsync(string? path = null)
    {
        SavePathForTest = path;
        return SaveAsync(SaveMode.Save);
    }
    internal static bool IsBundledPresetPathForTest(string path) => IsBundledPresetPath(path);

    internal byte[] ExportCurrentBytes() => current?.Document.ToBytes() ?? throw new InvalidOperationException("No document is open.");
    internal void RequestDragReorderForTest(byte module, int target) => workspace?.RequestMove(module, target);
    internal void SelectModuleForTest(byte module) => SelectModule(module);

    internal void AddImportedBytes(byte[] bytes, string name = "imported.prst")
    {
        var document = new PresetDocument(bytes);
        var path = Path.GetFullPath(name);
        entries.Add(new LibraryEntry { Path = path, Original = bytes, Document = document, PresetCatalog = Catalog.LocalInputCatalog(document) });
        current = entries[^1];
    }

    static async Task<byte[]> ReadAllBytesAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    /// Each rail area is implemented in its own file (Studio/UI/Areas/<Area>/...) as the matching partial method, which
    /// creates a fresh view; an area without one returns null and still shows the "not available" dialog.
    /// </summary>
    AreaView? CreateArea(string window)
    {
        AreaView? view = null;
        switch (window)
        {
            case "Mx42NamWindow": CreateNamArea(ref view); break;
            case "IrWindow": CreateIrArea(ref view); break;
            case "SnapToneImportWindow": CreateSnapToneArea(ref view); break;
            case "FxLabWindow": CreateFxLabArea(ref view); break;
            case "SceneFootswitchSettings": CreateFootswitchArea(ref view); break;
            case "DrumGridWindow": CreateDrumArea(ref view); break;
            case SettingsArea: CreateSettingsArea(ref view); break;
            case "DeviceProfilePanel": CreateProfileArea(ref view); break;
            case EffectsAreaWindow.WindowKey: CreateEffectsArea(ref view); break;
            case AiDraftWindow.WindowKey: CreateAiArea(ref view); break;
            case LiveStageView.WindowKey: CreateLiveArea(ref view); break;
            case HistoryAreaView.WindowKey: CreateHistoryArea(ref view); break;
            case SyncAreaView.WindowKey: CreateSyncArea(ref view); break;
        }
        return view;
    }

    partial void CreateNamArea(ref AreaView? view);
    partial void CreateIrArea(ref AreaView? view);
    partial void CreateSnapToneArea(ref AreaView? view);
    partial void CreateFxLabArea(ref AreaView? view);
    partial void CreateFootswitchArea(ref AreaView? view);
    partial void CreateDrumArea(ref AreaView? view);
    partial void CreateSettingsArea(ref AreaView? view);
    partial void CreateProfileArea(ref AreaView? view);
    partial void CreateEffectsArea(ref AreaView? view);
    partial void CreateAiArea(ref AreaView? view);
    partial void CreateLiveArea(ref AreaView? view);
    partial void CreateHistoryArea(ref AreaView? view);
    partial void CreateSyncArea(ref AreaView? view);

    // Navigation (odd/tasks/area-navigation.md): the content area shows the editor or one area view.
    AreaView? activeArea;
    string? activeAreaKey;
    ContentControl? areaContent;
    Control? mainArea;
    readonly List<(string? Key, Button Button, Border Bar)> railEntries = [];
    bool navigating;

    /// <summary>The area view shown in the content area, or null while the editor is shown.</summary>
    internal AreaView? ActiveArea => activeArea;

    /// <summary>
    /// Shows the rail entry <paramref name="area"/> (null = the editor). Refused while the shown view is busy (S3) or
    /// when its own guard keeps it; a view is created fresh on each visit and only once per area (S2).
    /// </summary>
    internal async Task<bool> NavigateAsync(string? area)
    {
        if (navigating) return false;
        if (area == activeAreaKey) return true;
        if (activeArea is { } shown)
        {
            if (RefuseBusy(shown)) return false;
            navigating = true;
            try
            {
                if (!await shown.CanLeaveAsync()) return false;
            }
            finally { navigating = false; }
            if (shown != activeArea || RefuseBusy(shown)) return false;
        }
        AreaView? next = null;
        if (area is not null)
        {
            next = AreaFactoryForTest is { } factory ? factory(area) : CreateArea(area);
            if (next is null)
            {
                await ShowUnavailableWindowAsync(area);
                return false;
            }
            next.BackRequested = () => _ = NavigateAsync(null);
        }
        var previous = activeArea;
        activeArea = next;
        activeAreaKey = area;
        if (areaContent is not null) areaContent.Content = next;
        ApplyView();
        if (previous is not null)
        {
            previous.BackRequested = null;
            previous.NotifyLeft();
        }
        if (next is null) PumpQueuedLive();
        return true;
    }

    bool RefuseBusy(AreaView view)
    {
        if (!view.IsBusy) return false;
        status.Text = view.BusyMessage;
        view.SetStatus(view.BusyMessage);
        return true;
    }

    /// <summary>Why the editor's live edits wait right now (an area view is reading or writing the pedal), or null.</summary>
    internal string? LiveEditRefusal() => activeArea is { IsBusy: true } view ? view.BusyMessage : null;

    /// <summary>Shows the editor or the area view, marks its rail entry and disables the Presets toggle outside the editor.</summary>
    void ApplyView()
    {
        bool area = activeArea is not null;
        if (mainArea is not null) mainArea.IsVisible = !area;
        if (areaContent is not null) areaContent.IsVisible = area;
        LibraryToggle.IsEnabled = !area;
        ApplyLibraryVisibility();
        foreach (var (key, button, bar) in railEntries)
        {
            bool selected = key == activeAreaKey;
            bar.IsVisible = selected;
            button.Foreground = selected ? UiTheme.Text : UiTheme.Text2;
        }
    }

    void OnNavigationKey(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Handled) return;
        if (e.KeyModifiers == Avalonia.Input.KeyModifiers.Meta && RailIndex(e.Key) is int index && index < Areas.Length)
        {
            e.Handled = true;
            _ = NavigateAsync(Areas[index].Window);
        }
        else if (e.Key == Avalonia.Input.Key.Escape && e.KeyModifiers == Avalonia.Input.KeyModifiers.None && activeArea is not null)
        {
            e.Handled = true;
            _ = NavigateAsync(null);
        }
    }

    void OnLiveKey(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (!e.Handled && activeArea is LiveStageView live && live.HandleKey(e.Key, e.KeyModifiers)) e.Handled = true;
    }

    static int? RailIndex(Avalonia.Input.Key key) => key switch
    {
        >= Avalonia.Input.Key.D1 and <= Avalonia.Input.Key.D9 => key - Avalonia.Input.Key.D1,
        >= Avalonia.Input.Key.NumPad1 and <= Avalonia.Input.Key.NumPad9 => key - Avalonia.Input.Key.NumPad1,
        _ => null,
    };

    internal Task ShowUnavailableWindowAsync(string windowName) => MacUnavailableDialog.ShowAsync(this, windowName);

    // ---------- Restart after a profile change (odd/tasks/firmware-detection.md L3) ----------

    internal enum UnsavedChoice { Save, Discard, Cancel }

    internal const string RestartBusyText = "No se puede reiniciar mientras hay una operación con la pedalera en curso.";
    internal const string RestartConfirmText = "¿Reiniciar el editor para aplicar el firmware detectado?";
    internal const string RestartUnsavedText = "Reinicio cancelado: el preset tiene cambios sin guardar.";

    /// <summary>Confirmation before a restart (tests replace it; never a modal there).</summary>
    internal Func<string, Task<bool>>? ConfirmRestartForTest { get; set; }
    /// <summary>Guardar / Descartar / Cancelar for unsaved local changes (tests replace it).</summary>
    internal Func<Task<UnsavedChoice>>? AskUnsavedForTest { get; set; }
    /// <summary>Raised once the live session was released for a restart (tests record the order).</summary>
    internal event Action? LiveReleased;

    /// <summary>Why a restart is refused now: a live edit, a bank or area write, or polling in flight.</summary>
    internal string? RestartRefusal() =>
        liveBusy || liveEdits.Running || liveEdits.Pending is not null || activeArea?.IsBusy == true || polling || sceneStatusPolling
            ? MacText.T(RestartBusyText) : null;

    /// <summary>
    /// "Reiniciar ahora": only when idle, after the unsaved prompt and a confirmation; the live session is released before
    /// the new process starts, then this one shuts down.
    /// </summary>
    internal Task RestartAsync() => RestartAsync(MacText.T(RestartConfirmText), apply: null);

    internal const string StockConfirmText = "¿Pasar al perfil Stock y reiniciar el editor? La pedalera no responde como Custom: con Stock funcionan las operaciones de banco nativas. Puedes volver a Automático o Custom en Perfil.";

    /// <summary>
    /// "Pasar a Stock y reiniciar" (usb-fixes S1): the same guarded restart; the Stock catalog is written only after the
    /// confirmation and the last idle check, right before the restart.
    /// </summary>
    internal Task SwitchToStockAsync() => RestartAsync(MacText.T(StockConfirmText), Firmware.SwitchToStock);

    async Task RestartAsync(string question, Action? apply)
    {
        if (RestartRefusal() is { } refused)
        {
            status.Text = refused;
            return;
        }
        if (current?.Dirty == true)
        {
            var choice = await (AskUnsavedForTest?.Invoke() ?? AskUnsavedAsync());
            if (choice == UnsavedChoice.Cancel) return;
            if (choice == UnsavedChoice.Save)
            {
                await SaveAsync(SaveMode.Save);
                if (current?.Dirty == true)
                {
                    status.Text = MacText.T(RestartUnsavedText);
                    return;
                }
            }
        }
        if (!await (ConfirmRestartForTest?.Invoke(question) ?? LibraryDialogs.ConfirmAsync(this, question))) return;
        // The dialogs awaited: something may have started meanwhile.
        if (RestartRefusal() is { } late)
        {
            status.Text = late;
            return;
        }
        apply?.Invoke();
        Firmware.RestartNow(ReleaseLiveSession);
    }

    void ReleaseLiveSession()
    {
        autoReconnect = false;
        if (live is not null) DeviceSession.Current.Reset();
        live = null;
        liveEntry = null;
        liveEdits.Clear();
        SetDisconnected();
        LiveReleased?.Invoke();
    }

    async Task<UnsavedChoice> AskUnsavedAsync()
    {
        var result = UnsavedChoice.Cancel;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var root = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
        root.Children.Add(new TextBlock { Text = MacText.T("El preset tiene cambios sin guardar."), TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text });
        root.Children.Add(buttons);
        var dialog = new Window { Title = MacText.T("Reiniciar ahora"), Width = 440, SizeToContent = SizeToContent.Height, CanResize = false, Background = UiTheme.Surface1, Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        foreach (var (text, choice, primary) in new[] { (MacText.T("Cancelar"), UnsavedChoice.Cancel, false), (MacText.T("Descartar"), UnsavedChoice.Discard, false), (UiText.T("Guardar"), UnsavedChoice.Save, true) })
        {
            var button = UiButtons.Text(ButtonKind.Header, text, primary);
            button.Click += (_, _) => { result = choice; dialog.Close(); };
            buttons.Children.Add(button);
        }
        await dialog.ShowDialog(this);
        return result;
    }

    internal void SetBusyForTest(bool liveBusy = false, bool polling = false, bool sceneStatusPolling = false, PresetDocument? pendingEdit = null)
    {
        this.liveBusy = liveBusy;
        this.polling = polling;
        this.sceneStatusPolling = sceneStatusPolling;
        liveEdits.Clear();
        if (pendingEdit is not null) liveEdits.Queue(pendingEdit);
    }

    void SetDisconnected(string? error = null)
    {
        ConnectionLog.Write("disconnected" + (error is null ? "" : ": " + error), null);
        PedalLock.Release();
        UpdateUsbMeter(connected: false);
        PaintConnection(false);
        // The detection belongs to the connection; a pending restart stays offered.
        Firmware.Disconnected();
        sceneBadges.Forget();
        ApplyFirmwareUi();
        Title = MacText.T("GP200 Studio");
        status.Text = error is null
            ? MacText.T("Sin dispositivo conectado. Conecta una GP-200 para edición en vivo.")
            : MacText.T("Sin dispositivo conectado. ") + error;
    }
}
