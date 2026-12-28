// Ported from Editor/Source/UI/SceneToolbar.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class SceneToolbar : StackPanel
{
    internal readonly Button BaseButton = new() { Content = "BASE", Tag = "scene-base", MinWidth = 42 };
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
        Spacing = 4;
        Children.Add(BaseButton);
        BaseButton.Click += (_, _) => Confirm(4);
        for (var i = 0; i < Buttons.Length; i++)
        {
            var scene = i;
            var button = new Button
            {
                Content = ((char)('A' + i)).ToString(),
                Tag = $"scene-{i}",
                MinWidth = 28,
                Padding = new Thickness(6, 7)
            };
            ToolTip.SetTip(button, UiText.T("Click to recall. Right-click to capture. Save to retain Scenes."));
            button.Click += async (_, _) => await Run(scene < 4 ? 3 + scene : 7 + scene);
            button.AddHandler(PointerPressedEvent, async (_, eventArgs) =>
            {
                if (!eventArgs.GetCurrentPoint(button).Properties.IsRightButtonPressed)
                    return;
                eventArgs.Handled = true;
                await Run(scene < 4 ? 7 + scene : 11 + scene);
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            Buttons[i] = button;
            Children.Add(button);
        }
        Refresh();
    }

    internal void Session(bool custom, bool ready, int? slot)
    {
        // Keep the control visible in the disconnected shell. Its state and commands remain inert
        // until Core's session reports a confirmed custom-firmware device.
        IsVisible = true;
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

    async Task Run(int command)
    {
        if (busy || paused || !connected || Status is null)
        {
            Refresh();
            return;
        }
        if (command >= 3 && Status == 4)
            return;
        busy = true;
        Refresh();
        try
        {
            Confirm(await Execute(command));
        }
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
        var enabled = Status.HasValue ? Status != 4 : connected && Slot.HasValue;
        BaseButton.Background = Status == 4 ? Brush.Parse("#1A5F59") : Brush.Parse("#24303E");
        BaseButton.Foreground = Status == 4 ? Brushes.White : Brushes.LightGray;
        BaseButton.IsEnabled = connected && Status.HasValue && !busy && !paused;
        for (var i = 0; i < Buttons.Length; i++)
        {
            var selected = Status == SceneMailbox.StatusFor(i);
            Buttons[i].Background = selected ? Brush.Parse("#1A5F59") : Brush.Parse("#24303E");
            Buttons[i].Foreground = selected ? Brushes.White : Brushes.LightGray;
            Buttons[i].FontWeight = selected ? FontWeight.Bold : FontWeight.Normal;
            Buttons[i].IsEnabled = enabled && BaseButton.IsEnabled && (i < 4 || Mx42SceneUsb.Universal);
        }
    }
}
