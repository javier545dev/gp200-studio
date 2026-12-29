// Our own (main-fidelity T3, design/editor-signal-flow/04-signal-flow-pro.html .lib): the library panel's look.
// Styles are scoped to the panel by class names (lib-*), so the window's own list of presets on this Mac keeps its look.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Gp200.Replica;

internal static class LibraryLook
{
    /// <summary>Artboard "#0a0e13": text on the white pressed segment.</summary>
    internal static readonly IBrush Ink = Brush.Parse("#0A0E13");
    /// <summary>Artboard ".row.sel": rgba(255, 255, 255, .07).</summary>
    static readonly IBrush Selected = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));

    // 24x24 stroke icons (artboard .ic: 14 px, stroke 1.5, round caps).
    internal const string History = "M3 12a9 9 0 1 0 3-6.7L3 8 M3 3v5h5 M12 7v5l3 2";
    internal const string Collapse = "M11 17l-5-5 5-5 M18 17l-5-5 5-5";
    internal const string Pedal = "M4 6h16a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1z M8 10a2 2 0 1 0 0 4a2 2 0 1 0 0-4z M16 10a2 2 0 1 0 0 4a2 2 0 1 0 0-4z";
    internal const string Laptop = "M5 5h14a1 1 0 0 1 1 1v10H4V6a1 1 0 0 1 1-1z M2 19h20";
    internal const string Chevron = "M9 6l6 6-6 6";

    /// <summary>A stroke icon drawn on a 24-unit grid, shown at <paramref name="size"/> px; its stroke follows the text colour.</summary>
    internal static Control Icon(string data, double size = 14)
    {
        var path = new Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = 1.5 * 24 / size,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        };
        path.Bind(Shape.StrokeProperty, path.GetObservable(TextElement.ForegroundProperty));
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>Icon and label side by side (artboard .btn.ico, gap 5-6 px).</summary>
    internal static StackPanel IconText(string icon, string text, double gap = 6) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = gap,
        VerticalAlignment = VerticalAlignment.Center,
        Children = { Icon(icon), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
    };

    /// <summary>Artboard .cap: 10.5 px, 700, letter-spacing .9 px, uppercase, --tx2.</summary>
    internal static TextBlock Cap(string text) => new()
    {
        Text = text, FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = 0.9, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center,
    };

    internal static Styles CreateStyles()
    {
        var styles = new Styles();
        void S(Func<Selector?, Selector> selector, params (AvaloniaProperty Property, object? Value)[] setters)
        {
            var style = new Style(selector);
            foreach (var (property, value) in setters) style.Setters.Add(new Setter(property, value));
            styles.Add(style);
        }
        Selector Presenter(Selector? x, string cls, params string[] pseudo)
        {
            var s = x!.Is<Button>().Class(cls);
            foreach (var p in pseudo) s = s.Class(p);
            return s.Template().OfType<ContentPresenter>().Name("PART_ContentPresenter");
        }
        var presenterBg = ContentPresenter.BackgroundProperty;
        var presenterFg = ContentPresenter.ForegroundProperty;
        var presenterLine = ContentPresenter.BorderBrushProperty;

        // .btn.sm: 24 px high, 0 9 px, 11.5 px 600, radius 6, --s2 on --line2.
        S(x => x!.Is<Button>().Class("lib-sm"),
            (Layoutable.MinHeightProperty, 24.0), (Layoutable.HeightProperty, 24.0), (TemplatedControl.PaddingProperty, new Thickness(9, 0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(6)), (TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            (TemplatedControl.BorderBrushProperty, UiTheme.Line2), (TemplatedControl.BackgroundProperty, UiTheme.Surface2),
            (TemplatedControl.ForegroundProperty, UiTheme.Text), (TemplatedControl.FontSizeProperty, 11.5), (TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
            (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center), (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
        S(x => Presenter(x, "lib-sm", ":pointerover"), (presenterBg, UiTheme.Surface3), (presenterLine, UiTheme.Line2), (presenterFg, UiTheme.Text));
        S(x => Presenter(x, "lib-sm", ":pressed"), (presenterBg, UiTheme.Line), (presenterFg, UiTheme.Text));
        S(x => Presenter(x, "lib-sm", ":disabled"), (presenterBg, Brushes.Transparent), (presenterLine, UiTheme.Line), (presenterFg, UiTheme.Text3));
        // .lib-tools .btn[aria-pressed="true"]: white with dark text.
        S(x => Presenter(x, "lib-sm", ":checked"), (presenterBg, UiTheme.Text), (presenterLine, UiTheme.Text), (presenterFg, Ink));
        S(x => Presenter(x, "lib-sm", ":checked", ":pointerover"), (presenterBg, UiTheme.Text), (presenterLine, UiTheme.Text), (presenterFg, Ink));

        // .ib.libhide / .kebab / .bk-t: borderless, --tx2, --s3 on hover.
        foreach (var cls in new[] { "lib-ib", "lib-kebab", "lib-bank" })
        {
            S(x => x!.Is<Button>().Class(cls),
                (TemplatedControl.BackgroundProperty, Brushes.Transparent), (TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                (TemplatedControl.ForegroundProperty, UiTheme.Text2), (Layoutable.MinHeightProperty, 0.0), (Layoutable.MinWidthProperty, 0.0),
                (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            S(x => Presenter(x, cls, ":pointerover"), (presenterBg, UiTheme.Surface3), (presenterFg, UiTheme.Text));
            S(x => Presenter(x, cls, ":pressed"), (presenterBg, UiTheme.Line), (presenterFg, UiTheme.Text));
        }
        S(x => x!.Is<Button>().Class("lib-ib"), (Layoutable.WidthProperty, 24.0), (Layoutable.HeightProperty, 24.0), (TemplatedControl.PaddingProperty, new Thickness(0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(6)), (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
        S(x => x!.Is<Button>().Class("lib-kebab"), (Layoutable.WidthProperty, 26.0), (Layoutable.HeightProperty, 22.0), (TemplatedControl.PaddingProperty, new Thickness(0, 0, 0, 5)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(5)), (TemplatedControl.FontSizeProperty, 15.0), (TemplatedControl.FontWeightProperty, FontWeight.ExtraBold),
            (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
        S(x => x!.Is<Button>().Class("lib-bank"), (Layoutable.HeightProperty, 22.0), (TemplatedControl.PaddingProperty, new Thickness(5, 0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(5)), (Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
            (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        S(x => Presenter(x, "lib-bank", ":pointerover"), (presenterBg, UiTheme.Surface2), (presenterFg, UiTheme.Text2));

        // .src button: 28 px, 11.5 px 600, --tx2; pressed = white with dark text, 700.
        S(x => x!.Is<Button>().Class("lib-src"),
            (Layoutable.HeightProperty, 28.0), (Layoutable.MinHeightProperty, 28.0), (TemplatedControl.PaddingProperty, new Thickness(0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(0)), (TemplatedControl.BorderThicknessProperty, new Thickness(0)),
            (TemplatedControl.BackgroundProperty, Brushes.Transparent), (TemplatedControl.ForegroundProperty, UiTheme.Text2),
            (TemplatedControl.FontSizeProperty, 11.5), (TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
            (Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch), (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
            (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        S(x => Presenter(x, "lib-src", ":pointerover"), (presenterBg, UiTheme.Surface2), (presenterFg, UiTheme.Text));
        S(x => x!.Is<Button>().Class("lib-src").Class(":checked"), (TemplatedControl.FontWeightProperty, FontWeight.Bold));
        S(x => Presenter(x, "lib-src", ":checked"), (presenterBg, UiTheme.Text), (presenterFg, Ink));
        S(x => Presenter(x, "lib-src", ":checked", ":pointerover"), (presenterBg, UiTheme.Text), (presenterFg, Ink));
        S(x => Presenter(x, "lib-src", ":checked", ":pressed"), (presenterBg, UiTheme.Text), (presenterFg, Ink));

        // .lib-tools input: 26 px, 0 9 px, radius 7, --line2 on --bg, 12 px; placeholder --tx3.
        S(x => x!.OfType<TextBox>().Class("lib-search"),
            (Layoutable.MinHeightProperty, 26.0), (Layoutable.HeightProperty, 26.0), (TemplatedControl.PaddingProperty, new Thickness(9, 0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(7)), (TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            (TemplatedControl.BackgroundProperty, UiTheme.Bg), (TemplatedControl.BorderBrushProperty, UiTheme.Line2),
            (TemplatedControl.ForegroundProperty, UiTheme.Text), (TemplatedControl.FontSizeProperty, 12.0), (TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        S(x => x!.OfType<TextBox>().Class("lib-search").Class(":pointerover").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, UiTheme.Bg), (Border.BorderBrushProperty, UiTheme.Text3));
        S(x => x!.OfType<TextBox>().Class("lib-search").Class(":focus").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, UiTheme.Bg), (Border.BorderBrushProperty, UiTheme.Text2), (Border.BorderThicknessProperty, new Thickness(1)));
        S(x => x!.OfType<TextBox>().Class("lib-search").Template().OfType<TextBlock>().Name("PART_Watermark"), (TextBlock.ForegroundProperty, UiTheme.Text3));
        S(x => x!.OfType<TextBox>().Class("lib-search").Class(":focus").Template().OfType<TextBlock>().Name("PART_Watermark"), (TextBlock.ForegroundProperty, UiTheme.Text3));

        // .row: 26 px, 3 px left border; hover --s2; current --s3 with an amber edge; selected rows lighter.
        S(x => x!.OfType<Border>().Class("lib-row"), (Border.BackgroundProperty, Brushes.Transparent), (Border.BorderBrushProperty, Brushes.Transparent));
        S(x => x!.OfType<Border>().Class("lib-row").Class(":pointerover"), (Border.BackgroundProperty, UiTheme.Surface2));
        S(x => x!.OfType<Border>().Class("lib-row").Class("sel"), (Border.BackgroundProperty, Selected));
        S(x => x!.OfType<Border>().Class("lib-row").Class("drop"), (Border.BackgroundProperty, UiTheme.Surface3), (Border.BorderBrushProperty, UiTheme.Text));
        S(x => x!.OfType<Border>().Class("lib-row").Class("cur"), (Border.BackgroundProperty, UiTheme.Surface3), (Border.BorderBrushProperty, UiTheme.Accent));
        S(x => x!.OfType<TextBlock>().Class("nm"), (TextBlock.ForegroundProperty, UiTheme.Text2));
        S(x => x!.OfType<Border>().Class("lib-row").Class(":pointerover").Descendant().OfType<TextBlock>().Class("nm"), (TextBlock.ForegroundProperty, UiTheme.Text));
        return styles;
    }
}
