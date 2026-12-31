// The header's "…" dropdown (odd/tasks/studio-header-polish.md S4): a themed popup instead of the native MenuFlyout.
// Visual language of the effect picker and artboard 04: s1 surface, 1 px line2 border, radius 10, soft shadow, 30 px
// rows (16 px line icon, 12.5/600 label, optional shortcut hint), hover/pressed from the theme, a 1 px rule as separator.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>
/// One dropdown row. <see cref="Hint"/> is a shortcut text and is only set for shortcuts that really exist. The rail's "…"
/// menu (studio-rail-overflow.md S1) also uses <see cref="IconViewBox"/> (rail icons are drawn in a 24 box, stroke 1.6),
/// <see cref="Selected"/> (the shown area: amber edge and a lifted row), <see cref="Enabled"/> (an area the firmware
/// lacks) and <see cref="Tooltip"/> (why).
/// </summary>
internal sealed record HeaderMenuItem(string Label, string? Icon, Action? Action, string? Hint = null,
    double IconViewBox = 16, bool Selected = false, bool Enabled = true, string? Tooltip = null)
{
    internal static readonly HeaderMenuItem Separator = new("", null, null);
    internal bool IsSeparator => Action is null;
}

internal sealed class HeaderMenu
{
    internal const double RowHeight = 30, MinWidth = 200;

    /// <summary>The popup's drop shadow; the ComboBox dropdown style (<see cref="DropdownStyles"/>) uses the same one.</summary>
    internal static BoxShadows Shadow => new(new BoxShadow { OffsetY = 12, Blur = 32, Color = Color.FromArgb(0x8C, 0, 0, 0) });

    readonly List<Button> rows = [];
    readonly List<HeaderMenuItem> actions = [];
    int highlight = -1;
    // A light dismiss that was caused by pressing the anchor itself must not be undone by the same click reopening it.
    bool closedByCode;
    long? dismissedAt;

