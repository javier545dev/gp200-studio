// Our own (redesign, design/editor-signal-flow/04-signal-flow-pro.html): pieces of the block inspector and the side panel.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>The artboard's 34x20 switch (.tog / .tgv). Visual only: the button that holds it handles clicks and keys.</summary>
internal sealed class PillSwitch : Control
{
    bool isChecked;

    internal PillSwitch()
    {
        Width = 34;
        Height = 20;
        IsHitTestVisible = false;
    }

    internal bool IsChecked
    {
        get => isChecked;
        set { isChecked = value; InvalidateVisual(); }
    }

    public override void Render(DrawingContext context)
    {
        var box = new Rect(.5, .5, 33, 19);
        context.DrawRectangle(isChecked ? UiTheme.Accent : UiTheme.Surface3, new Pen(isChecked ? UiTheme.Accent : UiTheme.Line2, 1), box, 9.5, 9.5);
        context.DrawEllipse(isChecked ? UiTheme.AccentInk : UiTheme.Text2, null, new Point(10 + (isChecked ? 14 : 0), 10), 7, 7);
    }
}

internal static class InspectorKit
{
    /// <summary>Block family per module (PRE..VOL), as in the artboard's inspector header.</summary>
    internal static readonly string[] Families =
        ["Preefecto", "Wah", "Distorsión", "Amplificador", "Puerta de ruido", "Gabinete", "Ecualizador", "Modulación", "Delay", "Reverb", "Volumen"];

    /// <summary>font-variant-numeric: tabular-nums, for values that change in place and for table cells.</summary>
    internal static FontFeatureCollection Tabular => [FontFeature.Parse("tnum")];

    internal static readonly IBrush Hover = new SolidColorBrush(Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF));
    internal static readonly IBrush AmberEdge = new SolidColorBrush(Color.FromArgb(0x8C, 0xF5, 0xB9, 0x42));
    internal static readonly IBrush ChangedCard = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.FromArgb(0x1A, 0xF5, 0xB9, 0x42), 0), new GradientStop(Color.Parse("#11171F"), 1) },
    };

    /// <summary>Section caption (.cap): 10.5 px bold capitals with letter spacing.</summary>
    internal static TextBlock Caption(string text) => new()
    {
        Text = text, FontSize = 10.5, FontWeight = FontWeight.Bold, LetterSpacing = .9, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Gives a Fluent button fixed colours in every state, so hover and press keep the card or chip look.</summary>
    internal static T Flat<T>(T button, IBrush background, IBrush border, IBrush foreground, IBrush? hover = null) where T : Button
    {
        button.Background = background;
        button.BorderBrush = border;
        button.Foreground = foreground;
        button.Resources["ButtonBackgroundPointerOver"] = hover ?? background;
        button.Resources["ButtonBorderBrushPointerOver"] = border;
        button.Resources["ButtonForegroundPointerOver"] = foreground;
        button.Resources["ButtonBackgroundPressed"] = hover ?? background;
        button.Resources["ButtonBorderBrushPressed"] = border;
        button.Resources["ButtonForegroundPressed"] = foreground;
        return button;
    }

    /// <summary>Small outlined tag (.tagq) next to the model selector.</summary>
    internal static Border Tag(string text) => new()
    {
        Padding = new Thickness(7, 2), CornerRadius = new CornerRadius(5), BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = UiTheme.Text2 },
    };

    /// <summary>Scene letters A-H with no stored scene, as "E a H" (or one letter).</summary>
    internal static string? EmptyScenes(IEnumerable<string> stored)
    {
        var have = stored.ToHashSet();
        var empty = "ABCDEFGH".Select(c => c.ToString()).Where(id => !have.Contains(id)).ToList();
        return empty.Count switch { 0 => null, 1 => empty[0], _ => $"{empty[0]}|{empty[^1]}" };
    }
}
