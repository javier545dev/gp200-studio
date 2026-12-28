// Ported from Editor/Source/UI/SceneToolbar.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>Scene recall/capture gestures; Core owns the mailbox transaction and readback.</summary>
internal sealed class SceneToolbar : StackPanel
{
    internal readonly CheckBox Toggle = new() { Content = "Enable Scenes", Tag = "scene-toggle", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) };
    internal readonly StackPanel Choices = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    internal readonly Button[] Buttons = new Button[8];
    internal Func<int, Task<int>> Execute { get; set; } = _ => throw new InvalidOperationException("Disconnected");
    internal Action<Exception>? Failed { get; set; }
    internal int? Status { get; private set; }
    internal int? Slot { get; private set; }
    bool connected;
    bool busy;
    bool paused;

    internal SceneToolbar()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(Toggle);
        Children.Add(Choices);
        Toggle.Click += async (_, _) => await Run(Status == ScenesOff ? 2 : 1);
        for (var index = 0; index < Buttons.Length; index++)
        {
            var scene = index;
            var button = new Button { Content = ((char)('A' + index)).ToString(), Tag = $"scene-{index}", MinWidth = 28, Padding = new Thickness(6, 7) };
            ToolTip.SetTip(button, MacText.T("Pulsa para recuperar. Pulsa de nuevo la escena activa para volver a BASE. Clic derecho para capturar. Guarda para conservar las escenas."));
            button.Click += async (_, _) => await Run(RecallCommandFor(scene));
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

    // Upstream SceneToolbar.cs:59: enabled=Status!=4. Status 4 means Scenes mode is off.
    // BASE is status 5 (SceneMailbox.StatusFor(255)), so recall stays enabled from BASE.
    internal const int ScenesOff = 4;

    internal static int RecallCommandFor(int scene) => scene is >= 0 and < 4 ? 3 + scene : scene is >= 4 and < 8 ? 7 + scene : throw new ArgumentOutOfRangeException(nameof(scene));
    internal static int CaptureCommandFor(int scene) => scene is >= 0 and < 4 ? 7 + scene : scene is >= 4 and < 8 ? 11 + scene : throw new ArgumentOutOfRangeException(nameof(scene));

    internal void Session(bool custom, bool ready, int? slot)
    {
        IsVisible = custom;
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
        Choices.IsVisible = enabled;
        for (var index = 0; index < Buttons.Length; index++)
        {
            var selected = Status == SceneMailbox.StatusFor(index);
            Buttons[index].Background = selected ? Brush.Parse("#1A5F59") : Brush.Parse("#24303E");
            Buttons[index].Foreground = selected ? Brushes.White : Brushes.LightGray;
            Buttons[index].FontWeight = selected ? FontWeight.Bold : FontWeight.Normal;
            Buttons[index].IsVisible = index < 4 || Mx42SceneUsb.Universal;
            Buttons[index].IsEnabled = enabled && Toggle.IsEnabled && (index < 4 || Mx42SceneUsb.Universal);
        }
    }
}
