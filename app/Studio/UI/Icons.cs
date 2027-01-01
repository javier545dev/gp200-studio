// Line icons of the approved artboard (design/editor-signal-flow/04-signal-flow-pro.html), path data from the
// author's review (REVIEW.md section 12). Each icon is one Path on a viewBox-sized Canvas inside a Viewbox.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal static class Icons
{
    // Rail, viewBox 24, rendered 20, stroke 1.6
    internal const string Editor = "M2 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M18 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M11 7.5h2a1.5 1.5 0 0 1 1.5 1.5v6a1.5 1.5 0 0 1-1.5 1.5h-2a1.5 1.5 0 0 1-1.5-1.5v-6A1.5 1.5 0 0 1 11 7.5zM6 12h3.5M14.5 12H18";
    internal const string Nam = "M7 4h10a3 3 0 0 1 3 3v10a3 3 0 0 1-3 3H7a3 3 0 0 1-3-3V7a3 3 0 0 1 3-3zM7.5 13l2-4 2.5 7 2-9 2.5 6";
    internal const string Ir = "M3 18h18M6 18V5M10 18v-8M14 18v-5M18 18v-2";
    internal const string SnapTone = "M4 12a8 8 0 1 0 16 0a8 8 0 1 0-16 0M9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0M12 4v2M12 18v2M4 12h2M18 12h2";
    internal const string FxLab = "M9 3h6M10 3v6l-5 9a2 2 0 0 0 1.8 3h10.4a2 2 0 0 0 1.8-3l-5-9V3M7.5 15h9";
    internal const string Footswitch = "M8 4h8a4 4 0 0 1 4 4v8a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4V8a4 4 0 0 1 4-4zM8 12a4 4 0 1 0 8 0a4 4 0 1 0-8 0";
    internal const string Drums = "M4 8a8 3 0 1 0 16 0a8 3 0 1 0-16 0M4 8v8c0 1.7 3.6 3 8 3s8-1.3 8-3V8";
    internal const string Settings = "M4 7h10M18 7h2M4 17h2M10 17h10M14 7a2 2 0 1 0 4 0a2 2 0 1 0-4 0M6 17a2 2 0 1 0 4 0a2 2 0 1 0-4 0";
    internal const string Profile = "M5 7h14a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V9a2 2 0 0 1 2-2zM7 11h4M7 14h2M14.5 12a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0";
    internal const string Effects = "M6 4h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zM15 4h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2h-3a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zM6 13h3a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2zM13 15h7M13 18.5h5";
    // Live (roadmap-songs-live.md S3): a broadcast dot with two pairs of waves.
    internal const string Live = "M10 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M7.8 7.8a6 6 0 0 0 0 8.4M16.2 7.8a6 6 0 0 1 0 8.4M4.9 4.9a10 10 0 0 0 0 14.2M19.1 4.9a10 10 0 0 1 0 14.2";
    // History (roadmap-songs-live.md S5/S6): a clock with a counter-clockwise arrow.
    internal const string History = "M3 12a9 9 0 1 0 3-6.7M3 4v5h5M12 7.5V12l3 2";
    // Sync (roadmap-songs-live.md S9): two arrows chasing each other.
    internal const string Sync = "M17 3l3 3-3 3M20 6H8a4 4 0 0 0-4 4M7 21l-3-3 3-3M4 18h12a4 4 0 0 0 4-4";
    internal const string Firmware = "M12 15V4M7.5 8.5L12 4l4.5 4.5M5 15v3a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-3";
    // AI: a four-point spark with two small ones (one path, like the other rail icons).
    internal const string Ai = "M10 5c.6 4.2 1.8 5.4 6 6-4.2.6-5.4 1.8-6 6-.6-4.2-1.8-5.4-6-6 4.2-.6 5.4-1.8 6-6zM18.5 3v4M16.5 5h4M18.5 16v3.5M16.75 17.75h3.5";

    // Settings menu (studio-settings-firmware.md S2): same 24 box and line style as the rail, rendered 16 px by Small.
    // Eq: three vertical faders; Midi: a DIN socket; MidiList: a bulleted list; Language: a globe; Agent: a robot head.
    internal const string Eq = "M6 4v4M6 12v8M12 4v9M12 17v3M18 4v2M18 10v10M4 10a2 2 0 1 0 4 0a2 2 0 1 0-4 0M10 15a2 2 0 1 0 4 0a2 2 0 1 0-4 0M16 8a2 2 0 1 0 4 0a2 2 0 1 0-4 0";
    internal const string Midi = "M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0M6.5 12h.01M17.5 12h.01M12 6.5h.01M8.5 8.5h.01M15.5 8.5h.01M10 17h4";
    internal const string MidiList = "M9 6h11M9 12h11M9 18h11M4 6h.01M4 12h.01M4 18h.01";
    internal const string Language = "M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0M3 12h18M12 3c2.5 2.5 3.6 5.5 3.6 9s-1.1 6.5-3.6 9c-2.5-2.5-3.6-5.5-3.6-9s1.1-6.5 3.6-9z";
    internal const string Agent = "M7 8h10a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2zM12 8V5M10.5 5h3M9.5 13h.01M14.5 13h.01M9.5 16.5h5";

    // Header and library, viewBox 16 (presets toggle 16 px; library/buttons 14 px; stroke 1.5)
    internal const string PresetsToggle = "M3.5 2.5h9a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2h-9a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2zM6 2.5v11";
    internal const string PresetsPane = "M3.5 2.5H6v11H3.5a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2z";
    internal const string Backup = "M2.5 8a5.5 5.5 0 1 0 1.8-4.1M2.5 2.5v3h3M8 5v3.2l2 1.3";
    internal const string HideLibrary = "M8 4L4 8l4 4M12.5 4l-4 4 4 4";
    internal const string Pedal = "M3.5 3.5h9a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-9a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2zM3.8 8a1.4 1.4 0 1 0 2.8 0a1.4 1.4 0 1 0-2.8 0M9.4 8a1.4 1.4 0 1 0 2.8 0a1.4 1.4 0 1 0-2.8 0";
    internal const string Laptop = "M4 3.5h8a1 1 0 0 1 1 1v5a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1v-5a1 1 0 0 1 1-1zM1.5 12.5h13";
    internal const string More = "M2.5 8a1.3 1.3 0 1 0 2.6 0a1.3 1.3 0 1 0-2.6 0M6.7 8a1.3 1.3 0 1 0 2.6 0a1.3 1.3 0 1 0-2.6 0M10.9 8a1.3 1.3 0 1 0 2.6 0a1.3 1.3 0 1 0-2.6 0";

    // Rail customization (studio-rail-overflow.md S2): pin, move up / down, sliders. viewBox 16, 16 px in menus, stroke 1.5.
    internal const string Pin = "M9.5 2.5l4 4M10.3 3.3l-3 .3-2.2 2.2 5.1 5.1 2.2-2.2.3-3M5.6 10.4l-3.1 3.1";
    internal const string ArrowUp = "M8 13V3M4 7l4-4 4 4";
    internal const string ArrowDown = "M8 3v10M4 9l4 4 4-4";
    internal const string Customize = "M2.5 5h6M11.5 5h2M2.5 11h2M7.5 11h6M8.5 5a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0M4.5 11a1.5 1.5 0 1 0 3 0a1.5 1.5 0 1 0-3 0";

    // Preset list scene badge (studio-scene-badges.md S1): three stacked layers, viewBox 16, drawn at 11 px.
    internal const string Scenes = "M8 2l5.5 3L8 8 2.5 5zM2.5 8L8 11l5.5-3M2.5 11L8 14l5.5-3";

    // Header Guardar button and the More menu rows: viewBox 16, 16 px in buttons, stroke 1.5.
    internal const string Save = "M3.5 2h7.5l2.5 2.5v8a1.5 1.5 0 0 1-1.5 1.5h-8.5A1.5 1.5 0 0 1 2 12.5v-9A1.5 1.5 0 0 1 3.5 2zM5 2v3h5V2M5 14v-4h6v4";
    internal const string Import = "M8 2.5v7M5 6.5l3 3 3-3M2.5 10v2.5a1 1 0 0 0 1 1h9a1 1 0 0 0 1-1V10";
    internal const string Export = "M8 10V3M5 5.5l3-3 3 3M2.5 10v2.5a1 1 0 0 0 1 1h9a1 1 0 0 0 1-1V10";
    internal const string Undo = "M5.5 3.5l-3 3 3 3M2.5 6.5H9a3.5 3.5 0 0 1 0 7H6";
    internal const string Redo = "M10.5 3.5l3 3-3 3M13.5 6.5H7a3.5 3.5 0 0 0 0 7h3";
    // Header connection button (studio-header-polish S6): a plug, two prongs, a round body and the cable. viewBox 16, 16 px.
    internal const string Plug = "M5.5 1.5v4M10.5 1.5v4M3.5 5.5h9V8a4.5 4.5 0 0 1-9 0zM8 12.5v2";

    // App logo (design/app-logo/01-cable-onda.html, chosen): viewBox 24, fill only; shape in Text, accent in amber.
    internal const string LogoShape = "M3 12A5.25 5.25 0 0 1 13.5 12L10.5 12A2.25 2.25 0 0 0 6 12Z M10.5 12A5.25 5.25 0 0 0 21 12L18 12A2.25 2.25 0 0 1 13.5 12Z M2 12.5a2.5 2.5 0 1 1 5 0a2.5 2.5 0 1 1 -5 0Z";
    internal const string LogoAccent = "M17 11.5a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0Z";

    /// <summary>The app logo: two filled paths (shape + amber output dot) at <paramref name="size"/> px.</summary>
    internal static Control Logo(double size)
    {
        var shape = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(LogoShape), Fill = UiTheme.Text };
        var accent = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(LogoAccent), Fill = UiTheme.Accent };
        return new Viewbox
        {
            Name = "AppLogo", Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
            Child = new Canvas { Width = 24, Height = 24, Children = { shape, accent } },
        };
    }

    // Other
    internal const string SelectChevron = "M1 1l4 4 4-4";         // viewBox 10x6
    internal const string BankChevron = "M6 4l4 4-4 4";          // viewBox 16, rendered 10
    internal const string ZoomMinus = "M9 14h10";                 // viewBox 28
    internal const string ZoomPlus = "M9 14h10M14 9v10";          // viewBox 28
    internal const string Info = "M14 6.5a7.5 7.5 0 1 0 0 15 7.5 7.5 0 0 0 0-15zM14 13.2v5M14 9.9h.01"; // viewBox 28: circle with an "i" (the flow legend)

    /// <summary>
    /// A line icon: <paramref name="data"/> drawn in a <paramref name="viewBox"/> square, rendered at
    /// <paramref name="size"/>. The stroke follows the hosting control's foreground unless <paramref name="brush"/>
    /// is given; <paramref name="filled"/> fills instead of stroking (dots, panes).
    /// </summary>
    internal static Control Make(string data, double size, double viewBox = 16, double stroke = 1.5, IBrush? brush = null, bool filled = false, double? viewHeight = null, double? height = null)
    {
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = filled ? 0 : stroke,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        };
        if (brush is not null)
        {
            if (filled) path.Fill = brush; else path.Stroke = brush;
        }
        else
        {
            // Follow the button/presenter foreground so hover, disabled and primary states recolour the icon.
            var binding = new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(ContentPresenter) }, FallbackValue = UiTheme.Text2 };
            path.Bind(filled ? Shape.FillProperty : Shape.StrokeProperty, binding);
        }
        var canvas = new Canvas { Width = viewBox, Height = viewHeight ?? viewBox, Children = { path } };
        return new Viewbox
        {
            Width = size, Height = height ?? size, Stretch = Stretch.Uniform, Child = canvas,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false,
        };
    }

    /// <summary>Settings menu icon: a rail icon (viewBox 24, stroke 1.6) rendered 16 px.</summary>
    internal static Control Small(string data) => Make(data, 16, 24, 1.6);

    /// <summary>Rail icon: viewBox 24, 20 px, stroke 1.6.</summary>
    internal static Control Rail(string data) => Make(data, 20, 24, 1.6);
}
