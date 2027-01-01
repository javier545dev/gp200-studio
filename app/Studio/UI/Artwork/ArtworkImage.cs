// A model picture drawn whole in its own area (odd/tasks/studio-effect-artwork.md S6): only the device (the content box of the file, see
// ArtworkContent), scaled Uniform ("contain") and centred, so it is never cropped, never stretched and never sits under text. The control
// has no background and no shade: what is behind it is the card, the tile or the row that holds it. A white-background file is drawn on a
// neutral rounded tile (the device on a bright hole would look wrong on the dark surfaces).
// The picture is decoded at the size its area needs (one of a few steps, so a window drag does not decode on every frame); the service
// caches every (file, width) pair and the content box of every file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Gp200.Replica;

internal sealed class ArtworkImage : Control
{
    /// <summary>Pixel widths a picture is decoded at, smallest first (the last is the upstream width: never upscaled past it).</summary>
    internal static readonly int[] Steps = [192, ArtworkContent.AnalysisWidth, 384, 576, 864, 1148];

    /// <summary>Width/height of the upstream pictures; used to size the decode before the picture's own size is known.</summary>
    internal const double PictureAspect = 1148.0 / 580;

    /// <summary>The neutral tile under a white-background picture, and the room it leaves around the device.</summary>
    internal static readonly IBrush NeutralTile = new SolidColorBrush(Color.Parse("#E4E7EC")).ToImmutable();
    internal const double TilePadding = 6, TileCorner = 8;

    readonly EffectArtwork service;
    readonly AlgorithmInfo model;
    Bitmap bitmap;
    int decodedWidth;

    ArtworkImage(EffectArtwork service, AlgorithmInfo model, Bitmap bitmap, ArtworkContent content, int decodedWidth)
    {
        this.service = service;
        this.model = model;
        this.bitmap = bitmap;
        Content = content;
        this.decodedWidth = decodedWidth;
        DecodeCount = 1;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    /// <summary>The part of the file that is shown, as fractions of it.</summary>
    internal ArtworkContent Content { get; }

    /// <summary>The decoded picture the control draws now.</summary>
    internal Bitmap Picture => bitmap;

    /// <summary>Pixel width of the picture held now, and how many times a decode was asked for (tests).</summary>
    internal int DecodedWidth => decodedWidth;
    internal int DecodeCount { get; private set; }

    /// <summary>The content box in pixels of the decoded bitmap: what is drawn, whole.</summary>
    internal Rect SourceRect => SourceRectOf(bitmap.PixelSize);

    Rect SourceRectOf(PixelSize size) => new(Content.X * size.Width, Content.Y * size.Height, Content.Width * size.Width, Content.Height * size.Height);

    double Inset => Content.WhiteBackground ? TilePadding : 0;

    /// <summary>Where the picture is drawn, in the control's own coordinates: the whole crop, Uniform in the area (less the tile's padding).</summary>
    internal Rect Placement => PlacementIn(Bounds.Size);

    Rect PlacementIn(Size area)
    {
        var inner = new Size(Math.Max(0, area.Width - 2 * Inset), Math.Max(0, area.Height - 2 * Inset));
        var placed = Place(inner, SourceRect.Size);
        return placed.Width <= 0 || placed.Height <= 0 ? default : placed.Translate(new Vector(Inset, Inset));
    }

    /// <summary>Uniform ("contain") placement of a crop of <paramref name="crop"/> pixels in <paramref name="area"/>: the largest undistorted rectangle that fits, centred. Empty when either is empty.</summary>
    internal static Rect Place(Size area, Size crop)
    {
        if (area.Width <= 0 || area.Height <= 0 || crop.Width <= 0 || crop.Height <= 0) return default;
        double scale = Math.Min(area.Width / crop.Width, area.Height / crop.Height);
        double width = crop.Width * scale, height = crop.Height * scale;
        return new Rect((area.Width - width) / 2, (area.Height - height) / 2, width, height);
    }

    /// <summary>The smallest decode step that keeps a crop drawn <paramref name="placement"/> device-independent pixels wide sharp on a screen of <paramref name="scaling"/>; a middle step while the size is not known yet.</summary>
    internal static int WantedWidth(Size placement, double cropWidth, double scaling)
    {
        if (placement.Width <= 0 || placement.Height <= 0 || cropWidth <= 0) return Steps[2];
        double need = placement.Width * Math.Max(scaling, 1) / cropWidth;
        foreach (int step in Steps)
            if (step >= need) return step;
        return Steps[^1];
    }

    /// <summary>The decode width for a picture that is not decoded yet, guessing its size from the upstream aspect.</summary>
    static int WantedFor(Size area, ArtworkContent content, double scaling)
    {
        double inset = content.WhiteBackground ? TilePadding : 0;
        var placed = Place(new Size(Math.Max(0, area.Width - 2 * inset), Math.Max(0, area.Height - 2 * inset)),
            new Size(content.Width * PictureAspect, content.Height));
        return WantedWidth(placed.Size, content.Width, scaling);
    }

    /// <summary>True when a picture decoded at <paramref name="decoded"/> should be decoded again for <paramref name="wanted"/>: it would be upscaled, or it is more than one and a half times what is needed (a neighbouring step never triggers it).</summary>
    internal static bool NeedsDecode(int decoded, int wanted) => decoded <= 0 || wanted > decoded || decoded > wanted * 1.5;

    /// <summary>The image for <paramref name="model"/>, or null when it has no readable picture (the caller keeps its plain look). <paramref name="area"/> is a first estimate of the space it gets; <see cref="Fit"/> corrects it once laid out.</summary>
    internal static ArtworkImage? Create(EffectArtwork service, AlgorithmInfo? model, Size area, double scaling = 1, string? name = null)
    {
        if (model is null || service.ResolvePath(model) is not { } path) return null;
        var content = service.ContentOf(path);
        int width = WantedFor(area, content, scaling);
        if (service.Load(path, ArtworkSize.ToWidth(width)) is not { } bitmap) return null;
        var image = new ArtworkImage(service, model, bitmap, content, width) { Name = name };
        image.SizeChanged += (_, e) => image.Fit(e.NewSize, TopLevel.GetTopLevel(image)?.RenderScaling ?? 1);
        return image;
    }

    /// <summary>Decodes again only when <see cref="NeedsDecode"/> says the area changed a lot; a failed decode keeps the picture on screen.</summary>
    internal void Fit(Size area, double scaling)
    {
        var placed = PlacementIn(area);
        int wanted = WantedWidth(placed.Size, Content.Width, scaling);
        if (!NeedsDecode(decodedWidth, wanted)) return;
        DecodeCount++;
        if (service.Load(model, ArtworkSize.ToWidth(wanted)) is not { } next) return;
        bitmap = next;
        decodedWidth = wanted;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var placed = Placement;
        if (placed.Width <= 0 || placed.Height <= 0) return;
        if (Content.WhiteBackground) context.DrawRectangle(NeutralTile, null, new RoundedRect(new Rect(Bounds.Size), TileCorner));
        context.DrawImage(bitmap, SourceRect, placed);
    }
}
