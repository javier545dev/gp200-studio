// The content box of a model picture (odd/tasks/studio-effect-artwork.md S6). The upstream pictures are 1148x580 with the device somewhere
// inside a transparent frame (all 323 shipped files have transparent corners; the device fills anywhere from a fifth to almost all of the
// width). The UI shows the device, not the frame, so each picture is measured once: the box that holds every visible pixel, as fractions
// of the picture. A file with an opaque near-white background (an own-folder picture may have one) is measured ignoring the white and is
// flagged so it is shown on a neutral tile instead of as a bright hole.
namespace Gp200.Replica;

/// <summary>The part of a picture worth showing, in fractions (0..1) of its width and height, and whether the file has a white background.</summary>
internal readonly record struct ArtworkContent(double X, double Y, double Width, double Height, bool WhiteBackground)
{
    /// <summary>The whole picture (nothing to crop, an empty or unreadable picture).</summary>
    internal static readonly ArtworkContent Full = new(0, 0, 1, 1, false);

    /// <summary>Pixel width a picture is decoded at to be measured (small: the box is a fraction; it is also the decode step the thumbnails use).</summary>
    internal const int AnalysisWidth = 288;

    /// <summary>A pixel with less alpha than this is empty.</summary>
    internal const byte MinAlpha = 16;

    /// <summary>A pixel whose three colour channels are all at least this is "white".</summary>
    internal const byte NearWhite = 240;

    /// <summary>Breathing room kept around the device, as a fraction of the larger side (anti-aliased edges, soft shadows).</summary>
    const double Margin = 0.01;

    /// <summary>The share of the outer ring of pixels that must be opaque near-white for the file to count as a white-background picture.</summary>
    const double WhiteRing = 0.9;

    /// <summary>
    /// Measures a 32-bit picture (alpha in the fourth byte of each pixel, the three colour channels in the first three, in any order).
    /// A buffer that is empty, too short or has no visible pixel gives <see cref="Full"/> (flagged white when the background is).
    /// </summary>
    internal static ArtworkContent Measure(ReadOnlySpan<byte> pixels, int width, int height, int stride)
    {
        if (width <= 0 || height <= 0 || stride < width * 4 || pixels.Length < (long)(height - 1) * stride + width * 4L) return Full;

        // The outer ring decides whether the file has a white background (corners alone would miss a picture that is white all round its edges).
        int ring = 0, ringWhite = 0;
        for (int x = 0; x < width; x++)
        {
            ring += height > 1 ? 2 : 1;
            if (IsWhite(pixels, stride, x, 0)) ringWhite++;
            if (height > 1 && IsWhite(pixels, stride, x, height - 1)) ringWhite++;
        }
        for (int y = 1; y < height - 1; y++)
        {
            ring += width > 1 ? 2 : 1;
            if (IsWhite(pixels, stride, 0, y)) ringWhite++;
            if (width > 1 && IsWhite(pixels, stride, width - 1, y)) ringWhite++;
        }
        bool white = ringWhite >= ring * WhiteRing;

        int minX = width, minY = height, maxX = -1, maxY = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * stride + x * 4;
                if (pixels[i + 3] < MinAlpha) continue;
                if (white && pixels[i] >= NearWhite && pixels[i + 1] >= NearWhite && pixels[i + 2] >= NearWhite) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        if (maxX < 0) return Full with { WhiteBackground = white };

        int pad = Math.Max(1, (int)Math.Round(Math.Max(width, height) * Margin));
        int x0 = Math.Max(0, minX - pad), y0 = Math.Max(0, minY - pad);
        int x1 = Math.Min(width, maxX + 1 + pad), y1 = Math.Min(height, maxY + 1 + pad);
        return new ArtworkContent((double)x0 / width, (double)y0 / height, (double)(x1 - x0) / width, (double)(y1 - y0) / height, white);
    }

    static bool IsWhite(ReadOnlySpan<byte> pixels, int stride, int x, int y)
    {
        int i = y * stride + x * 4;
        return pixels[i + 3] >= MinAlpha && pixels[i] >= NearWhite && pixels[i + 1] >= NearWhite && pixels[i + 2] >= NearWhite;
    }
}
