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
        RowDefinitions = new RowDefinitions("Auto,*");
        flowHost.Margin = new Thickness(0, 0, 0, 10);
        Children.Add(flowHost);
        var lower = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,360") };
        lower.Children.Add(inspector);
        Grid.SetColumn(sidePanel, 2);
        lower.Children.Add(sidePanel);
        var lowerBorder = new Border { BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 0), Child = lower };
        Grid.SetRow(lowerBorder, 1);
        Children.Add(lowerBorder);
        Refresh(selectedModule);
    }

    internal int ChainBlockCount => flow?.Tiles.Count ?? 0;
    internal SignalFlowView? Flow => flow;
    internal RotaryKnob? FirstKnob { get; private set; }
    internal ComboBox? ModelSelector { get; private set; }
    internal byte SelectedModule { get; private set; }
    internal SceneSet? Scenes { get; }
    /// <summary>Raised each time the flow is rebuilt, so the window can attach the USB level meter.</summary>
    internal static event Action<SignalFlowView>? FlowCreated;
    internal IReadOnlyList<SceneRow> SceneTable => Scenes?.Rows ?? [];
    internal Control? ParameterControlForTest(int slot) => parameterControls.GetValueOrDefault(slot);
    internal void RequestMove(byte module, int target) => moveBlock(module, target);

    /// <summary>Shows a scene on the chain (amber marks on the blocks it changes); null returns to BASE.</summary>
    internal void PreviewScene(string? id)
    {
        previewScene = id;
        flow?.MarkSceneChanges(id is null || Scenes is null ? new HashSet<byte>() : Scenes.ModulesChangedBy(id));
        BuildInspector(SelectedModule);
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

    static TextBlock Caption(string text) => new() { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3 };

    void BuildInspector(byte module)
    {
        var effect = document.GetEffect(module);
        var algorithm = catalog.Find(module, effect.Code);
        var content = new StackPanel { Spacing = 10, Margin = new Thickness(4, 0, 0, 0) };

        // Header: block position, model name, power switch.
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var names = new StackPanel { Spacing = 1 };
        names.Children.Add(new TextBlock { Text = $"{MacText.T("Bloque")} {module + 1:00} · {PresetDocument.Modules[module]}", FontSize = 11, Foreground = UiTheme.Text3 });
        names.Children.Add(new TextBlock { Text = algorithm?.Name ?? UiText.T("Algoritmo desconocido"), FontSize = 20, FontWeight = FontWeight.SemiBold });
        header.Children.Add(names);
        ModelSelector = new ComboBox { ItemsSource = catalog.ForModule(module), SelectedItem = catalog.ForModule(module).FirstOrDefault(a => a.Code == effect.Code), MinWidth = 220, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        ModelSelector.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<AlgorithmInfo>((a, _) => new TextBlock { Text = a?.Name });
        Avalonia.Automation.AutomationProperties.SetName(ModelSelector, MacText.T("Modelo"));
        var selector = ModelSelector;
        selector.SelectionChanged += (_, _) =>
        {
            if (selector.SelectedItem is AlgorithmInfo choice && choice.Code != document.GetEffect(module).Code)
                setModel?.Invoke(module, choice);
        };
        Grid.SetColumn(ModelSelector, 1);
        header.Children.Add(ModelSelector);
        var power = new ToggleSwitch { IsChecked = effect.Enabled, OnContent = MacText.T("Encendido"), OffContent = MacText.T("Apagado"), VerticalAlignment = VerticalAlignment.Center };
        power.IsCheckedChanged += (_, _) => setBypass(module, power.IsChecked == true);
        Grid.SetColumn(power, 2);
        header.Children.Add(power);
        content.Children.Add(header);

        // Parameters: one compact row (knob 56 px, toggles, menus).
        content.Children.Add(Caption(MacText.T("PARÁMETROS")));
        var parameters = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left, ItemWidth = 92 };
        parameterControls.Clear();
        FirstKnob = null;
        foreach (var parameter in algorithm?.Parameters ?? [])
        {
            var slot = parameter.Slot;
            var value = effect.Parameters[slot];
            var stack = new StackPanel { Spacing = 3, Margin = new Thickness(0, 0, 8, 8) };
            if (parameter.Kind == "Switch")
            {
                var toggle = new CheckBox { Tag = $"parameter-{slot}", Content = parameter.Name, IsChecked = value > 0, HorizontalAlignment = HorizontalAlignment.Center };
                toggle.IsCheckedChanged += (_, _) => setParameter(module, slot, toggle.IsChecked == true ? 1 : 0);
                parameterControls[slot] = toggle;
                stack.Children.Add(toggle);
                parameters.Children.Add(stack);
                continue;
            }
            stack.Children.Add(new TextBlock { Text = parameter.Name, FontSize = 11, Foreground = UiTheme.Text2, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            if (parameter.Kind == "Combox" && parameter.Menus.Count > 0)
            {
                var menu = new ComboBox { Tag = $"parameter-{slot}", ItemsSource = parameter.Menus, SelectedItem = parameter.Menus.FirstOrDefault(item => item.Value == value), HorizontalAlignment = HorizontalAlignment.Stretch };
                menu.SelectionChanged += (_, _) => { if (menu.SelectedItem is ParameterMenu choice) setParameter(module, slot, choice.Value); };
                parameterControls[slot] = menu;
                stack.Children.Add(menu);
                parameters.Children.Add(stack);
                continue;
            }
            var (minimum, maximum) = parameter.Bounds(effect);
            // Unknown/non-finite inputs stay preserved in the document; invalid knobs are not rendered.
            if (!float.IsFinite(value) || !float.IsFinite(minimum) || !float.IsFinite(maximum) || maximum <= minimum)
                continue;
            var knob = new RotaryKnob
            {
                Tag = $"parameter-{slot}", Minimum = minimum, Maximum = maximum, Value = Math.Clamp(value, minimum, maximum),
                TickFrequency = Math.Max(parameter.Number("step", 1), .0001f), PeqWord = parameter.IsPeq ? slot : null,
                Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center
            };
            Avalonia.Automation.AutomationProperties.SetName(knob, parameter.Name);
            var valueText = new TextBlock { Text = parameter.EditText((float)knob.Value), HorizontalAlignment = HorizontalAlignment.Center, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text };
            knob.ValueChanged += (_, change) =>
            {
                valueText.Text = parameter.EditText((float)change.NewValue);
                setParameter(module, slot, (float)change.NewValue);
            };
            knob.DoubleTapped += (_, _) => resetParameter(module, slot);
            FirstKnob ??= knob;
            parameterControls[slot] = knob;
            stack.Children.Add(knob);
            stack.Children.Add(valueText);
            parameters.Children.Add(stack);
        }
        content.Children.Add(parameters);
        content.Children.Add(new TextBlock { Text = MacText.T("Arrastra verticalmente un control o usa la rueda. Doble clic restaura el valor predeterminado."), FontSize = 11, Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap });

        // This block in every scene: a strip of pills (BASE + scenes); a click previews the scene on the chain.
        content.Children.Add(Caption(MacText.T("EN CADA ESCENA")));
        var strip = new WrapPanel();
        strip.Children.Add(ScenePill("BASE", MacText.T("preset guardado"), null));
        foreach (var scene in Scenes?.Scenes ?? [])
        {
            string detail = scene.Changes.TryGetValue(module, out var change)
                ? string.Join(" · ", new[] { change.On is bool on ? (on ? "ON" : "OFF") : null }.Concat(change.Params.Select(p => $"{p.Key} {p.Value}")).Where(x => x is not null))
                : MacText.T("igual que BASE");
            strip.Children.Add(ScenePill(scene.Id, detail, scene.Id));
        }
        if (Scenes is null)
            strip.Children.Add(new TextBlock { Text = MacText.T("Este preset no tiene escenas guardadas en el editor."), FontSize = 12, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) });
        content.Children.Add(strip);
        inspector.Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    Button ScenePill(string id, string detail, string? scene)
    {
        bool active = previewScene == scene;
        bool changes = scene is not null && Scenes?.ModulesChangedBy(scene).Contains(SelectedModule) == true;
        var text = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        text.Children.Add(new TextBlock { Text = id, FontWeight = FontWeight.Bold });
        text.Children.Add(new TextBlock { Text = detail, Foreground = changes ? UiTheme.Accent : UiTheme.Text2 });
        var pill = new Button
        {
            Content = text, Padding = new Thickness(10, 4), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(14),
            Background = active ? UiTheme.AccentBg : UiTheme.Surface2, BorderBrush = active || changes ? UiTheme.Accent : UiTheme.Line2, BorderThickness = new Thickness(1),
        };
        Avalonia.Automation.AutomationProperties.SetName(pill, $"{id}: {detail}");
        pill.Click += (_, _) => PreviewScene(scene);
        return pill;
    }

    void BuildSidePanel()
    {
        var tabs = new TabControl { Name = "SidePanel", Padding = new Thickness(0) };
        // Fluent's tab headers are 28 px display text; the side panel uses compact 13 px tabs.
        tabs.Resources["TabItemHeaderFontSize"] = 13.0;
        tabs.Resources["TabItemMinHeight"] = 32.0;
        TabItem Tab(string header, Control body) => new() { Header = header, Content = body, FontSize = 13, Padding = new Thickness(10, 4), MinHeight = 32 };
        tabs.Items.Add(Tab(MacText.T("Cambios por escena"), new ScrollViewer { Content = SceneTableView() }));
        tabs.Items.Add(Tab(MacText.T("Enrutamiento"), RoutingView()));
        sidePanel.Content = new Border { Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1), CornerRadius = UiTheme.Radius, Padding = new Thickness(10, 4), Child = tabs };
    }

    Control SceneTableView()
    {
        if (Scenes is null)
            return new TextBlock { Text = MacText.T("Este preset no tiene escenas guardadas en el editor."), Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8) };
        var ids = Scenes.Scenes.Select(s => s.Id).ToList();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*," + string.Join(",", Enumerable.Repeat("44", ids.Count + 1))), Margin = new Thickness(0, 6) };
        void Cell(int row, int column, string text, IBrush brush, bool bold = false, bool right = true)
        {
            var cell = new TextBlock { Text = text, Foreground = brush, FontSize = 12, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, TextAlignment = right ? TextAlignment.Right : TextAlignment.Left, Margin = new Thickness(0, 3) };
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Cell(0, 0, MacText.T("Bloque · parámetro"), UiTheme.Text3, right: false);
        Cell(0, 1, "BASE", UiTheme.Accent, bold: true);
        for (int i = 0; i < ids.Count; i++) Cell(0, i + 2, ids[i], previewScene == ids[i] ? UiTheme.Accent : UiTheme.Text2, bold: true);
        int r = 1;
        foreach (var row in Scenes.Rows)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Cell(r, 0, row.Label, UiTheme.Text, right: false);
            Cell(r, 1, row.Base, UiTheme.Text2);
            for (int i = 0; i < ids.Count; i++)
            {
                string value = row.Values.GetValueOrDefault(ids[i], row.Base);
                Cell(r, i + 2, value, value != row.Base ? UiTheme.Accent : UiTheme.Text3, bold: value != row.Base);
            }
            r++;
        }
        return grid;
    }

    Control RoutingView()
    {
        var routing = FlowRouting.From(document);
        var list = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8) };
        void Line(string label, string value)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(new TextBlock { Text = label, Foreground = UiTheme.Text2 });
            var v = new TextBlock { Text = value, FontWeight = FontWeight.SemiBold };
            Grid.SetColumn(v, 1);
            row.Children.Add(v);
            list.Children.Add(row);
        }
        Line(MacText.T("Cadena"), routing.Dual ? MacText.T("Cadena doble") : MacText.T("Cadena en serie"));
        if (routing.Dual)
        {
            Line("BLEND A/B", $"{routing.Blend:0}");
            Line("ALIGN", $"{routing.Align}");
            Line(MacText.T("Fase B"), MacText.T(routing.InvertB ? "invertida" : "normal"));
        }
        Line(MacText.T("Loop de efectos"), routing.Loop is { } loop ? MacText.T(loop.Parallel ? "paralelo" : "serie") : MacText.T("sin usar en este preset"));
        list.Children.Add(new TextBlock { Text = MacText.T("Con la cadena doble la señal se divide en dos ramas que suenan a la vez y se mezclan con BLEND, ALIGN y fase B."), FontSize = 11, Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        return list;
    }
}
