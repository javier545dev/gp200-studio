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

/// <summary>One dropdown row. <see cref="Hint"/> is a shortcut text and is only set for shortcuts that really exist.</summary>
internal sealed record HeaderMenuItem(string Label, string? Icon, Action? Action, string? Hint = null)
{
    internal static readonly HeaderMenuItem Separator = new("", null, null);
    internal bool IsSeparator => Action is null;
}

internal sealed class HeaderMenu
{
    internal const double RowHeight = 30, MinWidth = 200;

    readonly List<Button> rows = [];
    readonly List<HeaderMenuItem> actions = [];
    int highlight = -1;
    // A light dismiss that was caused by pressing the anchor itself must not be undone by the same click reopening it.
    bool closedByCode;
    long? dismissedAt;

    internal HeaderMenu(Control anchor, IReadOnlyList<HeaderMenuItem> items, string accessibleName)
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
            Name = "HeaderMenuFrame", Child = stack, MinWidth = MinWidth, Padding = new Thickness(4), Focusable = true,
            Background = UiTheme.Surface1, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), ClipToBounds = true,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 12, Blur = 32, Color = Color.FromArgb(0x8C, 0, 0, 0) }),
        };
        Avalonia.Automation.AutomationProperties.SetName(Frame, accessibleName);
        Frame.AddHandler(InputElement.KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Popup = new Popup
        {
            Child = Frame, PlacementTarget = anchor, Placement = PlacementMode.BottomEdgeAlignedRight, VerticalOffset = 6,
            IsLightDismissEnabled = true,
        };
        Popup.Closed += (_, _) =>
        {
            if (!closedByCode) dismissedAt = Environment.TickCount64;
            closedByCode = false;
            Paint(-1);
        };
    }

    internal Control Anchor { get; }
    internal Popup Popup { get; }
    internal Border Frame { get; }
    /// <summary>The action rows in order (separators are not rows).</summary>
    internal IReadOnlyList<Button> Rows => rows;
    /// <summary>The keyboard-highlighted row, or -1 while closed.</summary>
    internal int Highlighted => highlight;
    internal bool IsOpen => Popup.IsOpen;

    internal void Open()
    {
        if (Popup.IsOpen || rows.Count == 0) return;
        Popup.IsOpen = true;
        Frame.Focus();
        Highlight(0); // Enter right away picks the first row; nothing here is destructive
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
        if (dismissedAt is { } at && Environment.TickCount64 - at < 250) { dismissedAt = null; return; }
        Open();
    }

    Button Row(HeaderMenuItem item)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("16,*,Auto"), ColumnSpacing = 10, VerticalAlignment = VerticalAlignment.Center };
        if (item.Icon is { } icon) grid.Children.Add(Icons.Make(icon, 16));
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
        row.Resources["ButtonBorderBrushPointerOver"] = Brushes.Transparent;
        row.Resources["ButtonBorderBrushPressed"] = Brushes.Transparent;
        Avalonia.Automation.AutomationProperties.SetName(row, item.Label);
        row.PointerEntered += (_, _) => Paint(rows.IndexOf(row));
        row.Click += (_, _) => Choose(item);
        return row;
    }

    /// <summary>Closes the dropdown, then runs the item (what a click, Enter or Space on a row does).</summary>
    void Choose(HeaderMenuItem item)
    {
        Close();
        item.Action?.Invoke();
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Down: Highlight(Math.Min(highlight + 1, rows.Count - 1)); break;
            case Key.Up: Highlight(Math.Max(highlight - 1, 0)); break;
            case Key.Home: Highlight(0); break;
            case Key.End: Highlight(rows.Count - 1); break;
            case Key.Enter or Key.Space when highlight >= 0 && highlight < actions.Count: Choose(actions[highlight]); break;
            case Key.Enter or Key.Space: break;
            default: return;
        }
        e.Handled = true;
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
            rows[i].Background = i == index ? UiTheme.Surface3 : Brushes.Transparent;
            rows[i].Foreground = i == index ? UiTheme.Text : UiTheme.Text2;
        }
    }
}
