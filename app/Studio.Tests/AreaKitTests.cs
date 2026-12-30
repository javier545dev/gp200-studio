using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;
using Path = Avalonia.Controls.Shapes.Path;

namespace Gp200.Replica;

/// <summary>odd/tasks/fable-review-areas.md part 1 (K1-K8): the shared look of the area windows.</summary>
[Collection("UiLanguage")]
public sealed class AreaKitTests
{
    sealed class ProfileHost : IProfileHost
    {
        AppPreferences preferences = new();
        public AppPreferences Load() => preferences;
        public void Save(AppPreferences value) => preferences = value;
        public bool Connected => false;
        public string? Warning => null;
        DeviceProfileMode mode;
        public DeviceProfileMode LoadMode() => mode;
        public void SaveMode(DeviceProfileMode value) => mode = value;
        public DetectedFirmware? Detected => null;
        public bool SuggestStock => false;
        public Task SwitchToStockAsync() => Task.CompletedTask;
    }

    static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static AreaView Open(Control? body = null, string? icon = null)
    {
        MacText.SetLanguage("es", persist: false);
        var window = icon is null ? new AreaView("T", "Sub", 600, 400) : new AreaView("T", "Sub", 600, 400, icon);
        if (body is not null) window.Body = body;
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    static Rect BoundsIn(Visual visual, Visual root) =>
        new(visual.TranslatePoint(new Point(0, 0), root) ?? default, visual.Bounds.Size);

    [AvaloniaFact]
    public void An_area_window_has_the_prototype_header_and_status_bar_instead_of_the_grey_title_bar()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new ProfileAreaWindow(new ProfileHost());
        window.Show();
        Assert.IsAssignableFrom<AreaView>(window);
        // A view in the main window's content area: its top bar keeps no traffic-light column (S4).
        var top = Named<Grid>(window, "AreaHeader");
        Assert.Equal(AreaView.HeaderHeight, top.Height);
        Assert.Equal(12, top.ColumnDefinitions[0].Width.Value);
        Assert.Equal("Perfil", Named<TextBlock>(window, "AreaTitle").Text);
        // The window's status text lives in the status bar at the bottom.
        var bar = Named<Grid>(window, "AreaStatusBar");
        Assert.Contains(bar.GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "ProfileStatus");
        // The main action is the amber primary button; the pedal state is a chip in the header.
        Assert.Contains("primary", Named<Button>(window, "SaveProfile").Classes);
        Assert.True(Named<Border>(window, "AreaChip").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Area_buttons_use_the_prototype_measures()
    {
        var window = new AreaView("T", "", 400, 300) { Body = new Button { Name = "B", Content = "x" } };
        window.Show();
        var button = Named<Button>(window, "B");
        Assert.Equal(30, button.MinHeight);
        Assert.Equal(new CornerRadius(8), button.CornerRadius);
        Assert.Same(UiTheme.Surface2, button.Background);
        Assert.Equal(12.5, button.FontSize);
        window.Close();
    }

    // K1.1, K1.4-K1.6: header 56 high; columns 12 px inset (no traffic lights: the view sits under the main header), icon, names, right cluster; title 19/22/700/.1; subtitle tx2.
    [AvaloniaFact]
    public void The_header_is_56_high_with_the_area_icon_a_19px_title_and_a_tx2_subtitle()
    {
        var window = Open(icon: Icons.Profile);
        Assert.Equal(UiTheme.HeaderHeight, AreaView.HeaderHeight);
        var header = Named<Grid>(window, "AreaHeader");
        Assert.Equal(56, header.Bounds.Height);
        Assert.Equal("12,Auto,1*,Auto", string.Join(",", header.ColumnDefinitions.Select(c => c.Width.ToString())));
        var icon = Named<Viewbox>(window, "AreaIcon");
        Assert.Equal(1, Grid.GetColumn(icon));
        Assert.Equal(20, icon.Width);
        Assert.Equal(20, icon.Height);
        Assert.Equal(new Thickness(4, 0, 10, 0), icon.Margin);
        Assert.Same(UiTheme.Text2, icon.GetVisualDescendants().OfType<Path>().Single().Stroke);
        var title = Named<TextBlock>(window, "AreaTitle");
        Assert.Equal(19, title.FontSize);
        Assert.Equal(22, title.LineHeight);
        Assert.Equal(0.1, title.LetterSpacing);
        Assert.Equal(FontWeight.Bold, title.FontWeight);
        Assert.Equal(TextTrimming.CharacterEllipsis, title.TextTrimming);
        Assert.Same(UiTheme.Text2, Named<TextBlock>(window, "AreaSubtitle").Foreground);
        Assert.Equal(0, ((StackPanel)title.Parent!).Spacing);
        // Title and subtitle block is vertically centred in the 56 px header.
        var names = BoundsIn((Visual)title.Parent!, header);
        Assert.Equal(28, names.Y + names.Height / 2, 1);
        window.Close();
    }

    [AvaloniaFact]
    public void Without_an_icon_the_header_keeps_the_same_columns()
    {
        var window = Open();
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Viewbox>(), v => v.Name == "AreaIcon");
        Assert.Equal(4, Named<Grid>(window, "AreaHeader").ColumnDefinitions.Count);
        window.Close();
    }

    // K1.2: chip first, then the header buttons, spacing 10, right margin 16.
    [AvaloniaFact]
    public void The_connection_chip_comes_before_the_header_buttons()
    {
        var window = Open();
        window.AddHeaderAction(new Button { Name = "Act", Content = "Read" });
        window.SetConnection(false);
        Dispatcher.UIThread.RunJobs();
        var chip = Named<Border>(window, "AreaChip");
        var cluster = (StackPanel)chip.Parent!;
        Assert.Equal(0, cluster.Children.IndexOf(chip));
        Assert.Equal(10, cluster.Spacing);
        Assert.Equal(new Thickness(0, 0, 16, 0), cluster.Margin);
        var header = Named<Grid>(window, "AreaHeader");
        Assert.True(BoundsIn(chip, header).Right < BoundsIn(Named<Button>(window, "Act"), header).Left);
        window.Close();
    }

    // K1.8, K1.9: one kit method, two texts; live = green text, green border and a glowing dot.
    [AvaloniaFact]
    public void SetConnection_shows_one_of_two_texts_and_the_live_style()
    {
        var window = Open();
        var chip = Named<Border>(window, "AreaChip");
        var text = chip.GetLogicalDescendants().OfType<TextBlock>().Single();
        var dot = chip.GetLogicalDescendants().OfType<Ellipse>().Single();

        window.SetConnection(true);
        Assert.True(chip.IsVisible);
        Assert.Equal("GP-200 conectada", text.Text);
        Assert.Same(UiTheme.Live, text.Foreground);
        Assert.Equal(Color.Parse("#804ADE80"), ((ISolidColorBrush)chip.BorderBrush!).Color);
        Assert.Same(UiTheme.Live, dot.Fill);
        var glow = Assert.IsType<DropShadowEffect>(dot.Effect);
        Assert.Equal(8, glow.BlurRadius);
        Assert.Equal(Color.Parse("#4ADE80"), glow.Color);
        Assert.Equal(0, glow.OffsetX);
        Assert.Equal(0, glow.OffsetY);

        window.SetConnection(false);
        Assert.Equal("GP-200 desconectada", text.Text);
        Assert.Same(UiTheme.Text2, text.Foreground);
        Assert.Same(UiTheme.Line, chip.BorderBrush);
        Assert.Null(dot.Effect);
        window.Close();

        MacText.SetLanguage("en", persist: false);
        window = new AreaView("T", "", 400, 300);
        window.SetConnection(true);
        Assert.Equal("GP-200 connected", Named<Border>(window, "AreaChip").GetLogicalDescendants().OfType<TextBlock>().Single().Text);
        window.SetConnection(false);
        Assert.Equal("GP-200 disconnected", Named<Border>(window, "AreaChip").GetLogicalDescendants().OfType<TextBlock>().Single().Text);
        MacText.SetLanguage("es", persist: false);
    }

    // K2.1-K2.3: status bar 24 high, margin 16, tx2, no wrap with ellipsis and a tooltip; danger only for errors.
    [AvaloniaFact]
    public void The_status_bar_is_24_high_tx2_and_never_wraps()
    {
        var window = Open();
        var status = new TextBlock { Name = "S", Foreground = UiTheme.Text };
        window.UseStatus(status);
        window.SetStatusHint("hint");
        status.Text = "A very long status line that would otherwise wrap onto a second line and grow the bar";
        Dispatcher.UIThread.RunJobs();
        var bar = Named<Grid>(window, "AreaStatusBar");
        Assert.Equal(UiTheme.StatusHeight, bar.Height);
        Assert.Equal(24, bar.Bounds.Height);
        Assert.Equal(TextWrapping.NoWrap, status.TextWrapping);
        Assert.Equal(TextTrimming.CharacterEllipsis, status.TextTrimming);
        Assert.Same(UiTheme.Text2, status.Foreground);
        Assert.Equal(status.Text, ToolTip.GetTip(status));
        Assert.Equal(new Thickness(16, 0), ((Control)status.Parent!).Margin);
        Assert.Same(UiTheme.Text2, bar.Children.OfType<TextBlock>().Single(t => t.Text == "hint").Foreground);

        window.SetStatus("Fallo", error: true);
        Assert.Equal("Fallo", status.Text);
        Assert.Same(UiTheme.Danger, status.Foreground);
        window.SetStatus("Sin conexión");
        Assert.Same(UiTheme.Text2, status.Foreground);
        window.Close();
    }

    [AvaloniaFact]
    public void SetStatus_works_without_UseStatus()
    {
        var window = Open();
        window.SetStatus("Listo");
        Assert.Equal("Listo", Named<TextBlock>(window, "AreaStatus").Text);
        window.Close();
    }

    // K3.1-K3.5: capital label 10.5/.9/tx2; section gap 6; page stack 16; card padding 12; table panel.
    [AvaloniaFact]
    public void Sections_cards_and_stacks_use_the_prototype_gaps()
    {
        var label = AreaKit.SectionLabel("Perfil");
        Assert.Equal("PERFIL", label.Text);
        Assert.Equal(10.5, label.FontSize);
        Assert.Equal(0.9, label.LetterSpacing);
        Assert.Equal(FontWeight.Bold, label.FontWeight);
        Assert.Same(UiTheme.Text2, label.Foreground);
        Assert.Equal(6, ((StackPanel)AreaKit.Section("x", new TextBlock())).Spacing);
        var stack = AreaKit.Stack(new TextBlock(), new TextBlock());
        Assert.Equal(16, stack.Spacing);
        Assert.Equal(2, stack.Children.Count);
        Assert.Equal(new Thickness(12), AreaKit.Panel(new TextBlock()).Padding);
        var table = AreaKit.TablePanel(new TextBlock());
        Assert.Same(UiTheme.Surface1, table.Background);
        Assert.Same(UiTheme.Line, table.BorderBrush);
        Assert.Equal(new Thickness(1), table.BorderThickness);
        Assert.Equal(new CornerRadius(10), table.CornerRadius);
        Assert.Equal(new Thickness(0), table.Padding);
        Assert.True(table.ClipToBounds);
    }

    // K3.3: the scrollbar never covers the cards.
    [AvaloniaFact]
    public void ScrollBody_keeps_a_gutter_for_the_scrollbar()
    {
        var window = Open();
        var content = new StackPanel();
        window.ScrollBody(content);
        var scroll = Assert.IsType<ScrollViewer>(window.Body);
        Assert.Same(content, scroll.Content);
        Assert.Equal(new Thickness(0, 0, 16, 0), content.Margin);
        Assert.Equal(new Thickness(16, 16, 0, 16), ((Border)scroll.Parent!).Padding);
        window.Close();
    }

    // K5.1, K5.2, K5.4: 30 high, content centred on both axes, primary keeps weight 600.
    [AvaloniaFact]
    public void Buttons_are_30_high_with_the_label_centred()
    {
        var label = new TextBlock { Text = "Browse…" };
        var plain = new Button { Name = "B", Content = label, Width = 140 };
        var primary = AreaKit.Primary(new Button { Name = "P", Content = "Go" });
        var window = Open(new StackPanel { Children = { plain, primary } });
        Assert.Equal(30, plain.Height);
        Assert.Equal(30, plain.Bounds.Height);
        Assert.Equal(new Thickness(12, 0), plain.Padding);
        Assert.Equal(HorizontalAlignment.Center, plain.HorizontalContentAlignment);
        Assert.Equal(VerticalAlignment.Center, plain.VerticalContentAlignment);
        var box = BoundsIn(label, plain);
        Assert.Equal(70, box.X + box.Width / 2, 0.5);
        Assert.Equal(15, box.Y + box.Height / 2, 0.5);
        Assert.Equal(FontWeight.SemiBold, primary.FontWeight);
        Assert.Equal(30, primary.Bounds.Height);
        window.Close();
    }

    static ContentPresenter Presenter(Button button) =>
        button.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");

    // K5.5: every disabled variant is transparent with a line border and tx3 text.
    [AvaloniaFact]
    public void Disabled_buttons_of_every_variant_look_the_same()
    {
        var buttons = new[]
        {
            new Button { Content = "a", IsEnabled = false },
            AreaKit.Primary(new Button { Content = "b", IsEnabled = false }),
            AreaKit.Danger(new Button { Content = "c", IsEnabled = false }),
            AreaKit.DangerText(new Button { Content = "d", IsEnabled = false }),
        };
        var panel = new StackPanel();
        foreach (var b in buttons) panel.Children.Add(b);
        var window = Open(panel);
        foreach (var b in buttons)
        {
            var p = Presenter(b);
            Assert.Equal(Colors.Transparent, ((ISolidColorBrush)p.Background!).Color);
            Assert.Same(UiTheme.Line, p.BorderBrush);
            Assert.Same(UiTheme.Text3, p.Foreground);
        }
        window.Close();
    }

    // K5.6, K5.7: solid danger, danger-text, small.
    [AvaloniaFact]
    public void Danger_danger_text_and_small_buttons_follow_the_artboard()
    {
        var danger = AreaKit.Danger(new Button { Content = "Borrar" });
        var dangerText = AreaKit.DangerText(new Button { Content = "Borrar…" });
        var small = AreaKit.Small(new Button { Content = "Comprobar" });
        var window = Open(new StackPanel { Children = { danger, dangerText, small } });
        Assert.Same(UiTheme.Danger, danger.Background);
        Assert.Same(UiTheme.Danger, danger.BorderBrush);
        Assert.Equal(Color.Parse("#230705"), ((ISolidColorBrush)danger.Foreground!).Color);
        Assert.Same(UiTheme.Danger, dangerText.Foreground);
        Assert.Same(UiTheme.Surface2, dangerText.Background);
        Assert.Equal(24, small.Height);
        Assert.Equal(24, small.Bounds.Height);
        Assert.Equal(new Thickness(9, 0), small.Padding);
        Assert.Equal(11.5, small.FontSize);
        Assert.Equal(new CornerRadius(6), small.CornerRadius);
        window.Close();
    }

    // K5.8, K8: icon sizes are fixed (area 20 in a 24 box at 1.6, button 14 in a 16 box at 1.5).
    [AvaloniaFact]
    public void Icons_have_the_two_fixed_sizes()
    {
        static (double Size, double Box, double Stroke) Measure(Control icon)
        {
            var viewbox = Assert.IsType<Viewbox>(icon);
            var canvas = Assert.IsType<Canvas>(viewbox.Child);
            var path = canvas.Children.OfType<Path>().Single();
            Assert.Equal(PenLineCap.Round, path.StrokeLineCap);
            Assert.Equal(PenLineJoin.Round, path.StrokeJoin);
            Assert.Null(path.Fill);
            Assert.Equal(viewbox.Width, viewbox.Height);
            return (viewbox.Width, canvas.Width, path.StrokeThickness);
        }
        Assert.Equal((20, 24, 1.6), Measure(AreaKit.Icon(Icons.Nam, 20)));
        Assert.Equal((14, 16, 1.5), Measure(AreaKit.Icon(AreaKit.ReadIcon, 14)));
        Assert.Equal((20, 24, 1.6), Measure(AreaKit.Icon(Icons.Ir, 20, 24, 1.6, UiTheme.Text3)));

        var button = AreaKit.IconButton(AreaKit.ReadIcon, "Leer GP-200", "Read");
        Assert.Equal("Read", button.Name);
        var content = Assert.IsType<StackPanel>(button.Content);
        Assert.Equal(Orientation.Horizontal, content.Orientation);
        Assert.Equal(5, content.Spacing);
        Assert.Equal((14, 16, 1.5), Measure((Control)content.Children[0]));
        Assert.Equal("Leer GP-200", Assert.IsType<TextBlock>(content.Children[1]).Text);
        Assert.All(content.Children, c => Assert.Equal(VerticalAlignment.Center, c.VerticalAlignment));
        foreach (var data in new[] { AreaKit.ReadIcon, AreaKit.BackupIcon, AreaKit.PlayIcon, AreaKit.StopIcon })
            Assert.NotNull(Geometry.Parse(data));
    }

    // K7: footer bar between body and status bar, 50 high, s1, top line, buttons on the right; hidden when empty.
    [AvaloniaFact]
    public void The_footer_bar_holds_the_commit_buttons_above_the_status_bar()
    {
        var window = Open();
        var footer = Named<Border>(window, "AreaFooter");
        Assert.False(footer.IsVisible);
        var cancel = new Button { Name = "C", Content = "Cancelar" };
        var save = AreaKit.Primary(new Button { Name = "Sv", Content = "Guardar" });
        var progress = new ProgressBar { Name = "Pg" };
        window.SetFooter(progress, cancel, save);
        Dispatcher.UIThread.RunJobs();
        Assert.True(footer.IsVisible);
        Assert.Equal(50, footer.Height);
        Assert.Equal(50, footer.Bounds.Height);
        Assert.Same(UiTheme.Surface1, footer.Background);
        Assert.Same(UiTheme.Line, footer.BorderBrush);
        Assert.Equal(new Thickness(0, 1, 0, 0), footer.BorderThickness);
        Assert.Equal(new Thickness(16, 0), footer.Padding);
        var root = (Grid)footer.Parent!;
        Assert.Equal("Auto,1*,Auto,Auto", string.Join(",", root.RowDefinitions.Select(r => r.Height.ToString())));
        Assert.Equal(2, Grid.GetRow(footer));
        Assert.Equal(3, Grid.GetRow((Control)Named<Grid>(window, "AreaStatusBar").Parent!));
        var right = (StackPanel)save.Parent!;
        Assert.Same(right, cancel.Parent);
        Assert.Equal(8, right.Spacing);
        Assert.Equal(1, right.Children.IndexOf(save));
        Assert.Equal(4, progress.Height);
        Assert.Equal(180, progress.Width);
        Assert.Equal(VerticalAlignment.Center, progress.VerticalAlignment);
        Assert.True(BoundsIn(save, window).Bottom <= BoundsIn(Named<Grid>(window, "AreaStatusBar"), window).Top);
        window.SetFooter(null);
        Assert.False(footer.IsVisible);
        window.Close();
    }

    // K4.2, K4.5: fields 30 high at 12.5 px; caption above, note under.
    [AvaloniaFact]
    public void Fields_are_30_high_with_a_caption_and_a_note()
    {
        var box = new TextBox { Name = "Nm" };
        var combo = new ComboBox { Name = "Cb" };
        var field = AreaKit.Field("Nombre", box, "1–16 caracteres");
        var window = Open(new StackPanel { Children = { field, combo } });
        Assert.Equal(30, box.Bounds.Height);
        Assert.Equal(30, combo.Bounds.Height);
        Assert.Equal(12.5, box.FontSize);
        Assert.Equal(12.5, combo.FontSize);
        Assert.Equal(new Thickness(9, 0), box.Padding);
        var parts = ((StackPanel)field).Children;
        Assert.Equal(3, parts.Count);
        var note = Assert.IsType<TextBlock>(parts[2]);
        Assert.Equal("1–16 caracteres", note.Text);
        Assert.Equal(11, note.FontSize);
        Assert.Same(UiTheme.Text3, note.Foreground);
        Assert.Equal(4, note.Margin.Top);
        window.Close();
    }

    // K4.6: the on/off switch is 34x20 with a 14 px knob.
    [AvaloniaFact]
    public void Toggle_is_a_34_by_20_switch_with_its_label()
    {
        var toggle = AreaKit.Toggle("Afinador");
        toggle.Name = "Tg";
        var window = Open(toggle);
        var track = toggle.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Track");
        Assert.Equal(34, track.Bounds.Width);
        Assert.Equal(20, track.Bounds.Height);
        Assert.Equal(new CornerRadius(10), track.CornerRadius);
        var knob = toggle.GetVisualDescendants().OfType<Ellipse>().Single(e => e.Name == "Knob");
        Assert.Equal(14, knob.Bounds.Width);
        Assert.Same(UiTheme.Surface3, track.Background);
        var offX = knob.Bounds.X;
        toggle.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Same(UiTheme.Accent, track.Background);
        Assert.True(knob.Bounds.X > offX);
        Assert.Equal("Afinador", toggle.Content);
        window.Close();
    }

    // K6.4: one empty-state pattern.
    [AvaloniaFact]
    public void Empty_state_is_one_centred_column()
    {
        var action = new Button { Content = "Leer" };
        var empty = Assert.IsType<StackPanel>(AreaKit.Empty(Icons.Settings, "Sin datos", "Lee la pedalera.", action));
        Assert.Equal(320, empty.MaxWidth);
        Assert.Equal(HorizontalAlignment.Center, empty.HorizontalAlignment);
        Assert.Equal(VerticalAlignment.Center, empty.VerticalAlignment);
        var title = empty.Children.OfType<TextBlock>().First();
        Assert.Equal(12.5, title.FontSize);
        Assert.Equal(FontWeight.SemiBold, title.FontWeight);
        var text = empty.Children.OfType<TextBlock>().Last();
        Assert.Equal(11.5, text.FontSize);
        Assert.Same(UiTheme.Text2, text.Foreground);
        Assert.Equal(16, text.LineHeight);
        Assert.Equal(TextAlignment.Center, text.TextAlignment);
        Assert.Same(action, empty.Children.Last());
        Assert.Equal(20, ((Viewbox)empty.Children[0]).Width);
    }

    // K6.6, K6.7: notice box and hint.
    [AvaloniaFact]
    public void Hints_and_notices_use_tx2()
    {
        var hint = AreaKit.Hint("x");
        Assert.Equal(11.5, hint.FontSize);
        Assert.Same(UiTheme.Text2, hint.Foreground);
        Assert.Equal(16, hint.LineHeight);
        var notice = AreaKit.Notice("y");
        Assert.Equal(new Thickness(8, 5, 8, 6), notice.Padding);
        Assert.Equal(new CornerRadius(7), notice.CornerRadius);
        Assert.Same(UiTheme.Bg, notice.Background);
        Assert.Same(UiTheme.Surface1, AreaKit.Notice("z", onBackground: true).Background);
        var text = Assert.IsType<TextBlock>(notice.Child);
        Assert.Equal(11, text.FontSize);
        Assert.Equal(14, text.LineHeight);
    }

    // K6.1: list rows 30 high, 3 px left border; selected = s3 + accent border.
    [AvaloniaFact]
    public void List_rows_mark_the_current_row_with_an_accent_edge()
    {
        var list = new ListBox { ItemsSource = new[] { "Uno", "Dos" }, SelectedIndex = 0 };
        var window = Open(AreaKit.TablePanel(list));
        var items = list.GetVisualDescendants().OfType<ListBoxItem>().ToList();
        Assert.Equal(30, items[0].Bounds.Height);
        Assert.Equal(new Thickness(3, 0, 0, 0), items[0].BorderThickness);
        var selected = items[0].GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
        Assert.Same(UiTheme.Surface3, selected.Background);
        Assert.Same(UiTheme.Accent, selected.BorderBrush);
        Assert.Equal(new Thickness(0), list.BorderThickness);
        window.Close();
    }
}
