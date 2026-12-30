// Our own (redesign, design/editor-signal-flow/04-signal-flow-pro.html): design tokens for the Mac editor.
using Avalonia;
using Avalonia.Media;

namespace Gp200.Replica;

internal static class UiTheme
{
    // Surfaces (artboard 04 :root --bg, --s1..--s3, --line, --line2)
    internal static readonly IBrush Bg = Brush.Parse("#0A0E13");
    internal static readonly IBrush Surface1 = Brush.Parse("#11171F");
    internal static readonly IBrush Surface2 = Brush.Parse("#161E28");
    internal static readonly IBrush Surface3 = Brush.Parse("#1E2834");
    internal static readonly IBrush Line = Brush.Parse("#263140");
    internal static readonly IBrush Line2 = Brush.Parse("#3A4859");
    // Text (--tx, --tx2, --tx3)
    internal static readonly IBrush Text = Brush.Parse("#EEF2F7");
    internal static readonly IBrush Text2 = Brush.Parse("#AAB8C8");
    internal static readonly IBrush Text3 = Brush.Parse("#8797AA");
    // Accent and states (--acc, --acc-ink, --acc-bg, --live, --cable, --danger)
    internal static readonly IBrush Accent = Brush.Parse("#F5B942");
    internal static readonly IBrush AccentInk = Brush.Parse("#1C1400");
    internal static readonly IBrush AccentBg = new SolidColorBrush(Color.FromArgb(0x21, 0xF5, 0xB9, 0x42));
    internal static readonly IBrush Live = Brush.Parse("#4ADE80");
    internal static readonly IBrush Cable = Brush.Parse("#CDD7E2");
    internal static readonly IBrush Danger = Brush.Parse("#FF7B72");

    // Sizes (--rail-w, --top-h, --sc-h, --st-h, --lib-w)
    internal const double RailWidth = 72;
    /// <summary>Space kept at the left of the header for the macOS close/minimize/zoom buttons.</summary>
    /// <summary>Same width as the rail (Fable review H1: the traffic lights take the artboard's 72 px brand block).</summary>
    internal const double TrafficLightsWidth = 72;
    internal const double HeaderHeight = 56;
    internal const double SceneBarHeight = 46;
    internal const double StatusHeight = 24;
    internal const double LibraryWidth = 288;
    /// <summary>Below this window width the library starts hidden (artboard: popover under 1240 px).</summary>
    internal const double LibraryAutoHideWidth = 1240;
    /// <summary>Below this content width (window minus rail and docked library) the artboard uses its compact size set (G1).</summary>
    internal const double CompactWidth = 1168;
    /// <summary>Main padding --pad (scene bar, inspector): 16 roomy, 12 compact.</summary>
    internal static double Pad(bool compact) => compact ? 12 : 16;

    internal static readonly CornerRadius Radius = new(8);
    internal static readonly CornerRadius RadiusSmall = new(6);

    /// <summary>Category colors per block module (PRE..VOL), as in the artboard tiles.</summary>
    internal static readonly IBrush[] Category =
    [
        Brush.Parse("#E8B84A"), Brush.Parse("#D98D3F"), Brush.Parse("#E2584F"), Brush.Parse("#E07A3A"), Brush.Parse("#8A97A6"), Brush.Parse("#A7825D"),
        Brush.Parse("#4FC1A6"), Brush.Parse("#A77CE8"), Brush.Parse("#4F9EF0"), Brush.Parse("#5FD0E8"), Brush.Parse("#DFE6EE"),
    ];
}
