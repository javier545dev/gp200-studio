// Where a model picture goes in the lists (odd/tasks/studio-effect-artwork.md S6): a small Uniform thumbnail in a column of its own at the
// left of a picker / Efectos row. (The file keeps the name it had in S1-S5, when the picture was a shaded backdrop; nothing is shaded
// or placed behind text any more: the image is a sibling of the labels, never under them.)
using Avalonia;
using Avalonia.Controls;

namespace Gp200.Replica;

internal static class ArtworkBackdrop
{
    /// <summary>Width of the thumbnail column of a 30 px list row (the picture's area is this less <see cref="ThumbMargin"/>); the column is reserved for every row, so the names line up whether or not a model has a picture.</summary>
    internal const double ThumbColumn = 44;

    /// <summary>The room around the thumbnail inside its column: 3 px above and below, 6 px before the name.</summary>
    internal static readonly Thickness ThumbMargin = new(0, 3, 6, 3);

    static readonly Size ThumbArea = new(ThumbColumn - 6, 24);

    /// <summary>
    /// Puts the model's picture in <paramref name="column"/> of a list row's grid and returns it, or returns null (row untouched) when the model has none.
    /// </summary>
    internal static ArtworkImage? AttachThumb(EffectArtwork service, Grid grid, int column, AlgorithmInfo model, string name)
    {
        var image = ArtworkImage.Create(service, model, ThumbArea, TopLevel.GetTopLevel(grid)?.RenderScaling ?? 2, name);
        if (image is null) return null;
        image.Margin = ThumbMargin;
        Grid.SetColumn(image, column);
        grid.Children.Add(image);
        return image;
    }
}
