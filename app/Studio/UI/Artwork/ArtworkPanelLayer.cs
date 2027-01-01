// The inspector's picture tile (odd/tasks/studio-effect-artwork.md S6): a rounded tile at the left of the knob cards with the selected
// model's device drawn whole in it (Uniform, never cropped). It has a place of its own in the inspector's layout, so nothing is drawn
// over the picture and the picture is not drawn over any text or knob: there is no shade and the cards keep their opaque surface.
// (The class keeps the name it had in S5, when the picture was a layer behind the whole panel.)
using Avalonia;
using Avalonia.Controls;

namespace Gp200.Replica;

internal sealed class ArtworkPanelLayer : Border
{
    /// <summary>Room between the tile and the knob cards.</summary>
    internal const double Gap = 12;

    /// <summary>The narrowest the tile gets before it is hidden, and the width a knob card (or, with no cards, the EQ graph) keeps before the tile gives way.</summary>
    internal const double HideBelow = 110, CardRoom = 116, GraphRoom = 360;

    /// <summary>Inner room between the tile's edge and the device.</summary>
    internal const double Inner = 12;

    ArtworkPanelLayer(ArtworkImage image)
    {
        Name = "InspectorArtTile";
        Image = image;
        Child = image;
        Padding = new Thickness(Inner);
        Background = UiTheme.Surface1;
        BorderBrush = UiTheme.Line;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        ClipToBounds = true;
        IsHitTestVisible = false;
        Margin = new Thickness(0, 8, Gap, 8);
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
    }

    /// <summary>The picture inside the tile (its name is <c>InspectorArt</c>).</summary>
    internal ArtworkImage Image { get; }

    /// <summary>The tile's width for an inspector of <paramref name="inspectorWidth"/> device-independent pixels: 28 % of it, 130 to 280 (210 while the width is not known).</summary>
    internal static double WidthFor(double inspectorWidth) => inspectorWidth > 0 ? Math.Clamp(Math.Round(inspectorWidth * 0.28), 130, 280) : 210;

    /// <summary>The tile is never taller than this times its width (the device pictures are about twice as wide as tall): a tall inspector centres it instead of stretching an empty tile.</summary>
    internal const double MaxHeightPerWidth = 0.78;

    /// <summary>The tile for <paramref name="model"/>, or null when it has no picture (the caller keeps today's plain inspector).</summary>
    internal static ArtworkPanelLayer? Create(EffectArtwork service, AlgorithmInfo? model, double inspectorWidth, double scaling = 1)
    {
        double width = WidthFor(inspectorWidth);
        var image = ArtworkImage.Create(service, model, new Size(width - 2 * Inner - 2, 150), scaling, "InspectorArt");
        if (image is null) return null;
        return new ArtworkPanelLayer(image) { Width = width, MaxHeight = width * MaxHeightPerWidth };
    }
}
