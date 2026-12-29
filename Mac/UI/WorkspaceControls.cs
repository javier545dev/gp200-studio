// Ported from Editor/Source/UI/WorkspaceControls.cs @ b7c6615
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Gp200.Replica;

internal sealed class ChainBlock : Button
{
    Point? dragStart;
    bool dragging;
    bool enabled;

    // Artboard 04 serial tile at 100 %: 128 px tall, the cable (port line) at 87 px.
    internal const double TileWidth = 92;
    internal const double TileHeight = 128;
    internal const double ThruY = 87;
    static readonly Color Ink = Color.Parse("#05080B");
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
    readonly Border strip;
    readonly Border led;
    readonly TextBlock name;
    readonly TextBlock state;
    readonly Border stateArea;
    readonly Avalonia.Controls.Shapes.Rectangle dashedEdge;
    readonly Avalonia.Controls.Shapes.Line thru;
    readonly Border[] stubs;
    readonly IBrush category;
    readonly bool selected;
    bool sceneChanged;

    internal ChainBlock(byte module, string label, bool selected, bool enabled)
    {
        Module = module;
        this.selected = selected;
        this.enabled = enabled;
        Tag = $"chain-module-{module}";
        Avalonia.Automation.AutomationProperties.SetName(this, $"{PresetDocument.Modules[module]} {label}");
        category = UiTheme.Category[Math.Min(module, (byte)(UiTheme.Category.Length - 1))];
        Caption = $"{module + 1:00} {PresetDocument.Modules[module]}";

        var body = new Grid { ClipToBounds = true };
        strip = new Border { Height = 3, VerticalAlignment = VerticalAlignment.Top, Background = category, CornerRadius = new CornerRadius(8, 8, 0, 0) };
        body.Children.Add(strip);
        var slot = new TextBlock { FontSize = 9.5, LineHeight = 12, LetterSpacing = 0.6, Foreground = UiTheme.Text2 };
        slot.Inlines!.Add(new Avalonia.Controls.Documents.Run($"{module + 1:00}") { FontWeight = FontWeight.Medium });
        slot.Inlines.Add(new Avalonia.Controls.Documents.Run($" {PresetDocument.Modules[module]}") { FontWeight = FontWeight.Bold });
        name = new TextBlock { Text = label, FontSize = 15, LineHeight = 18, FontWeight = FontWeight.Bold, LetterSpacing = -0.1, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        var head = new StackPanel { Margin = new Thickness(8, 13, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        head.Children.Add(slot);
        head.Children.Add(name);
        body.Children.Add(head);

        // The signal passes through the tile on the port line: cable-coloured port stubs when on, a dashed line when off.
        thru = new Avalonia.Controls.Shapes.Line { StartPoint = new Point(0, ThruY), EndPoint = new Point(TileWidth, ThruY), Stroke = UiTheme.Text3, StrokeThickness = 2, StrokeDashArray = [2, 2] };
        body.Children.Add(new Canvas { Children = { thru } });
        stubs =
        [
            new Border { Width = 5, Height = 8, Background = UiTheme.Cable, CornerRadius = new CornerRadius(0, 2, 2, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, ThruY - 5, 0, 0) },
            new Border { Width = 5, Height = 8, Background = UiTheme.Cable, CornerRadius = new CornerRadius(2, 0, 0, 2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, ThruY - 5, 0, 0) },
        ];
        foreach (var stub in stubs) body.Children.Add(stub);

        // LED + ON/OFF (the block's effect.Enabled); clicking it switches the block on or off, as the old check box did.
        led = new Border { Name = "TileLed", Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), VerticalAlignment = VerticalAlignment.Center };
        state = new TextBlock { FontSize = 10, LineHeight = 12, FontWeight = FontWeight.Bold, LetterSpacing = 0.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
        var stateRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        stateRow.Children.Add(led);
        stateRow.Children.Add(state);
        stateArea = new Border
        {
            Name = "TileState", Child = stateRow, Background = Brushes.Transparent, Padding = new Thickness(0, 3, 6, 0), Cursor = new Cursor(StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 8, 11),
        };
        Avalonia.Automation.AutomationProperties.SetName(stateArea, "Bypass");
        ToolTip.SetTip(stateArea, MacText.T("Encender o apagar el bloque"));
        stateArea.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(stateArea).Properties.IsLeftButtonPressed) return;
            ToggleBypass();
            e.Handled = true;
        };
        body.Children.Add(stateArea);

        dashedEdge = new Avalonia.Controls.Shapes.Rectangle { RadiusX = 9, RadiusY = 9, StrokeThickness = 1, StrokeDashArray = [3, 2], IsHitTestVisible = false };
        body.Children.Add(dashedEdge);
        card = new Border { Child = body, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1) };
        Content = card;
        Width = TileWidth;
        Height = TileHeight;
        Padding = new Thickness(0);
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Foreground = UiTheme.Text;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        ApplyLook();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(PointerPressedEvent, OnPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnPointerMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>"NN CAT" over the model name, as in the artboard.</summary>
    internal string Caption { get; }

    /// <summary>"ON" or "OFF" next to the LED.</summary>
    internal string StateText => state.Text ?? "";

    /// <summary>Switches the block on or off (what clicking the LED does).</summary>
    internal void ToggleBypass()
    {
        enabled = !enabled;
        ApplyLook();
        BypassChanged?.Invoke(enabled);
    }

    internal byte Module { get; }

    /// <summary>The selected scene changes this block (amber border).</summary>
    internal bool SceneChanged
    {
        get => sceneChanged;
        set { sceneChanged = value; ApplyLook(); }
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
        name.Foreground = on ? UiTheme.Text : UiTheme.Text2;
        name.FontWeight = on ? FontWeight.Bold : FontWeight.SemiBold;
        thru.IsVisible = !on;
        foreach (var stub in stubs) stub.IsVisible = on;
        card.Background = !on ? OffFill : selected ? SelectedTop : OnTop;
        var edge = sceneChanged ? UiTheme.Accent : on ? UiTheme.Line2 : UiTheme.Text3;
        // Avalonia borders cannot be dashed: an off block draws its dashed edge with a rectangle instead.
        card.BorderBrush = on ? edge : Brushes.Transparent;
        dashedEdge.Stroke = edge;
        dashedEdge.IsVisible = !on;
        card.BoxShadow = selected
            ? new BoxShadows(new BoxShadow { Spread = 2, Color = Color.Parse("#EEF2F7") }, [new BoxShadow { OffsetY = 8, Blur = 18, Color = Color.FromArgb(0x80, 0, 0, 0) }])
            : on ? new BoxShadows(new BoxShadow { OffsetY = 1, Color = Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF), IsInset = true }, [new BoxShadow { OffsetY = 6, Blur = 14, Color = Color.FromArgb(0x66, Ink.R, Ink.G, Ink.B) }])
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
