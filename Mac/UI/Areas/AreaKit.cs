// Shared look of the rail area windows, taken from the approved prototype
// design/editor-signal-flow/04-signal-flow-pro.html (buttons, fields, panels, chips, header and status bar).
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Gp200.Replica;

/// <summary>
/// Base window for every rail area: header under the macOS traffic lights (no grey title bar), body on the app
/// background and a status bar at the bottom, like the main editor window.
/// </summary>
internal class AreaWindow : Window
{
    internal const double HeaderHeight = 52;
    readonly TextBlock heading = new() { Name = "AreaTitle", FontSize = 15, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text };
    readonly TextBlock subheading = new() { Name = "AreaSubtitle", FontSize = 11.5, Foreground = UiTheme.Text3, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly StackPanel headerActions = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
    readonly Border body = new() { Padding = new Thickness(16) };
    readonly Border statusSlot = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock statusHint = new() { FontSize = 11.5, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    readonly Border chip;
    readonly TextBlock chipText = new() { FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly Ellipse chipDot = new() { Width = 7, Height = 7, Fill = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center };

    internal AreaWindow(string title, string subtitle, double width, double height)
    {
        Title = title;
        Width = width;
        Height = height;
        MinWidth = Math.Min(width, 420);
        MinHeight = Math.Min(height, 300);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiTheme.Bg;
        Foreground = UiTheme.Text;
        FontSize = 13;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.PreferSystemChrome;
        ExtendClientAreaTitleBarHeightHint = HeaderHeight;
        Styles.Add(AreaKit.CreateStyles());

        heading.Text = title;
        subheading.Text = subtitle;
        subheading.IsVisible = subtitle.Length > 0;

        var names = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) };
        names.Children.Add(heading);
        names.Children.Add(subheading);
        var chipRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        chipRow.Children.Add(chipDot);
        chipRow.Children.Add(chipText);
        chip = AreaKit.ChipBorder(chipRow);
        chip.Name = "AreaChip";
        chip.IsVisible = false;
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        right.Children.Add(headerActions);
        right.Children.Add(chip);

        var header = new Grid { Name = "AreaHeader", ColumnDefinitions = new ColumnDefinitions($"{UiTheme.TrafficLightsWidth},*,Auto"), Height = HeaderHeight, Background = UiTheme.Surface1 };
        Grid.SetColumn(names, 1);
        Grid.SetColumn(right, 2);
        header.Children.Add(names);
        header.Children.Add(right);

        var statusBar = new Grid { Name = "AreaStatusBar", ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 28, Background = UiTheme.Surface1 };
        statusSlot.Margin = new Thickness(16, 5);
        Grid.SetColumn(statusHint, 1);
        statusHint.Margin = new Thickness(16, 0, 16, 0);
        statusBar.Children.Add(statusSlot);
        statusBar.Children.Add(statusHint);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(new Border { Child = header, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1) });
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        var statusBorder = new Border { Child = statusBar, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(statusBorder, 2);
        root.Children.Add(statusBorder);
        Content = root;
    }

    // Title (the macOS window list name) can be changed after construction; the header keeps the short title.

    /// <summary>The window's own content, placed under the header with the standard 16 px padding.</summary>
    internal Control? Body
    {
        get => body.Child as Control;
        set => body.Child = value;
    }

    /// <summary>Removes the body padding (for content that draws to the edges, like a grid or a split view).</summary>
    internal void FullBleed() => body.Padding = new Thickness(0);

    /// <summary>Moves the window's status text into the status bar (wrapping, polite live region).</summary>
    internal void UseStatus(TextBlock status)
    {
        (status.Parent as Panel)?.Children.Remove(status);
        if (status.Parent is Decorator decorator) decorator.Child = null;
        status.FontSize = 11.5;
        status.Margin = new Thickness(0);
        status.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        statusSlot.Child = status;
    }

    /// <summary>Short permanent hint on the right of the status bar.</summary>
    internal void SetStatusHint(string text) => statusHint.Text = text;

    /// <summary>Connection chip in the header: green dot when <paramref name="live"/>.</summary>
    internal void SetChip(string text, bool live)
    {
        chipText.Text = text;
        chipDot.Fill = live ? UiTheme.Live : UiTheme.Text3;
        chip.IsVisible = text.Length > 0;
    }

    internal void SetSubtitle(string text)
    {
        subheading.Text = text;
        subheading.IsVisible = text.Length > 0;
    }

    /// <summary>Buttons shown in the header, left of the chip (Read, Refresh…).</summary>
    internal void AddHeaderAction(Control action)
    {
        (action.Parent as Panel)?.Children.Remove(action);
        headerActions.Children.Add(action);
    }
}

/// <summary>Components and styles of the prototype for the area windows.</summary>
internal static class AreaKit
{
    static readonly IBrush AccentHover = Brush.Parse("#F7C661"), AccentPressed = Brush.Parse("#D99E2B");

