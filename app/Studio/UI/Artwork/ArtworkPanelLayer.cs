// The inspector's background picture (odd/tasks/studio-effect-artwork.md S8): the selected model's device drawn whole (the content box of the file,
// Uniform "contain", never cropped) and as large as the panel allows, centred, blurred, at low opacity and faded out towards its edges with an opacity
// mask, so it reads as ambience behind the knob cards and not as a picture. It is a layer behind the padded inspector box: it measures to nothing, so the
// box, the header, the cards and the scene row lay out exactly as without it, and it takes no clicks. Nothing is drawn over the knobs or the labels.
// (The class keeps the name it had in S5, when the picture was also a layer behind the whole panel.)
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class ArtworkPanelLayer : Panel
{
    /// <summary>The blur (Avalonia <see cref="BlurEffect.Radius"/>) and the opacity of the whole stage: ambience, not a picture.</summary>
    internal const double BlurRadius = 14, StageOpacity = 0.45; // user 2026-12-31: more visible than 20 / 0.30

    /// <summary>The stage is the device plus this share of it on every side (columns and rows 1*, 8*, 1*): room for the blur and the fade.</summary>
    internal const double Pad = 0.1;

    ArtworkPanelLayer(ArtworkImage image)
    {
        Name = "InspectorArtLayer";
        Image = image;
        IsHitTestVisible = false;
        image.Name = "InspectorArt";
        Grid.SetRow(image, 1);
        Grid.SetColumn(image, 1);
        Stage = new Grid
        {
            Name = "InspectorArtBackground",
            ColumnDefinitions = new ColumnDefinitions("1*,8*,1*"),
            RowDefinitions = new RowDefinitions("1*,8*,1*"),
            IsHitTestVisible = false,
            Effect = new BlurEffect { Radius = BlurRadius },
            Opacity = StageOpacity,
            OpacityMask = FadeMask(),
            Children = { image },
        };
        Children.Add(Stage);
    }

    /// <summary>The picture inside the stage (its name is <c>InspectorArt</c>).</summary>
    internal ArtworkImage Image { get; }

    /// <summary>The blurred, faded part of the layer (its name is <c>InspectorArtBackground</c>): the device plus its fade margin, centred in the panel and always inside it.</summary>
    internal Grid Stage { get; }

    /// <summary>Opaque in the middle, fully transparent at the stage's edge: the picture has no hard edge, and a device cut by the file's own edge shows no cut.</summary>
    internal static IBrush FadeMask() => new RadialGradientBrush
    {
        Center = RelativePoint.Center,
        GradientOrigin = RelativePoint.Center,
        RadiusX = RelativeScalar.Middle,
        RadiusY = RelativeScalar.Middle,
        GradientStops =
        {
            new GradientStop(Colors.White, 0),
            new GradientStop(Color.FromArgb(0xE6, 255, 255, 255), 0.65),
            new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
        },
    };

    /// <summary>
    /// Where the stage goes in a panel of <paramref name="panel"/> and for a device whose content box is <paramref name="crop"/> pixels: the largest rectangle
    /// of the device's aspect that fits (contain), centred. The device itself is the stage less <see cref="Pad"/> on every side, so it is inside the panel too.
    /// Empty when either size is empty.
    /// </summary>
    internal static Rect StageIn(Size panel, Size crop) => ArtworkImage.Place(panel, crop);

    protected override Size MeasureOverride(Size availableSize)
    {
        Stage.Measure(availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var rect = StageIn(finalSize, Image.SourceRect.Size);
        if (rect.Width <= 0 || rect.Height <= 0) rect = default;
        Stage.Arrange(rect);
        return finalSize;
    }

    /// <summary>The layer for <paramref name="model"/>, or null when it has no picture (the caller keeps today's plain inspector). <paramref name="panel"/> is a first estimate of the panel's size; the image corrects its decode once laid out.</summary>
    internal static ArtworkPanelLayer? Create(EffectArtwork service, AlgorithmInfo? model, Size panel, double scaling = 1)
    {
        var estimate = panel.Width > 0 && panel.Height > 0 ? new Size(panel.Width * (1 - 2 * Pad), panel.Height * (1 - 2 * Pad)) : new Size(640, 200);
        var image = ArtworkImage.Create(service, model, estimate, scaling, "InspectorArt");
        return image is null ? null : new ArtworkPanelLayer(image);
    }
}
