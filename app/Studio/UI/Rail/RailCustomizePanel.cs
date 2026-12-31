// "Personalizar barra…" (odd/tasks/studio-rail-overflow.md S2): a small themed panel (same frame as the header dropdown) that lists
// the top-group areas in the user's order with a pin toggle, up and down per row, and "Restablecer orden". It is a light-dismiss
// popup, not a modal window: the rail behind it follows every change live.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Gp200.Replica;

/// <summary>One row of the panel: the area, its icon (rail icons are drawn in a 24 box) and what its buttons may do.</summary>
internal sealed record RailPanelRow(string Id, string Label, string Icon, bool Pinned, bool CanUp, bool CanDown);

internal sealed class RailCustomizePanel
{
    internal const double Width = 300, RowHeight = 32;

    readonly Func<IReadOnlyList<RailPanelRow>> rows;
    readonly Action<string> togglePin;
    readonly Action<string, int> move;
    readonly Action reset;
    readonly StackPanel list = new() { Spacing = 2 };

    internal RailCustomizePanel(Control anchor, Func<IReadOnlyList<RailPanelRow>> rows, Action<string> togglePin, Action<string, int> move, Action reset)
    {
        this.rows = rows;
        this.togglePin = togglePin;
        this.move = move;
        this.reset = reset;
        Anchor = anchor;

        var title = new TextBlock { Text = MacText.T("Personalizar barra"), FontSize = 13, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text };
        var hint = new TextBlock
        {
            Text = MacText.T("Las áreas fijadas siempre se ven; las demás pasan a «Más» si no caben."), FontSize = 11.5,
            Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap,
        };
        var resetButton = UiButtons.Text(ButtonKind.Small, MacText.T("Restablecer orden"));
        resetButton.Name = "RailReset";
        Avalonia.Automation.AutomationProperties.SetName(resetButton, MacText.T("Restablecer orden"));
        ToolTip.SetTip(resetButton, MacText.T("Orden original y sin áreas fijadas"));
        resetButton.Click += (_, _) => reset(); // the window persists, re-plans the rail and refreshes this panel
        var done = UiButtons.Text(ButtonKind.Small, MacText.T("Listo"), primary: true);
        done.Name = "RailDone";
        Avalonia.Automation.AutomationProperties.SetName(done, MacText.T("Listo"));
        done.Click += (_, _) => Close();
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        footer.Children.Add(resetButton);
        Grid.SetColumn(done, 2);
        footer.Children.Add(done);

        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(title);
        stack.Children.Add(hint);
        stack.Children.Add(new ScrollViewer { MaxHeight = 420, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = list });
        stack.Children.Add(new Border { Height = 1, Background = UiTheme.Line });
        stack.Children.Add(footer);

        Frame = new Border
        {
            Name = "RailCustomizePanel", Child = stack, Width = Width, Padding = new Thickness(12), Focusable = true,
            Background = UiTheme.Surface1, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), ClipToBounds = true,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 12, Blur = 32, Color = Color.FromArgb(0x8C, 0, 0, 0) }),
        };
        Avalonia.Automation.AutomationProperties.SetName(Frame, MacText.T("Personalizar barra"));
        Frame.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Close();
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Popup = new Popup
        {
            Child = Frame, PlacementTarget = anchor, Placement = PlacementMode.Right, HorizontalOffset = 8, VerticalOffset = 6,
            IsLightDismissEnabled = true,
        };
        Refresh();
    }

    internal Control Anchor { get; }
    internal Popup Popup { get; }
    internal Border Frame { get; }
    internal bool IsOpen => Popup.IsOpen;

    internal void Open()
    {
        if (Popup.IsOpen) return;
        Refresh();
        Popup.IsOpen = true;
        Frame.Focus();
    }

    internal void Close()
    {
        if (!Popup.IsOpen) return;
        Popup.IsOpen = false;
    }

    /// <summary>Rebuilds the rows from the current layout; keyboard focus stays on the same kind of button of the same area.</summary>
    internal void Refresh()
    {
        string? focusedName = null, focusedId = null;
        if (TopLevel.GetTopLevel(Frame)?.FocusManager?.GetFocusedElement() is Button { Tag: string id } focused && list.IsVisualAncestorOf(focused))
        {
            focusedName = focused.Name;
            focusedId = id;
        }
        list.Children.Clear();
        foreach (var row in rows()) list.Children.Add(Row(row));
        if (focusedName is not null)
            foreach (var grid in list.Children.OfType<Grid>())
                foreach (var button in grid.Children.OfType<Button>())
                    if (button.Name == focusedName && (string?)button.Tag == focusedId && button.IsEnabled) button.Focus();
    }

    Grid Row(RailPanelRow row)
    {
        var grid = new Grid
        {
            Name = "RailCustomizeRow", Tag = row.Id, Height = RowHeight, ColumnDefinitions = new ColumnDefinitions("16,*,Auto,Auto,Auto"), ColumnSpacing = 6,
        };
        grid.Children.Add(Icons.Make(row.Icon, 16, 24, 1.6, brush: row.Pinned ? UiTheme.Text : UiTheme.Text2));
        var label = new TextBlock
        {
            Text = row.Label, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = row.Pinned ? UiTheme.Text : UiTheme.Text2,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);

        string pinVerb = MacText.T(row.Pinned ? "Quitar fijación" : "Fijar");
        var pin = Tool(Icons.Pin, "RailPin", row.Id, $"{pinVerb} · {row.Label}", pinVerb, enabled: true);
        pin.Foreground = row.Pinned ? UiTheme.Accent : UiTheme.Text3;
        pin.Click += (_, _) => togglePin(row.Id);
        var up = Tool(Icons.ArrowUp, "RailUp", row.Id, $"{MacText.T("Subir")} · {row.Label}", MacText.T("Subir"), row.CanUp);
        up.Click += (_, _) => move(row.Id, -1);
        var down = Tool(Icons.ArrowDown, "RailDown", row.Id, $"{MacText.T("Bajar")} · {row.Label}", MacText.T("Bajar"), row.CanDown);
        down.Click += (_, _) => move(row.Id, 1);
        Grid.SetColumn(pin, 2);
        Grid.SetColumn(up, 3);
        Grid.SetColumn(down, 4);
        grid.Children.Add(pin);
        grid.Children.Add(up);
        grid.Children.Add(down);
        return grid;
    }

    static Button Tool(string icon, string name, string id, string accessibleName, string tooltip, bool enabled)
    {
        var button = UiButtons.IconOnly(ButtonKind.Icon, icon, 14);
        button.Name = name;
        button.Tag = id;
        button.IsEnabled = enabled;
        button.Background = Brushes.Transparent;
        button.BorderThickness = new Thickness(0);
        button.Foreground = UiTheme.Text2;
        button.Cursor = new Cursor(StandardCursorType.Hand);
        button.Resources["ButtonBackgroundPointerOver"] = UiTheme.Surface3;
        button.Resources["ButtonBackgroundPressed"] = UiTheme.Surface2;
        button.Resources["ButtonBorderBrushPointerOver"] = Brushes.Transparent;
        button.Resources["ButtonBorderBrushPressed"] = Brushes.Transparent;
        Avalonia.Automation.AutomationProperties.SetName(button, accessibleName);
        ToolTip.SetTip(button, tooltip);
        return button;
    }
}
