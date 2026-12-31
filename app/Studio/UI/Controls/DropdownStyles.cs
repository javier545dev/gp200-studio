// The ComboBox dropdown in the look of HeaderMenu (odd/tasks/studio-custom-dropdowns.md S3): surface 1, 1 px line 2 border,
// radius 10, the same shadow, 30 px rows (12.5/600 label, radius 6), hover = surface 3, the chosen row lifted (surface 2) with
// the 3 px amber edge. Only colours and measures: the ComboBox itself, its selection and its keyboard handling stay Avalonia's.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Gp200.Replica;

/// <summary>Styles for the dropdown of every <see cref="ComboBox"/>; one instance lives in the application's styles.</summary>
internal sealed class DropdownStyles : Styles
{
    internal DropdownStyles()
    {
        // A row: HeaderMenu.Row (30 high, 10 px sides, radius 6, 12.5/600, text 2).
        Add(x => x!.OfType<ComboBoxItem>(),
            (Layoutable.HeightProperty, HeaderMenu.RowHeight), (Layoutable.MinHeightProperty, HeaderMenu.RowHeight),
            (TemplatedControl.PaddingProperty, new Thickness(10, 0)), (TemplatedControl.CornerRadiusProperty, new CornerRadius(6)),
            (TemplatedControl.FontSizeProperty, 12.5), (TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
            (TemplatedControl.ForegroundProperty, UiTheme.Text2), (TemplatedControl.BackgroundProperty, Brushes.Transparent),
            (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        Add(x => Presenter(x, null), (ContentPresenter.BackgroundProperty, Brushes.Transparent), (ContentPresenter.ForegroundProperty, UiTheme.Text2),
            (ContentPresenter.BorderThicknessProperty, new Thickness(0)), (ContentPresenter.CornerRadiusProperty, new CornerRadius(6)));
        // Chosen: lifted (surface 2), bright, amber edge. Hover and press go one step from there, as the HeaderMenu rows do.
        Add(x => Presenter(x, ":selected"), (ContentPresenter.BackgroundProperty, UiTheme.Surface2), (ContentPresenter.ForegroundProperty, UiTheme.Text),
            (ContentPresenter.BorderBrushProperty, UiTheme.Accent), (ContentPresenter.BorderThicknessProperty, new Thickness(3, 0, 0, 0)));
        Add(x => Presenter(x, ":pointerover"), (ContentPresenter.BackgroundProperty, UiTheme.Surface3), (ContentPresenter.ForegroundProperty, UiTheme.Text));
        Add(x => Presenter(x, ":selected:pointerover"), (ContentPresenter.BackgroundProperty, UiTheme.Surface3), (ContentPresenter.ForegroundProperty, UiTheme.Text),
            (ContentPresenter.BorderBrushProperty, UiTheme.Accent), (ContentPresenter.BorderThicknessProperty, new Thickness(3, 0, 0, 0)));
        Add(x => Presenter(x, ":pressed"), (ContentPresenter.BackgroundProperty, UiTheme.Surface2), (ContentPresenter.ForegroundProperty, UiTheme.Text));
        Add(x => Presenter(x, ":selected:pressed"), (ContentPresenter.BackgroundProperty, UiTheme.Surface2), (ContentPresenter.ForegroundProperty, UiTheme.Text),
            (ContentPresenter.BorderBrushProperty, UiTheme.Accent), (ContentPresenter.BorderThicknessProperty, new Thickness(3, 0, 0, 0)));
        Add(x => Presenter(x, ":disabled"), (ContentPresenter.ForegroundProperty, UiTheme.Text3));
    }

    static Selector Presenter(Selector? x, string? pseudo)
    {
        var item = x!.OfType<ComboBoxItem>();
        if (pseudo is not null)
            foreach (var part in pseudo.Split(':', StringSplitOptions.RemoveEmptyEntries)) item = item.Class(":" + part);
        return item.Template().OfType<ContentPresenter>().Name("PART_ContentPresenter");
    }

    void Add(Func<Selector?, Selector> selector, params (AvaloniaProperty Property, object? Value)[] setters)
    {
        var style = new Style(selector);
        foreach (var (property, value) in setters) style.Setters.Add(new Setter(property, value));
        base.Add(style);
    }

    static bool frameHandlerAdded;

    /// <summary>
    /// The dropdown frame (the template's "PopupBorder") in HeaderMenu's Frame look. The Fluent template sets its colours, radius and
    /// padding from theme resources at template priority, which a style cannot override, so they are set as local values when the
    /// ComboBox's template is applied.
    /// </summary>
    static void StyleFrame(ComboBox combo, TemplateAppliedEventArgs e)
    {
        if (e.NameScope.Find<Border>("PopupBorder") is { } frame)
        {
            frame.Background = UiTheme.Surface1;
            frame.BorderBrush = UiTheme.Line2;
            frame.BorderThickness = new Thickness(1);
            frame.CornerRadius = new CornerRadius(10);
            frame.Padding = new Thickness(4);
            frame.BoxShadow = HeaderMenu.Shadow;
        }
        if (e.NameScope.Find<ItemsPresenter>("PART_ItemsPresenter") is { } items) items.Margin = new Thickness(0);
    }

    /// <summary>Adds the dropdown style to the application once (it is theme-wide, not per window).</summary>
    internal static void Install()
    {
        if (!frameHandlerAdded)
        {
            frameHandlerAdded = true;
            TemplatedControl.TemplateAppliedEvent.AddClassHandler<ComboBox>(StyleFrame);
        }
        if (Application.Current is not { } app || app.Styles.OfType<DropdownStyles>().Any()) return;
        app.Styles.Add(new DropdownStyles());
    }
}
