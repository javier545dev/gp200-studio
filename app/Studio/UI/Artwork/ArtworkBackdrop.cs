// The picture layer behind a block card, the whole inspector panel or a picker row (odd/tasks/studio-effect-artwork.md S1/S5): the model's
// picture, cover-fitted, under a dark gradient so the labels stay readable on any picture. Nothing is built when the model has no
// picture: the caller keeps its module colour. The layer never takes input.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Gp200.Replica;

internal enum ArtworkStyle
{
    /// <summary>A chain block card: portrait, text at the top (names) and at the bottom (ON/OFF), the picture shows in the middle.</summary>
    Tile,
    /// <summary>The whole inspector panel (header row, knob cards, scene row): text everywhere, so the shade never drops below the contrast floor; see <see cref="ArtworkPanelLayer"/>.</summary>
    Panel,
    /// <summary>A list row of a picker: a wide, 30 px band; the source mark sits at the right.</summary>
    Row,
}

internal static class ArtworkBackdrop
{
    /// <summary>The shade's colour (the app's background family); only its alpha changes along the gradient.</summary>
    internal static readonly Color ShadeColor = Color.Parse("#0B1016");

    /// <summary>Pixel size a picture is decoded at for each style (cards and header at twice their design size for sharp edges, rows at 1x: there can be hundreds).</summary>
    internal static ArtworkSize SizeFor(ArtworkStyle style) => style switch
    {
        ArtworkStyle.Tile => ArtworkSize.ToHeight(256),
        ArtworkStyle.Panel => ArtworkSize.ToWidth(ArtworkPanelLayer.Steps[^1]),
        _ => ArtworkSize.ToWidth(300),
    };

    /// <summary>The knob cards' own surface over the picture (the artboard's Surface1, <see cref="CardAlpha"/> opaque) and the lightest colour the changed-in-scene card gradient reaches.</summary>
    internal static readonly Color CardColor = Color.Parse("#11171F"), ChangedCardTop = Color.Parse("#282823");
    internal const byte CardAlpha = 0xCC;

    /// <summary>Translucent knob card surface used while the panel shows a picture (opaque <c>UiTheme.Surface1</c> otherwise).</summary>
    internal static IBrush CardSurface { get; } = new SolidColorBrush(Color.FromArgb(CardAlpha, CardColor.R, CardColor.G, CardColor.B)).ToImmutable();

