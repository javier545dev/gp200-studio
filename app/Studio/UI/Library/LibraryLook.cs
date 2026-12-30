// Our own (main-fidelity T3, design/editor-signal-flow/04-signal-flow-pro.html .lib): the library panel's look.
// Styles are scoped to the panel by class names (lib-*); buttons come from UiButtons and icons from Icons (Fable review 10-11).
// The window's list of presets on this Mac is restyled here (lib-local) with the pedal list's row (Fable review L5-L6).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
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

    /// <summary>Artboard .cap: 10.5 px, 700, letter-spacing .9 px, uppercase, --tx2.</summary>
    internal static TextBlock Cap(string text) => new()
    {
        Text = text, FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = 0.9, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// Scene badge of a preset row (studio-scene-badges.md S1): a small line icon and the count (4 or 8), --tx3 like the
    /// slot code; the tooltip reads "N escenas" / "N scenes". Not hit-testable, so a click on it is a click on the row.
    /// </summary>
    internal static Control SceneBadge(int count)
    {
        var badge = new StackPanel
        {
            Name = "SceneBadge", Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
            Children =
            {
                Icons.Make(Icons.Scenes, 11, 16, 1.4, UiTheme.Text3),
                new TextBlock { Text = count.ToString(), FontSize = 10.5, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        ToolTip.SetTip(badge, $"{count} {MacText.T("escenas")}");
        return badge;
    }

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

        // Seleccionar (a factory .btn.sm toggle, UiButtons): the App's "ui" colours cover Button only, so the toggle gets them
        // here; pressed = white with dark text (.lib-tools .btn[aria-pressed="true"]).
        S(x => x!.Is<ToggleButton>().Class("lib-toggle"),
            (TemplatedControl.BorderBrushProperty, UiTheme.Line2), (TemplatedControl.BackgroundProperty, UiTheme.Surface2), (TemplatedControl.ForegroundProperty, UiTheme.Text));
        S(x => Presenter(x, "lib-toggle", ":pointerover"), (presenterBg, UiTheme.Surface3), (presenterLine, UiTheme.Line2), (presenterFg, UiTheme.Text));
        S(x => Presenter(x, "lib-toggle", ":pressed"), (presenterBg, UiTheme.Line), (presenterFg, UiTheme.Text));
        S(x => Presenter(x, "lib-toggle", ":disabled"), (presenterBg, Brushes.Transparent), (presenterLine, UiTheme.Line), (presenterFg, UiTheme.Text3));
        S(x => Presenter(x, "lib-toggle", ":checked"), (presenterBg, UiTheme.Text), (presenterLine, UiTheme.Text), (presenterFg, Ink));
        S(x => Presenter(x, "lib-toggle", ":checked", ":pointerover"), (presenterBg, UiTheme.Text), (presenterLine, UiTheme.Text), (presenterFg, Ink));

        // .kebab / .bk-t: borderless, --tx2, --s3 on hover; greyed while the pedal is offline.
        foreach (var cls in new[] { "lib-kebab", "lib-bank" })
        {
            S(x => x!.Is<Button>().Class(cls),
                (TemplatedControl.BackgroundProperty, Brushes.Transparent), (TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                (TemplatedControl.ForegroundProperty, UiTheme.Text2), (Layoutable.MinWidthProperty, 0.0),
                (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            S(x => Presenter(x, cls, ":pointerover"), (presenterBg, UiTheme.Surface3), (presenterFg, UiTheme.Text));
            S(x => Presenter(x, cls, ":pressed"), (presenterBg, UiTheme.Line), (presenterFg, UiTheme.Text));
            S(x => Presenter(x, cls, ":disabled"), (presenterBg, Brushes.Transparent), (presenterFg, UiTheme.Text3));
        }
        // .kebab: 26x22, radius 5; three drawn dots centred (no glyph, so no padding-bottom).
        S(x => x!.Is<Button>().Class("lib-kebab"), (Layoutable.WidthProperty, 26.0), (Layoutable.MinWidthProperty, 26.0), (Layoutable.HeightProperty, 22.0),
            (Layoutable.MinHeightProperty, 22.0), (TemplatedControl.PaddingProperty, new Thickness(0)), (TemplatedControl.CornerRadiusProperty, new CornerRadius(5)),
            (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
        S(x => x!.Is<Button>().Class("lib-bank"), (Layoutable.HeightProperty, 22.0), (Layoutable.MinHeightProperty, 22.0), (TemplatedControl.PaddingProperty, new Thickness(5, 0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(5)), (Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
            (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        S(x => Presenter(x, "lib-bank", ":pointerover"), (presenterBg, UiTheme.Surface2), (presenterFg, UiTheme.Text2));

        // .src button: 28 px, 11.5 px 600, --tx2; pressed = white with dark text, 700.
        S(x => x!.Is<Button>().Class("lib-src"),
            (Layoutable.HeightProperty, 28.0), (Layoutable.MinHeightProperty, 28.0), (Layoutable.MinWidthProperty, 0.0), (TemplatedControl.PaddingProperty, new Thickness(0)),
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

        // .row input[type=checkbox]: 14x14 after 9 px, accent --tx (white box, dark mark), in both lists. Fluent centres the
        // box in a fixed 20 px column, so the control is 20 wide and its margins take those 3 px back on each side.
        S(x => x!.OfType<CheckBox>().Class("lib-check"), (Layoutable.MarginProperty, new Thickness(6, 0, -3, 0)), (Layoutable.MinWidthProperty, 0.0), (Layoutable.MinHeightProperty, 0.0),
            (Layoutable.WidthProperty, 20.0), (Layoutable.HeightProperty, 14.0), (TemplatedControl.PaddingProperty, new Thickness(0)), (Layoutable.VerticalAlignmentProperty, VerticalAlignment.Center));
        Selector Box(Selector? x, params string[] pseudo)
        {
            var s = x!.OfType<CheckBox>().Class("lib-check");
            foreach (var p in pseudo) s = s.Class(p);
            return s.Template().OfType<Border>().Name("NormalRectangle");
        }
        S(x => x!.OfType<CheckBox>().Class("lib-check").Template().OfType<Grid>(), (Layoutable.HeightProperty, 14.0));
        foreach (var state in new[] { Array.Empty<string>(), [":pointerover"], [":pressed"] })
            S(x => Box(x, state), (Layoutable.WidthProperty, 14.0), (Layoutable.HeightProperty, 14.0), (Border.CornerRadiusProperty, new CornerRadius(3)),
                (Border.BackgroundProperty, UiTheme.Text), (Border.BorderBrushProperty, UiTheme.Text2), (Border.BorderThicknessProperty, new Thickness(1)));
        foreach (var state in new[] { new[] { ":checked" }, [":checked", ":pointerover"], [":checked", ":pressed"] })
            S(x => Box(x, state), (Border.BackgroundProperty, UiTheme.Text), (Border.BorderBrushProperty, UiTheme.Text));
        S(x => x!.OfType<CheckBox>().Class("lib-check").Template().OfType<Avalonia.Controls.Shapes.Path>().Name("CheckGlyph"),
            (Avalonia.Controls.Shapes.Shape.FillProperty, Ink));

        // The list on this Mac uses the same .row: 26 px, no outer margin, 3 px left edge; hover --s2; the current
        // (selected) preset --s3 with an amber edge and a bold --tx name, instead of the window's amber-tinted fill.
        S(x => x!.Is<ListBoxItem>().Class("lib-local"),
            (Layoutable.HeightProperty, 26.0), (Layoutable.MinHeightProperty, 26.0), (Layoutable.MarginProperty, new Thickness(0)),
            (TemplatedControl.PaddingProperty, new Thickness(0)), (TemplatedControl.BorderThicknessProperty, new Thickness(3, 0, 0, 0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(0)), (TemplatedControl.BackgroundProperty, Brushes.Transparent),
            (TemplatedControl.BorderBrushProperty, Brushes.Transparent), (TemplatedControl.ForegroundProperty, UiTheme.Text2),
            (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch), (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        Selector Item(Selector? x, params string[] pseudo)
        {
            var s = x!.Is<ListBoxItem>().Class("lib-local");
            foreach (var p in pseudo) s = s.Class(p);
            return s;
        }
        Selector ItemPresenter(Selector? x, params string[] pseudo) => Item(x, pseudo).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter");
        // Each group of the list on this Mac is a bare list: no frame, no padding, as tall as its rows.
        S(x => x!.OfType<ListBox>().Class("lib-group"), (TemplatedControl.BackgroundProperty, Brushes.Transparent), (TemplatedControl.BorderThicknessProperty, new Thickness(0)),
            (TemplatedControl.PaddingProperty, new Thickness(0)), (Layoutable.MarginProperty, new Thickness(0)), (TemplatedControl.ForegroundProperty, UiTheme.Text));
        // .row.sel (checked in select mode): rgba(255, 255, 255, .07); the open preset keeps its own look below.
        S(x => Item(x).Class("sel").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"), (presenterBg, Selected));
        S(x => ItemPresenter(x, ":pointerover"), (presenterBg, UiTheme.Surface2), (presenterLine, Brushes.Transparent));
        S(x => ItemPresenter(x, ":pressed"), (presenterBg, UiTheme.Surface2), (presenterLine, Brushes.Transparent));
        S(x => Item(x, ":pointerover").Descendant().OfType<TextBlock>().Class("nm"), (TextBlock.ForegroundProperty, UiTheme.Text));
        foreach (var state in new[] { new[] { ":selected" }, new[] { ":selected", ":pointerover" }, new[] { ":selected", ":pressed" }, new[] { ":selected", ":focus" } })
        {
            S(x => ItemPresenter(x, state), (presenterBg, UiTheme.Surface3), (presenterLine, UiTheme.Accent), (presenterFg, UiTheme.Text));
            S(x => Item(x, state).Descendant().OfType<TextBlock>().Class("nm"), (TextBlock.ForegroundProperty, UiTheme.Text), (TextBlock.FontWeightProperty, FontWeight.Bold));
        }
        return styles;
    }
}
