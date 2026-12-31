// Shared look of the rail area windows, taken from the approved prototype
// design/editor-signal-flow/04-signal-flow-pro.html (buttons, fields, panels, chips, header, footer and status bar),
// with the measures of the design review odd/tasks/fable-review-areas.md part 1 (K1-K8).
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Gp200.Replica;

/// <summary>
/// Base view for every rail area, shown in the main window's content area (odd/tasks/area-navigation.md): a top bar
/// (title, subtitle, header buttons; the rail shows the area icon and the main header the connection), the body on the app background, an optional footer action bar and a
/// status bar at the bottom. The main window keeps its own header and status bar above and below it.
/// </summary>
internal class AreaView : UserControl
{
    internal const double HeaderHeight = UiTheme.HeaderHeight;
    internal const double FooterHeight = 50;
    readonly TextBlock heading = new()
    {
        Name = "AreaTitle", FontSize = 19, LineHeight = 22, LetterSpacing = 0.1, FontWeight = FontWeight.Bold,
        Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis,
    };
    readonly TextBlock subheading = new() { Name = "AreaSubtitle", FontSize = 11.5, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly StackPanel headerActions = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
    readonly Border body = new() { Padding = new Thickness(16) };
    readonly Border statusSlot = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0) };
    readonly TextBlock statusHint = new() { FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
    readonly Border footer;
    readonly Border footerLeft = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel footerRight = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
    bool opened;

    /// <summary>Long name of the area (the former window title); the top bar shows the short title.</summary>
    internal string Title { get; set; }

    /// <summary>Size the area was designed for (its former window size); a standalone host window uses it.</summary>
    internal double DesignWidth { get; }
    internal double DesignHeight { get; }

    /// <summary>Raised once, the first time the view is shown (attached to a window).</summary>
    internal event EventHandler? Opened;

    /// <summary>Raised when the main window leaves this view for another one.</summary>
    internal event Action? Left;

    /// <summary>Set by the main window: goes back to the editor (subject to the busy and unsaved-changes guards).</summary>
    internal Action? BackRequested { get; set; }

    /// <summary>True while the view reads or writes the pedal: navigation and the editor's live edits wait.</summary>
    internal virtual bool IsBusy => false;

    /// <summary>Status text shown when leaving is refused because the view is busy.</summary>
    internal virtual string BusyMessage => MacText.T("Espera a que termine la operación en curso con la GP-200.");

    /// <summary>Asked before leaving a view that is not busy; a view with unsaved changes asks the user here.</summary>
    internal virtual Task<bool> CanLeaveAsync() => Task.FromResult(true);

    /// <summary>Window the view is shown in (owner of its dialogs and file pickers).</summary>
    internal Window OwnerWindow => (TopLevel.GetTopLevel(this) as Window)!;

    /// <summary>Goes back to the editor, or closes the window when the view is hosted on its own.</summary>
    internal void Close()
    {
        if (BackRequested is { } back) back();
        else (TopLevel.GetTopLevel(this) as Window)?.Close();
    }

    internal void NotifyLeft() => Left?.Invoke();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (opened) return;
        opened = true;
        Opened?.Invoke(this, EventArgs.Empty);
    }

    /// <param name="iconData">Ignored: the header shows no area icon (the rail has it; studio-area-header-cleanup.md S1). Kept only so callers outside the Areas folder keep compiling.</param>
    internal AreaView(string title, string subtitle, double width, double height, string? iconData = null)
    {
        Title = title;
        DesignWidth = width;
        DesignHeight = height;
        Background = UiTheme.Bg;
        Foreground = UiTheme.Text;
        FontSize = 13;
        DropdownStyles.Install();
        Styles.Add(AreaKit.CreateStyles());

        heading.Text = title;
        subheading.Text = subtitle;
        subheading.IsVisible = subtitle.Length > 0;

        // Top bar: title + subtitle, then header buttons (no traffic-light column: the main window header sits above the view;
        // no area icon, the rail shows it; no connection chip, the main header's connect button is the only one).
        var header = new Grid { Name = "AreaHeader", ColumnDefinitions = new ColumnDefinitions("12,*,Auto"), Height = HeaderHeight, Background = UiTheme.Surface1 };
        var names = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) };
        names.Children.Add(heading);
        names.Children.Add(subheading);
        headerActions.Margin = new Thickness(0, 0, 16, 0);
        Grid.SetColumn(names, 1);
        Grid.SetColumn(headerActions, 2);
        header.Children.Add(names);
        header.Children.Add(headerActions);

        // Footer action bar: secondary action or progress on the left, commit buttons on the right (amber last).
        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footerGrid.Children.Add(footerLeft);
        Grid.SetColumn(footerRight, 1);
        footerGrid.Children.Add(footerRight);
        footer = new Border
        {
            Name = "AreaFooter", Child = footerGrid, Height = FooterHeight, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line,
            BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 0), IsVisible = false,
        };

        // Status bar (.status): 24 high, one line of tx2 text, a permanent hint on the right.
        var statusBar = new Grid { Name = "AreaStatusBar", ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = UiTheme.StatusHeight, Background = UiTheme.Surface1 };
        Grid.SetColumn(statusHint, 1);
        statusBar.Children.Add(statusSlot);
        statusBar.Children.Add(statusHint);
        Adopt(new TextBlock { Name = "AreaStatus" });

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto") };
        root.Children.Add(new Border { Child = header, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1) });
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        var statusBorder = new Border { Child = statusBar, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(statusBorder, 3);
        root.Children.Add(statusBorder);
        Content = root;
    }

    /// <summary>The view's own content, placed under the header with the standard 16 px padding.</summary>
    internal Control? Body
    {
        get => body.Child as Control;
        set => body.Child = value;
    }

    /// <summary>Removes the body padding (for content that draws to the edges, like a grid or a split view).</summary>
    internal void FullBleed() => body.Padding = new Thickness(0);

    /// <summary>
    /// Scrolling body whose scrollbar never covers the cards: body padding 16,16,0,16 and a 16 px right gutter on
    /// <paramref name="content"/>.
    /// </summary>
    internal ScrollViewer ScrollBody(Control content)
    {
        (content.Parent as Panel)?.Children.Remove(content);
        body.Padding = new Thickness(16, 16, 0, 16);
        content.Margin = new Thickness(0, 0, 16, 0);
        var scroll = new ScrollViewer { Name = "AreaScroll", Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.Child = scroll;
        return scroll;
    }

    /// <summary>Moves the view's status text into the status bar (one line, tx2, polite live region).</summary>
    internal void UseStatus(TextBlock status)
    {
        (status.Parent as Panel)?.Children.Remove(status);
        if (status.Parent is Decorator decorator) decorator.Child = null;
        Adopt(status);
    }

    void Adopt(TextBlock status)
    {
        status.FontSize = 11.5;
        status.Margin = new Thickness(0);
        status.Foreground = UiTheme.Text2;
        status.TextWrapping = TextWrapping.NoWrap;
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Bind(ToolTip.TipProperty, status.GetObservable(TextBlock.TextProperty));
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        statusSlot.Child = status;
    }

    /// <summary>Status bar text: tx2, or danger only when <paramref name="error"/> (being offline is not an error).</summary>
    internal void SetStatus(string text, bool error = false)
    {
        if (statusSlot.Child is not TextBlock status) return;
        status.Text = text;
        status.Foreground = error ? UiTheme.Danger : UiTheme.Text2;
    }

    /// <summary>Short permanent hint on the right of the status bar.</summary>
    internal void SetStatusHint(string text) => statusHint.Text = text;

    internal void SetSubtitle(string text)
    {
        subheading.Text = text;
        subheading.IsVisible = text.Length > 0;
    }

    /// <summary>
    /// Buttons shown at the right of the header (Reload, Refresh…). Rule (K1.10): a header button is a plain
    /// button with a 14 px icon (<see cref="AreaKit.IconButton"/>); the amber one belongs in the footer or the empty state.
    /// </summary>
    internal void AddHeaderAction(Control action)
    {
        (action.Parent as Panel)?.Children.Remove(action);
        headerActions.Children.Add(action);
    }

    /// <summary>
    /// Footer action bar above the status bar (50 high, s1, top line): <paramref name="left"/> holds a secondary action
    /// or a progress bar (4×180), <paramref name="right"/> the buttons with the amber one last. Nothing = hidden.
    /// </summary>
    internal void SetFooter(Control? left, params Button[] right)
    {
        footerLeft.Child = null;
        footerRight.Children.Clear();
        if (left is not null)
        {
            Detach(left);
            if (left is ProgressBar progress)
            {
                progress.Height = 4;
                progress.Width = 180;
                progress.VerticalAlignment = VerticalAlignment.Center;
                progress.HorizontalAlignment = HorizontalAlignment.Left;
            }
            footerLeft.Child = left;
        }
        foreach (var button in right)
        {
            Detach(button);
            footerRight.Children.Add(button);
        }
        footer.IsVisible = left is not null || right.Length > 0;
    }

    static void Detach(Control control)
    {
        (control.Parent as Panel)?.Children.Remove(control);
        if (control.Parent is Decorator decorator) decorator.Child = null;
    }
}

