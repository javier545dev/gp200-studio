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

    internal ChainBlock(byte module, string label, bool selected, bool enabled)
    {
        Module = module;
        Tag = $"chain-module-{module}";
        // This checkbox reflects effect.Enabled (the block is active), not its inverse.
        bypass = new CheckBox { Content = "Bypass", IsChecked = enabled, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center };
        bypass.IsCheckedChanged += (_, _) => BypassChanged?.Invoke(bypass.IsChecked == true);
        Content = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = $"{module + 1:00}", FontSize = 10, Foreground = Brush.Parse("#91A1B4"), HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 11 },
                bypass
            }
        };
        MinWidth = 72;
        Height = 86;
        Padding = new Thickness(5);
        Background = Brush.Parse(selected ? "#1A4B4E" : "#151E28");
        BorderBrush = Brush.Parse(selected ? "#70E0BA" : "#354456");
        BorderThickness = new Thickness(1);
        Foreground = Brushes.White;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(PointerPressedEvent, OnPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnPointerMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    internal byte Module { get; }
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
    internal bool Drop(string? text)
    {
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
