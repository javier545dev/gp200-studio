using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

public sealed class UiButtonsTests
{
    [AvaloniaFact]
    public void Factory_buttons_center_their_label_and_keep_the_artboard_height()
    {
        foreach (var (kind, height) in new[] { (ButtonKind.Header, 30.0), (ButtonKind.Small, 24.0), (ButtonKind.Scene, 28.0), (ButtonKind.Pill, 32.0) })
        {
            var button = UiButtons.Text(kind, "Guardar");
            Assert.Equal(height, button.Height);
            Assert.Equal(height, button.MinHeight);
            Assert.Equal(0, button.Padding.Top);
            Assert.Equal(0, button.Padding.Bottom);
            Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
            Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment);
            var label = Assert.IsType<TextBlock>(button.Content);
            Assert.True(double.IsNaN(label.LineHeight) || label.LineHeight == 0, "a LineHeight would lift the text");
        }
    }

    [AvaloniaFact]
    public void Factory_buttons_use_the_artboard_colours_and_the_system_font()
    {
        var plain = UiButtons.Text(ButtonKind.Header, "Guardar");
        var primary = UiButtons.Text(ButtonKind.Header, "Conectar", primary: true);
        var window = new Window { Content = new StackPanel { Children = { plain, primary } } };
        window.Show();
        Assert.Same(UiTheme.Surface2, plain.Background);
        Assert.Same(UiTheme.Line2, plain.BorderBrush);
        Assert.Same(UiTheme.Accent, primary.Background);
        Assert.Same(UiTheme.AccentInk, primary.Foreground);
        Assert.Contains(".AppleSystemUIFont", window.FontFamily.ToString());
        window.Close();
    }

    [AvaloniaFact]
    public void Every_artboard_icon_parses()
    {
        foreach (var field in typeof(Icons).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic))
            if (field.IsLiteral) Assert.NotNull(Avalonia.Media.Geometry.Parse((string)field.GetRawConstantValue()!));
    }
}
