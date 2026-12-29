// Ported from Editor/Source/UI/WorkspaceControls.cs @ b7c6615
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class ChainBlock : Button
{
    readonly CheckBox bypass;
    Point? dragStart;
    bool dragging;

    internal const double TileWidth = 92;
    internal const double TileHeight = 96;
    readonly Border card;
    readonly bool selected;
    bool sceneChanged;

    internal ChainBlock(byte module, string label, bool selected, bool enabled)
    {
        Module = module;
        this.selected = selected;
        Tag = $"chain-module-{module}";
        Avalonia.Automation.AutomationProperties.SetName(this, $"{PresetDocument.Modules[module]} {label}");
        // This checkbox reflects effect.Enabled (the block is active), not its inverse; shown as a LED + ON/OFF.
        bypass = new CheckBox { Content = enabled ? "ON" : "OFF", IsChecked = enabled, FontSize = 10, Foreground = UiTheme.Text2, MinHeight = 0, Padding = new Thickness(4, 0, 0, 0) };
        Avalonia.Automation.AutomationProperties.SetName(bypass, "Bypass");
        bypass.IsCheckedChanged += (_, _) =>
        {
            bypass.Content = bypass.IsChecked == true ? "ON" : "OFF";
            ApplyLook();
            BypassChanged?.Invoke(bypass.IsChecked == true);
        };
        var category = UiTheme.Category[Math.Min(module, (byte)(UiTheme.Category.Length - 1))];
        var body = new Grid { RowDefinitions = new RowDefinitions("3,Auto,Auto,*,Auto") };
        body.Children.Add(new Border { Background = category, CornerRadius = new CornerRadius(8, 8, 0, 0) });
        var position = new TextBlock { Text = $"{module + 1:00} · {PresetDocument.Modules[module]}", FontSize = 10, Foreground = UiTheme.Text3, Margin = new Thickness(9, 7, 6, 0) };
        Grid.SetRow(position, 1);
        body.Children.Add(position);
        var name = new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, MaxLines = 2, Margin = new Thickness(9, 2, 6, 0) };
        Grid.SetRow(name, 2);
        body.Children.Add(name);
        bypass.Margin = new Thickness(7, 0, 0, 5);
        Grid.SetRow(bypass, 4);
        body.Children.Add(bypass);
        card = new Border { Child = body, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5) };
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

    internal byte Module { get; }

    /// <summary>The selected scene changes this block (amber border).</summary>
    internal bool SceneChanged
    {
        get => sceneChanged;
        set { sceneChanged = value; ApplyLook(); }
    }

    void ApplyLook()
    {
        bool on = bypass.IsChecked == true;
        card.Background = on ? UiTheme.Surface2 : UiTheme.Surface1;
        card.BorderBrush = selected ? UiTheme.Text : sceneChanged ? UiTheme.Accent : UiTheme.Line;
        card.Opacity = on ? 1 : 0.72;
    }
    internal bool BypassChecked => bypass.IsChecked == true;
    internal event Action<bool>? BypassChanged;
    // Carries the dragged SOURCE module: the event fires on the drop target, so the owner must not assume its own module.
    internal event Action<byte, int>? MoveRequested;
    internal void RequestMove(int target) => MoveRequested?.Invoke(Module, target);

    void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not CheckBox)
            dragStart = e.GetPosition(this);
    }

    async void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (dragging || dragStart is not Point origin || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is CheckBox)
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