/// <summary>Components and styles of the prototype for the area windows.</summary>
internal static class AreaKit
{
    static readonly IBrush AccentHover = Brush.Parse("#F7C661"), AccentPressed = Brush.Parse("#D99E2B");
    static readonly IBrush DangerInk = Brush.Parse("#230705"), DangerHover = Brush.Parse("#FF938B");

    // Button icons (box 16) the rail set in Icons.cs lacks (fable-review-areas.md K8).
    /// <summary>Read / Refresh / Check now: the "Respaldo" arrow without the clock hands.</summary>
    internal const string ReadIcon = "M2.5,8a5.5,5.5 0 1,0 1.8,-4.1M2.5,2.5v3h3";
    /// <summary>Back up: the "Respaldo" icon unchanged.</summary>
    internal const string BackupIcon = Icons.Backup;
    internal const string PlayIcon = "M5,3.5v9l7,-4.5z";
    internal const string StopIcon = "M5.5,4H10.5A1.5,1.5 0 0 1 12,5.5V10.5A1.5,1.5 0 0 1 10.5,12H5.5A1.5,1.5 0 0 1 4,10.5V5.5A1.5,1.5 0 0 1 5.5,4Z";

    /// <summary>
    /// Button, field, list, tab, switch and checkbox styles with the prototype's measures. Button classes: "primary"
    /// (amber), "danger" (solid red, confirm button of a destructive dialog), "danger-text" (plain button with red
    /// text), "small" (24 high), "ghost" (link-like). ListBox class "tabs". A Styles instance belongs to one window.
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
        static FuncTemplate<Control> Focus(double radius) => new(() => new Border
        {
            BorderThickness = new Thickness(2), BorderBrush = UiTheme.Accent, CornerRadius = new CornerRadius(radius), Margin = new Thickness(-3),
        });

