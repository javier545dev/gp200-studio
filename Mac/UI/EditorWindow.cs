// Ported from Editor/Source/UI/EditorWindow.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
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
    readonly ListBox library = new();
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

    public EditorWindow(string[] paths, bool autoConnect = true)
    {
        Title = "GP200 Replica · Editor local";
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

        HookLanguageButton();
        HookUsbMeter();
        HookUpdateBanner();
        if (autoConnect) Opened += (_, _) => _ = CheckForUpdatesAsync();
        connectionPill.Text = MacText.T("GP-200 desconectada");
        connectionDot.Fill = UiTheme.Text3;
        // Cmd +/−/0 zoom the signal flow from anywhere in the window.
        AddHandler(KeyDownEvent, (_, e) => { if (workspace?.Flow?.HandleZoomKey(e.Key, e.KeyModifiers) == true) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Content = BuildModernShell();
        if (current is not null)
            RenderDocument();
        else
            RenderEmpty();
        SetDisconnected();

        autoReconnect = autoConnect;
        refreshTimer.Tick += async (_, _) => await RefreshDeviceAsync();
        Loaded += async (_, _) =>
        {
            refreshTimer.Start();
            if (autoReconnect)
                await TryAutoConnectAsync();
        };
        Closed += (_, _) => refreshTimer.Stop();
    }

    internal int ChainBlockCount => workspace?.ChainBlockCount ?? 0;
    internal SceneToolbar SceneToolbar => sceneToolbar;
    internal PresetDocument? CurrentDocument => current?.Document;
    internal RotaryKnob? FirstKnob => workspace?.FirstKnob;
    internal Control? ParameterControlForTest(int slot) => workspace?.ParameterControlForTest(slot);
    internal string StatusText => status.Text ?? string.Empty;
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
    readonly TextBlock connectionPill = new() { Name = "ConnectionPill", FontSize = 12, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly Avalonia.Controls.Shapes.Ellipse connectionDot = new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock statusRight = new() { Name = "StatusRight", Foreground = UiTheme.Text2, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap };
    Border? libraryColumn;
    ContentControl? workspaceHost;
    Grid? body;
    bool libraryHooked;

    Control BuildModernShell()
    {
        Background = UiTheme.Bg;
        var root = new Grid { RowDefinitions = new RowDefinitions($"{UiTheme.HeaderHeight},*,{UiTheme.StatusHeight}") };
        root.Children.Add(BuildHeader());

        body = new Grid { ColumnDefinitions = new ColumnDefinitions($"{UiTheme.RailWidth},{UiTheme.LibraryWidth},*") };
        Grid.SetRow(body, 1);
        body.Children.Add(BuildRail());
        libraryColumn = (Border)BuildLibrarySidebar();
        Grid.SetColumn(libraryColumn, 1);
        body.Children.Add(libraryColumn);

        var main = new Grid { Name = "MainArea", RowDefinitions = new RowDefinitions($"{UiTheme.SceneBarHeight},*") };
        main.Children.Add(BuildSceneBar());
        workspaceHost = new ContentControl { Tag = "workspace-host", Margin = new Thickness(16, 10, 16, 8) };
        Grid.SetRow(workspaceHost, 1);
        main.Children.Add(workspaceHost);
        Grid.SetColumn(main, 2);
        body.Children.Add(main);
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

        HookLibraryToggle();
        ApplyLibraryVisibility();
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
        bool open = LibraryToggle.IsChecked == true;
        libraryColumn.IsVisible = open;
        body.ColumnDefinitions[1].Width = open ? new GridLength(UiTheme.LibraryWidth) : new GridLength(0);
    }

    static readonly (string Label, string Glyph, string? Window)[] Areas =
    [
        ("Editor", "◎", null), ("NAM", "∿", "Mx42NamWindow"), ("IR", "▥", "IrWindow"), ("SnapTone", "◉", "SnapToneImportWindow"),
        ("FX Lab", "⚗", "FxLabWindow"), ("Footswitch", "⊙", "SceneFootswitchSettings"), ("Batería", "◍", "DrumGridWindow"),
        ("Firmware", "⇪", FirmwareArea),
        // Docked at the bottom of the rail, apart from the editing areas.
        ("Perfil", "▣", "DeviceProfilePanel"), ("Ajustes", "⚙", "SettingsWindow"),
    ];
    static readonly HashSet<string> BottomAreas = ["Perfil", "Ajustes"];
    const string FirmwareArea = "FirmwareWindow";

    Control BuildRail()
    {
        var rail = new Grid { Name = "AreaRail", RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(0, 10, 0, 10) };
        var top = new StackPanel { Spacing = 2 };
        var bottom = new StackPanel { Spacing = 2 };
        foreach (var (label, glyph, window) in Areas)
        {
            string shown = MacText.T(label);
            var content = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new TextBlock { Text = glyph, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock { Text = shown, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center });
            var button = new Button
            {
                Content = content, Width = UiTheme.RailWidth - 8, Height = 52, HorizontalAlignment = HorizontalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Background = window is null ? UiTheme.Surface3 : Brushes.Transparent, Foreground = window is null ? UiTheme.Text : UiTheme.Text2,
                BorderThickness = new Thickness(window is null ? 3 : 0, 0, 0, 0), BorderBrush = UiTheme.Accent, CornerRadius = UiTheme.RadiusSmall,
            };
            Avalonia.Automation.AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, shown);
            if (window == FirmwareArea) button.Click += (_, _) => OpenFirmware();
            else if (window is not null) button.Click += async (_, _) =>
            {
                bool opened = false;
                OpenArea(window, ref opened);
                if (!opened) await ShowUnavailableWindowAsync(window);
            };
            (BottomAreas.Contains(label) ? bottom : top).Children.Add(button);
        }
        Grid.SetRow(bottom, 1);
        rail.Children.Add(top);
        rail.Children.Add(bottom);
        return new Border { Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = rail };
    }

    // Main window fidelity T1 (odd/tasks/main-fidelity.md S2): the header of artboard 04 (.top).
    readonly TextBlock slotChip = new() { Name = "SlotChip", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock saveChipText = new() { Name = "SaveChip", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
    readonly Avalonia.Controls.Shapes.Ellipse saveDot = new() { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center };
    readonly Border saveChip = new() { Height = 24, Padding = new Thickness(9, 0), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
    readonly Border connectionChip = new() { Height = 24, Padding = new Thickness(9, 0), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
    readonly Border libraryPane = new() { Width = 5, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(1, 0, 0, 1) };
    readonly Border libraryIcon = new() { Name = "LibraryIcon", Width = 15, Height = 13, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(2.5), VerticalAlignment = VerticalAlignment.Center };
    Button? connectButton;

    /// <summary>Artboard 04 .btn: 30 px high, 8 px radius, s2 fill, line2 border, 12.5 px semibold.</summary>
    Button HeaderButton(string label, Action action)
    {
        var button = new Button
        {
            Content = label, Height = 30, Padding = new Thickness(12, 0), CornerRadius = UiTheme.Radius, BorderThickness = new Thickness(1),
            Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2, Foreground = UiTheme.Text, FontSize = 12.5, FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Resources["ButtonBackgroundPointerOver"] = UiTheme.Surface3;
        button.Resources["ButtonBorderBrushPointerOver"] = UiTheme.Line2;
        button.Resources["ButtonForegroundPointerOver"] = UiTheme.Text;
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
        // The first column is left free for the macOS traffic lights, which now sit inside the header.

        var preset = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 10, 0), ClipToBounds = true };
        StyleLibraryToggle();
        preset.Children.Add(Detached(LibraryToggle));
        preset.Children.Add(new Border
        {
            Padding = new Thickness(8, 4), CornerRadius = UiTheme.RadiusSmall, Background = UiTheme.Surface3, BorderBrush = UiTheme.Line2,
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Child = Detached(slotChip),
        });
        ToolTip.SetTip(slotChip.Parent as Control ?? slotChip, MacText.T("Slot del preset en la GP-200"));
        var names = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        title.Name = "PresetTitle";
        title.FontSize = 18;
        title.FontWeight = FontWeight.Bold;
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
        Grid.SetColumn(preset, 1);
        header.Children.Add(preset);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var pill = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        connectionDot.Width = connectionDot.Height = 7;
        pill.Children.Add(Detached(connectionDot));
        connectionPill.FontSize = 11.5;
        pill.Children.Add(Detached(connectionPill));
        Detached(connectionChip).Child = pill;
        actions.Children.Add(connectionChip);
        connectButton = HeaderButton(MacText.T("Conectar"), () => _ = GuardAsync(() => ToggleLiveAsync(), UiText.T("Conexión GP-200")));
        connectButton.Name = "ConnectButton";
        connectButton.Background = UiTheme.Accent;
        connectButton.BorderBrush = UiTheme.Accent;
        connectButton.Foreground = UiTheme.AccentInk;
        connectButton.Resources["ButtonBackgroundPointerOver"] = Brush.Parse("#F7C55E");
        connectButton.Resources["ButtonBorderBrushPointerOver"] = Brush.Parse("#F7C55E");
        connectButton.Resources["ButtonForegroundPointerOver"] = UiTheme.AccentInk;
        connectButton.Resources["ButtonBackgroundPressed"] = UiTheme.Accent;
        connectButton.Resources["ButtonForegroundPressed"] = UiTheme.AccentInk;
        actions.Children.Add(connectButton);
        actions.Children.Add(new Border { Name = "HeaderSeparator", Width = 1, Height = 22, Background = UiTheme.Line, VerticalAlignment = VerticalAlignment.Center });
        actions.Children.Add(HeaderButton(MacText.T("Preset con IA"), () => new AiDraftWindow(openInEditor: (bytes, name) => { AddImportedBytes(bytes, name); RenderDocument(); }) { OpenSongInEditor = (bytes, name, song) => { AddImportedSong(bytes, name, song); RenderDocument(); } }.Show(this)));
        actions.Children.Add(HeaderButton(UiText.T("Guardar"), () => _ = GuardAsync(() => SaveAsync(SaveMode.Save), UiText.T("Guardar"))));
        actions.Children.Add(BuildLanguageSwitch());

        // File and undo/redo leave the header (S2): same operations, in the "⋯" menu.
        var more = HeaderButton("⋯", () => { });
        more.Name = "MoreMenu";
        more.Padding = new Thickness(9, 0);
        more.FontSize = 15;
        Avalonia.Automation.AutomationProperties.SetName(more, MacText.T("Más acciones"));
        ToolTip.SetTip(more, MacText.T("Más acciones: archivo, deshacer y rehacer"));
        more.Flyout = new MenuFlyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Items =
            {
                Menu(MacText.T("Importar"), () => _ = GuardAsync(ImportAsync, MacText.T("Importar"))),
                Menu(UiText.T("Guardar como"), () => _ = GuardAsync(() => SaveAsync(SaveMode.SaveAs), UiText.T("Guardar"))),
                Menu(MacText.T("Exportar"), () => _ = GuardAsync(() => SaveAsync(SaveMode.Export), MacText.T("Exportar"))),
                new Separator(),
                Menu(UiText.T("Deshacer"), () => Guard(() => UndoLastChange())),
                Menu(UiText.T("Rehacer"), () => Guard(() => RedoLastChange())),
            },
        };
        actions.Children.Add(more);
        Grid.SetColumn(actions, 2);
        header.Children.Add(actions);
        PaintSaveChip(current?.Dirty == true);
        PaintConnection(live is not null);
        return new Border { BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = header };
    }

    /// <summary>Artboard 04 .libtog: icon and label; raised with a filled pane while the library shows.</summary>
    void StyleLibraryToggle()
    {
        var label = new TextBlock { Text = MacText.T("Presets"), FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Detached(libraryIcon).Child = Detached(libraryPane);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(libraryIcon);
        content.Children.Add(label);
        LibraryToggle.Content = content;
        LibraryToggle.Height = 30;
        LibraryToggle.Padding = new Thickness(8, 0, 10, 0);
        LibraryToggle.CornerRadius = UiTheme.Radius;
        LibraryToggle.BorderThickness = new Thickness(1);
        LibraryToggle.VerticalAlignment = VerticalAlignment.Center;
        LibraryToggle.VerticalContentAlignment = VerticalAlignment.Center;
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
        libraryIcon.BorderBrush = open ? UiTheme.Text : UiTheme.Text2;
        libraryPane.Background = open ? UiTheme.Text : Brushes.Transparent;
        ToolTip.SetTip(LibraryToggle, open ? MacText.T("Ocultar la lista de presets") : MacText.T("Mostrar la lista de presets"));
    }

    /// <summary>Artboard 04 .seg: ES | EN, the current language raised; the other one is the switch button.</summary>
    Control BuildLanguageSwitch()
    {
        bool english = UiText.Language == "en";
        LanguageButton.Content = english ? "ES" : "EN";
        LanguageButton.MinWidth = 0;
        LanguageButton.Padding = new Thickness(9, 3);
        LanguageButton.FontSize = 11.5;
        LanguageButton.Background = Brushes.Transparent;
        LanguageButton.Foreground = UiTheme.Text2;
        LanguageButton.BorderThickness = new Thickness(0);
        LanguageButton.CornerRadius = new CornerRadius(0);
        LanguageButton.VerticalAlignment = VerticalAlignment.Stretch;
        LanguageButton.VerticalContentAlignment = VerticalAlignment.Center;
        LanguageButton.Resources["ButtonBackgroundPointerOver"] = UiTheme.Surface2;
        LanguageButton.Resources["ButtonForegroundPointerOver"] = UiTheme.Text;
        ToolTip.SetTip(LanguageButton, MacText.T("Idioma: cambiar a inglés"));
        var active = new Border
        {
            Background = UiTheme.Surface3, Padding = new Thickness(9, 3),
            Child = new TextBlock { Text = english ? "EN" : "ES", FontSize = 11.5, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center },
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (english) { row.Children.Add(Detached(LanguageButton)); row.Children.Add(active); }
        else { row.Children.Add(active); row.Children.Add(Detached(LanguageButton)); }
        var segment = new Border
        {
            BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center, Child = row,
        };
        Avalonia.Automation.AutomationProperties.SetName(segment, MacText.T("Idioma"));
        return segment;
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

    /// <summary>Artboard 04 .connchip and #connbtn: green chip and "Desconectar" while live.</summary>
    void PaintConnection(bool connected)
    {
        connectionChip.BorderBrush = connected ? new SolidColorBrush(Color.FromArgb(0x80, 0x4A, 0xDE, 0x80)) : UiTheme.Line;
        connectionPill.Foreground = connected ? UiTheme.Live : UiTheme.Text2;
        if (connectButton is not null)
            connectButton.Content = live is not null ? MacText.T("Desconectar") : MacText.T("Conectar");
    }

    static MenuItem Menu(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    // Main window fidelity T1 (S3): artboard 04 .scenes: caption, BASE / A-H, then the one-line explanation.
    Control BuildSceneBar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0) };
        bar.Children.Add(new TextBlock { Text = MacText.T("ESCENAS"), Foreground = UiTheme.Text2, FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = 0.9, VerticalAlignment = VerticalAlignment.Center });
        Detached(sceneToolbar);
        sceneToolbar.Execute = ExecuteToolbarSceneAsync;
        sceneToolbar.Failed = error => ReportError(error, MacText.T("Escenas"));
        sceneToolbar.Preview = id => workspace?.PreviewScene(id);
        bar.Children.Add(sceneToolbar);
        var summary = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 0) };
        summary.Children.Add(new TextBlock { Text = "BASE", Foreground = UiTheme.Text, FontSize = 12, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center });
        summary.Children.Add(new TextBlock { Text = MacText.T("es el preset guardado. Elige una escena y verás qué cambia."), Foreground = UiTheme.Text2, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        bar.Children.Add(summary);
        return new Border { Name = "SceneBar", BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = bar, ClipToBounds = true };
    }

    LibraryPanel? libraryPanel;

    Control BuildLibrarySidebar()
    {
        (library.Parent as Panel)?.Children.Remove(library); // reused across shell rebuilds
        if (library.Parent is ContentControl host) host.Content = null;
        library.Margin = new Thickness(6, 0, 6, 8);
        library.Background = Brushes.Transparent;
        library.Foreground = UiTheme.Text;
        library.SelectionMode = SelectionMode.Multiple;
        if (!librarySelectionHooked)
        {
            librarySelectionHooked = true;
            library.SelectionChanged += (_, _) =>
            {
                if (!rendering && library.SelectedItem is LibraryEntry entry && entry != current)
                {
                    current = entry;
                    RenderDocument();
                }
            };
            library.ContextMenu = new ContextMenu
            {
                Items =
                {
                    Menu(MacText.T("Renombrar"), () => _ = GuardAsync(RenameLocalAsync, MacText.T("Renombrar"))),
                    Menu(MacText.T("Duplicar"), () => Guard(DuplicateLocal)),
                    Menu(MacText.T("Enviar a la GP-200…"), () => _ = GuardAsync(SendSelectedToPedalAsync, MacText.T("Enviar a la GP-200…"))),
                    Menu(MacText.T("Quitar de la lista"), () => Guard(RemoveLocal)),
                    Menu(MacText.T("Mover el archivo a la papelera"), () => _ = GuardAsync(TrashLocalAsync, MacText.T("Mover el archivo a la papelera"))),
                },
            };
        }
        libraryPanel = new LibraryPanel(this);
        libraryPanel.CollapseRequested += () => LibraryToggle.IsChecked = false;
        SyncLibraryMarks();
        libraryPanel.SetLocalView(library);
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
        connectionPill.Text = MacText.T(connected ? "GP-200 conectada" : "GP-200 desconectada");
        connectionDot.Fill = connected ? UiTheme.Live : UiTheme.Text3;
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

    void OpenFirmware()
    {
        var window = new FirmwareWindow(new FirmwareHost(this));
        window.AutoCheckChanged += ApplyAutoCheck;
        window.Show(this);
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
                    && !name.Contains("Replica", StringComparison.OrdinalIgnoreCase) && !name.Contains("Mac", StringComparison.Ordinal);
            });
    }

    sealed class FirmwareHost(EditorWindow window) : IFirmwareHost
    {
        public UpdateChecker Updates => window.Updates;
        public string PedalState => window.live is null ? MacText.T("No conectada")
            : CatalogRuntime.Current.IsMx42 ? MacText.T("Conectada · responde el firmware Custom") : MacText.T("Conectada · firmware de fábrica o perfil estándar");
        public string DownloadRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 Firmware");
        public string? ValetonApp { get; } = FindValetonApp();
        public Task<string> GetAsync(Uri uri, CancellationToken token) => UpdateFeed.GetAsync(uri, token);
        public async Task<string?> BackupAllAsync() => window.libraryPanel is { } panel ? await panel.BackupAsync() : null;
        public void Launch(string target, string? application = null) => EditorWindow.Launch(target, application);
    }

    // ---------- ILibraryHost ----------
    IPedalBank? ILibraryHost.Pedal => live is null ? null : new BankPedal();
    string ILibraryHost.AutomaticBackupFolder => AppPaths.Backups;
    bool ILibraryHost.Busy => liveBusy || liveEdits.Running || liveEdits.Pending is not null;
    bool ILibraryHost.SupportsBankMove => CatalogRuntime.Current.IsMx42;
    async Task ILibraryHost.AfterPedalWriteAsync()
    {
        // A bank write can touch the active preset: reread it so the editor never shows stale values.
        if (live is not null) await RefreshDeviceAsync();
    }
    string ILibraryHost.BackupRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 Respaldos");
    Task<bool> ILibraryHost.ConfirmAsync(string message) => LibraryDialogs.ConfirmAsync(this, message);
    Task<int?> ILibraryHost.AskSlotAsync(string title) => LibraryDialogs.AskSlotAsync(this, title);
    void ILibraryHost.Announce(string message) => status.Text = message;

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

    async Task SendSelectedToPedalAsync()
    {
        var selected = library.SelectedItems?.OfType<LibraryEntry>().ToList() ?? [];
        if (selected.Count == 0 && current is not null) selected.Add(current);
        if (libraryPanel is not null) await libraryPanel.SendToPedalAsync(selected.Select(e => e.Document.ToBytes()).ToList());
    }

    bool librarySelectionHooked;

    Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Background = UiTheme.Surface2, Foreground = UiTheme.Text, Padding = new Thickness(12, 7), BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = UiTheme.Radius };
        button.Click += (_, _) => Guard(action);
        return button;
    }

    void Guard(Action action)
    {
        try { action(); }
        catch (Exception error) { ReportError(error, MacText.T("GP200 Replica")); }
    }

    async Task GuardAsync(Func<Task> action, string caption)
    {
        try { await action(); }
        catch (Exception error) { ReportError(error, caption); }
    }

    internal void InvokeGuardForTest(Action action) => Guard(action);

    internal void ReportError(Exception error, string caption)
    {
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

    /// <summary>ES/EN switch: saves the choice and rebuilds the shell in the new language.</summary>
    internal readonly Button LanguageButton = new() { MinWidth = 40 };
    bool languageHooked;

    void SwitchLanguage(bool persist)
    {
        MacText.SetLanguage(UiText.Language == "en" ? "es" : "en", persist);
        var keepStatus = status.Text;
        // The shell reuses controls kept in fields (status, library, toolbar...): take the old tree apart first.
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

    void HookLanguageButton()
    {
        if (languageHooked) return;
        languageHooked = true;
        LanguageButton.Click += (_, _) => SwitchLanguage(persist: true);
    }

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
            // S2: "<artist> · <song> · <bpm> BPM" from the song spec when known, else where the preset lives.
            subtitle.Text = songCaptions.GetValueOrDefault(current)
                ?? $"{(current == liveEntry && live is not null ? MacText.T("EN VIVO") : MacText.T("LOCAL"))} · {slot} · {document.Tempo} BPM";
            PaintConnection(live is not null);
            // Upstream EditorWindow.cs:251 refreshes each label before binding; DisplayLabel is empty until then.
            foreach (var entry in entries) entry.RefreshDisplayLabel();
            library.ItemsSource = entries;
            library.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(LibraryEntry.DisplayLabel));
            library.SelectedItem = current;
            workspace = new EditorWorkspace(document, catalog, selectedModule,
                module => Guard(() => SelectModule(module)),
                (module, slot, value) => Guard(() => SetParameter(module, slot, value)),
                (module, slot) => Guard(() => ResetParameter(module, slot)),
                (module, enabled) => Guard(() => SetBypass(module, enabled)),
                (module, target) => Guard(() => MoveBlock(module, target)),
                this,
                ScenesFor(current),
                (module, algorithm) => Guard(() => Edit(document => document.SetAlgorithm(module, algorithm))));
            workspace.FlowCreated += AttachFlow;
            // The chain was rebuilt: show the scene the bar has selected again, or go back to BASE for another preset.
            if (sceneBarEntry != current) sceneToolbar.ResetPreview();
            sceneBarEntry = current;
            sceneToolbar.SetStored(ScenesFor(current)?.Scenes.Select(scene => scene.Id) ?? []);
            if (sceneToolbar.ShownScene is { } shownScene) workspace.PreviewScene(shownScene);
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
        var parts = new List<string> { MacText.T("Carga de DSP: en la pantalla de la GP-200"), $"Firmware {(Catalog.IsMx42 ? "Custom" : "Stock")}" };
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
        if (AppPreferences.ProfileSelectionRequired || live is not null || DateTime.UtcNow < nextConnect)
            return;
        nextConnect = DateTime.UtcNow.AddSeconds(3);
        if (ReadOnlyMidi.IsDeviceAvailable())
            await ToggleLiveAsync(automatic: true);
        else
            SetDisconnected();
    }

    async Task ToggleLiveAsync(bool automatic = false)
    {
        if (liveBusy)
            return;
        if (AppPreferences.ProfileSelectionRequired)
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
        liveBusy = true;
        status.Text = UiText.T("Conectando y leyendo el preset activo…");
        try
        {
            var connected = await LiveEditing.ConnectAsync();
            live = connected;
            if (!automatic)
                autoReconnect = true;
            OpenSnapshot(connected.Baseline);
            UpdateUsbMeter(connected: true);
            // ConnectAsync performs the MX42 capability probe and records EightScenes in DeviceSession.
            status.Text = CatalogRuntime.Current.IsMx42
                ? "MX42 conectado · edición en vivo y escenas detectadas."
                : MacText.T("EN VIVO · Parámetros, bypass y cadena se envían con lectura de verificación.");
            await RefreshSceneToolbarAsync(force: true);
        }
        catch (Exception error)
        {
            live = null;
            liveEntry = null;
            SetDisconnected(error.Message);
            if (!automatic)
                await UiDialogs.ShowAsync(this, error.Message, UiText.T("Conexión GP-200"));
        }
        finally
        {
            liveBusy = false;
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
            HandleLiveFailure(session, error, UiText.T("Edición en vivo"));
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
            live = null;
            liveEntry = null;
            SetDisconnected(error.Message);
        }
    }

    async Task CommitLiveAsync(LibraryEntry entry, PresetDocument candidate, bool redo)
    {
        if (live is null || liveBusy)
            return;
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
            HandleLiveFailure(session, error, UiText.T("Edición en vivo"));
        }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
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
        if (polling || liveBusy || !devicePollSchedule.Due(DateTime.UtcNow) || liveEntry is null)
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
            if (changed)
            {
                session.AcceptSnapshot(actual);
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
                status.Text = UiText.T("GP-200 · Estado actualizado desde la pedalera.");
            }
            devicePollSchedule.Complete(DateTime.UtcNow, changed);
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

    internal Task<int?> PollSceneStatusForTestAsync(Func<Task<int>> read) => PollSceneStatusAsync(read);

    async Task RefreshSceneToolbarAsync(bool force = false)
    {
        var session = live;
        var entry = liveEntry;
        sceneToolbar.Session(Catalog.IsMx42, session is not null && entry is not null, entry?.DeviceSlot);
        sceneToolbar.Pause(liveBusy || liveEdits.Running || polling || current != entry);
        if (session is null || entry?.DeviceSlot is not int slot || !Catalog.IsMx42 || sceneStatusPolling || (!force && DateTime.UtcNow < nextSceneStatus))
            return;
        try
        {
            var result = await PollSceneStatusAsync(() => SceneMailbox.Command(slot, session.Baseline.GetEffect(10).Code, 0, null));
            if (result.HasValue && live == session && liveEntry == entry && !liveBusy && !liveEdits.Running)
                sceneToolbar.Confirm(result);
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
    /// Each rail area is implemented in its own file (Mac/UI/Areas/<Area>/...) as the matching partial method, which sets
    /// <paramref name="opened"/>; an area without one still shows the "not available" dialog.
    /// </summary>
    void OpenArea(string window, ref bool opened)
    {
        switch (window)
        {
            case "Mx42NamWindow": OpenNamArea(ref opened); break;
            case "IrWindow": OpenIrArea(ref opened); break;
            case "SnapToneImportWindow": OpenSnapToneArea(ref opened); break;
            case "FxLabWindow": OpenFxLabArea(ref opened); break;
            case "SceneFootswitchSettings": OpenFootswitchArea(ref opened); break;
            case "DrumGridWindow": OpenDrumArea(ref opened); break;
            case "SettingsWindow": OpenSettingsArea(ref opened); break;
            case "DeviceProfilePanel": OpenProfileArea(ref opened); break;
        }
    }

    partial void OpenNamArea(ref bool opened);
    partial void OpenIrArea(ref bool opened);
    partial void OpenSnapToneArea(ref bool opened);
    partial void OpenFxLabArea(ref bool opened);
    partial void OpenFootswitchArea(ref bool opened);
    partial void OpenDrumArea(ref bool opened);
    partial void OpenSettingsArea(ref bool opened);
    partial void OpenProfileArea(ref bool opened);

    internal Task ShowUnavailableWindowAsync(string windowName) => MacUnavailableDialog.ShowAsync(this, windowName);

    void SetDisconnected(string? error = null)
    {
        UpdateUsbMeter(connected: false);
        PaintConnection(false);
        Title = "GP200 Replica · Editor local";
        status.Text = error is null
            ? MacText.T("Sin dispositivo conectado. Conecta una GP-200 para edición en vivo.")
            : MacText.T("Sin dispositivo conectado. ") + error;
    }
}