    /// <summary>The same for a card the shown scene changes: the amber wash at the top, as <c>InspectorKit.ChangedCard</c>.</summary>
    internal static IBrush ChangedCardSurface { get; } = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.FromArgb(CardAlpha, ChangedCardTop.R, ChangedCardTop.G, ChangedCardTop.B), 0),
            new GradientStop(Color.FromArgb(CardAlpha, CardColor.R, CardColor.G, CardColor.B), 1),
        },
    }.ToImmutable();

    /// <summary>The shade's alpha stops: (offset 0..1 along the gradient, alpha 0..1). Text zones keep the high alpha.</summary>
    internal static IReadOnlyList<(double Offset, double Alpha)> Stops(ArtworkStyle style) => style switch
    {
        // Top 36 % holds the caption and the model name, the bottom 16 % the ON/OFF state; the middle lets the picture through.
        ArtworkStyle.Tile => [(0, 0.88), (0.36, 0.80), (0.52, 0.30), (0.76, 0.30), (0.84, 0.80), (1, 0.90)],
        // Top to bottom: header row, knob cards (their own translucent surface adds shade), hint / scene row. Solid floor 0.82.
        ArtworkStyle.Panel => [(0, 0.88), (0.25, 0.84), (0.7, 0.82), (1, 0.88)],
        _ => [(0, 0.90), (0.6, 0.84), (1, 0.78)],
    };

    /// <summary>Where along the gradient the style puts text: the contrast guard checks these offsets (inclusive ranges).</summary>
    internal static IReadOnlyList<(double From, double To)> TextZones(ArtworkStyle style) => style switch
    {
        ArtworkStyle.Tile => [(0, 0.36), (0.84, 1)],
        _ => [(0, 1)],
    };

    /// <summary>Shade alpha at <paramref name="offset"/> (linear between the stops, like the brush).</summary>
    internal static double AlphaAt(ArtworkStyle style, double offset)
    {
        var stops = Stops(style);
        if (offset <= stops[0].Offset) return stops[0].Alpha;
        for (int i = 1; i < stops.Count; i++)
        {
            if (offset > stops[i].Offset) continue;
            var (o0, a0) = stops[i - 1];
            var (o1, a1) = stops[i];
            return a0 + (a1 - a0) * (offset - o0) / (o1 - o0);
        }
        return stops[^1].Alpha;
    }

    /// <summary>
    /// The lowest WCAG contrast ratio a text colour reaches in the style's text zones over the worst picture (pure white,
    /// the brightest a picture can be): the white picture composited with the shade (and, with <paramref name="onCard"/>, the translucent
    /// knob card over it), against the text colour.
    /// </summary>
    internal static double WorstCaseContrast(ArtworkStyle style, Color text, bool onCard = false)
    {
        double worst = double.MaxValue;
        foreach (var (from, to) in TextZones(style))
            for (int step = 0; step <= 20; step++)
            {
                double alpha = AlphaAt(style, from + (to - from) * step / 20);
                double Mix(byte shade) => 255 * (1 - alpha) + shade * alpha;
                double r = Mix(ShadeColor.R), g = Mix(ShadeColor.G), b = Mix(ShadeColor.B);
                if (onCard)
                {
                    // text on a knob card: the card's surface (lightest colour it reaches) over the shaded picture
                    double a = CardAlpha / 255.0;
                    r = r * (1 - a) + ChangedCardTop.R * a;
                    g = g * (1 - a) + ChangedCardTop.G * a;
                    b = b * (1 - a) + ChangedCardTop.B * a;
                }
                double background = Luminance(r, g, b);
                double foreground = Luminance(text.R, text.G, text.B);
                double hi = Math.Max(background, foreground), lo = Math.Min(background, foreground);
                worst = Math.Min(worst, (hi + 0.05) / (lo + 0.05));
            }
        return worst;
    }

    static double Luminance(double r, double g, double b)
    {
        static double Channel(double value)
        {
            double c = value / 255;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    internal static IBrush Shade(ArtworkStyle style)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = style is ArtworkStyle.Tile or ArtworkStyle.Panel ? new RelativePoint(0, 1, RelativeUnit.Relative) : new RelativePoint(1, 0, RelativeUnit.Relative),
        };
        foreach (var (offset, alpha) in Stops(style))
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(alpha * 255), ShadeColor.R, ShadeColor.G, ShadeColor.B), offset));
        return brush;
    }

    /// <summary>The layer for <paramref name="model"/> from <paramref name="service"/>, or null when there is no picture (so the caller keeps its colour).</summary>
    internal static Border? Create(EffectArtwork service, AlgorithmInfo? model, ArtworkStyle style, string name, CornerRadius corner = default)
    {
        if (service.Load(model, SizeFor(style)) is not { } bitmap) return null;
        return Build(bitmap, style, name, corner);
    }

    internal static Border Build(Bitmap bitmap, ArtworkStyle style, string name, CornerRadius corner = default) => new()
    {
        Name = name,
        IsHitTestVisible = false,
        ClipToBounds = true,
        CornerRadius = corner,
        Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center },
        Child = new Border { Name = name + "Shade", IsHitTestVisible = false, CornerRadius = corner, Background = Shade(style) },
    };

    /// <summary>The picture a layer shows (its brush source), or null.</summary>
    internal static IImage? PictureOf(Border? layer) => (layer?.Background as ImageBrush)?.Source as IImage;

    /// <summary>
    /// Puts a picture behind a list row whose <see cref="Border.Child"/> is <paramref name="content"/>: the row then holds a grid with the
    /// layer under the content, and the row's own padding moves to the content so the picture fills the row. Returns the layer, or null (row untouched).
    /// </summary>
    internal static Border? AttachToRow(EffectArtwork service, Border row, Control content, AlgorithmInfo model, string name)
    {
        var layer = Create(service, model, ArtworkStyle.Row, name, row.CornerRadius);
        if (layer is null) return null;
        content.Margin = row.Padding;
        row.Padding = default;
        row.ClipToBounds = true;
        row.Child = null; // the content moves into the new grid
        row.Child = new Grid { Children = { layer, content } };
        return layer;
    }
}
