// Ported from Editor/Source/UI/EffectArtwork.cs @ b7c6615
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Gp200.Replica;

internal static class EffectArtwork
{
    internal static string EffectPath(string name) => Path.Combine(AppContext.BaseDirectory, "Data", "Effects", name + ".png");

    internal static Image? Load(string path, double width)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return new Image { Source = new Bitmap(path), Width = width, Stretch = Stretch.Uniform };
        }
        catch
        {
            return null;
        }
    }
}
