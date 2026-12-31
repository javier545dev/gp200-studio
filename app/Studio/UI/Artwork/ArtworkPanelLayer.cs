// The picture behind the whole inspector panel (odd/tasks/studio-effect-artwork.md S5): the selected model's picture, UniformToFill and
// anchored to the left (the upstream 1148x580 pictures draw the device on the left over a white background), under the panel shade of
// ArtworkBackdrop. It is decoded at the panel's pixel size, not at the picture's: one of a few steps, so a window drag does not decode on
// every frame; it only decodes again when the panel outgrows the decoded picture or needs less than two thirds of it (the service caches both).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Gp200.Replica;

internal sealed class ArtworkPanelLayer : Border
{
    /// <summary>Pixel widths a picture is decoded at (the last is the upstream width: never upscaled past it).</summary>
    internal static readonly int[] Steps = [384, 576, 864, 1148];

    /// <summary>Width/height of the upstream pictures; UniformToFill needs the width that also covers the panel's height.</summary>
    internal const double PictureAspect = 1148.0 / 580;

    readonly EffectArtwork service;
    readonly AlgorithmInfo model;
    readonly ImageBrush brush;
    int decodedWidth;

    ArtworkPanelLayer(EffectArtwork service, AlgorithmInfo model, ImageBrush brush)
    {
        this.service = service;
        this.model = model;
        this.brush = brush;
        Name = "InspectorArt";
        IsHitTestVisible = false;
        ClipToBounds = true;
        Background = brush;
        Child = new Border { Name = "InspectorArtShade", IsHitTestVisible = false, Background = ArtworkBackdrop.Shade(ArtworkStyle.Panel) };
    }

    /// <summary>Pixel width the picture should be decoded at for a panel of <paramref name="panel"/> device-independent pixels (the smallest step that covers it).</summary>
    internal static int WantedWidth(Size panel, double scaling)
    {
        if (panel.Width <= 0 || panel.Height <= 0) return Steps[2]; // not laid out yet: a middle step, corrected by the first real size
        double need = Math.Max(panel.Width, panel.Height * PictureAspect) * Math.Max(scaling, 1);
        foreach (int step in Steps)
            if (step >= need) return step;
        return Steps[^1];
    }

    /// <summary>True when a picture decoded at <paramref name="decoded"/> should be decoded again for <paramref name="wanted"/>: it would be upscaled, or it is more than one and a half times what is needed (a neighbouring step never triggers it).</summary>
    internal static bool NeedsDecode(int decoded, int wanted) => decoded <= 0 || wanted > decoded || decoded > wanted * 1.5;

    /// <summary>Pixel width of the picture the brush holds now, and how many times a decode was asked for (tests).</summary>
    internal int DecodedWidth => decodedWidth;
    internal int DecodeCount { get; private set; }

    /// <summary>The layer for <paramref name="model"/>, or null when it has no picture (the caller keeps today's plain look).</summary>
    internal static ArtworkPanelLayer? Create(EffectArtwork service, AlgorithmInfo? model, Size panel, double scaling = 1)
    {
        if (model is null) return null;
        int width = WantedWidth(panel, scaling);
        if (service.Load(model, ArtworkSize.ToWidth(width)) is not { } bitmap) return null;
        var brush = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Center };
        var layer = new ArtworkPanelLayer(service, model, brush) { decodedWidth = width, DecodeCount = 1 };
        layer.SizeChanged += (_, e) => layer.Fit(e.NewSize, TopLevel.GetTopLevel(layer)?.RenderScaling ?? 1);
        return layer;
    }

    /// <summary>Re-decodes only when <see cref="NeedsDecode"/> says the size changed a lot; a failed decode keeps the picture on screen.</summary>
    internal void Fit(Size panel, double scaling)
    {
        int wanted = WantedWidth(panel, scaling);
        if (!NeedsDecode(decodedWidth, wanted)) return;
        DecodeCount++;
        if (service.Load(model, ArtworkSize.ToWidth(wanted)) is not { } bitmap) return;
        brush.Source = bitmap;
        decodedWidth = wanted;
    }
}
