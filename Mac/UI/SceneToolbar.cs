// Ported from Editor/Source/UI/SceneToolbar.cs @ b7c6615; restyled as the scene bar of artboard 04 (main-fidelity S3).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>
/// Scene bar: BASE and A-H. With a Custom GP-200 connected the letters recall (click) and capture (right click) the
/// pedal's scenes; Core owns the mailbox transaction and readback. Without it they preview the scenes of the song spec.
/// </summary>
internal sealed class SceneToolbar : StackPanel
{
    internal readonly CheckBox Toggle = new() { Tag = "scene-toggle", IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), FontSize = 12 };
    internal readonly StackPanel Choices = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
    internal readonly Button BaseButton = SceneButton("BASE");
    internal readonly Button[] Buttons = new Button[8];
    internal Func<int, Task<int>> Execute { get; set; } = _ => throw new InvalidOperationException("Disconnected");
    internal Action<Exception>? Failed { get; set; }
    /// <summary>Shows a scene of the song spec on the chain (null = BASE) when no Custom GP-200 drives the bar.</summary>
    internal Action<string?>? Preview { get; set; }
    internal int? Status { get; private set; }
    internal int? Slot { get; private set; }
    bool connected;
    bool busy;
    bool paused;
    int? previewed;
    HashSet<string> stored = [];

    internal SceneToolbar()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        Toggle.Content = MacText.T("Activar escenas");
        Choices.Children.Add(BaseButton);
        Children.Add(Choices);
        Children.Add(Toggle);
        Toggle.Click += async (_, _) => await Run(Status == ScenesOff ? 2 : 1);
        ToolTip.SetTip(BaseButton, MacText.T("BASE es el preset guardado."));
        BaseButton.Click += async (_, _) => await ReturnToBase();
        for (var index = 0; index < Buttons.Length; index++)
        {
            var scene = index;
            var button = SceneButton(((char)('A' + index)).ToString());
            button.Tag = $"scene-{index}";
            ToolTip.SetTip(button, MacText.T("Pulsa para recuperar. Pulsa de nuevo la escena activa para volver a BASE. Clic derecho para capturar. Guarda para conservar las escenas."));
            button.Click += async (_, _) => await Pick(scene);
            var captureGesture = false;
            button.AddHandler(PointerPressedEvent, (_, eventArgs) =>
            {
                if (!eventArgs.GetCurrentPoint(button).Properties.IsRightButtonPressed)
                    return;
                captureGesture = true;
                eventArgs.Pointer.Capture(button);
                eventArgs.Handled = true;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            button.AddHandler(PointerReleasedEvent, async (_, eventArgs) =>
            {
                var capture = captureGesture && button.Bounds.Contains(eventArgs.GetPosition(button));
                captureGesture = false;
                if (eventArgs.Pointer.Captured == button)
                    eventArgs.Pointer.Capture(null);
                if (!capture)
                    return;
                eventArgs.Handled = true;
                await Run(CaptureCommandFor(scene));
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            button.AddHandler(PointerCaptureLostEvent, (_, _) => captureGesture = false);
            Buttons[index] = button;
            Choices.Children.Add(button);
        }
        Refresh();
    }

    // Artboard 04 .sc: 28 px high, 7 px radius, bold 12 px letter.
    static Button SceneButton(string label) => new()
    {
        Content = label, Height = 28, MinWidth = 28, Padding = new Thickness(10, 0), CornerRadius = new CornerRadius(7),
        BorderThickness = new Thickness(1), FontSize = 12, FontWeight = FontWeight.ExtraBold,
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
    };

    // Upstream SceneToolbar.cs:59: enabled=Status!=4. Status 4 means Scenes mode is off.
    // BASE is status 5 (SceneMailbox.StatusFor(255)), so recall stays enabled from BASE.
    internal const int ScenesOff = 4;

    internal static int RecallCommandFor(int scene) => scene is >= 0 and < 4 ? 3 + scene : scene is >= 4 and < 8 ? 7 + scene : throw new ArgumentOutOfRangeException(nameof(scene));
    internal static int CaptureCommandFor(int scene) => scene is >= 0 and < 4 ? 7 + scene : scene is >= 4 and < 8 ? 11 + scene : throw new ArgumentOutOfRangeException(nameof(scene));

    /// <summary>True when the connected Custom GP-200 drives the bar (its scene state is known).</summary>
    bool DeviceDriven => connected && Status.HasValue;

    /// <summary>The scene shown on the chain: the pedal's active scene, or the previewed one; null for BASE.</summary>
    internal string? ShownScene => ActiveIndex is int index ? ((char)('A' + index)).ToString() : null;

    int? ActiveIndex => DeviceDriven
        ? Enumerable.Range(0, Buttons.Length).Select(i => (int?)i).FirstOrDefault(i => Status == SceneMailbox.StatusFor(i!.Value))
        : previewed;

    /// <summary>The scene letters the song spec stores; the others are shown dimmed.</summary>
    internal void SetStored(IEnumerable<string> ids)
    {
        stored = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Refresh();
    }

    /// <summary>Back to BASE without notifying (the chain was rebuilt for another preset).</summary>
    internal void ResetPreview()
    {
        previewed = null;
        Refresh();
    }

    internal void Session(bool custom, bool ready, int? slot)
    {
        if (!ready || Slot != slot)
            Status = null;
        Slot = slot;
        connected = custom && ready;
        Refresh();
    }

    internal void Confirm(int? status)
    {
        if (status is < 0 or > 9)
            throw new ArgumentOutOfRangeException(nameof(status));
        Status = status;
        Refresh();
    }

    internal void Pause(bool value)
    {
        paused = value;
        Refresh();
    }

    internal Task CaptureForTestAsync(int scene, bool releasedInside) => releasedInside ? Run(CaptureCommandFor(scene)) : Task.CompletedTask;
    internal Task ToggleForTestAsync() => Run(Status == ScenesOff ? 2 : 1);
    internal Task ReturnToBaseForTestAsync() => ReturnToBase();

    async Task Pick(int scene)
    {
        if (DeviceDriven)
        {
            await Run(RecallCommandFor(scene));
            return;
        }
        previewed = previewed == scene ? null : scene;
        Refresh();
        Preview?.Invoke(ShownScene);
    }

    async Task ReturnToBase()
    {
        if (DeviceDriven)
        {
            // Upstream gesture: recalling the active scene again returns the pedal to BASE.
            if (ActiveIndex is int active)
                await Run(RecallCommandFor(active));
            return;
        }
        previewed = null;
        Refresh();
        Preview?.Invoke(null);
    }

    async Task Run(int command)
    {
        if (busy || paused || !connected || Status is null || (command >= 11 && !Mx42SceneUsb.Universal))
        {
            Refresh();
            return;
        }
        if (command >= 3 && Status == ScenesOff)
            return;
        busy = true;
        Refresh();
        try { Confirm(await Execute(command)); }
        catch (Exception error)
        {
            Confirm(null);
            Failed?.Invoke(error);
        }
        finally
        {
            busy = false;
            Refresh();
        }
    }

    void Refresh()
    {
        var enabled = Status.HasValue ? Status != ScenesOff : connected && Toggle.IsChecked == true;
        Toggle.IsChecked = enabled;
        Toggle.IsEnabled = connected && Status.HasValue && !busy && !paused;
        Toggle.IsVisible = connected;
        var device = DeviceDriven;
        var active = ActiveIndex;
        for (var index = 0; index < Buttons.Length; index++)
        {
            var available = index < 4 || Mx42SceneUsb.Universal;
            var empty = !device && !stored.Contains(((char)('A' + index)).ToString());
            Paint(Buttons[index], active == index, empty);
            Buttons[index].IsEnabled = !device || (enabled && Toggle.IsEnabled && available);
        }
        Paint(BaseButton, active is null, empty: false);
        BaseButton.IsEnabled = !device || (!busy && !paused);
    }

    /// <summary>Artboard 04: amber when pressed, outlined on s2 when stored, transparent and dimmed when empty.</summary>
    static void Paint(Button button, bool pressed, bool empty)
    {
        IBrush background = pressed ? UiTheme.Accent : empty ? Brushes.Transparent : UiTheme.Surface2;
        IBrush border = pressed ? UiTheme.Accent : empty ? UiTheme.Line : UiTheme.Line2;
        IBrush foreground = pressed ? UiTheme.AccentInk : empty ? UiTheme.Text3 : UiTheme.Text;
        button.Background = background;
        button.BorderBrush = border;
        button.Foreground = foreground;
        button.Padding = new Thickness(empty && !pressed ? 9 : 10, 0);
        // Fluent replaces the local brushes while hovered or pressed: keep the state colours there too.
        button.Resources["ButtonBackgroundPointerOver"] = pressed ? UiTheme.Accent : UiTheme.Surface3;
        button.Resources["ButtonBackgroundPressed"] = pressed ? UiTheme.Accent : UiTheme.Surface3;
        button.Resources["ButtonForegroundPointerOver"] = foreground;
        button.Resources["ButtonForegroundPressed"] = foreground;
        button.Resources["ButtonBorderBrushPointerOver"] = border;
        button.Resources["ButtonBorderBrushPressed"] = border;
        button.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
        button.Resources["ButtonBorderBrushDisabled"] = UiTheme.Line;
        button.Resources["ButtonForegroundDisabled"] = UiTheme.Text3;
    }
}