    /// <param name="placement">Where the popup opens; the header's menu hangs under its button, the rail's beside it.</param>
    internal HeaderMenu(Control anchor, IReadOnlyList<HeaderMenuItem> items, string accessibleName,
        PlacementMode placement = PlacementMode.BottomEdgeAlignedRight, double verticalOffset = 6, double horizontalOffset = 0, double? maxHeight = null)
    {
        Anchor = anchor;
        var stack = new StackPanel { Spacing = 0 };
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                stack.Children.Add(new Border { Name = "HeaderMenuSeparator", Height = 1, Background = UiTheme.Line, Margin = new Thickness(6, 4) });
                continue;
            }
            var row = Row(item);
            rows.Add(row);
            actions.Add(item);
            stack.Children.Add(row);
        }
        Frame = new Border
        {
            Name = "HeaderMenuFrame", MinWidth = MinWidth, Padding = new Thickness(4), Focusable = true,
            Background = UiTheme.Surface1, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), ClipToBounds = true,
            BoxShadow = Shadow,
        };
        // A long list (the 32 Scene names) scrolls inside the frame instead of running off the window.
        Frame.Child = maxHeight is { } limit ? new ScrollViewer { Content = stack, MaxHeight = limit, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto } : stack;
        Avalonia.Automation.AutomationProperties.SetName(Frame, accessibleName);
        Frame.AddHandler(InputElement.KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Popup = new Popup
        {
            Child = Frame, PlacementTarget = anchor, Placement = placement, VerticalOffset = verticalOffset, HorizontalOffset = horizontalOffset,
            IsLightDismissEnabled = true,
        };
        Popup.Closed += (_, _) =>
        {
            if (!closedByCode) dismissedAt = Environment.TickCount64;
            closedByCode = false;
            Paint(-1);
        };
        Paint(-1);
    }

    internal Control Anchor { get; }
    internal Popup Popup { get; }
    internal Border Frame { get; }
    /// <summary>The action rows in order (separators are not rows).</summary>
    internal IReadOnlyList<Button> Rows => rows;
    /// <summary>The items behind <see cref="Rows"/>, same order.</summary>
    internal IReadOnlyList<HeaderMenuItem> Items => actions;
    /// <summary>The keyboard-highlighted row, or -1 while closed.</summary>
    internal int Highlighted => highlight;
    internal bool IsOpen => Popup.IsOpen;

    internal void Open()
    {
        if (Popup.IsOpen || rows.Count == 0) return;
        Popup.IsOpen = true;
        Frame.Focus();
        Highlight(Step(-1, 1)); // Enter right away picks the first row; nothing here is destructive
    }

    internal void Close()
    {
        if (!Popup.IsOpen) return;
        closedByCode = true;
        Popup.IsOpen = false;
        (Anchor as InputElement)?.Focus();
    }

    /// <summary>Anchor click: closes when open; a press that just light-dismissed the popup does not reopen it.</summary>
    internal void Toggle()
    {
        if (Popup.IsOpen) { Close(); return; }
        if (ConsumeRecentDismissal()) return;
        Open();
    }

    /// <summary>
    /// True once when the popup was light-dismissed a moment ago: the press that closed it was on the anchor, and its click must
    /// not open it again. Callers that make a menu per click (list kebabs) use this instead of <see cref="Toggle"/>.
    /// </summary>
    internal bool ConsumeRecentDismissal()
    {
        if (dismissedAt is not { } at || Environment.TickCount64 - at >= 250) return false;
        dismissedAt = null;
        return true;
    }

    Button Row(HeaderMenuItem item)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("16,*,Auto"), ColumnSpacing = 10, VerticalAlignment = VerticalAlignment.Center };
        if (item.Icon is { } icon) grid.Children.Add(Icons.Make(icon, 16, item.IconViewBox, item.IconViewBox > 16 ? 1.6 : 1.5));
        var label = new TextBlock { Text = item.Label, FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        if (item.Hint is { Length: > 0 } hint)
        {
            var text = new TextBlock { Text = hint, FontSize = 11.5, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 2);
            grid.Children.Add(text);
        }
        var row = new Button
        {
            Content = grid, Height = RowHeight, MinHeight = RowHeight, MinWidth = 0, Padding = new Thickness(10, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Foreground = UiTheme.Text2,
            BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(6), Cursor = new Cursor(StandardCursorType.Hand),
        };
        row.Resources["ButtonBackgroundPointerOver"] = UiTheme.Surface3;
        row.Resources["ButtonBackgroundPressed"] = UiTheme.Surface2;
        row.Resources["ButtonForegroundPointerOver"] = UiTheme.Text;
        row.Resources["ButtonForegroundPressed"] = UiTheme.Text;
        var edge = item.Selected ? UiTheme.Accent : Brushes.Transparent;
        if (item.Selected) { row.BorderThickness = new Thickness(3, 0, 0, 0); row.BorderBrush = edge; }
        row.Resources["ButtonBorderBrushPointerOver"] = edge;
        row.Resources["ButtonBorderBrushPressed"] = edge;
        row.IsEnabled = item.Enabled;
        if (item.Tooltip is { Length: > 0 } tip)
        {
            ToolTip.SetTip(row, tip);
            ToolTip.SetShowOnDisabled(row, true);
        }
        Avalonia.Automation.AutomationProperties.SetName(row, item.Label);
        row.PointerEntered += (_, _) => Paint(rows.IndexOf(row));
        row.Click += (_, _) => Choose(item);
        return row;
    }

    /// <summary>Closes the dropdown, then runs the item (what a click, Enter or Space on a row does).</summary>
    void Choose(HeaderMenuItem item)
    {
        if (!item.Enabled) return; // a disabled row (an area the firmware lacks) neither closes the menu nor runs
        Close();
        item.Action?.Invoke();
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Down: Highlight(Step(highlight, 1)); break;
            case Key.Up: Highlight(Step(highlight, -1)); break;
            case Key.Home: Highlight(Step(-1, 1)); break;
            case Key.End: Highlight(Step(rows.Count, -1)); break;
            case Key.Enter or Key.Space when highlight >= 0 && highlight < actions.Count: Choose(actions[highlight]); break;
            case Key.Enter or Key.Space: break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>The next enabled row from <paramref name="from"/> in direction <paramref name="direction"/>; stays put at an end.</summary>
    int Step(int from, int direction)
    {
        for (int i = from + direction; i >= 0 && i < rows.Count; i += direction)
            if (actions[i].Enabled) return i;
        return Math.Clamp(from, 0, rows.Count - 1);
    }

    void Highlight(int index)
    {
        if (index < 0 || index >= rows.Count) return;
        Paint(index);
        rows[index].Focus();
    }

    void Paint(int index)
    {
        highlight = index;
        for (int i = 0; i < rows.Count; i++)
        {
            // The row of the shown area stays lifted (surface 2) and bright; hover/keyboard goes one step lighter.
            bool selected = actions[i].Selected;
            rows[i].Background = i == index ? UiTheme.Surface3 : selected ? UiTheme.Surface2 : Brushes.Transparent;
            rows[i].Foreground = i == index || selected ? UiTheme.Text : UiTheme.Text2;
        }
    }
}