        // Dark disabled fields and tx3 placeholders (theme resources used by the Fluent templates).
        styles.Resources["TextControlBackgroundDisabled"] = UiTheme.Bg;
        styles.Resources["TextControlBorderBrushDisabled"] = UiTheme.Line;
        styles.Resources["TextControlForegroundDisabled"] = UiTheme.Text3;
        styles.Resources["ComboBoxBackgroundDisabled"] = UiTheme.Bg;
        styles.Resources["ComboBoxBorderBrushDisabled"] = UiTheme.Line;
        styles.Resources["ComboBoxForegroundDisabled"] = UiTheme.Text3;
        styles.Resources["TextControlPlaceholderForeground"] = UiTheme.Text3;
        styles.Resources["TextControlPlaceholderForegroundPointerOver"] = UiTheme.Text3;
        styles.Resources["TextControlPlaceholderForegroundFocused"] = UiTheme.Text3;
        styles.Resources["TextControlPlaceholderForegroundDisabled"] = UiTheme.Text3;

        // Buttons (.btn): height 30 (Height = MinHeight), padding 0 12, radius 8, content centred on both axes.
        S(x => x!.OfType<Button>(),
            (Layoutable.HeightProperty, 30.0), (Layoutable.MinHeightProperty, 30.0), (Layoutable.MinWidthProperty, 0.0),
            (TemplatedControl.PaddingProperty, new Thickness(12, 0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(8)), (TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            (TemplatedControl.BorderBrushProperty, UiTheme.Line2), (TemplatedControl.BackgroundProperty, UiTheme.Surface2),
            (TemplatedControl.ForegroundProperty, UiTheme.Text), (TemplatedControl.FontSizeProperty, 12.5),
            (TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
            (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center), (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
            (Control.FocusAdornerProperty, Focus(10)));
        S(x => x!.OfType<Button>().Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"),
            (ContentPresenter.HorizontalContentAlignmentProperty, HorizontalAlignment.Center), (ContentPresenter.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        S(x => Presenter(x, null, ":pointerover"), (ContentPresenter.BackgroundProperty, UiTheme.Surface3), (ContentPresenter.BorderBrushProperty, UiTheme.Line2), (ContentPresenter.ForegroundProperty, UiTheme.Text));
        S(x => Presenter(x, null, ":pressed"), (ContentPresenter.BackgroundProperty, UiTheme.Line), (ContentPresenter.ForegroundProperty, UiTheme.Text));

        S(x => x!.OfType<Button>().Class("small"),
            (Layoutable.HeightProperty, 24.0), (Layoutable.MinHeightProperty, 24.0), (TemplatedControl.PaddingProperty, new Thickness(9, 0)),
            (TemplatedControl.FontSizeProperty, 11.5), (TemplatedControl.CornerRadiusProperty, new CornerRadius(6)), (Control.FocusAdornerProperty, Focus(8)));

        S(x => x!.OfType<Button>().Class("primary"),
            (TemplatedControl.BackgroundProperty, UiTheme.Accent), (TemplatedControl.BorderBrushProperty, UiTheme.Accent), (TemplatedControl.ForegroundProperty, UiTheme.AccentInk));
        S(x => Presenter(x, "primary", ":pointerover"), (ContentPresenter.BackgroundProperty, AccentHover), (ContentPresenter.BorderBrushProperty, AccentHover), (ContentPresenter.ForegroundProperty, UiTheme.AccentInk));
        S(x => Presenter(x, "primary", ":pressed"), (ContentPresenter.BackgroundProperty, AccentPressed), (ContentPresenter.ForegroundProperty, UiTheme.AccentInk));

        S(x => x!.OfType<Button>().Class("danger"), (TemplatedControl.BackgroundProperty, UiTheme.Danger), (TemplatedControl.BorderBrushProperty, UiTheme.Danger), (TemplatedControl.ForegroundProperty, DangerInk));
        S(x => Presenter(x, "danger", ":pointerover"), (ContentPresenter.BackgroundProperty, DangerHover), (ContentPresenter.BorderBrushProperty, DangerHover), (ContentPresenter.ForegroundProperty, DangerInk));
        S(x => Presenter(x, "danger", ":pressed"), (ContentPresenter.BackgroundProperty, UiTheme.Danger), (ContentPresenter.ForegroundProperty, DangerInk));

        S(x => x!.OfType<Button>().Class("danger-text"), (TemplatedControl.ForegroundProperty, UiTheme.Danger));
        S(x => Presenter(x, "danger-text", ":pointerover"), (ContentPresenter.ForegroundProperty, UiTheme.Danger));

        S(x => x!.OfType<Button>().Class("ghost"), (TemplatedControl.BackgroundProperty, Brushes.Transparent), (TemplatedControl.BorderThicknessProperty, new Thickness(0)), (TemplatedControl.ForegroundProperty, UiTheme.Text2));
        S(x => Presenter(x, "ghost", ":pointerover"), (ContentPresenter.BackgroundProperty, Brushes.Transparent), (ContentPresenter.ForegroundProperty, UiTheme.Text));

        // Disabled (.btn[aria-disabled]): one look for every variant, so it comes after them.
        S(x => Presenter(x, null, ":disabled"), (ContentPresenter.BackgroundProperty, Brushes.Transparent), (ContentPresenter.BorderBrushProperty, UiTheme.Line), (ContentPresenter.ForegroundProperty, UiTheme.Text3));

        // Fields: 30 high, padding 0 9, 12.5 px, radius 8, bg background, line2 border.
        S(x => x!.OfType<TextBox>(),
            (Layoutable.HeightProperty, 30.0), (Layoutable.MinHeightProperty, 30.0), (TemplatedControl.CornerRadiusProperty, new CornerRadius(8)), (TemplatedControl.BackgroundProperty, UiTheme.Bg),
            (TemplatedControl.BorderBrushProperty, UiTheme.Line2), (TemplatedControl.ForegroundProperty, UiTheme.Text), (TemplatedControl.FontSizeProperty, 12.5),
            (TemplatedControl.PaddingProperty, new Thickness(9, 0)), (TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center),
            (Control.FocusAdornerProperty, Focus(10)));
        S(x => x!.OfType<TextBox>().Class(":pointerover").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, UiTheme.Bg), (Border.BorderBrushProperty, UiTheme.Text3));
        S(x => x!.OfType<TextBox>().Class(":focus").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, UiTheme.Bg), (Border.BorderBrushProperty, UiTheme.Accent), (Border.BorderThicknessProperty, new Thickness(1)));
        S(x => x!.OfType<TextBox>().Class(":disabled"), (TemplatedControl.ForegroundProperty, UiTheme.Text3));
        S(x => x!.OfType<TextBox>().Class(":disabled").Template().OfType<Border>().Name("PART_BorderElement"), (Border.BackgroundProperty, UiTheme.Bg), (Border.BorderBrushProperty, UiTheme.Line));

        S(x => x!.OfType<ComboBox>(),
            (Layoutable.HeightProperty, 30.0), (Layoutable.MinHeightProperty, 30.0), (TemplatedControl.CornerRadiusProperty, new CornerRadius(8)), (TemplatedControl.BackgroundProperty, UiTheme.Bg),
            (TemplatedControl.BorderBrushProperty, UiTheme.Line2), (TemplatedControl.ForegroundProperty, UiTheme.Text), (TemplatedControl.FontSizeProperty, 12.5),
            (TemplatedControl.PaddingProperty, new Thickness(9, 0)), (ComboBox.VerticalContentAlignmentProperty, VerticalAlignment.Center),
            (Control.FocusAdornerProperty, Focus(10)));
        S(x => x!.OfType<ComboBox>().Class(":pointerover").Template().OfType<Border>().Name("Background"), (Border.BackgroundProperty, UiTheme.Surface2), (Border.BorderBrushProperty, UiTheme.Text3));
        S(x => x!.OfType<ComboBox>().Template().OfType<PathIcon>().Name("DropDownGlyph"), (Layoutable.WidthProperty, 10.0), (Layoutable.HeightProperty, 6.0), (TemplatedControl.ForegroundProperty, UiTheme.Text2));
        S(x => x!.OfType<ComboBox>().Class(":disabled"), (TemplatedControl.ForegroundProperty, UiTheme.Text3));
        S(x => x!.OfType<ComboBox>().Class(":disabled").Template().OfType<Border>().Name("Background"), (Border.BackgroundProperty, UiTheme.Bg), (Border.BorderBrushProperty, UiTheme.Line));

        // Lists: the list is itself the card (TablePanel); rows 30 high with a 3 px left edge, accent when current.
        S(x => x!.OfType<ListBox>(), (TemplatedControl.BackgroundProperty, Brushes.Transparent), (TemplatedControl.BorderThicknessProperty, new Thickness(0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(0)), (TemplatedControl.PaddingProperty, new Thickness(0)));
        S(x => x!.OfType<ListBoxItem>(), (Layoutable.HeightProperty, 30.0), (Layoutable.MinHeightProperty, 0.0), (TemplatedControl.PaddingProperty, new Thickness(10, 0)),
            (TemplatedControl.CornerRadiusProperty, new CornerRadius(0)), (TemplatedControl.BorderThicknessProperty, new Thickness(3, 0, 0, 0)),
            (TemplatedControl.BorderBrushProperty, Brushes.Transparent), (TemplatedControl.BackgroundProperty, Brushes.Transparent),
            (ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center), (Control.FocusAdornerProperty, Focus(2)));
        S(x => x!.OfType<ListBoxItem>().Class(":pointerover").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"),
            (ContentPresenter.BackgroundProperty, UiTheme.Surface2), (ContentPresenter.BorderBrushProperty, Brushes.Transparent), (ContentPresenter.ForegroundProperty, UiTheme.Text));
        S(x => x!.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"),
            (ContentPresenter.BackgroundProperty, UiTheme.Surface3), (ContentPresenter.BorderBrushProperty, UiTheme.Accent), (ContentPresenter.ForegroundProperty, UiTheme.Text));

        // Tabs / segments (.tabs): equal columns in a 32 high line2 frame; current = s3, tx, 700, 2 px tx underline.
        S(x => x!.OfType<ListBox>().Class("tabs"), (Layoutable.HeightProperty, 32.0), (TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            (TemplatedControl.BorderBrushProperty, UiTheme.Line2), (TemplatedControl.CornerRadiusProperty, new CornerRadius(8)), (Visual.ClipToBoundsProperty, true));
        S(x => x!.OfType<ListBox>().Class("tabs").Descendant().OfType<ListBoxItem>(), (Layoutable.HeightProperty, 30.0), (TemplatedControl.PaddingProperty, new Thickness(0)),
            (TemplatedControl.BorderThicknessProperty, new Thickness(0, 0, 0, 2)), (TemplatedControl.FontSizeProperty, 11.5), (TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
            (TemplatedControl.ForegroundProperty, UiTheme.Text2), (ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
        S(x => x!.OfType<ListBox>().Class("tabs").Descendant().OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"),
            (ContentPresenter.BackgroundProperty, UiTheme.Surface3), (ContentPresenter.BorderBrushProperty, UiTheme.Text), (ContentPresenter.ForegroundProperty, UiTheme.Text),
            (ContentPresenter.FontWeightProperty, FontWeight.Bold));

        // Confirmation checkbox: 16×16 box, radius 4; checked = accent with acc-ink glyph; content 8 px to the right.
        S(x => x!.OfType<CheckBox>(), (TemplatedControl.FontSizeProperty, 12.5), (TemplatedControl.ForegroundProperty, UiTheme.Text),
            (TemplatedControl.PaddingProperty, new Thickness(8, 0, 0, 0)), (Control.FocusAdornerProperty, Focus(6)));
        S(x => x!.OfType<CheckBox>().Template().OfType<Border>().Name("NormalRectangle"), (Layoutable.WidthProperty, 16.0), (Layoutable.HeightProperty, 16.0),
            (Border.CornerRadiusProperty, new CornerRadius(4)), (Border.BorderThicknessProperty, new Thickness(1)), (Border.BorderBrushProperty, UiTheme.Line2), (Border.BackgroundProperty, UiTheme.Bg));
        S(x => x!.OfType<CheckBox>().Class(":pointerover").Template().OfType<Border>().Name("NormalRectangle"), (Border.BorderBrushProperty, UiTheme.Text3), (Border.BackgroundProperty, UiTheme.Bg));
        S(x => x!.OfType<CheckBox>().Class(":checked").Template().OfType<Border>().Name("NormalRectangle"), (Border.BorderBrushProperty, UiTheme.Accent), (Border.BackgroundProperty, UiTheme.Accent));
        S(x => x!.OfType<CheckBox>().Class(":checked").Template().OfType<Avalonia.Controls.Shapes.Path>().Name("CheckGlyph"), (Shape.FillProperty, UiTheme.AccentInk));

        // On/off switch (.tog): 34×20 track, radius 10, line2 border, s3; 14 px tx2 knob; on = accent with acc-ink knob.
        S(x => x!.OfType<ToggleButton>().Class("toggle"), (Control.FocusAdornerProperty, Focus(12)));
        S(x => x!.OfType<ToggleButton>().Class("toggle").Template().OfType<Border>().Name("Track"), (Border.BackgroundProperty, UiTheme.Surface3), (Border.BorderBrushProperty, UiTheme.Line2));
        S(x => x!.OfType<ToggleButton>().Class("toggle").Template().OfType<Ellipse>().Name("Knob"), (Shape.FillProperty, UiTheme.Text2), (Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Left));
        S(x => x!.OfType<ToggleButton>().Class("toggle").Class(":checked").Template().OfType<Border>().Name("Track"), (Border.BackgroundProperty, UiTheme.Accent), (Border.BorderBrushProperty, UiTheme.Accent));
        S(x => x!.OfType<ToggleButton>().Class("toggle").Class(":checked").Template().OfType<Ellipse>().Name("Knob"), (Shape.FillProperty, UiTheme.AccentInk), (Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Right));
        S(x => x!.OfType<ToggleButton>().Class("toggle").Class(":disabled"), (Visual.OpacityProperty, 0.5));

        S(x => x!.OfType<ProgressBar>(), (Layoutable.MinHeightProperty, 4.0), (TemplatedControl.ForegroundProperty, UiTheme.Accent), (TemplatedControl.BackgroundProperty, UiTheme.Surface3), (TemplatedControl.CornerRadiusProperty, new CornerRadius(2)));
        return styles;
    }

    /// <summary>Section title in capitals (.cap: 10.5 px, 700, letter-spacing .9, tx2).</summary>
    internal static TextBlock SectionLabel(string text) => new()
    {
        Text = text.ToUpper(System.Globalization.CultureInfo.CurrentCulture), FontSize = 10.5, FontWeight = FontWeight.Bold,
        Foreground = UiTheme.Text2, LetterSpacing = 0.9,
    };

    /// <summary>A labelled panel: capital title 6 px above a card (s1, line border, radius 10).</summary>
    internal static Control Section(string label, Control content, string? name = null)
    {
        var stack = new StackPanel { Spacing = 6 };
        if (name is not null) stack.Name = name;
        stack.Children.Add(SectionLabel(label));
        stack.Children.Add(Panel(content));
        return stack;
    }

    /// <summary>The page column: sections 16 px apart (--pad).</summary>
    internal static StackPanel Stack(params Control[] children)
    {
        var stack = new StackPanel { Spacing = 16 };
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    /// <summary>A card with the prototype's panel look (padding 12).</summary>
    internal static Border Panel(Control content) => new()
    {
        Child = content, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(12),
    };

    /// <summary>A list or table that is itself the card: s1, line border, radius 10, no padding, clipped.</summary>
    internal static Border TablePanel(Control? content = null) => new()
    {
        Child = content, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(0), ClipToBounds = true,
    };

    /// <summary>Header row of a <see cref="TablePanel"/>: 30 high, 11.5 px tx2, bottom line, rows' padding (13 left).</summary>
    internal static Border TableHeader(string columns, params string[] headers)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = new TextBlock { Text = headers[i], FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }
        return new Border { Child = grid, Height = 30, Padding = new Thickness(13, 0, 10, 0), BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    /// <summary>
    /// A row of a slot list (IR bank, SnapTone slots; studio-ir-snaptone-lists.md S3): the slot label in tx3 in a
    /// <paramref name="labelWidth"/> column, then the name, or italic tx3 "vacío" when the slot is <paramref name="empty"/>.
    /// </summary>
    internal static Control SlotRow(string label, string name, bool empty, double labelWidth = 26)
    {
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(new GridLength(labelWidth)), new ColumnDefinition(GridLength.Star) } };
        row.Children.Add(new TextBlock { Text = label, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center });
        var cell = empty || name.Length == 0
            ? EmptyCell()
            : new TextBlock { Text = name, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(cell, 1);
        row.Children.Add(cell);
        return row;
    }

    /// <summary>A slot list: transparent, no border, one <paramref name="row"/> per slot.</summary>
    internal static ListBox SlotList<T>(string name, Func<T, Control> row) => new()
    {
        Name = name, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
        ItemTemplate = new FuncDataTemplate<T>((slot, _) => slot is null ? null : row(slot)), // a replaced ItemsSource hands the template a null once
    };

    /// <summary>
    /// The left pane of a slot area (288 wide, surface 1, right line): the cap and the <paramref name="count"/> on one 36 px
    /// row, then the <paramref name="list"/> with the <paramref name="empty"/> state laid over it until the slots are read.
    /// </summary>
    internal static Border SlotPane(string name, string caption, TextBlock count, Control list, Control empty)
    {
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var cap = SectionLabel(caption);
        cap.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(cap);
        Grid.SetColumn(count, 1);
        top.Children.Add(count);
        var topRow = new Border { Child = top, Height = 36, Padding = new Thickness(12, 0) };
        var rows = new Grid();
        rows.Children.Add(list);
        rows.Children.Add(empty);
        var content = new DockPanel();
        DockPanel.SetDock(topRow, Dock.Top);
        content.Children.Add(topRow);
        content.Children.Add(rows);
        return new Border
        {
            Name = name, Child = content, Width = 288, Background = UiTheme.Surface1, BorderBrush = UiTheme.Line,
            BorderThickness = new Thickness(0, 0, 1, 0),
        };
    }

    /// <summary>An empty row or slot: italic tx3 "vacío".</summary>
    internal static TextBlock EmptyCell(string? text = null) => new()
    {
        Text = text ?? MacText.T("vacío"), FontStyle = FontStyle.Italic, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>The one empty state: centred column (max 320), area icon, title, text and an optional (amber) action.</summary>
    internal static Control Empty(string iconData, string title, string text, Button? action = null)
    {
        var stack = new StackPanel { MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = Icon(iconData, 20, UiTheme.Text3);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(icon);
        stack.Children.Add(new TextBlock
        {
            Text = title, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
        });
        stack.Children.Add(new TextBlock
        {
            Text = text, FontSize = 11.5, Foreground = UiTheme.Text2, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            LineHeight = 16, Margin = new Thickness(0, 4, 0, 0),
        });
        if (action is not null)
        {
            (action.Parent as Panel)?.Children.Remove(action);
            action.HorizontalAlignment = HorizontalAlignment.Center;
            action.Margin = new Thickness(0, 12, 0, 0);
            stack.Children.Add(action);
        }
        return stack;
    }

    /// <summary>A boxed note (.srcnote): line border, radius 7, 11 px tx2; <paramref name="onBackground"/> uses s1 instead of bg.</summary>
    internal static Border Notice(string text, bool onBackground = false) => new()
    {
        Padding = new Thickness(8, 5, 8, 6), CornerRadius = new CornerRadius(7), BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
        Background = onBackground ? UiTheme.Surface1 : UiTheme.Bg,
        Child = new TextBlock { Text = text, FontSize = 11, LineHeight = 14, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap },
    };

    /// <summary>A caption above an input.</summary>
    internal static Control Field(string label, Control input) => Field(label, input, null);

    /// <summary>A short caption (11.5/600 tx2) above an input and an optional rule note (11 px tx3) 4 px under it.</summary>
    internal static Control Field(string label, Control input, string? note)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = label, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2, Margin = new Thickness(0, 0, 0, 5) });
        stack.Children.Add(input);
        if (note is not null)
            stack.Children.Add(new TextBlock { Text = note, FontSize = 11, Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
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

    internal static TextBlock Hint(string text) => new() { Text = text, FontSize = 11.5, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, LineHeight = 16 };

    /// <summary>An on/off switch (.tog, 34×20) with its 12.5 px label 8 px to the right; IsChecked is the state.</summary>
    internal static ToggleButton Toggle(string label)
    {
        var toggle = new ToggleButton
        {
            Content = label, Background = Brushes.Transparent, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Template = new FuncControlTemplate<ToggleButton>((owner, scope) =>
            {
                var knob = new Ellipse { Name = "Knob", Width = 14, Height = 14, Margin = new Thickness(2, 0), VerticalAlignment = VerticalAlignment.Center };
                var track = new Border { Name = "Track", Width = 34, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = knob, VerticalAlignment = VerticalAlignment.Center };
                var label = new ContentPresenter
                {
                    Name = "Label", FontSize = 12.5, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center,
                    [!ContentPresenter.ContentProperty] = owner[!ContentControl.ContentProperty],
                };
                knob.RegisterInNameScope(scope);
                track.RegisterInNameScope(scope);
                label.RegisterInNameScope(scope);
                return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Children = { track, label } };
            }),
        };
        toggle.Classes.Add("toggle");
        return toggle;
    }

    /// <summary>Two-option (or more) control in the .tabs style: equal columns; SelectedIndex is the choice.</summary>
    internal static ListBox Tabs(string name, IEnumerable<string> options, int selected)
    {
        var tabs = new ListBox
        {
            Name = name, SelectionMode = SelectionMode.Single | SelectionMode.AlwaysSelected,
            ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid { Rows = 1 }),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(tabs, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(tabs, ScrollBarVisibility.Disabled);
        tabs.Classes.Add("tabs");
        foreach (var option in options) tabs.Items.Add(option);
        tabs.SelectedIndex = selected;
        return tabs;
    }

    /// <summary>[–] value [+]: two 30×30 buttons around a 56 wide centred value, gap 4; <paramref name="step"/> gets -1 or +1.</summary>
    internal static StackPanel Stepper(TextBox value, Action<int>? step = null)
    {
        (value.Parent as Panel)?.Children.Remove(value);
        Button Make(string text, int delta, string suffix)
        {
            var button = new Button { Content = text, Width = 30, Height = 30, Padding = new Thickness(0), FontSize = 14 };
            if (value.Name is { } name) button.Name = name + suffix;
            if (step is not null) button.Click += (_, _) => step(delta);
            return button;
        }
        value.Width = 56;
        value.TextAlignment = TextAlignment.Center;
        value.HorizontalContentAlignment = HorizontalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        row.Children.Add(Make("–", -1, "Minus"));
        row.Children.Add(value);
        row.Children.Add(Make("+", 1, "Plus"));
        return row;
    }

    /// <summary>A row of buttons; <paramref name="right"/> aligns them to the right edge.</summary>
    internal static StackPanel Actions(bool right, params Control[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        foreach (var button in buttons) { (button.Parent as Panel)?.Children.Remove(button); row.Children.Add(button); }
        return row;
    }

    /// <summary>Marks a button as the window's one commit action (amber).</summary>
    internal static T Primary<T>(T button) where T : Button { button.Classes.Add("primary"); return button; }

    /// <summary>Solid red (.btn.dng): only the confirm button of a destructive confirmation dialog.</summary>
    internal static T Danger<T>(T button) where T : Button { button.Classes.Add("danger"); return button; }

    /// <summary>A plain button with red text, for in-window buttons that open a destructive confirmation ("Borrar…").</summary>
    internal static T DangerText<T>(T button) where T : Button { button.Classes.Add("danger-text"); return button; }

    /// <summary>A 24 high button (.btn.sm) for a row of text.</summary>
    internal static T Small<T>(T button) where T : Button { button.Classes.Add("small"); return button; }

    /// <summary>
    /// A line icon with the two fixed sizes: 20 (area: box 24, stroke 1.6) or 14 (button: box 16, stroke 1.5). Without
    /// <paramref name="brush"/> it follows the hosting button's text colour.
    /// </summary>
    internal static Control Icon(string data, double size, IBrush? brush = null) =>
        size >= 20 ? Icon(data, size, 24, 1.6, brush) : Icon(data, size, 16, 1.5, brush);

    /// <summary>A line icon: <paramref name="data"/> in a <paramref name="box"/> square shown at <paramref name="size"/>.</summary>
    internal static Control Icon(string data, double size, double box, double stroke, IBrush? brush = null) =>
        Icons.Make(data, size, box, stroke, brush);

    /// <summary>Icon + text button (.btn.ico): 14 px icon, gap 5, both centred. Header buttons use it (plain, never amber).</summary>
    internal static Button IconButton(string iconData, string text, string? name = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(Icon(iconData, 14));
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center });
        var button = new Button { Content = content };
        if (name is not null) button.Name = name;
        AutomationProperties.SetName(button, text);
        return button;
    }

    /// <summary>
    /// The header reload (studio-area-header-cleanup.md S3): the refresh icon alone, plain like every header button;
    /// tooltip and automation name «Recargar» (<see cref="RelabelReload"/> after a language change).
    /// </summary>
    internal static Button ReloadButton(string name)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(Icon(ReadIcon, 14));
        var button = new Button { Name = name, Content = content };
        RelabelReload(button);
        return button;
    }

    /// <summary>Sets the reload button's tooltip and automation name in the current language.</summary>
    internal static void RelabelReload(Button button)
    {
        var label = MacText.T("Recargar");
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
    }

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

/// <summary>
/// The slots an area read from the pedal this session (studio-ir-snaptone-lists.md S1, S3). An area view is created fresh on
/// every visit, so its host keeps one of these: arriving again shows the stored slots instead of reading the pedal, until the
/// pedal changed (another <c>session</c> object, i.e. a new connection) or a write made them stale (<see cref="Forget"/>).
/// </summary>
internal sealed class SessionSlots<T>
{
    object? session;
    IReadOnlyList<T>? slots;

    /// <summary>The stored slots when they were read in <paramref name="current"/> (a live connection), else null.</summary>
    internal IReadOnlyList<T>? Fresh(object? current) => current is not null && ReferenceEquals(current, session) ? slots : null;

    /// <summary>Remembers a complete read (<paramref name="expected"/> slots) made in <paramref name="current"/>; anything else forgets.</summary>
    internal void Store(object? current, IReadOnlyList<T> read, int expected)
    {
        if (current is null || read.Count != expected) { Forget(); return; }
        session = current;
        slots = read;
    }

    internal void Forget() { session = null; slots = null; }
}
