// Ported from Editor/Source/UI/SceneToolbar.cs @ aac84f9
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class SceneToolbar : StackPanel
{
    internal readonly Button BaseButton = new() { Content = "BASE", Tag = "scene-base" };
    internal readonly Button[] Buttons = new Button[4];
    internal int? Status { get; private set; }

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
            var button = new Button { Content = ((char)('A' + i)).ToString(), Tag = $"scene-{i}", MinWidth = 32 };
            button.Click += (_, _) => Confirm(scene);
            Buttons[i] = button;
            Children.Add(button);
        }
        Confirm(4);
    }

    internal void Confirm(int? status)
    {
        Status = status;
        BaseButton.Background = status == 4 ? Brush.Parse("#1A5F59") : Brush.Parse("#24303E");
        for (var i = 0; i < Buttons.Length; i++)
            Buttons[i].Background = status == i ? Brush.Parse("#1A5F59") : Brush.Parse("#24303E");
    }
}
