using Avalonia.Input;
// Our own redesign (odd/tasks/ui-redesign.md T2-T5), built from the upstream EditorWorkspace @ b7c6615 parameter logic:
// signal flow on top, compact block inspector below, side panel with scene changes and routing.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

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
        // Artboard .bottom: inspector | side panel (392 px roomy, 336 compact; s1, line on the left).
        compact = lastCompact;
        lower = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        lower.ColumnDefinitions[1].Width = new GridLength(SideWidth, GridUnitType.Pixel);
        inspector.ClipToBounds = true;
        lower.Children.Add(inspector);
        Grid.SetColumn(sidePanel, 1);
        lower.Children.Add(sidePanel);
        Grid.SetRow(lower, 2);
        Children.Add(lower);
        Refresh(selectedModule);
        ApplyRememberedFlowHeight();
        SizeChanged += (_, _) => ApplyCompact();
    }

    // ---------- size sets (review G1): compact when the main area is narrower than 1168 px ----------
    internal const double CompactBelow = 1168;
    // The window redraws the workspace often; the next one starts in the set the last one measured.
    static bool lastCompact = true;
    readonly Grid lower;
    bool compact;
    double Pad => compact ? 12 : 16;
    double SideWidth => compact ? 336 : 392;

    void ApplyCompact()
    {
        if (Bounds.Width <= 0 || Bounds.Width < CompactBelow == compact) return;
        compact = lastCompact = !compact;
        lower.ColumnDefinitions[1].Width = new GridLength(SideWidth, GridUnitType.Pixel);
        BuildInspector(SelectedModule);
        BuildSidePanel();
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
    /// <summary>The connection's firmware detection: marks the picker entries (odd/tasks/firmware-detection.md S4).</summary>
    internal FirmwareSession? Firmware { get; set; }

    /// <summary>The effect picker opened last from a tile or the model selector (L7).</summary>
    internal EffectPicker? Picker { get; private set; }

    // Selecting rebuilds the window's workspace: the picker opens on the tile of the workspace that is shown now.
    void OpenPickerOnTile(byte module, TopLevel? top)
    {
        var owner = this.GetVisualRoot() is not null ? this
            : top?.GetVisualDescendants().OfType<EditorWorkspace>().FirstOrDefault(w => w.SelectedModule == module);
        if (owner is null) return;
        owner.UpdateLayout();
        if (owner.Flow?.Tiles.FirstOrDefault(t => t.Module == module) is { } tile) owner.OpenPicker(module, tile);
    }

    /// <summary>Opens the effect picker for <paramref name="module"/> under <paramref name="anchor"/>; a pick goes through setModel, as the combo did.</summary>
    internal void OpenPicker(byte module, Control anchor)
    {
        if (Picker is { } old)
        {
            old.Close();
            Children.Remove(old.Popup);
        }
        var picker = new EffectPicker(anchor, module, catalog.ForModule(module), document.GetEffect(module).Code, choice =>
        {
            if (choice.Code != document.GetEffect(module).Code) setModel?.Invoke(module, choice);
        }, Firmware is { } firmware ? firmware.Mark : null, Firmware?.PickerNote);
        Picker = picker;
        Children.Add(picker.Popup);
        picker.Open();
    }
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
            var block = new ChainBlock(module, algorithm?.Name ?? PresetDocument.Modules[module], module == selectedModule, effect.Enabled, algorithm);
            block.Click += (_, _) =>
            {
                bool pick = block.TakePointerClick();
                var top = TopLevel.GetTopLevel(this);
                select(module);
                if (pick) OpenPickerOnTile(module, top);
            };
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

    /// <summary>The tile at the left of the knob cards that holds the selected block's picture (S6), or null when its model has none (plain inspector).</summary>
    internal ArtworkPanelLayer? InspectorArtTile { get; private set; }

    /// <summary>The picture inside the inspector's tile, or null.</summary>
    internal ArtworkImage? InspectorArtwork => InspectorArtTile?.Image;

    // Artboard .insp: header on top, the parameter cards in the middle, the scene strip at the bottom.
    void BuildInspector(byte module)
    {
        var effect = document.GetEffect(module);
        var algorithm = catalog.Find(module, effect.Code);
        var category = UiTheme.Category[module];
        var change = previewScene is not null && Scenes?.Scenes.FirstOrDefault(s => s.Id == previewScene) is { } shown && shown.Changes.TryGetValue(module, out var c) ? c : null;
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };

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
            Padding = new Thickness(10, 0, 8, 0), CornerRadius = UiTheme.Radius, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            Foreground = UiTheme.Text, FontSize = 16, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        ModelSelector.Resources["ComboBoxBackgroundPointerOver"] = UiTheme.Surface3;
        ModelSelector.Resources["ComboBoxBorderBrushPointerOver"] = UiTheme.Line2;
        ModelSelector.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<AlgorithmInfo>((a, _) => new TextBlock { Text = a?.Name ?? UiText.T("Algoritmo desconocido"), TextTrimming = TextTrimming.CharacterEllipsis });
        Avalonia.Automation.AutomationProperties.SetName(ModelSelector, MacText.T("Modelo"));
        var selector = ModelSelector;
        // Artboard .msel: its own 10x6 chevron, 10 px from the right edge, instead of the stock glyph.
        selector.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<Control>("DropDownGlyph") is not { Parent: Panel panel } glyph) return;
            glyph.Opacity = 0;
            if (panel is Grid { ColumnDefinitions.Count: > 1 } grid) grid.ColumnDefinitions[^1].Width = new GridLength(20, GridUnitType.Pixel);
            var chevron = Icons.Make(Icons.SelectChevron, 10, 10, 1.6, UiTheme.Text2, viewHeight: 6, height: 6);
            chevron.Name = "ModelChevron";
            chevron.Margin = new Thickness(0, 0, 10, 0);
            chevron.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(chevron, Grid.GetColumn(glyph));
            panel.Children.Add(chevron);
        };
        // The selector opens the effect picker under it instead of the plain drop-down list.
        selector.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(selector).Properties.IsLeftButtonPressed) e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        selector.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            e.Handled = true;
            OpenPicker(module, selector);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        selector.PropertyChanged += (_, e) =>
        {
            if (e.Property != ComboBox.IsDropDownOpenProperty || !selector.IsDropDownOpen) return;
            // Any other way the list opened: close it once the combo is done opening (closing it inside this event
            // ping-pongs with the template binding) and show the picker instead.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                selector.IsDropDownOpen = false;
                if (selector.GetVisualRoot() is not null) OpenPicker(module, selector);
            });
        };
        // The keys that open a combo (Space, Enter, F4, Alt+Up/Down) open the picker directly.
        selector.AddHandler(KeyDownEvent, (_, e) =>
        {
            bool open = e.Key is Key.Space or Key.Enter or Key.F4 || e.Key is Key.Down or Key.Up && e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            if (!open) return;
            e.Handled = true;
            OpenPicker(module, selector);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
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
        // studio-effect-artwork S6: the selected model's picture has a tile of its own at the left of the knob cards (drawn whole, Uniform);
        // nothing is drawn over it and it is not drawn over anything. A model without a picture keeps the plain inspector.
        InspectorArtTile = ArtworkPanelLayer.Create(EffectArtwork.Shared, algorithm, inspector.Bounds.Width, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        content.Children.Add(header);

        // Parameters (.pwrap / .params): one row, one card per knob, switch or menu (name, big value, range), then the hint.
        // LayoutInspector sizes the cards and the knobs from the inspector's height and width.
        var cards = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        cardsRow = cards;
        cardParts.Clear();
        parameterControls.Clear();
        FirstKnob = null;
        // EQ blocks (odd/tasks/eq-view.md S1): the response graph with faders or nodes instead of the knob cards.
        if (EqView.Handles(algorithm, module))
        {
            BuildEqBody(content, module, effect, algorithm!, category, change);
            BuildSceneStrip(content, module, effect);
            return;
        }
        foreach (var parameter in algorithm?.Parameters ?? [])
        {
            var slot = parameter.Slot;
            var value = effect.Parameters[slot];
            string? sceneValue = change?.Params.GetValueOrDefault(parameter.Name);
            bool changed = sceneValue is not null;
            string? sceneMeta = changed ? string.Format(MacText.T("en {0}: {1}"), previewScene, sceneValue) : null;
            var name = new TextBlock { Text = parameter.Name, FontSize = 11.5, LineHeight = 14, Foreground = UiTheme.Text2, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var shownValue = new TextBlock { FontSize = 16, LineHeight = 19, FontWeight = FontWeight.Bold, FontFeatures = InspectorKit.Tabular, Foreground = changed ? UiTheme.Accent : UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var meta = new TextBlock { FontSize = 10, LineHeight = 12, Foreground = changed ? UiTheme.Text2 : UiTheme.Text3, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            // .pc: the knob (or the switch), 4 px, then .pt = name / value / range with no gap between the lines.
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, shownValue, meta } };
            var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

            if (parameter.Kind == "Switch")
            {
                bool on = value > 0;
                var visual = new PillSwitch { IsChecked = on, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                shownValue.Text = on ? "ON" : "OFF";
                meta.Text = sceneMeta ?? MacText.T("interruptor");
                stack.Children.Add(visual);
                stack.Children.Add(text);
                var card = InspectorKit.Flat(new Button
                {
                    Tag = $"parameter-{slot}", Content = stack, MinHeight = 0, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                }, CardSurface(changed), changed ? UiTheme.Accent : UiTheme.Line, UiTheme.Text, UiTheme.Surface2);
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
                cardParts.Add(new CardParts(card, stack, visual, text, name, shownValue, meta));
                continue;
            }

            Control shape;
            if (parameter.Kind == "Combox" && parameter.Menus.Count > 0)
            {
                var menu = new ComboBox
                {
                    Tag = $"parameter-{slot}", ItemsSource = parameter.Menus, SelectedItem = parameter.Menus.FirstOrDefault(item => item.Value == value),
                    MaxWidth = 84, Height = 32, MinHeight = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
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
                meta.Text = sceneMeta ?? MacText.T("menú");
                shape = menu;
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
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ArcBrush = changed ? UiTheme.Accent : category,
                };
                // Artboard .btk: a tick outside the arc where the shown scene puts this knob.
                if (sceneValue is not null && double.TryParse(sceneValue, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sceneNumber))
                    knob.MarkValue = Math.Clamp(sceneNumber, minimum, maximum);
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
                meta.Text = sceneMeta ?? string.Format(MacText.T("{0} a {1}"), parameter.EditText(minimum), parameter.EditText(maximum));
                shape = knob;
            }
            stack.Children.Add(shape);
            stack.Children.Add(text);
            var box = new Border
            {
                Child = stack, CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1), BorderBrush = changed ? UiTheme.Accent : UiTheme.Line, Background = CardSurface(changed),
            };
            box.Classes.Add("param-card");
            if (changed) box.Classes.Add("chg");
            cards.Children.Add(box);
            cardParts.Add(new CardParts(box, stack, shape, text, name, shownValue, meta));
        }
        // .pwrap: the row (it scrolls sideways when the cards cannot shrink more) and, 7 px under it, the hint.
        var parameters = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8) };
        parameters.Children.Add(new ScrollViewer { Content = cards, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        hint = new TextBlock
        {
            Name = "InspectorHint", Text = MacText.T("Perillas: arrastra arriba o abajo, o usa las flechas · doble clic: valor inicial · interruptores: clic"),
            FontSize = 11, LineHeight = 14, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        parameters.Children.Add(hint);
        content.Children.Add(WithArtTile(parameters));
        BuildSceneStrip(content, module, effect);
    }

    /// <summary>A knob card's surface: the artboard's opaque colour (nothing sits under the cards any more).</summary>
    static IBrush CardSurface(bool changed) => changed ? InspectorKit.ChangedCard : UiTheme.Surface1;

    /// <summary>The middle row of the inspector: the picture tile (when there is one) at the left of <paramref name="body"/>, which takes the rest of the width.</summary>
    Control WithArtTile(Control body)
    {
        if (InspectorArtTile is not { } tile)
        {
            Grid.SetRow(body, 1);
            return body;
        }
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Grid.SetColumn(body, 1);
        row.Children.Add(tile);
        row.Children.Add(body);
        Grid.SetRow(row, 1);
        return row;
    }

    void BuildEqBody(Grid content, byte module, Effect effect, AlgorithmInfo algorithm, IBrush category, SceneBlockChange? change)
    {
        var view = new EqView(algorithm, effect, category, (slot, value) => setParameter(module, slot, value), slot => resetParameter(module, slot),
            change?.Params.Keys.ToHashSet());
        foreach (var (slot, control) in view.Controls) parameterControls[slot] = control;
        FirstKnob = view.Controls.Values.OfType<RotaryKnob>().FirstOrDefault();
        cardsRow = new StackPanel();
        hint = new TextBlock
        {
            Name = "InspectorHint",
            Text = MacText.T(view.Parametric
                ? "Nodos: arrastra para frecuencia y ganancia · rueda o campo: Q · flechas, ⇧ para más · doble clic o Inicio: valor inicial"
                : "Bandas: arrastra el punto o el fader · flechas, ⇧ para más · doble clic o Inicio: valor inicial"),
            FontSize = 11, LineHeight = 14, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var body = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 7, Margin = new Thickness(0, 8) };
        body.Children.Add(view);
        Grid.SetRow(hint, 1);
        body.Children.Add(hint);
        content.Children.Add(WithArtTile(body));
    }

    void BuildSceneStrip(Grid content, byte module, Effect effect)
    {
        // This block in every scene (.inscn): caption, one 32 px pill per scene (BASE + stored scenes), 5 px apart, never wrapped; a click previews it.
        var strip = new StackPanel { Name = "SceneStrip", Orientation = Orientation.Horizontal, Spacing = 5, Height = 32, VerticalAlignment = VerticalAlignment.Bottom };
        var caption = InspectorKit.Caption(MacText.T("EN CADA ESCENA"));
        caption.Margin = new Thickness(0, 0, 3, 0);
        strip.Children.Add(caption);
        strip.Children.Add(ScenePill("BASE", null, effect.Enabled, null, module));
        foreach (var scene in Scenes?.Scenes ?? [])
            strip.Children.Add(ScenePill(scene.Id, scene.Id, effect.Enabled, scene.Changes.GetValueOrDefault(module), module));
        if (Scenes is null)
            strip.Children.Add(new TextBlock { Text = MacText.T("Este preset no tiene escenas guardadas en el editor."), FontSize = 11, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        else if (EmptyLetters() is { } empty)
            strip.Children.Add(new TextBlock
            {
                Text = empty.Last is null ? string.Format(MacText.T("{0} vacía"), empty.First) : string.Format(MacText.T("{0} a {1} vacías"), empty.First, empty.Last),
                FontSize = 11, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0),
            });
        Grid.SetRow(strip, 2);
        content.Children.Add(strip);

        // .insp: 10 px above and below, --pad at the sides; header on top, strip at the bottom, cards centred in between.
        // Nothing scrolls vertically: LayoutInspector picks the layout that fits the height the splitter leaves.
        var frame = new Border { Name = "InspectorBox", Padding = new Thickness(Pad, 10), Child = content };
        frame.SizeChanged += (_, e) => LayoutInspector(e.NewSize);
        inspector.Content = frame;
        LayoutInspector(inspector.Bounds.Size);
    }

    sealed record CardParts(Control Card, StackPanel Stack, Control Shape, StackPanel Text, TextBlock Name, TextBlock Value, TextBlock Meta);
    readonly List<CardParts> cardParts = [];
    StackPanel? cardsRow;
    TextBlock? hint;

    /// <summary>
    /// Artboard container queries on the inspector's content height (its height minus the 20 px of padding):
    /// under 208 one row of 62 px cells with a 52 px knob beside the text; 208-329 column cards with a knob of
    /// height - 156 (52 to 88); from 330 the 96 px knob and the hint. The cards share the row's width
    /// (76 to 200 px each); an unknown size (not laid out yet) gets the tall layout.
    /// </summary>
    void LayoutInspector(Size size)
    {
        if (cardsRow is null || hint is null) return;
        double inner = size.Height - 20;
        int mode = size.Height <= 0 || inner >= 330 ? 2 : inner >= 208 ? 1 : 0;
        bool column = mode != 0;
        double knob = mode switch { 0 => 52, 1 => Math.Clamp(Math.Floor(inner - 156), 52, 88), _ => 96 };
        double gap = column ? 8 : 6;
        int count = cardParts.Count;
        // the picture tile (and the gap after it) takes its width off the row the cards share, but never so much that the cards (or the EQ graph)
        // drop under their comfortable width: a narrow inspector shrinks the tile, and under 110 px it is hidden
        double tile = 0;
        if (InspectorArtTile is { } art)
        {
            double wanted = ArtworkPanelLayer.WidthFor(size.Width);
            double reserved = count > 0 ? count * ArtworkPanelLayer.CardRoom + gap * (count - 1) : ArtworkPanelLayer.GraphRoom;
            double room = size.Width > 0 ? size.Width - 2 * Pad - 1 - reserved - ArtworkPanelLayer.Gap : wanted;
            art.Width = Math.Min(wanted, Math.Max(room, 0));
            art.MaxHeight = art.Width * ArtworkPanelLayer.MaxHeightPerWidth;
            art.IsVisible = art.Width >= ArtworkPanelLayer.HideBelow;
            if (art.IsVisible) tile = art.Width + ArtworkPanelLayer.Gap;
        }
        double share = size.Width > 0 && count > 0 ? (size.Width - 2 * Pad - tile - gap * (count - 1) - 1) / count : mode == 1 ? 104 : 116;
        cardsRow.Spacing = gap;
        hint.IsVisible = mode == 2;
        var side = column ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        foreach (var card in cardParts)
        {
            bool button = card.Card is Button;
            var padding = column ? new Thickness(6, 8, 6, 7) : new Thickness(button ? 9 : 5, 0, 9, 0);
            if (card.Card is Button b) { b.Padding = padding; b.HorizontalContentAlignment = side; }
            else if (card.Card is Border border) border.Padding = padding;
            card.Card.Width = column ? Math.Clamp(share, 76, 200) : double.NaN;
            card.Card.MinWidth = column ? 0 : Math.Clamp(share, 0, 196);
            card.Card.MaxWidth = column ? double.PositiveInfinity : 196;
            card.Card.Height = column ? double.NaN : 62;
            card.Stack.Orientation = column ? Orientation.Vertical : Orientation.Horizontal;
            card.Stack.Spacing = column ? 4 : 7;
            card.Stack.HorizontalAlignment = side;
            card.Text.HorizontalAlignment = side;
            foreach (var line in new[] { card.Name, card.Value, card.Meta }) line.HorizontalAlignment = side;
            (card.Name.FontSize, card.Name.LineHeight) = column ? (11.5, 14) : (11, 13);
            (card.Value.FontSize, card.Value.LineHeight) = column ? (16, 19) : (15, 18);
            switch (card.Shape)
            {
                case RotaryKnob k: k.Width = k.Height = knob; break;
                // The switch and the menu take the knob's height, so name, value and range line up across cards.
                case PillSwitch s: s.Margin = column ? new Thickness(0, (knob - 20) / 2) : default; break;
                case ComboBox m: m.Margin = column ? new Thickness(0, (knob - 32) / 2) : default; break;
            }
        }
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
            Name = $"ScenePill-{id}", Content = text, Height = 32, MinHeight = 32, Padding = new Thickness(11, 0), CornerRadius = new CornerRadius(16),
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
        sceneGrid = null;
        footnote = null;
        sceneHeads.Clear();
        sceneRowButtons.Clear();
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
        TabItem Tab(string header, Control body, bool first)
        {
            var tab = new TabItem
            {
                Header = header, Content = PanelBody(body), FontSize = 11.5, FontWeight = FontWeight.SemiBold, MinHeight = 32, Height = 32, Padding = new Thickness(6, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, BorderBrush = UiTheme.Line2,
                BorderThickness = first ? new Thickness(1, 1, 0, 1) : new Thickness(1), CornerRadius = first ? new CornerRadius(8, 0, 0, 8) : new CornerRadius(0, 8, 8, 0),
            };
            // Artboard .tabs [aria-selected]: 700 and a 2 px line along the whole bottom edge, inside the rounded box
            // (the stock selection pipe is inset and floats above the edge).
            var underline = new Border { Name = "TabUnderline", Height = 2, Background = UiTheme.Text, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-6, 0), IsHitTestVisible = false };
            void Paint()
            {
                underline.IsVisible = tab.IsSelected;
                tab.FontWeight = tab.IsSelected ? FontWeight.Bold : FontWeight.SemiBold;
            }
            tab.TemplateApplied += (_, e) =>
            {
                if (e.NameScope.Find<Control>("PART_SelectedPipe") is { } pipe) pipe.IsVisible = false;
                if (e.NameScope.Find<Border>("PART_LayoutRoot") is not { Child: Panel panel } root) return;
                root.ClipToBounds = true;
                panel.Children.Add(underline);
                Paint();
            };
            tab.PropertyChanged += (_, e) => { if (e.Property == TabItem.IsSelectedProperty) Paint(); };
            return tab;
        }
        tabs.Items.Add(Tab(MacText.T("Cambios por escena"), SceneTableView(), first: true));
        tabs.Items.Add(Tab($"{MacText.T("Enrutamiento")} · {MacText.T(routing.Dual ? "doble" : "serie")}", RoutingView(routing), first: false));
        tabs.SelectedIndex = Math.Clamp(sideTab, 0, 1);
        tabs.SelectionChanged += (_, _) => sideTab = Math.Max(0, tabs.SelectedIndex);
        var box = new Border { Name = "SideBox", Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(10, 10, 10, 8), Child = tabs };
        box.SizeChanged += (_, e) => LayoutSide(e.NewSize.Height);
        sidePanel.Content = box;
        LayoutSide(sidePanel.Bounds.Height);
    }

    Grid? sceneGrid;
    TextBlock? footnote;
    readonly List<Button> sceneHeads = [], sceneRowButtons = [];

    /// <summary>
    /// Artboard .panel --row-h: clamp(24, (side content height - 58) / (rows + 1), 33), the head chips 6 px less;
    /// the footnote only when the side panel is at least 372 px tall. An unknown height gets the roomy values.
    /// </summary>
    void LayoutSide(double height)
    {
        if (sceneGrid is null) return;
        int rows = sceneGrid.RowDefinitions.Count - 1;
        double row = height <= 0 ? 33 : Math.Clamp(Math.Floor((height - 18 - 58) / (rows + 1)), 24, 33);
        foreach (var definition in sceneGrid.RowDefinitions) definition.Height = new GridLength(row, GridUnitType.Pixel);
        foreach (var head in sceneHeads) head.Height = head.MinHeight = row - 6;
        foreach (var pick in sceneRowButtons) pick.Height = row - 1;
        if (footnote is not null) footnote.IsVisible = height <= 0 || height >= 372;
    }

    // The panel under the tabs (.panel): rounded, darkest surface, scrolls.
    Control PanelBody(Control body) => new Border
    {
        Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(compact ? 8 : 10, 3, compact ? 8 : 10, 6), CornerRadius = new CornerRadius(10), BorderBrush = UiTheme.Line,
        BorderThickness = new Thickness(1), Background = UiTheme.Bg, Child = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
    };

    // Scene table: header chips BASE / A-D (click previews), 32 px rows "CAT · parameter", changed values amber, the shown scene's column lit.
    Control SceneTableView()
    {
        if (Scenes is null)
            return new TextBlock { Text = MacText.T("Este preset no tiene escenas guardadas en el editor."), FontSize = 12, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8) };
        var columns = new List<string?> { null };
        columns.AddRange(Scenes.Scenes.Select(s => s.Id));
        // BASE needs a wider column than the scene letters so its head chip is never cut (review P7: 50 / 34 compact).
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*" + string.Concat(columns.Select(c => c is null ? ",50" : compact ? ",34" : ",37"))) };
        sceneGrid = grid;
        const double RowHeight = 33; // LayoutSide follows the panel height
        double font = compact ? 11.5 : 12;
        void Put(Control cell, int row, int column, int span = 1)
        {
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            Grid.SetColumnSpan(cell, span);
            grid.Children.Add(cell);
        }
        grid.RowDefinitions.Add(new RowDefinition(RowHeight, GridUnitType.Pixel));
        Put(new TextBlock { Text = MacText.T("Bloque"), FontSize = 11, FontWeight = FontWeight.Medium, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) }, 0, 0);
        for (int i = 0; i < columns.Count; i++)
        {
            string? scene = columns[i];
            bool on = previewScene == scene;
            var chip = InspectorKit.Flat(new Button
            {
                Name = $"SceneHead-{scene ?? "BASE"}", Content = scene ?? "BASE", MinWidth = compact ? 26 : 30, Height = RowHeight - 6, MinHeight = RowHeight - 6, Padding = new Thickness(compact ? 3 : 5, 0), CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1), FontSize = 11, FontWeight = FontWeight.ExtraBold, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            }, on ? UiTheme.Accent : UiTheme.Surface2, on ? UiTheme.Accent : UiTheme.Line2, on ? UiTheme.AccentInk : UiTheme.Text, on ? UiTheme.Accent : UiTheme.Surface3);
            if (on) chip.Classes.Add("on");
            chip.Click += (_, _) => PickScene(scene);
            sceneHeads.Add(chip);
            Put(chip, 0, i + 1);
        }
        int r = 1;
        foreach (var row in Scenes.Rows)
        {
            grid.RowDefinitions.Add(new RowDefinition(RowHeight, GridUnitType.Pixel));
            Put(new Border { BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0), IsHitTestVisible = false }, r, 0, columns.Count + 1);
            int dot = row.Label.IndexOf(" · ", StringComparison.Ordinal);
            var label = new TextBlock { FontSize = font, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            label.Inlines!.Add(new Avalonia.Controls.Documents.Run(dot < 0 ? row.Label : row.Label[..dot]) { FontWeight = FontWeight.Bold, Foreground = UiTheme.Text });
            if (dot >= 0) label.Inlines.Add(new Avalonia.Controls.Documents.Run(row.Label[dot..]));
            var pick = InspectorKit.Flat(new Button
            {
                Name = $"SceneRow-{row.Label}", Content = label, Height = RowHeight - 1, MinHeight = 0, Padding = new Thickness(4, 0), BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom, VerticalContentAlignment = VerticalAlignment.Center,
            }, Brushes.Transparent, Brushes.Transparent, UiTheme.Text2, InspectorKit.Hover);
            byte module = row.Module;
            pick.Click += (_, _) => select(module);
            sceneRowButtons.Add(pick);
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
                        Text = value, FontSize = font, FontFeatures = InspectorKit.Tabular, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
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
        footnote = new TextBlock { Name = "SceneFootnote", Text = note, FontSize = 11, LineHeight = 14, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        body.Children.Add(footnote);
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
