using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>
/// Vertical splitter between the library column and the content (main-fidelity L6), in the language of the flow /
/// inspector splitter (<see cref="EditorWorkspace"/>): a thin Surface1 bar with a line, a 3 x 40 grip that lights up on
/// hover, focus or drag, and a wider transparent hit area. Drag: 240-480 px; double click or Enter: 288; Left / Right
/// move 16 px (48 with Shift), Home / End go to the limits.
/// </summary>
internal sealed class LibrarySplitter
{
    internal const double MinWidth = 240, MaxWidth = 480, DefaultWidth = UiTheme.LibraryWidth, BarWidth = 8;

    readonly Func<double> width;
    readonly Action<double> resize;
    readonly Border grip = new()
    {
        Width = 3, Height = 40, CornerRadius = new CornerRadius(2), Background = UiTheme.Line2,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
    };
    bool dragging;
    double dragStartX, dragStartWidth;

    /// <summary>The bar, on the right edge of the library's grid column (the column width includes it).</summary>
    internal Border Bar { get; }
    /// <summary>The transparent hit area over the bar and past it into the content; same column, above its neighbours.</summary>
    internal Border Hit { get; }

    internal LibrarySplitter(Func<double> width, Action<double> resize)
    {
        this.width = width;
        this.resize = resize;
        var cursor = new Cursor(StandardCursorType.SizeWestEast);
        Bar = new Border
        {
            Name = "LibrarySplitter", Width = BarWidth, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line,
            BorderThickness = new Thickness(0, 0, 1, 0), Focusable = true, Cursor = cursor, Child = grip,
        };
        Avalonia.Automation.AutomationProperties.SetName(Bar, MacText.T("Cambiar el ancho de la lista de presets"));
        ToolTip.SetTip(Bar, MacText.T("Arrastra para cambiar el ancho · doble clic: ancho inicial"));
        // 20 px wide: the bar and 12 px into the content (the workspace's own 16 px margin keeps its controls clear).
        Hit = new Border
        {
            Name = "LibrarySplitterHit", Background = Brushes.Transparent, Width = BarWidth + 12, Margin = new Thickness(0, 0, -12, 0),
            Cursor = cursor, ZIndex = 10,
        };
        foreach (var target in new Control[] { Bar, Hit })
        {
            target.PointerEntered += (_, _) => PaintGrip();
            target.PointerExited += (_, _) => PaintGrip();
            target.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(target).Properties.IsLeftButtonPressed) return;
                if (e.ClickCount >= 2) { Reset(); e.Handled = true; return; }
                dragging = true;
                dragStartX = PointerX(target, e);
                dragStartWidth = width();
                e.Pointer.Capture(target);
                Bar.Focus();
                PaintGrip();
                e.Handled = true;
            };
            target.PointerMoved += (_, e) =>
            {
                if (dragging) Set(dragStartWidth + PointerX(target, e) - dragStartX);
            };
            target.PointerReleased += (_, e) =>
            {
                if (!dragging) return;
                dragging = false;
                e.Pointer.Capture(null);
                PaintGrip();
            };
            target.PointerCaptureLost += (_, _) => { dragging = false; PaintGrip(); };
        }
        Bar.GotFocus += (_, _) => PaintGrip();
        Bar.LostFocus += (_, _) => PaintGrip();
        Bar.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            double step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 48 : 16;
            switch (e.Key)
            {
                case Key.Right: Set(width() + step); break;
                case Key.Left: Set(width() - step); break;
                case Key.Home: Set(MinWidth); break;
                case Key.End: Set(MaxWidth); break;
                case Key.Enter: Reset(); break;
                default: return;
            }
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>Shows or hides the bar and its hit area with the library.</summary>
    internal bool IsVisible
    {
        set => Bar.IsVisible = Hit.IsVisible = value;
    }

    // The window does not move while dragging (the bar does): measure the pointer against it.
    static double PointerX(Control target, PointerEventArgs e) => e.GetPosition(TopLevel.GetTopLevel(target) ?? (Visual)target).X;

    internal static double Clamp(double value) => Math.Clamp(Math.Round(value), MinWidth, MaxWidth);

    void Set(double value) => resize(Clamp(value));

    void Reset() => resize(DefaultWidth);

    void PaintGrip() => grip.Background = dragging || Bar.IsPointerOver || Hit.IsPointerOver || Bar.IsFocused ? UiTheme.Text : UiTheme.Line2;
}
