// Effect picker (odd/tasks/main-fidelity.md L7): a popup under a block tile or the inspector's model selector with the
// models of that block's type, a search box and the current model marked. Visual language of artboard 04
// (s1/s2 surfaces, line borders, radius 10, amber accent, 12.5/600 rows, the category colour as the header strip).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class EffectPicker
{
    internal const double PopupWidth = 300, ListMaxHeight = 420, RowHeight = 30;
    /// <summary>Rows PageUp / PageDown move the highlight by.</summary>
    internal const int PageStep = 8;
    const string CheckPath = "M3.5 8.5l3 3 6-7";
    const string SearchPath = "M7 12.5a5.5 5.5 0 1 1 0-11 5.5 5.5 0 0 1 0 11zM11 11l3.5 3.5";

    readonly IReadOnlyList<AlgorithmInfo> models;
    readonly Action<AlgorithmInfo> apply;
    readonly Func<AlgorithmInfo, PickerMark>? mark;
    readonly StackPanel list = new();
    readonly ScrollViewer scroller;
    readonly TextBlock empty;
    readonly List<Border> rows = [];
    // studio-effect-artwork S1: each row shows its model's picture (under a dark shade) once it is near the visible part of the list;
    // decoding the 87 amps when the popup opens would stall the UI, and a row without a picture keeps the plain look.
    readonly EffectArtwork artwork = EffectArtwork.Shared;
    readonly HashSet<Border> artTried = [];
    readonly Dictionary<Border, Border> artLayers = [];
    const int ArtBuffer = 3;
    const double HighlightedArtOpacity = 0.5;
    List<AlgorithmInfo> visible = [];
    int highlight = -1;

    // odd/tasks/firmware-detection.md S4: mark gives each row its source (device, catalog, unverified); note says when the
    // whole list is catalog-only. Unverified rows are read-only unless the block already holds them.
    internal EffectPicker(Control anchor, byte module, IReadOnlyList<AlgorithmInfo> models, uint currentCode, Action<AlgorithmInfo> apply,
        Func<AlgorithmInfo, PickerMark>? mark = null, string? note = null)
    {
        this.mark = mark;
        Anchor = anchor;
        Module = module;
        MarkedCode = currentCode;
        this.models = models;
        this.apply = apply;
        var category = UiTheme.Category[Math.Min(module, (byte)(UiTheme.Category.Length - 1))];
        HeaderText = string.Format(MacText.T(models.Count == 1 ? "{0} · {1} modelo" : "{0} · {1} modelos"), PresetDocument.Modules[module], models.Count);

        var panel = new DockPanel();
        // Header strip in the block's category colour, then "<CAT> · N modelos".
        var strip = new Border { Name = "PickerStrip", Height = 3, Background = category, CornerRadius = new CornerRadius(9, 9, 0, 0) };
        DockPanel.SetDock(strip, Dock.Top);
        panel.Children.Add(strip);
        var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 9, 12, 8) };
        headerRow.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = category, VerticalAlignment = VerticalAlignment.Center });
        headerRow.Children.Add(new TextBlock { Name = "PickerHeader", Text = HeaderText, FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 0.4, Foreground = category, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(headerRow, Dock.Top);
        panel.Children.Add(headerRow);
        if (note is not null)
        {
            var noteText = new TextBlock { Name = "PickerSourceNote", Text = note, FontSize = 10.5, Foreground = UiTheme.Text3, Margin = new Thickness(12, -4, 12, 8), TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(noteText, Dock.Top);
            panel.Children.Add(noteText);
        }

        Search = new TextBox
        {
            Name = "PickerSearch", Watermark = MacText.T("Buscar modelo"), Height = 30, MinHeight = 30, FontSize = 12.5, Padding = new Thickness(6, 0, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            CornerRadius = UiTheme.Radius, Foreground = UiTheme.Text, Margin = new Thickness(10, 0, 10, 8),
            InnerLeftContent = new Border { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = Icons.Make(SearchPath, 13, 16, 1.6, UiTheme.Text3) },
        };
        Search.Resources["TextControlBackgroundPointerOver"] = UiTheme.Surface2;
        Search.Resources["TextControlBackgroundFocused"] = UiTheme.Surface2;
        Search.Resources["TextControlBorderBrushPointerOver"] = UiTheme.Line2;
        Search.Resources["TextControlBorderBrushFocused"] = UiTheme.Accent;
        Search.Resources["TextControlForegroundFocused"] = UiTheme.Text;
        Search.Resources["TextControlPlaceholderForeground"] = UiTheme.Text3;
        Search.Resources["TextControlPlaceholderForegroundFocused"] = UiTheme.Text3;
        Avalonia.Automation.AutomationProperties.SetName(Search, MacText.T("Buscar modelo"));
        Search.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Filter(); };
        DockPanel.SetDock(Search, Dock.Top);
        panel.Children.Add(Search);

        var hint = new Border
        {
            BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 6),
            Child = new TextBlock { Text = MacText.T("↑↓ mover · ⏎ elegir · esc cerrar"), FontSize = 10.5, Foreground = UiTheme.Text3 },
        };
        DockPanel.SetDock(hint, Dock.Bottom);
        panel.Children.Add(hint);

        empty = new TextBlock { Text = MacText.T("Sin resultados"), FontSize = 12, Foreground = UiTheme.Text3, Margin = new Thickness(12, 6, 12, 10), IsVisible = false };
        DockPanel.SetDock(empty, Dock.Top);
        panel.Children.Add(empty);
        list.Margin = new Thickness(6, 0, 6, 6);
        scroller = new ScrollViewer { Name = "PickerList", Content = list, MaxHeight = ListMaxHeight, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        panel.Children.Add(scroller);
        scroller.ScrollChanged += (_, _) => EnsureArtwork();

        var frame = new Border
        {
            Name = "EffectPicker", Child = panel, Width = PopupWidth, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), ClipToBounds = true,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 12, Blur = 32, Color = Color.FromArgb(0x8C, 0, 0, 0) }),
        };
        Avalonia.Automation.AutomationProperties.SetName(frame, MacText.T("Elegir modelo"));
        frame.AddHandler(InputElement.KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        Popup = new Popup
        {
            Child = frame, PlacementTarget = anchor, Placement = PlacementMode.BottomEdgeAlignedLeft, VerticalOffset = 6,
            IsLightDismissEnabled = true,
        };
        Filter();
        // The current model starts highlighted, so Enter right away changes nothing.
        int current = visible.FindIndex(a => a.Code == currentCode);
        if (current >= 0) Highlight(current);
    }

    internal Popup Popup { get; }
    internal Control Anchor { get; }
    internal byte Module { get; }
    internal uint MarkedCode { get; }
    internal string HeaderText { get; }
    internal TextBox Search { get; }
    internal bool IsOpen => Popup.IsOpen;
    /// <summary>The models the list shows now, in order (filtered by the search box).</summary>
    internal IReadOnlyList<AlgorithmInfo> Visible => visible;
    internal AlgorithmInfo? Highlighted => highlight >= 0 && highlight < visible.Count ? visible[highlight] : null;

    /// <summary>The picture layer behind a row (a row's <see cref="Border.Tag"/> is its model), or null: no picture, or the row is not near the visible part yet.</summary>
    internal Border? ArtworkOf(AlgorithmInfo model) => rows.FirstOrDefault(r => r.Tag is AlgorithmInfo a && a.Code == model.Code && a.Module == model.Module) is { } row && artLayers.TryGetValue(row, out var layer) ? layer : null;

    internal void Open()
    {
        Popup.IsOpen = true;
        EnsureArtwork();
        Search.Focus();
        if (highlight >= 0 && highlight < rows.Count) rows[highlight].BringIntoView();
    }

    internal void Close() => Popup.IsOpen = false;

    /// <summary>Closes the picker and applies <paramref name="model"/> (what a click or Enter on a row does).</summary>
    internal void Choose(AlgorithmInfo model)
    {
        if (Locked(model)) return;
        Close();
        apply(model);
    }

    /// <summary>An unverified model the block does not already hold cannot be chosen.</summary>
    bool Locked(AlgorithmInfo model) => model.Code != MarkedCode && mark?.Invoke(model) == PickerMark.Unverified;

    static string MarkText(PickerMark value) => value switch
    {
        PickerMark.Device => MacText.T("dispositivo"),
        PickerMark.Unverified => MacText.T("no verificado"),
        _ => MacText.T("catálogo"),
    };

    void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Down: Highlight(Math.Min(highlight + 1, visible.Count - 1)); break;
            case Key.Up: Highlight(Math.Max(highlight - 1, 0)); break;
            case Key.PageDown: Highlight(Math.Min(highlight + PageStep, visible.Count - 1)); break;
            case Key.PageUp: Highlight(Math.Max(highlight - PageStep, 0)); break;
            // Home and End are the search box's caret keys as soon as it holds text: the list takes them only while it is empty.
            case Key.Home when string.IsNullOrEmpty(Search.Text): Highlight(0); break;
            case Key.End when string.IsNullOrEmpty(Search.Text): Highlight(visible.Count - 1); break;
            case Key.Enter when Highlighted is { } model: Choose(model); break;
            case Key.Enter: break;
            default: return;
        }
        e.Handled = true;
    }

    void Filter()
    {
        var term = Search.Text?.Trim() ?? "";
        visible = models.Where(a => term.Length == 0 || a.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Children.Clear();
        rows.Clear();
        foreach (var model in visible) rows.Add(Row(model));
        foreach (var row in rows) list.Children.Add(row);
        empty.IsVisible = visible.Count == 0;
        highlight = -1;
        artTried.Clear();
        artLayers.Clear();
        if (visible.Count > 0) Highlight(0);
        EnsureArtwork();
    }

    /// <summary>Gives the rows in (and a few around) the visible part of the list their picture layer, once each.</summary>
    void EnsureArtwork()
    {
        if (rows.Count == 0) return;
        double height = scroller.Viewport.Height > 0 ? scroller.Viewport.Height : ListMaxHeight;
        int first = Math.Max(0, (int)(scroller.Offset.Y / RowHeight) - ArtBuffer);
        int last = Math.Min(rows.Count - 1, (int)((scroller.Offset.Y + height) / RowHeight) + ArtBuffer);
        for (int i = first; i <= last; i++)
        {
            var row = rows[i];
            if (!artTried.Add(row) || row.Tag is not AlgorithmInfo model || row.Child is not Control content) continue;
            if (ArtworkBackdrop.AttachToRow(artwork, row, content, model, "PickerArt") is not { } layer) continue;
            artLayers[row] = layer;
            // The source mark is 10 px grey text: lift it one step so it keeps its contrast over the picture.
            foreach (var mark in content.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Name == "PickerMark" && ReferenceEquals(t.Foreground, UiTheme.Text3)))
                mark.Foreground = UiTheme.Text2;
            if (i == highlight) layer.Opacity = HighlightedArtOpacity;
        }
    }

    Border Row(AlgorithmInfo model)
    {
        bool current = model.Code == MarkedCode;
        bool locked = Locked(model);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("18,*,Auto") };
        if (current)
        {
            var check = Icons.Make(CheckPath, 12, 16, 2, UiTheme.Accent);
            check.Name = "PickerCheck";
            check.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(check, MacText.T("Modelo actual"));
            grid.Children.Add(check);
        }
        var name = new TextBlock
        {
            Text = model.Name, FontSize = 12.5, FontWeight = current ? FontWeight.Bold : FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = current ? UiTheme.Accent : UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        if (mark?.Invoke(model) is { } source)
        {
            var chip = new TextBlock
            {
                Name = "PickerMark", Text = MarkText(source), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
                Foreground = source == PickerMark.Device ? UiTheme.Accent : UiTheme.Text3,
            };
            Grid.SetColumn(chip, 2);
            grid.Children.Add(chip);
        }
        var row = new Border
        {
            Name = current ? "PickerRowCurrent" : locked ? "PickerRowLocked" : "PickerRow", Opacity = locked ? 0.5 : 1, Child = grid, Height = RowHeight, Padding = new Thickness(8, 0, 10, 0),
            CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Tag = model,
        };
        Avalonia.Automation.AutomationProperties.SetName(row, model.Name);
        if (locked) ToolTip.SetTip(row, MacText.T("No verificado: solo lectura hasta conocer cuántos modelos de EQ tiene la pedalera."));
        row.PointerEntered += (_, _) => Highlight(rows.IndexOf(row));
        row.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            e.Handled = true;
            Choose(model);
        };
        return row;
    }

    void Highlight(int index)
    {
        if (index < 0 || index >= rows.Count) return;
        if (highlight >= 0 && highlight < rows.Count)
        {
            rows[highlight].Background = Brushes.Transparent;
            if (artLayers.TryGetValue(rows[highlight], out var old)) old.Opacity = 1;
        }
        highlight = index;
        rows[index].Background = UiTheme.Surface3;
        // The picture sits over the row's background: dim it on the highlighted row so the highlight still reads.
        if (artLayers.TryGetValue(rows[index], out var lit)) lit.Opacity = HighlightedArtOpacity;
        rows[index].BringIntoView();
    }
}