    /// <summary>
    /// Button, text box, combo box and list styles with the prototype's measures. Classes: "primary" (amber),
    /// "danger" (destructive, outlined red), "ghost" (no border). A Styles instance belongs to one window.
    /// </summary>
    internal static Styles CreateStyles()
    {
        var styles = new Styles();
        Style S(Func<Selector?, Selector> selector, params (AvaloniaProperty Property, object? Value)[] setters)
        {
            var style = new Style(selector);
            foreach (var (property, value) in setters) style.Setters.Add(new Setter(property, value));
            styles.Add(style);
            return style;
        }
        Selector Presenter(Selector? x, string? cls, string? pseudo)
        {
            var s = x!.OfType<Button>();
            if (cls is not null) s = s.Class(cls);
            if (pseudo is not null) s = s.Class(pseudo);
            return s.Template().OfType<ContentPresenter>().Name("PART_ContentPresenter");
        }

        S(x => x!.OfType<Button>(),
            (Layoutable.MinHeightProperty, 30.0), (TemplatedControl.PaddingProperty, new Thickness(12, 0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(8)), (TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            (TemplatedControl.BorderBrushProperty, UiTheme.Line2), (TemplatedControl.BackgroundProperty, UiTheme.Surface2),
            (TemplatedControl.ForegroundProperty, UiTheme.Text), (TemplatedControl.FontSizeProperty, 12.5),
            (TemplatedControl.FontWeightProperty, FontWeight.SemiBold), (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        S(x => Presenter(x, null, ":pointerover"), (ContentPresenter.BackgroundProperty, UiTheme.Surface3), (ContentPresenter.BorderBrushProperty, UiTheme.Line2), (ContentPresenter.ForegroundProperty, UiTheme.Text));
        S(x => Presenter(x, null, ":pressed"), (ContentPresenter.BackgroundProperty, UiTheme.Line), (ContentPresenter.ForegroundProperty, UiTheme.Text));
        S(x => Presenter(x, null, ":disabled"), (ContentPresenter.BackgroundProperty, UiTheme.Surface2), (ContentPresenter.BorderBrushProperty, UiTheme.Line), (ContentPresenter.ForegroundProperty, UiTheme.Text3));

        S(x => x!.OfType<Button>().Class("primary"),
            (TemplatedControl.BackgroundProperty, UiTheme.Accent), (TemplatedControl.BorderBrushProperty, UiTheme.Accent), (TemplatedControl.ForegroundProperty, UiTheme.AccentInk),
            (TemplatedControl.FontWeightProperty, FontWeight.Bold));
        S(x => Presenter(x, "primary", ":pointerover"), (ContentPresenter.BackgroundProperty, AccentHover), (ContentPresenter.BorderBrushProperty, AccentHover), (ContentPresenter.ForegroundProperty, UiTheme.AccentInk));
        S(x => Presenter(x, "primary", ":pressed"), (ContentPresenter.BackgroundProperty, AccentPressed), (ContentPresenter.ForegroundProperty, UiTheme.AccentInk));
        S(x => Presenter(x, "primary", ":disabled"), (ContentPresenter.BackgroundProperty, UiTheme.Surface3), (ContentPresenter.BorderBrushProperty, UiTheme.Line), (ContentPresenter.ForegroundProperty, UiTheme.Text3));

        S(x => x!.OfType<Button>().Class("danger"), (TemplatedControl.ForegroundProperty, UiTheme.Danger), (TemplatedControl.BorderBrushProperty, UiTheme.Danger), (TemplatedControl.BackgroundProperty, Brushes.Transparent));
        S(x => Presenter(x, "danger", ":pointerover"), (ContentPresenter.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0x7B, 0x72))), (ContentPresenter.BorderBrushProperty, UiTheme.Danger), (ContentPresenter.ForegroundProperty, UiTheme.Danger));

        S(x => x!.OfType<Button>().Class("ghost"), (TemplatedControl.BackgroundProperty, Brushes.Transparent), (TemplatedControl.BorderThicknessProperty, new Thickness(0)), (TemplatedControl.ForegroundProperty, UiTheme.Text2));

        S(x => x!.OfType<TextBox>(),
            (Layoutable.MinHeightProperty, 30.0), (TemplatedControl.CornerRadiusProperty, new CornerRadius(8)), (TemplatedControl.BackgroundProperty, UiTheme.Bg),
            (TemplatedControl.BorderBrushProperty, UiTheme.Line2), (TemplatedControl.ForegroundProperty, UiTheme.Text), (TemplatedControl.FontSizeProperty, 13.0),
            (TemplatedControl.PaddingProperty, new Thickness(9, 6)), (TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        S(x => x!.OfType<TextBox>().Class(":pointerover").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, UiTheme.Bg), (Border.BorderBrushProperty, UiTheme.Text3));
        S(x => x!.OfType<TextBox>().Class(":focus").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, UiTheme.Bg), (Border.BorderBrushProperty, UiTheme.Accent), (Border.BorderThicknessProperty, new Thickness(1)));

        S(x => x!.OfType<ComboBox>(),
            (Layoutable.MinHeightProperty, 30.0), (TemplatedControl.CornerRadiusProperty, new CornerRadius(8)), (TemplatedControl.BackgroundProperty, UiTheme.Bg),
            (TemplatedControl.BorderBrushProperty, UiTheme.Line2), (TemplatedControl.ForegroundProperty, UiTheme.Text), (TemplatedControl.FontSizeProperty, 13.0));
        S(x => x!.OfType<ComboBox>().Class(":pointerover").Template().OfType<Border>().Name("Background"), (Border.BackgroundProperty, UiTheme.Surface2), (Border.BorderBrushProperty, UiTheme.Text3));

        S(x => x!.OfType<ListBox>(), (TemplatedControl.BackgroundProperty, UiTheme.Bg), (TemplatedControl.BorderBrushProperty, UiTheme.Line),
            (TemplatedControl.BorderThicknessProperty, new Thickness(1)), (TemplatedControl.CornerRadiusProperty, new CornerRadius(10)), (TemplatedControl.PaddingProperty, new Thickness(4)));
        S(x => x!.OfType<ListBoxItem>(), (TemplatedControl.CornerRadiusProperty, new CornerRadius(6)), (TemplatedControl.PaddingProperty, new Thickness(10, 6)), (Layoutable.MinHeightProperty, 30.0));

        S(x => x!.OfType<CheckBox>(), (TemplatedControl.FontSizeProperty, 12.5), (TemplatedControl.ForegroundProperty, UiTheme.Text));
        S(x => x!.OfType<ProgressBar>(), (Layoutable.MinHeightProperty, 4.0), (TemplatedControl.ForegroundProperty, UiTheme.Accent), (TemplatedControl.BackgroundProperty, UiTheme.Surface3), (TemplatedControl.CornerRadiusProperty, new CornerRadius(2)));
        return styles;
    }

    /// <summary>Section title in capitals (like "PRESETS" or "SIGNAL FLOW" in the main window).</summary>
    internal static TextBlock SectionLabel(string text) => new()
    {
        Text = text.ToUpper(System.Globalization.CultureInfo.CurrentCulture), FontSize = 11, FontWeight = FontWeight.Bold,
        Foreground = UiTheme.Text3, LetterSpacing = 0.6,
    };

    /// <summary>A labelled panel: capital title above a card (s1, line border, radius 10).</summary>
    internal static Control Section(string label, Control content, string? name = null)
    {
        var stack = new StackPanel { Spacing = 8 };
        if (name is not null) stack.Name = name;
        stack.Children.Add(SectionLabel(label));
        stack.Children.Add(Panel(content));
        return stack;
    }

    /// <summary>A card with the prototype's panel look.</summary>
    internal static Border Panel(Control content) => new()
    {
        Child = content, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(14),
    };

    /// <summary>A caption above an input.</summary>
    internal static Control Field(string label, Control input)
    {
        var stack = new StackPanel { Spacing = 5 };
        stack.Children.Add(new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2 });
        stack.Children.Add(input);
        return stack;
    }

    /// <summary>A label and value on one line (state rows).</summary>
    internal static Control KeyValue(string label, Control value, double labelWidth = 150)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions($"{labelWidth},*"), MinHeight = 24 };
        var key = new TextBlock { Text = label, FontSize = 12.5, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(key);
        Grid.SetColumn(value, 1);
        value.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(value);
        return row;
    }

    internal static TextBlock Hint(string text) => new() { Text = text, FontSize = 12, Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap, LineHeight = 17 };

    /// <summary>A row of buttons; <paramref name="right"/> aligns them to the right edge.</summary>
    internal static StackPanel Actions(bool right, params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        foreach (var button in buttons) { (button.Parent as Panel)?.Children.Remove(button); row.Children.Add(button); }
        return row;
    }

    /// <summary>Marks a button as the window's main action (amber).</summary>
    internal static T Primary<T>(T button) where T : Button { button.Classes.Add("primary"); return button; }

    /// <summary>Marks a button as destructive (outlined red).</summary>
    internal static T Danger<T>(T button) where T : Button { button.Classes.Add("danger"); return button; }

    internal static Border ChipBorder(Control content) => new()
    {
        Child = content, Height = 24, Padding = new Thickness(9, 0), CornerRadius = new CornerRadius(12),
        BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A small rounded label (counts, states).</summary>
    internal static Border Chip(string text, IBrush? foreground = null) => ChipBorder(new TextBlock
    {
        Text = text, FontSize = 11.5, Foreground = foreground ?? UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center,
    });
}
