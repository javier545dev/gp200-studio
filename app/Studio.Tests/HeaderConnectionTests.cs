using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/studio-header-polish.md T2 (S6): the status chip and Conectar/Desconectar are ONE header control.</summary>
[Collection("UiLanguage")]
public sealed class HeaderConnectionTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Path.Combine(Path.GetTempPath(), $"gp200-headerconn-{Guid.NewGuid():N}");
    PedalLock? agent;

    public void Dispose()
    {
        agent?.Dispose();
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static EditorWindow Open(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static Button Connect(Window window) => Named<Button>(window, "ConnectButton");
    static string? Label(Window window) => SceneBarTests.TextOf(Connect(window));
    static Avalonia.Controls.Shapes.Ellipse Dot(Window window) => Named<Avalonia.Controls.Shapes.Ellipse>(window, "ConnectionDot");

    static void Paint(EditorWindow window, HeaderConnectionState state)
    {
        window.PaintConnectionForTest(state);
        window.UpdateLayout();
    }

    static void Hover(EditorWindow window, bool over)
    {
        var button = Connect(window);
        var point = over
            ? button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value
            : new Point(window.Bounds.Width / 2, window.Bounds.Height - 10);
        window.MouseMove(point, RawInputModifiers.None);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    // ---- one control, with a plug icon ---------------------------------------------------------------------------

    [AvaloniaFact]
    public void The_status_chip_is_gone_and_the_connect_button_is_the_only_connection_control()
    {
        var window = Open();
        var group = Named<Panel>(window, "HeaderConnectionGroup");
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name is "ConnectionChip" or "ConnectionPill");
        Assert.Equal(["ConnectButton", "RestartNow"],
            group.GetVisualDescendants().OfType<Button>().Select(b => b.Name).Where(n => !string.IsNullOrEmpty(n)).ToList());
        Assert.Equal("Conectar", Label(window));
        window.Close();
    }

    [AvaloniaFact]
    public void The_connect_button_has_a_status_dot_a_16px_plug_line_icon_and_a_label_in_that_order()
    {
        var window = Open();
        var button = Connect(window);
        var content = Assert.IsType<StackPanel>(button.Content);
        Assert.Equal(3, content.Children.Count);
        Assert.Same(Dot(window), content.Children[0]);
        Assert.Equal(7, Dot(window).Width);
        var icon = Assert.IsType<Viewbox>(content.Children[1]);
        Assert.Equal(16, icon.Bounds.Width, 1);
        var path = Assert.Single(icon.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.Equal(Geometry.Parse(Icons.Plug).Bounds, path.Data!.Bounds);
        Assert.Equal(1.5, path.StrokeThickness);
        Assert.IsType<TextBlock>(content.Children[2]);
        Assert.Equal(30, button.Bounds.Height, 1);
        Assert.Equal(30, button.MinHeight);
        Assert.Equal(new Thickness(12, 0), button.Padding);
        window.Close();
    }

    // ---- states --------------------------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Disconnected_is_a_primary_button_with_a_gray_dot_and_a_disconnected_tooltip()
    {
        var window = Open();
        Paint(window, HeaderConnectionState.Disconnected);
        var button = Connect(window);
        Assert.Equal("Conectar", Label(window));
        Assert.Contains("primary", button.Classes);
        Assert.True(button.IsEnabled);
        Assert.Same(UiTheme.Text3, Dot(window).Fill);
        Assert.Null(Dot(window).Effect);
        Assert.Equal("GP-200 desconectada. Pulsa para conectar", ToolTip.GetTip(button));
        Assert.Equal("Conectar", AutomationProperties.GetName(button));
        window.Close();
    }

    [AvaloniaFact]
    public void Connecting_is_a_disabled_quiet_button_that_says_Conectando()
    {
        var window = Open();
        Paint(window, HeaderConnectionState.Connecting);
        var button = Connect(window);
        Assert.Equal("Conectando…", Label(window));
        Assert.False(button.IsEnabled);
        Assert.DoesNotContain("primary", button.Classes);
        Assert.Equal("Conectando con la GP-200…", ToolTip.GetTip(button));
        window.Close();
    }

    [AvaloniaFact]
    public void Connected_is_a_quiet_button_with_a_green_glowing_dot_and_GP200_conectada()
    {
        var window = Open();
        Paint(window, HeaderConnectionState.Connected);
        var button = Connect(window);
        Assert.Equal("GP-200 conectada", Label(window));
        Assert.DoesNotContain("primary", button.Classes);
        Assert.True(button.IsEnabled);
        Assert.Same(UiTheme.Live, Dot(window).Fill);
        Assert.IsType<Avalonia.Media.DropShadowEffect>(Dot(window).Effect);
        Assert.Equal("Desconectar la GP-200", ToolTip.GetTip(button));
        Assert.Equal("Desconectar", AutomationProperties.GetName(button));
        window.Close();
    }

    [AvaloniaFact]
    public void Going_back_to_disconnected_restores_the_primary_look()
    {
        var window = Open();
        Paint(window, HeaderConnectionState.Connected);
        Paint(window, HeaderConnectionState.Disconnected);
        Assert.Equal("Conectar", Label(window));
        Assert.Contains("primary", Connect(window).Classes);
        Assert.Same(UiTheme.Text3, Dot(window).Fill);
        Assert.Null(Dot(window).Effect);
        window.Close();
    }

    // ---- hover ---------------------------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Hovering_the_connected_button_says_Desconectar_and_reverts_when_the_pointer_leaves()
    {
        var window = Open();
        Paint(window, HeaderConnectionState.Connected);
        double width = Connect(window).Bounds.Width;

        Hover(window, over: true);
        Assert.Equal("Desconectar", Label(window));
        Assert.Equal(width, Connect(window).Bounds.Width, 1); // the swap never moves the neighbours

        Hover(window, over: false);
        Assert.Equal("GP-200 conectada", Label(window));
        window.Close();
    }

    [AvaloniaFact]
    public void Hovering_the_disconnected_button_keeps_Conectar()
    {
        var window = Open();
        Paint(window, HeaderConnectionState.Disconnected);
        Hover(window, over: true);
        Assert.Equal("Conectar", Label(window));
        window.Close();
    }

    // ---- click ---------------------------------------------------------------------------------------------------

    [AvaloniaFact]
    public async Task Clicking_the_button_runs_the_existing_connect_path()
    {
        // Held by an agent: ToggleLiveAsync refuses before it would ever open MIDI, and says why in the status bar.
        agent = new PedalLock(Path.Combine(folder, "pedal.lock")) { Pid = 4242 };
        Assert.True(agent.TryAcquire(PedalLock.Gateway, out _));
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.PedalLock = new PedalLock(Path.Combine(folder, "pedal.lock"));
        window.Show();
        window.UpdateLayout();

        Connect(window).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        for (int i = 0; i < 100 && window.StatusText != "Pedal en uso por un agente"; i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        Assert.Equal("Pedal en uso por un agente", window.StatusText);
        Assert.False(window.IsLive);
        Assert.Equal("Conectar", Label(window)); // a refused connect leaves the disconnected look
        window.Close();
    }

    // ---- language ------------------------------------------------------------------------------------------------

    [AvaloniaFact]
    public void Every_state_has_an_English_text()
    {
        var window = Open("en");
        var button = Connect(window);
        Paint(window, HeaderConnectionState.Disconnected);
        Assert.Equal("Connect", Label(window));
        Assert.Equal("GP-200 disconnected. Click to connect", ToolTip.GetTip(button));
        Paint(window, HeaderConnectionState.Connecting);
        Assert.Equal("Connecting…", Label(window));
        Assert.Equal("Connecting to the GP-200…", ToolTip.GetTip(button));
        Paint(window, HeaderConnectionState.Connected);
        Assert.Equal("GP-200 connected", Label(window));
        Assert.Equal("Disconnect the GP-200", ToolTip.GetTip(button));
        Assert.Equal("Disconnect", AutomationProperties.GetName(button));
        Hover(window, over: true);
        Assert.Equal("Disconnect", Label(window));
        window.Close();
    }
}
