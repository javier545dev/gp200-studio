// The signal flow's legend (odd/tasks/studio-effect-artwork.md S7): a small "Leyenda" button in the flow that opens a themed popover listing how to
// read the chain (order, dotted = off, amber = scene change, drag to reorder), instead of a row under the canvas that took height all the time.
// The popover has the HeaderMenu's frame (s1 surface, 1 px line2 border, radius 10, soft shadow) but its rows are plain text with their glyph, not buttons.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class FlowLegend
{
    internal const double ButtonSize = 28, RowHeight = 28, MinWidth = 260;

    // A light dismiss that was caused by pressing the button itself must not be undone by the same click reopening it (as HeaderMenu).
    bool closedByCode;
    long? dismissedAt;

    /// <param name="items">The glyph and the text of each row, in order.</param>
    internal FlowLegend(IReadOnlyList<(Control Icon, string Text)> items)
    {
        string name = MacText.T("Leyenda");
        Button = UiButtons.IconOnly(ButtonKind.Zoom, Icons.Info, ButtonSize, 28, 1.6);
        Button.Name = "FlowLegendButton";
        Avalonia.Automation.AutomationProperties.SetName(Button, name);
        ToolTip.SetTip(Button, name);
        Button.Click += (_, _) => Toggle();

        var stack = new StackPanel { Spacing = 0 };
        foreach (var (icon, text) in items)
        {
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            var row = new Grid { Height = RowHeight, ColumnDefinitions = new ColumnDefinitions("24,*"), Margin = new Thickness(10, 0) };
            row.Children.Add(icon);
            var label = new TextBlock
            {
                Name = "FlowLegendText", Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            stack.Children.Add(row);
        }
        Frame = new Border
        {
            Name = "FlowLegendFrame", MinWidth = MinWidth, Padding = new Thickness(4), Focusable = true,
            Background = UiTheme.Surface1, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), ClipToBounds = true, BoxShadow = HeaderMenu.Shadow, Child = stack,
        };
        Avalonia.Automation.AutomationProperties.SetName(Frame, name);
        Frame.AddHandler(InputElement.KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Popup = new Popup
        {
            Name = "FlowLegendPopup", Child = Frame, PlacementTarget = Button, Placement = PlacementMode.BottomEdgeAlignedRight, VerticalOffset = 6,
            IsLightDismissEnabled = true,
        };
        Popup.Closed += (_, _) =>
        {
            if (!closedByCode) dismissedAt = Environment.TickCount64;
            closedByCode = false;
        };
    }

    internal Button Button { get; }
    internal Popup Popup { get; }
    internal Border Frame { get; }
    internal bool IsOpen => Popup.IsOpen;

    void OnKey(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape) return;
        Close();
        args.Handled = true;
    }

    internal void Open()
    {
        if (Popup.IsOpen) return;
        Popup.IsOpen = true;
        Frame.Focus();
    }

    internal void Close()
    {
        if (!Popup.IsOpen) return;
        closedByCode = true;
        Popup.IsOpen = false;
        Button.Focus();
    }

    /// <summary>The button's click: closes when open; a press that just light-dismissed the popover does not open it again.</summary>
    internal void Toggle()
    {
        if (Popup.IsOpen) { Close(); return; }
        if (dismissedAt is { } at && Environment.TickCount64 - at < 250)
        {
            dismissedAt = null;
            return;
        }
        Open();
    }
}
