// One button factory for the main window, with the author's rules (REVIEW.md section 10): fixed Height = MinHeight,
// horizontal-only padding, content centred on both axes, a centred TextBlock without LineHeight, 1 px border.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal enum ButtonKind
{
    /// <summary>.btn: 30 high, 0 12, radius 8, 12.5/600.</summary>
    Header,
    /// <summary>.btn.sm: 24 high, 0 9, radius 6, 11.5/600.</summary>
    Small,
    /// <summary>.btn.sm in the library search row: 26 high.</summary>
    SmallSearch,
    /// <summary>scene .sc: 28 high, 0 10, radius 7, 12/800.</summary>
    Scene,
    /// <summary>zoom .zb: 28x28, radius 7, 11.5/600 (Fit uses padding 0 9).</summary>
    Zoom,
    /// <summary>icon button .ib: 24x24, radius 6.</summary>
    Icon,
    /// <summary>scene pill .isc: 32 high, 0 11, radius 16, 11.5.</summary>
    Pill,
}

internal static class UiButtons
{
    sealed record Spec(double Height, double PadX, double Radius, double FontSize, FontWeight Weight, double? Width = null);

    static Spec For(ButtonKind kind) => kind switch
    {
        ButtonKind.Header => new(30, 12, 8, 12.5, FontWeight.SemiBold),
        ButtonKind.Small => new(24, 9, 6, 11.5, FontWeight.SemiBold),
        ButtonKind.SmallSearch => new(26, 9, 6, 11.5, FontWeight.SemiBold),
        ButtonKind.Scene => new(28, 10, 7, 12, FontWeight.ExtraBold),
        ButtonKind.Zoom => new(28, 0, 7, 11.5, FontWeight.SemiBold, 28),
        ButtonKind.Icon => new(24, 0, 6, 11.5, FontWeight.SemiBold, 24),
        ButtonKind.Pill => new(32, 11, 16, 11.5, FontWeight.SemiBold),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>A centred label: no LineHeight (in Avalonia extra line height goes below the text and lifts it).</summary>
    internal static TextBlock Label(string text, double fontSize, FontWeight weight) => new()
    {
        Text = text, FontSize = fontSize, FontWeight = weight, TextAlignment = TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
    };

    /// <summary>Applies the shape of <paramref name="kind"/> to any button (Button or ToggleButton).</summary>
    internal static T Shape<T>(T button, ButtonKind kind) where T : Button
    {
        var spec = For(kind);
        button.Height = spec.Height;
        button.MinHeight = spec.Height;
        button.MinWidth = 0;
        if (spec.Width is { } width) { button.Width = width; button.MinWidth = width; }
        button.Padding = new Thickness(spec.PadX, 0);
        button.CornerRadius = new CornerRadius(spec.Radius);
        button.BorderThickness = new Thickness(1);
        button.FontSize = spec.FontSize;
        button.FontWeight = spec.Weight;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.Classes.Add("ui");
        if (button.Content is string text) button.Content = Label(text, spec.FontSize, spec.Weight);
        return button;
    }

    /// <summary>A button of <paramref name="kind"/> with a text label; <paramref name="primary"/> makes it amber.</summary>
    internal static Button Text(ButtonKind kind, string text, bool primary = false)
    {
        var button = Shape(new Button { Content = text }, kind);
        if (primary) button.Classes.Add("primary");
        return button;
    }

    /// <summary>Icon + text (".btn.ico"): icon in a fixed box, gap 5 (6 in the header), both centred.</summary>
    internal static Button IconText(ButtonKind kind, string iconData, string text, double iconSize = 14, double gap = 5, bool primary = false)
    {
        var spec = For(kind);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = gap, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(Icons.Make(iconData, iconSize));
        content.Children.Add(Label(text, spec.FontSize, spec.Weight));
        var button = Shape(new Button { Content = content }, kind);
        if (primary) button.Classes.Add("primary");
        return button;
    }

    /// <summary>An icon-only button (zoom −/+, more, hide library).</summary>
    internal static Button IconOnly(ButtonKind kind, string iconData, double iconSize, double viewBox = 16, double stroke = 1.5, bool filled = false)
    {
        var button = Shape(new Button { Content = Icons.Make(iconData, iconSize, viewBox, stroke, filled: filled) }, kind);
        return button;
    }
}
