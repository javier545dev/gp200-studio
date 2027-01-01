// Ported from Editor/Source/UI/WorkspaceControls.cs @ b7c6615
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Gp200.Replica;

/// <summary>
/// The measures of one block tile (artboard 04 .tile) at the current zoom and size set. <see cref="Thru"/> is the port
/// line: the y, from the top of the tile, where the cable, the port stubs and the dashed bypass line are centred.
/// </summary>
internal readonly record struct TileMetrics(double Width, double Height, double Thru, double NameSize, double NameLine, double TopPad, double SidePad, double StatusBottom, double Type, bool Low, bool Number = true)
{
    /// <summary>Serial chain, roomy, 100 %.</summary>
    internal static readonly TileMetrics Default = new(ChainBlock.TileWidth, ChainBlock.TileHeight, ChainBlock.ThruY, 15, 18, 13, 8, 11, 1, false);
}

internal sealed class ChainBlock : Button
{
    Point? dragStart;
    bool dragging;
    bool pointerClick;
    bool enabled;

    // Artboard 04 serial tile at 100 %: 128 px tall, the cable (port line) at 87 px; the flow sets its stage width (112, 100 in dual).
    internal const double TileWidth = 92;
    internal const double TileHeight = 128;
    internal const double ThruY = 87;
    internal const double StubWidth = 5, StubHeight = 8;
    static readonly IBrush OnTop = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#212C3A"), 0), new GradientStop(Color.Parse("#18212C"), 1) },
    };
    static readonly IBrush SelectedTop = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#2A384A"), 0), new GradientStop(Color.Parse("#1F2A38"), 1) },
    };
    static readonly IBrush OffFill = new SolidColorBrush(Color.FromArgb(0x8C, 0x16, 0x1E, 0x28));
    readonly Border card;
    readonly ArtworkImage? artwork;
    readonly Border ring;
    readonly Border strip;
    readonly Border led;
    readonly Border badge;
    readonly TextBlock badgeText;
    readonly TextBlock slot;
    readonly TextBlock name;
    readonly TextBlock state;
    readonly StackPanel head;
    readonly Border stateArea;
    readonly Avalonia.Controls.Shapes.Rectangle dashedEdge;
    readonly Avalonia.Controls.Shapes.Line thru;
    readonly Border[] stubs;
    readonly IBrush category;
    readonly bool selected;
    bool sceneChanged;
    string? sceneName;

    internal ChainBlock(byte module, string label, bool selected, bool enabled, AlgorithmInfo? model = null)
    {
        Module = module;
        this.selected = selected;
        this.enabled = enabled;
        Tag = $"chain-module-{module}";
        Avalonia.Automation.AutomationProperties.SetName(this, $"{PresetDocument.Modules[module]} {label}");
        category = UiTheme.Category[Math.Min(module, (byte)(UiTheme.Category.Length - 1))];
        Caption = $"{module + 1:00} {PresetDocument.Modules[module]}";

        // Rows: the caption and name, the picture's own area, the ON/OFF row (studio-effect-artwork S6). Without a picture the middle row is just empty.
        var body = new Grid { ClipToBounds = true, RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        artwork = ArtworkImage.Create(EffectArtwork.Shared, model, new Size(TileWidth - 18, 58), 2, "TileArt");
        if (artwork is not null)
        {
            Grid.SetRow(artwork, 1);
            body.Children.Add(artwork);
        }
        strip = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Top, Background = category, CornerRadius = new CornerRadius(8, 8, 0, 0) };
        body.Children.Add(strip);
        slot = new TextBlock { LetterSpacing = 0.6, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.NoWrap };
        // One line at every zoom (main-fidelity L8): a long model name ends in an ellipsis, the tile's tooltip has it whole.
        name = new TextBlock { Text = label.Replace('-', '\u2011'), FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.NoWrap, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(this, label);
        head = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        head.Children.Add(slot);
        head.Children.Add(name);
        body.Children.Add(head);

        // LED + ON/OFF (the block's effect.Enabled); clicking it switches the block on or off, as the old check box did.
        led = new Border { Name = "TileLed", Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), VerticalAlignment = VerticalAlignment.Center };
        state = new TextBlock { FontWeight = FontWeight.Bold, LetterSpacing = 0.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
        var stateRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Height = 12 };
        stateRow.Children.Add(led);
        stateRow.Children.Add(state);
        stateArea = new Border
        {
            Name = "TileState", Child = stateRow, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
        };
        Grid.SetRow(stateArea, 2);
        Avalonia.Automation.AutomationProperties.SetName(stateArea, "Bypass");
        ToolTip.SetTip(stateArea, MacText.T("Encender o apagar el bloque"));
        stateArea.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(stateArea).Properties.IsLeftButtonPressed) return;
            ToggleBypass();
            e.Handled = true;
        };
        body.Children.Add(stateArea);

        // Artboard .bdg: the scene that changes this block, top right.
        badgeText = new TextBlock { FontSize = 9.5, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.AccentInk, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        badge = new Border
        {
            Name = "TileBadge", Child = badgeText, MinWidth = 15, Height = 15, Padding = new Thickness(3, 0), CornerRadius = new CornerRadius(8), Background = UiTheme.Accent,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, IsVisible = false,
        };
        body.Children.Add(badge);

        // The tile is the box; its border is 1 px inside it, so the port line is measured from the top of the box.
        card = new Border { Child = body, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1) };
        // Avalonia borders cannot be dashed: an off block draws its dashed edge with a rectangle instead.
        dashedEdge = new Avalonia.Controls.Shapes.Rectangle { RadiusX = 9, RadiusY = 9, StrokeThickness = 1, StrokeDashArray = [3, 2], IsHitTestVisible = false };
        // Selected (artboard: box-shadow 0 0 0 2px tx): a real 2 px ring outside the box, so nothing clips it.
        ring = new Border { Name = "TileRing", Margin = new Thickness(-2), CornerRadius = new CornerRadius(11), BorderBrush = UiTheme.Text, BorderThickness = new Thickness(2), IsHitTestVisible = false, IsVisible = selected };

        // The signal passes through the tile on the port line: cable-coloured port stubs when on, a dashed line from
        // edge to edge when off. They live in box coordinates, over the card, so they meet the cables exactly.
        thru = new Avalonia.Controls.Shapes.Line { Stroke = UiTheme.Text3, StrokeThickness = 2, StrokeDashArray = [1.5, 1.5] };
        stubs =
        [
            new Border { Name = "TilePort", Width = StubWidth, Height = StubHeight, Background = UiTheme.Cable, CornerRadius = new CornerRadius(0, 2, 2, 0) },
            new Border { Name = "TilePort", Width = StubWidth, Height = StubHeight, Background = UiTheme.Cable, CornerRadius = new CornerRadius(2, 0, 0, 2) },
        ];
        var ports = new Canvas { IsHitTestVisible = false, Children = { thru, stubs[0], stubs[1] } };

        Content = new Grid { Children = { ring, card, dashedEdge, ports } };
        ClipToBounds = false;
        Padding = new Thickness(0);
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Foreground = UiTheme.Text;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Apply(TileMetrics.Default);
        ApplyLook();
        DragDrop.SetAllowDrop(this, true);
        DragCursor.Apply(this);
        AddHandler(PointerPressedEvent, OnPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnPointerMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnPointerReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>"NN CAT" over the model name, as in the artboard.</summary>
    internal string Caption { get; }
    /// <summary>What the small caption over the name shows now ("01 PRE", or "PRE" when the zoom drops the number).</summary>
    internal string SlotText => string.Concat(slot.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text));

    /// <summary>The model's picture in its own area of the card (between the labels and the ON/OFF row), or null when the model has none (the card keeps its module-coloured look).</summary>
    internal ArtworkImage? Artwork => artwork;

    /// <summary>The model name under the caption.</summary>
    internal TextBlock NameBlock => name;

    /// <summary>"ON" or "OFF" next to the LED.</summary>
    internal string StateText => state.Text ?? "";

    /// <summary>The measures in use; the flow sets them on every layout (size, zoom, serial or dual).</summary>
    internal TileMetrics Metrics { get; private set; }
    /// <summary>The port line, from the top of the tile.</summary>
    internal double ThruLine => Metrics.Thru;
    /// <summary>The two port stubs (left, right) of a block that is on.</summary>
    internal IReadOnlyList<Control> PortStubs => stubs;
    /// <summary>The dashed line a bypassed block shows from edge to edge.</summary>
    internal Avalonia.Controls.Shapes.Line ThruMark => thru;
    internal bool Selected => selected;
    internal string BadgeText => badge.IsVisible ? badgeText.Text ?? "" : "";

    /// <summary>Sizes the tile and everything in it (artboard --tw, --tile-h, --thru-y, --zf).</summary>
    internal void Apply(TileMetrics m)
    {
        Metrics = m;
        Width = m.Width;
        Height = m.Height;
        // Paddings are measured inside the card's 1 px border, as CSS does in the artboard.
        head.Margin = new Thickness(m.SidePad, m.TopPad, m.SidePad, 0);
        slot.FontSize = 9.5 * m.Type;
        slot.LineHeight = m.Low ? 11 : 12 * m.Type;
        slot.Inlines!.Clear();
        if (m.Number) slot.Inlines.Add(new Avalonia.Controls.Documents.Run($"{Module + 1:00} ") { FontWeight = FontWeight.Medium });
        slot.Inlines.Add(new Avalonia.Controls.Documents.Run(PresetDocument.Modules[Module]) { FontWeight = FontWeight.Bold });
        name.FontSize = m.NameSize;
        name.LineHeight = m.NameLine;
        name.LetterSpacing = m.Low || !m.Number ? -0.2 : -0.1;
        name.Margin = new Thickness(0, m.Low ? 1 : 2, 0, 0);
        state.FontSize = 10 * m.Type;
        stateArea.Margin = new Thickness(m.SidePad, 0, m.SidePad, m.StatusBottom);
        if (artwork is not null) artwork.Margin = new Thickness(m.SidePad, 2, m.SidePad, 2);
        badge.Margin = m.Low ? new Thickness(0, 5, 3, 0) : new Thickness(0, 7, 6, 0);
        thru.StartPoint = new Point(0, m.Thru);
        thru.EndPoint = new Point(m.Width, m.Thru);
        Canvas.SetLeft(stubs[0], 0);
        Canvas.SetLeft(stubs[1], m.Width - StubWidth);
        foreach (var stub in stubs) Canvas.SetTop(stub, m.Thru - StubHeight / 2);
    }

    /// <summary>Switches the block on or off (what clicking the LED does).</summary>
    internal void ToggleBypass()
    {
        enabled = !enabled;
        ApplyLook();
        BypassChanged?.Invoke(enabled);
    }

    internal byte Module { get; }

    /// <summary>The selected scene changes this block (amber border and badge).</summary>
    internal bool SceneChanged
    {
        get => sceneChanged;
        set { sceneChanged = value; ApplyLook(); }
    }

    /// <summary>The scene shown in the badge of a changed block ("A".."H"); null shows a plain mark.</summary>
    internal string? SceneName
    {
        get => sceneName;
        set { sceneName = value; ApplyLook(); }
    }

    void ApplyLook()
    {
        bool on = enabled;
        state.Text = on ? "ON" : "OFF";
        var colour = category is ISolidColorBrush solid ? solid.Color : Colors.White;
        led.Background = on ? category : Brushes.Transparent;
        led.BorderBrush = on ? null : UiTheme.Text3;
        led.BorderThickness = new Thickness(on ? 0 : 1.5);
        led.BoxShadow = on ? new BoxShadows(new BoxShadow { Blur = 7, Color = colour }) : default;
        strip.Opacity = on ? 1 : 0.45;
        if (artwork is not null) artwork.Opacity = on ? 1 : 0.4;
        name.Foreground = on ? UiTheme.Text : UiTheme.Text2;
        name.FontWeight = on ? FontWeight.Bold : FontWeight.SemiBold;
        thru.IsVisible = !on;
        foreach (var stub in stubs) stub.IsVisible = on;
        card.Background = !on ? OffFill : selected ? SelectedTop : OnTop;
        var edge = sceneChanged ? UiTheme.Accent : UiTheme.Line2;
        card.BorderBrush = on ? edge : Brushes.Transparent;
        dashedEdge.Stroke = edge;
        dashedEdge.IsVisible = !on;
        badge.IsVisible = sceneChanged;
        badgeText.Text = string.IsNullOrEmpty(sceneName) ? "•" : sceneName;
        var black = Color.FromArgb(0x80, 0, 0, 0);
        card.BoxShadow = selected
            ? new BoxShadows(new BoxShadow { OffsetY = 8, Blur = 18, Color = black })
            : on ? new BoxShadows(new BoxShadow { OffsetY = 1, Color = Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF), IsInset = true }, [new BoxShadow { OffsetY = 6, Blur = 14, Color = Color.FromArgb(0x66, 0, 0, 0) }])
            : default;
    }
    internal bool BypassChecked => enabled;
    internal event Action<bool>? BypassChanged;
    // Carries the dragged SOURCE module: the event fires on the drop target, so the owner must not assume its own module.
    internal event Action<byte, int>? MoveRequested;
    internal void RequestMove(int target) => MoveRequested?.Invoke(Module, target);

    void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && !FromState(e.Source))
            dragStart = e.GetPosition(this);
    }

    async void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (dragging || dragStart is not Point origin || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || FromState(e.Source))
            return;
        var point = e.GetPosition(this);
        if (Math.Abs(point.X - origin.X) + Math.Abs(point.Y - origin.Y) < 8)
            return;
        dragStart = null;
        dragging = true;
        try
        {
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText(Module.ToString(CultureInfo.InvariantCulture)));
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
        }
        finally { dragging = false; }
    }

    // A press and release on the tile without a drag (not on the LED): the click that follows opens the effect picker.
    void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        pointerClick = e.InitialPressMouseButton == MouseButton.Left && dragStart is not null && !dragging
            && new Rect(Bounds.Size).Contains(e.GetPosition(this));
        dragStart = null;
    }

    /// <summary>True once after a pointer click without a drag (a keyboard click returns false).</summary>
    internal bool TakePointerClick()
    {
        bool click = pointerClick;
        pointerClick = false;
        return click;
    }

    bool FromState(object? source) => source is Visual visual && (ReferenceEquals(visual, stateArea) || stateArea.IsVisualAncestorOf(visual));

    void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        if (Drop(e.DataTransfer.TryGetText()))
            e.Handled = true;
    }

    // Kept separate so the data-transfer path and the headless drag regression use identical ordering logic.
    /// <summary>Set by the signal flow, which knows the whole chain and its groups; null keeps the sibling-based fallback.</summary>
    internal Func<string?, bool>? DropHandler { get; set; }

    internal bool Drop(string? text)
    {
        if (DropHandler is not null)
            return DropHandler(text);
        if (text is null || !byte.TryParse(text, CultureInfo.InvariantCulture, out var source) || source == Module || Parent is not Panel panel)
            return false;
        var sourcePosition = panel.Children.OfType<ChainBlock>().ToList().FindIndex(block => block.Module == source);
        var targetPosition = panel.Children.OfType<ChainBlock>().ToList().FindIndex(block => ReferenceEquals(block, this));
        if (sourcePosition < 0 || targetPosition < 0)
            return false;
        // Chain position, rather than module id, is the insertion coordinate (upstream ConfigureChainDrop).
        if (sourcePosition < targetPosition)
            targetPosition--;
        MoveRequested?.Invoke(source, targetPosition);
        return true;
    }
}

internal sealed class WorkspaceSection : StackPanel
{
    internal WorkspaceSection(string title, string description)
    {
        Spacing = 6;
        Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.SemiBold });
        Children.Add(new TextBlock { Text = description, Foreground = Brush.Parse("#91A1B4"), TextWrapping = TextWrapping.Wrap });
    }
}
