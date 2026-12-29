using Avalonia.Input;
// Our own redesign (odd/tasks/ui-redesign.md T2-T5), built from the upstream EditorWorkspace @ b7c6615 parameter logic:
// signal flow on top, compact block inspector below, side panel with scene changes and routing.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class EditorWorkspace : Grid
{
    SignalFlowView? flow;
    bool flowWasShown;
    readonly ContentControl flowHost = new();
    readonly ContentControl inspector = new();
    readonly ContentControl sidePanel = new();
    readonly PresetDocument document;
    readonly Catalog catalog;
    readonly Action<byte> select;
    readonly Action<byte, int, float> setParameter;
    readonly Action<byte, int> resetParameter;
    readonly Action<byte, bool> setBypass;
    readonly Action<byte, int> moveBlock;
    readonly IFlowActions? flowActions;
    readonly Action<byte, AlgorithmInfo>? setModel;
    readonly Dictionary<int, Control> parameterControls = [];
    string? previewScene;
    int sideTab;

    internal EditorWorkspace(PresetDocument document, Catalog catalog, byte selectedModule, Action<byte> select,
        Action<byte, int, float> setParameter, Action<byte, int> resetParameter, Action<byte, bool> setBypass,
        Action<byte, int> moveBlock, IFlowActions? flowActions = null, SceneSet? scenes = null, Action<byte, AlgorithmInfo>? setModel = null)
    {
        this.document = document;
        this.catalog = catalog;
        this.select = select;
        this.setParameter = setParameter;
        this.resetParameter = resetParameter;
        this.setBypass = setBypass;
        this.moveBlock = moveBlock;
        this.flowActions = flowActions;
        this.setModel = setModel;
        Scenes = scenes;
        // Artboard .main rows: flow · 9 px splitter · inspector (at least 176 px).
        RowDefinitions = new RowDefinitions("Auto,9,*");
        RowDefinitions[2].MinHeight = MinInspector;
        flowHost.Margin = new Thickness(0, 0, 0, 10);
        Children.Add(flowHost);
        BuildSplitter();
        // Artboard .bottom: inspector | side panel (392 px, s1, line on the left), under a line.
        var lower = new Grid { ColumnDefinitions = new ColumnDefinitions("*,392") };
        lower.Children.Add(inspector);
        Grid.SetColumn(sidePanel, 1);
        lower.Children.Add(sidePanel);
        Grid.SetRow(lower, 2);
        Children.Add(lower);
        Refresh(selectedModule);
        ApplyRememberedFlowHeight();
    }

    // ---------- splitter between flow and inspector (artboard section 6) ----------
    internal const double MinFlow = 132, MinInspector = 176, SplitterHeight = 9;
    // Height chosen by the user, per routing (serial / dual), for the session; null = auto.
    static readonly Dictionary<bool, double?> rememberedFlow = [];
    internal static void ResetRememberedFlowHeights() => rememberedFlow.Clear();

    readonly Border grip = new() { Width = 40, Height = 3, CornerRadius = new CornerRadius(2), Background = UiTheme.Line2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0), IsHitTestVisible = false };
    Border? splitter;
    bool dragging;
    double dragStartY, dragStartHeight;

    bool Dual => flow?.DualSwitchOn == true;
    internal bool FlowRowIsAuto => RowDefinitions[0].Height.IsAuto;
    internal double FlowHeight => RowDefinitions[0].Height.IsAuto ? flowHost.Bounds.Height + flowHost.Margin.Bottom : RowDefinitions[0].Height.Value;
    double MaxFlow => Math.Max(MinFlow, Bounds.Height - SplitterHeight - MinInspector);

    void BuildSplitter()
    {
        splitter = new Border
        {
            Name = "FlowSplitter", Height = SplitterHeight, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line,
            BorderThickness = new Thickness(0, 1), Focusable = true, Cursor = new Cursor(StandardCursorType.SizeNorthSouth), Child = grip,
        };
        Avalonia.Automation.AutomationProperties.SetName(splitter, MacText.T("Cambiar el alto del panel inferior"));
        ToolTip.SetTip(splitter, MacText.T("Arrastra para cambiar el alto · doble clic: automático"));
        Grid.SetRow(splitter, 1);
        Children.Add(splitter);
        // Hit area 32 px tall (15 above the bar, 8 below), above the flow and the inspector.
        var hit = new Border { Background = Brushes.Transparent, Height = 32, Margin = new Thickness(0, -15, 0, -8), Cursor = new Cursor(StandardCursorType.SizeNorthSouth), ZIndex = 10 };
        Grid.SetRow(hit, 1);
        Children.Add(hit);
        foreach (var target in new Control[] { splitter, hit })
        {
            target.PointerEntered += (_, _) => PaintGrip();
            target.PointerExited += (_, _) => PaintGrip();
            target.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                if (e.ClickCount >= 2) { ResetFlowHeight(); e.Handled = true; return; }
                dragging = true;
                dragStartY = e.GetPosition(this).Y;
                dragStartHeight = FlowHeight;
                e.Pointer.Capture(target);
                splitter.Focus();
                PaintGrip();
                e.Handled = true;
            };
            target.PointerMoved += (_, e) =>
            {
                if (!dragging) return;
                SetFlowHeight(dragStartHeight + e.GetPosition(this).Y - dragStartY);
            };
            target.PointerReleased += (_, e) =>
            {
                if (!dragging) return;
                dragging = false;
                e.Pointer.Capture(null);
                PaintGrip();
            };
        }
        splitter.GotFocus += (_, _) => PaintGrip();
        splitter.LostFocus += (_, _) => PaintGrip();
        splitter.AddHandler(KeyDownEvent, (_, e) =>
        {
            double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 48 : 16;
            switch (e.Key)
            {
                case Key.Down: SetFlowHeight(FlowHeight + step); break;
                case Key.Up: SetFlowHeight(FlowHeight - step); break;
                case Key.Home: SetFlowHeight(MinFlow); break;
                case Key.End: SetFlowHeight(MaxFlow); break;
                case Key.Enter: ResetFlowHeight(); break;
                default: return;
            }
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        // The window got smaller: keep the inspector at its minimum.
        SizeChanged += (_, _) => { if (!FlowRowIsAuto && FlowHeight > MaxFlow) SetFlowHeight(MaxFlow); };
    }

    void PaintGrip() => grip.Background = dragging || splitter?.IsPointerOver == true || splitter?.IsFocused == true ? UiTheme.Text : UiTheme.Line2;

    void SetFlowHeight(double height)
    {
        double h = Math.Clamp(height, MinFlow, MaxFlow);
        RowDefinitions[0].Height = new GridLength(h, GridUnitType.Pixel);
        rememberedFlow[Dual] = h;
    }

    /// <summary>Double-click or Enter: the flow goes back to its content height.</summary>
    internal void ResetFlowHeight()
    {
        RowDefinitions[0].Height = GridLength.Auto;
        rememberedFlow[Dual] = null;
    }

    /// <summary>Moves the grip by <paramref name="delta"/> px, as a drag does.</summary>
    internal void DragSplitter(double delta) => SetFlowHeight(FlowHeight + delta);

    void ApplyRememberedFlowHeight()
    {
        if (rememberedFlow.TryGetValue(Dual, out var h) && h is { } height)
            RowDefinitions[0].Height = new GridLength(height, GridUnitType.Pixel);
    }

    internal int ChainBlockCount => flow?.Tiles.Count ?? 0;
    internal SignalFlowView? Flow => flow;
    internal RotaryKnob? FirstKnob { get; private set; }
    internal ComboBox? ModelSelector { get; private set; }
    internal byte SelectedModule { get; private set; }
    internal SceneSet? Scenes { get; }
    /// <summary>Raised each time the flow is rebuilt, so the window can attach the USB level meter.</summary>
    internal event Action<SignalFlowView>? FlowCreated;
    internal IReadOnlyList<SceneRow> SceneTable => Scenes?.Rows ?? [];
    internal Control? ParameterControlForTest(int slot) => parameterControls.GetValueOrDefault(slot);
    internal void RequestMove(byte module, int target) => moveBlock(module, target);
    /// <summary>Raised when the user picks a scene in the inspector pills or the table header (null = BASE), so the window can sync its scene bar.</summary>
    internal event Action<string?>? ScenePicked;

    void PickScene(string? id)
    {
        PreviewScene(id);
        ScenePicked?.Invoke(id);
    }

    /// <summary>Shows a scene on the chain (amber marks on the blocks it changes); null returns to BASE.</summary>
    internal void PreviewScene(string? id)
    {
        previewScene = id;
        flow?.MarkSceneChanges(id is null || Scenes is null ? new HashSet<byte>() : Scenes.ModulesChangedBy(id));
        BuildInspector(SelectedModule);
        BuildSidePanel();
    }

    internal void Refresh(byte selectedModule)
    {
        SelectedModule = selectedModule;
        int previousZoom = flow?.ZoomPercent ?? 100;
        var blocks = new List<(ChainBlock, string)>();
        foreach (var module in document.Chain)
        {
            var effect = document.GetEffect(module);
            var algorithm = catalog.Find(module, effect.Code);
            var block = new ChainBlock(module, algorithm?.Name ?? PresetDocument.Modules[module], module == selectedModule, effect.Enabled);
            block.Click += (_, _) => select(module);
            block.BypassChanged += enabled => setBypass(module, enabled);
            block.MoveRequested += (source, target) => moveBlock(source, target);
            var summary = string.Join("\n", (algorithm?.Parameters ?? []).Take(3).Select(p => $"{p.Name} {p.EditText(effect.Parameters[p.Slot])}"));
            blocks.Add((block, summary));
        }
        flow = new SignalFlowView(blocks, FlowRouting.From(document), flowActions);
        if (previousZoom != 100 || flowWasShown) flow.KeepZoom();
        flowWasShown = true;
        while (flow.ZoomPercent < previousZoom) flow.ZoomIn();
        while (flow.ZoomPercent > previousZoom) flow.ZoomOut();
        if (previewScene is not null && Scenes is not null) flow.MarkSceneChanges(Scenes.ModulesChangedBy(previewScene));
        flowHost.Content = flow;
        FlowCreated?.Invoke(flow);
        BuildInspector(selectedModule);
        BuildSidePanel();
    }

    // Artboard .insp: header on top, the parameter cards in the middle, the scene strip at the bottom.
    void BuildInspector(byte module)
    {
        var effect = document.GetEffect(module);
        var algorithm = catalog.Find(module, effect.Code);
        var category = UiTheme.Category[module];
        var change = previewScene is not null && Scenes?.Scenes.FirstOrDefault(s => s.Id == previewScene) is { } shown && shown.Changes.TryGetValue(module, out var c) ? c : null;
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(16, 10) };

        // Header (.insp-h): colour bar, "Bloque NN · CAT" / "<family> · N modelos", model selector, routing tag, power switch.
        var header = new DockPanel { MinHeight = 36 };
        var power = InspectorKit.Flat(new Button { Name = "PowerSwitch", Padding = new Thickness(0), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center },
            Brushes.Transparent, Brushes.Transparent, UiTheme.Text);
        var powerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        powerRow.Children.Add(new TextBlock { Text = MacText.T("Encendido"), FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        powerRow.Children.Add(new PillSwitch { IsChecked = effect.Enabled, VerticalAlignment = VerticalAlignment.Center });
        power.Content = powerRow;
        Avalonia.Automation.AutomationProperties.SetName(power, MacText.T("Encendido"));
        power.Click += (_, _) => setBypass(module, !document.GetEffect(module).Enabled);
        DockPanel.SetDock(power, Dock.Right);
        header.Children.Add(power);

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        left.Children.Add(new Border { Name = "CategoryBar", Width = 4, CornerRadius = new CornerRadius(2), Background = category });
        var models = catalog.ForModule(module);
        var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        who.Children.Add(new TextBlock { Text = $"{MacText.T("Bloque")} {module + 1:00} · {PresetDocument.Modules[module]}", FontSize = 11, LineHeight = 15, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text });
        who.Children.Add(new TextBlock
        {
            Text = $"{MacText.T(InspectorKit.Families[module])} · {string.Format(MacText.T(models.Length == 1 ? "{0} modelo" : "{0} modelos"), models.Length)}",
            FontSize = 11, LineHeight = 15, Foreground = UiTheme.Text2,
        });
        left.Children.Add(who);
        ModelSelector = new ComboBox
        {
            ItemsSource = models, SelectedItem = models.FirstOrDefault(a => a.Code == effect.Code), MinWidth = 96, MaxWidth = 230, Height = 32, MinHeight = 32,
            Padding = new Thickness(10, 0, 4, 0), CornerRadius = UiTheme.Radius, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            Foreground = UiTheme.Text, FontSize = 16, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        ModelSelector.Resources["ComboBoxBackgroundPointerOver"] = UiTheme.Surface3;
        ModelSelector.Resources["ComboBoxBorderBrushPointerOver"] = UiTheme.Line2;
        ModelSelector.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<AlgorithmInfo>((a, _) => new TextBlock { Text = a?.Name ?? UiText.T("Algoritmo desconocido"), TextTrimming = TextTrimming.CharacterEllipsis });
        Avalonia.Automation.AutomationProperties.SetName(ModelSelector, MacText.T("Modelo"));
        var selector = ModelSelector;
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedItem is AlgorithmInfo choice && choice.Code != document.GetEffect(module).Code)
                setModel?.Invoke(module, choice);
        };
        left.Children.Add(ModelSelector);
        left.Children.Add(InspectorKit.Tag(RoutingGroup(module)));
        if (previewScene is not null)
            left.Children.Add(InspectorKit.Tag(string.Format(MacText.T("viendo escena {0}"), previewScene)));
        header.Children.Add(left);
        content.Children.Add(header);

        // Parameters (.pwrap / .params): one card per knob, switch or menu (name, big value, range), then the hint.
        var cards = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
        parameterControls.Clear();
        FirstKnob = null;
        const double Knob = 84;
        foreach (var parameter in algorithm?.Parameters ?? [])
        {
            var slot = parameter.Slot;
            var value = effect.Parameters[slot];
            string? sceneValue = change?.Params.GetValueOrDefault(parameter.Name);
            bool changed = sceneValue is not null;
            string? sceneMeta = changed ? string.Format(MacText.T("en {0}: {1}"), previewScene, sceneValue) : null;
            var name = new TextBlock { Text = parameter.Name, FontSize = 11.5, LineHeight = 14, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var shownValue = new TextBlock { FontSize = 16, LineHeight = 19, FontWeight = FontWeight.Bold, Foreground = changed ? UiTheme.Accent : UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            TextBlock Meta(string text) => new() { Text = text, FontSize = 10, LineHeight = 12, Foreground = changed ? UiTheme.Text2 : UiTheme.Text3, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };

            if (parameter.Kind == "Switch")
            {
                bool on = value > 0;
                var visual = new PillSwitch { IsChecked = on, Margin = new Thickness(0, (Knob - 20) / 2), HorizontalAlignment = HorizontalAlignment.Center };
                shownValue.Text = on ? "ON" : "OFF";
                stack.Children.Add(visual);
                stack.Children.Add(name);
                stack.Children.Add(shownValue);
                stack.Children.Add(Meta(sceneMeta ?? MacText.T("interruptor")));
                var card = InspectorKit.Flat(new Button
                {
                    Tag = $"parameter-{slot}", Content = stack, Width = 116, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(6, 8, 6, 7),
                    CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Center,
                }, changed ? InspectorKit.ChangedCard : UiTheme.Surface1, changed ? UiTheme.Accent : UiTheme.Line, UiTheme.Text, UiTheme.Surface2);
                card.Classes.Add("param-card");
                if (changed) card.Classes.Add("chg");
                Avalonia.Automation.AutomationProperties.SetName(card, parameter.Name);
                card.Click += (_, _) =>
                {
                    on = !on;
                    visual.IsChecked = on;
                    shownValue.Text = on ? "ON" : "OFF";
                    setParameter(module, slot, on ? 1 : 0);
                };
                parameterControls[slot] = card;
                cards.Children.Add(card);
                continue;
            }

            if (parameter.Kind == "Combox" && parameter.Menus.Count > 0)
            {
                var menu = new ComboBox
                {
                    Tag = $"parameter-{slot}", ItemsSource = parameter.Menus, SelectedItem = parameter.Menus.FirstOrDefault(item => item.Value == value),
                    MaxWidth = 100, Height = 32, MinHeight = 32, Margin = new Thickness(0, (Knob - 32) / 2), HorizontalAlignment = HorizontalAlignment.Center,
                    CornerRadius = UiTheme.RadiusSmall, Background = UiTheme.Surface3, BorderBrush = UiTheme.Line2, FontSize = 11.5,
                };
                Avalonia.Automation.AutomationProperties.SetName(menu, parameter.Name);
                shownValue.Text = (menu.SelectedItem as ParameterMenu)?.Name ?? "";
                menu.SelectionChanged += (_, _) =>
                {
                    if (menu.SelectedItem is not ParameterMenu choice) return;
                    shownValue.Text = choice.Name;
                    setParameter(module, slot, choice.Value);
                };
                parameterControls[slot] = menu;
                stack.Children.Add(menu);
                stack.Children.Add(name);
                stack.Children.Add(shownValue);
                stack.Children.Add(Meta(sceneMeta ?? MacText.T("menú")));
            }
            else
            {
                var (minimum, maximum) = parameter.Bounds(effect);
                // Unknown/non-finite inputs stay preserved in the document; invalid knobs are not rendered.
                if (!float.IsFinite(value) || !float.IsFinite(minimum) || !float.IsFinite(maximum) || maximum <= minimum)
                    continue;
                var knob = new RotaryKnob
                {
                    Tag = $"parameter-{slot}", Minimum = minimum, Maximum = maximum, Value = Math.Clamp(value, minimum, maximum),
                    TickFrequency = Math.Max(parameter.Number("step", 1), .0001f), PeqWord = parameter.IsPeq ? slot : null,
                    Width = Knob, Height = Knob, HorizontalAlignment = HorizontalAlignment.Center, ArcBrush = changed ? UiTheme.Accent : category,
                };
                Avalonia.Automation.AutomationProperties.SetName(knob, parameter.Name);
                shownValue.Text = parameter.EditText((float)knob.Value);
                knob.ValueChanged += (_, e) =>
                {
                    shownValue.Text = parameter.EditText((float)e.NewValue);
                    setParameter(module, slot, (float)e.NewValue);
                };
                knob.DoubleTapped += (_, _) => resetParameter(module, slot);
                FirstKnob ??= knob;
                parameterControls[slot] = knob;
                stack.Children.Add(knob);
                stack.Children.Add(name);
                stack.Children.Add(shownValue);
                stack.Children.Add(Meta(sceneMeta ?? string.Format(MacText.T("{0} a {1}"), parameter.EditText(minimum), parameter.EditText(maximum))));
            }
            var box = new Border
            {
                Child = stack, Width = 116, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(6, 8, 6, 7), CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1), BorderBrush = changed ? UiTheme.Accent : UiTheme.Line, Background = changed ? InspectorKit.ChangedCard : UiTheme.Surface1,
            };
            box.Classes.Add("param-card");
            if (changed) box.Classes.Add("chg");
            cards.Children.Add(box);
        }
        var parameters = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8) };
        parameters.Children.Add(cards);
        parameters.Children.Add(new TextBlock
        {
            Text = MacText.T("Perillas: arrastra arriba o abajo, o usa las flechas · doble clic: valor inicial · interruptores: clic"),
            FontSize = 11, LineHeight = 14, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap,
        });
        Grid.SetRow(parameters, 1);
        content.Children.Add(parameters);

        // This block in every scene (.inscn): caption, one 32 px pill per scene (BASE + stored scenes); a click previews it.
        var strip = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var caption = InspectorKit.Caption(MacText.T("EN CADA ESCENA"));
        caption.Margin = new Thickness(0, 0, 8, 5);
        strip.Children.Add(caption);
        strip.Children.Add(ScenePill("BASE", null, effect.Enabled, null, module));
        foreach (var scene in Scenes?.Scenes ?? [])
            strip.Children.Add(ScenePill(scene.Id, scene.Id, effect.Enabled, scene.Changes.GetValueOrDefault(module), module));
        if (Scenes is null)
            strip.Children.Add(new TextBlock { Text = MacText.T("Este preset no tiene escenas guardadas en el editor."), FontSize = 11, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 5) });
        else if (EmptyLetters() is { } empty)
            strip.Children.Add(new TextBlock
            {
                Text = empty.Last is null ? string.Format(MacText.T("{0} vacía"), empty.First) : string.Format(MacText.T("{0} a {1} vacías"), empty.First, empty.Last),
                FontSize = 11, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 5),
            });
        Grid.SetRow(strip, 2);
        content.Children.Add(strip);

        // The middle row centres the cards when there is room and the whole inspector scrolls when there is not.
        var scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.SizeChanged += (_, e) => content.MinHeight = e.NewSize.Height;
        inspector.Content = scroll;
    }

    (string First, string? Last)? EmptyLetters()
    {
        if (Scenes is null || InspectorKit.EmptyScenes(Scenes.Scenes.Select(s => s.Id)) is not { } empty) return null;
        var parts = empty.Split('|');
        return (parts[0], parts.Length > 1 ? parts[1] : null);
    }

    string RoutingGroup(byte module)
    {
        var routing = FlowRouting.From(document);
        if (!routing.Dual) return MacText.T("cadena en serie");
        if (routing.A.Contains(module)) return MacText.T("rama A");
        if (routing.B.Contains(module)) return MacText.T("rama B");
        return routing.Out.Contains(module) ? MacText.T("común, salida") : MacText.T("común, entrada");
    }

    // One scene pill (.isc): bold letter, ON/OFF (amber when the scene switches the block), what it changes (amber).
    Button ScenePill(string id, string? scene, bool baseOn, SceneBlockChange? change, byte module)
    {
        bool active = previewScene == scene;
        bool differs = scene is not null && Scenes?.ModulesChangedBy(scene).Contains(module) == true;
        bool on = change?.On ?? baseOn;
        bool stateChanges = change?.On is bool switched && switched != baseOn;
        string what = string.Join(" · ", change?.Params.Select(p => $"{p.Key} {p.Value}") ?? []);
        var text = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        text.Children.Add(new TextBlock { Text = id, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center });
        text.Children.Add(new TextBlock { Text = on ? "ON" : "OFF", Foreground = stateChanges ? UiTheme.Accent : UiTheme.Text2, FontWeight = stateChanges ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center });
        if (what.Length > 0)
            text.Children.Add(new TextBlock { Text = what, Foreground = UiTheme.Accent, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220, VerticalAlignment = VerticalAlignment.Center });
        var border = active ? (differs ? UiTheme.Accent : UiTheme.Text2) : differs ? InspectorKit.AmberEdge : UiTheme.Line;
        var pill = InspectorKit.Flat(new Button
        {
            Name = $"ScenePill-{id}", Content = text, Height = 32, MinHeight = 32, Padding = new Thickness(11, 0), Margin = new Thickness(0, 0, 5, 5), CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1), FontSize = 11.5, VerticalContentAlignment = VerticalAlignment.Center,
        }, active ? UiTheme.Surface3 : UiTheme.Surface1, border, UiTheme.Text2, active ? UiTheme.Surface3 : UiTheme.Surface2);
        if (differs) pill.Classes.Add("dif");
        if (active) pill.Classes.Add("on");
        string detail = (on ? "ON" : "OFF") + (what.Length > 0 ? " · " + what : scene is null ? "" : " · " + MacText.T("igual que BASE"));
        Avalonia.Automation.AutomationProperties.SetName(pill, $"{id}: {detail}");
        pill.Click += (_, _) => PickScene(scene);
        return pill;
    }

    // Side panel (.side): two segmented tabs, then the panel with the scene table or the routing.
    void BuildSidePanel()
    {
        var routing = FlowRouting.From(document);
        var tabs = new TabControl { Name = "SidePanel", Padding = new Thickness(0) };
        tabs.ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new UniformGrid { Columns = 2 });
        tabs.Resources["TabItemHeaderFontSize"] = 11.5;
        tabs.Resources["TabItemMinHeight"] = 32.0;
        tabs.Resources["TabItemHeaderBackgroundSelected"] = UiTheme.Surface3;
        tabs.Resources["TabItemHeaderBackgroundSelectedPointerOver"] = UiTheme.Surface3;
        tabs.Resources["TabItemHeaderBackgroundSelectedPressed"] = UiTheme.Surface3;
        tabs.Resources["TabItemHeaderBackgroundUnselected"] = Brushes.Transparent;
        tabs.Resources["TabItemHeaderBackgroundUnselectedPointerOver"] = UiTheme.Surface2;
        tabs.Resources["TabItemHeaderBackgroundUnselectedPressed"] = UiTheme.Surface2;
        tabs.Resources["TabItemHeaderForegroundSelected"] = UiTheme.Text;
        tabs.Resources["TabItemHeaderForegroundSelectedPointerOver"] = UiTheme.Text;
        tabs.Resources["TabItemHeaderForegroundSelectedPressed"] = UiTheme.Text;
        tabs.Resources["TabItemHeaderForegroundUnselected"] = UiTheme.Text2;
        tabs.Resources["TabItemHeaderForegroundUnselectedPointerOver"] = UiTheme.Text;
        tabs.Resources["TabItemHeaderForegroundUnselectedPressed"] = UiTheme.Text;
        tabs.Resources["TabItemHeaderSelectedPipeFill"] = UiTheme.Text;
        TabItem Tab(string header, Control body, bool first) => new()
        {
            Header = header, Content = PanelBody(body), FontSize = 11.5, FontWeight = FontWeight.SemiBold, MinHeight = 32, Height = 32, Padding = new Thickness(6, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, BorderBrush = UiTheme.Line2,
            BorderThickness = first ? new Thickness(1, 1, 0, 1) : new Thickness(1), CornerRadius = first ? new CornerRadius(8, 0, 0, 8) : new CornerRadius(0, 8, 8, 0),
        };
        tabs.Items.Add(Tab(MacText.T("Cambios por escena"), SceneTableView(), first: true));
        tabs.Items.Add(Tab($"{MacText.T("Enrutamiento")} · {MacText.T(routing.Dual ? "doble" : "serie")}", RoutingView(routing), first: false));
        tabs.SelectedIndex = Math.Clamp(sideTab, 0, 1);
        tabs.SelectionChanged += (_, _) => sideTab = Math.Max(0, tabs.SelectedIndex);
        sidePanel.Content = new Border { Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(10, 10, 10, 8), Child = tabs };
    }

    // The panel under the tabs (.panel): rounded, darkest surface, scrolls.
    static Control PanelBody(Control body) => new Border
    {
        Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 3, 10, 6), CornerRadius = new CornerRadius(10), BorderBrush = UiTheme.Line,
        BorderThickness = new Thickness(1), Background = UiTheme.Bg, Child = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
    };

    // Scene table: header chips BASE / A-D (click previews), 32 px rows "CAT · parameter", changed values amber, the shown scene's column lit.
    Control SceneTableView()
    {
        if (Scenes is null)
            return new TextBlock { Text = MacText.T("Este preset no tiene escenas guardadas en el editor."), FontSize = 12, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8) };
        var columns = new List<string?> { null };
        columns.AddRange(Scenes.Scenes.Select(s => s.Id));
        // BASE needs a wider column than the scene letters so its head chip is never cut.
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*" + string.Concat(columns.Select(c => c is null ? ",50" : ",37"))) };
        const double RowHeight = 32;
        void Put(Control cell, int row, int column, int span = 1)
        {
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            Grid.SetColumnSpan(cell, span);
            grid.Children.Add(cell);
        }
        grid.RowDefinitions.Add(new RowDefinition(RowHeight, GridUnitType.Pixel));
        Put(new TextBlock { Text = MacText.T("Bloque · parámetro"), FontSize = 11, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center }, 0, 0);
        for (int i = 0; i < columns.Count; i++)
        {
            string? scene = columns[i];
            bool on = previewScene == scene;
            var chip = InspectorKit.Flat(new Button
            {
                Name = $"SceneHead-{scene ?? "BASE"}", Content = scene ?? "BASE", MinWidth = 30, Height = 26, MinHeight = 26, Padding = new Thickness(5, 0), CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1), FontSize = 11, FontWeight = FontWeight.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            }, on ? UiTheme.Accent : UiTheme.Surface2, on ? UiTheme.Accent : UiTheme.Line2, on ? UiTheme.AccentInk : UiTheme.Text, on ? UiTheme.Accent : UiTheme.Surface3);
            if (on) chip.Classes.Add("on");
            chip.Click += (_, _) => PickScene(scene);
            Put(chip, 0, i + 1);
        }
        int r = 1;
        foreach (var row in Scenes.Rows)
        {
            grid.RowDefinitions.Add(new RowDefinition(RowHeight, GridUnitType.Pixel));
            Put(new Border { BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0), IsHitTestVisible = false }, r, 0, columns.Count + 1);
            int dot = row.Label.IndexOf(" · ", StringComparison.Ordinal);
            var label = new TextBlock { FontSize = 12, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            label.Inlines!.Add(new Avalonia.Controls.Documents.Run(dot < 0 ? row.Label : row.Label[..dot]) { FontWeight = FontWeight.Bold, Foreground = UiTheme.Text });
            if (dot >= 0) label.Inlines.Add(new Avalonia.Controls.Documents.Run(row.Label[dot..]));
            var pick = InspectorKit.Flat(new Button
            {
                Name = $"SceneRow-{row.Label}", Content = label, Height = RowHeight - 1, MinHeight = 0, Padding = new Thickness(0, 0, 4, 0), BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom, VerticalContentAlignment = VerticalAlignment.Center,
            }, Brushes.Transparent, Brushes.Transparent, UiTheme.Text2, InspectorKit.Hover);
            byte module = row.Module;
            pick.Click += (_, _) => select(module);
            Put(pick, r, 0);
            for (int i = 0; i < columns.Count; i++)
            {
                string value = columns[i] is { } id ? row.Values.GetValueOrDefault(id, row.Base) : row.Base;
                bool changed = i > 0 && value != row.Base, current = previewScene == columns[i];
                var cell = new Border
                {
                    Margin = new Thickness(0, 1, 0, 0), Background = current ? (changed ? UiTheme.AccentBg : InspectorKit.Hover) : Brushes.Transparent,
                    Child = new TextBlock
                    {
                        Text = value, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        Foreground = changed ? UiTheme.Accent : current ? UiTheme.Text : UiTheme.Text2, FontWeight = changed ? FontWeight.ExtraBold : FontWeight.Normal,
                    },
                };
                Put(cell, r, i + 1);
            }
            r++;
        }
        var body = new StackPanel();
        body.Children.Add(grid);
        string note = MacText.T("Una escena solo enciende o apaga bloques y cambia sus parámetros; no cambia modelos ni el orden.");
        if (EmptyLetters() is { } empty)
            note += " " + (empty.Last is null ? string.Format(MacText.T("{0} está vacía."), empty.First) : string.Format(MacText.T("{0} a {1} están vacías."), empty.First, empty.Last));
        body.Children.Add(new TextBlock { Text = note, FontSize = 11, LineHeight = 14, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        return body;
    }

    // Routing (.rt / .rr): 34 px rows "label  value", then the note.
    Control RoutingView(FlowRouting routing)
    {
        var list = new StackPanel();
        void Line(string label, string value)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Height = 34 };
            row.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = value, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center });
            list.Children.Add(row);
        }
        Line(MacText.T("Cadena"), routing.Dual ? MacText.T("Cadena doble") : string.Format(MacText.T("en serie, {0} bloques"), document.Chain.Count()));
        if (routing.Dual)
        {
            Line("BLEND A/B", $"{routing.Blend:0}");
            Line("ALIGN", $"{routing.Align}");
            Line(MacText.T("Fase B"), MacText.T(routing.InvertB ? "invertida" : "normal"));
        }
        Line(MacText.T("Loop de efectos"), routing.Loop is { } loop ? MacText.T(loop.Parallel ? "paralelo" : "serie") : MacText.T("sin usar en este preset"));
        list.Children.Add(new TextBlock { Text = MacText.T("Con la cadena doble la señal se divide en dos ramas que suenan a la vez y se mezclan con BLEND, ALIGN y fase B."), FontSize = 11, LineHeight = 14, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        return list;
    }
}
