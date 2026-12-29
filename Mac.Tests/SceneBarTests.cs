using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Main window fidelity T1 (odd/tasks/main-fidelity.md S3): the scene bar of artboard 04.</summary>
[Collection("UiLanguage")]
public sealed class SceneBarTests
{
    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public void The_scene_bar_shows_base_and_the_letters_a_to_h_with_base_active()
    {
        MacText.SetLanguage("es", persist: false);
        var toolbar = new SceneToolbar();
        Assert.Equal("BASE", toolbar.BaseButton.Content);
        Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "H"], toolbar.Buttons.Select(b => (string?)b.Content));
        Assert.All(toolbar.Buttons, b => Assert.True(b.IsVisible));
        Assert.Same(UiTheme.Accent, toolbar.BaseButton.Background);
        Assert.All(toolbar.Buttons, b => Assert.NotSame(UiTheme.Accent, b.Background));
    }

    [AvaloniaFact]
    public void Letters_with_no_stored_scene_are_dimmed()
    {
        var toolbar = new SceneToolbar();
        toolbar.SetStored(["A", "B", "C", "D"]);
        Assert.Same(UiTheme.Text, toolbar.Buttons[0].Foreground);
        Assert.Same(UiTheme.Text3, toolbar.Buttons[4].Foreground);
        Assert.Same(UiTheme.Text3, toolbar.Buttons[7].Foreground);
    }

    [AvaloniaFact]
    public void Without_a_device_a_letter_previews_its_scene_and_base_returns()
    {
        var toolbar = new SceneToolbar();
        var shown = new List<string?>();
        toolbar.Preview = shown.Add;

        Click(toolbar.Buttons[1]);
        Assert.Same(UiTheme.Accent, toolbar.Buttons[1].Background);
        Assert.NotSame(UiTheme.Accent, toolbar.BaseButton.Background);
        Click(toolbar.BaseButton);

        Assert.Equal(["B", null], shown);
        Assert.Same(UiTheme.Accent, toolbar.BaseButton.Background);
    }

    [AvaloniaFact]
    public void The_enable_toggle_only_shows_with_a_custom_gp200_connected()
    {
        MacText.SetLanguage("es", persist: false);
        var toolbar = new SceneToolbar();
        Assert.False(toolbar.Toggle.IsVisible);
        toolbar.Session(custom: true, ready: true, slot: 0);
        Assert.True(toolbar.Toggle.IsVisible);
        Assert.Equal("Activar escenas", toolbar.Toggle.Content);
    }

    [AvaloniaFact]
    public async Task On_the_device_base_recalls_the_active_scene_again_to_return_to_base()
    {
        var toolbar = new SceneToolbar();
        toolbar.Session(custom: true, ready: true, slot: 0);
        toolbar.Confirm(EditorWindow.SceneStatus(1));
        var commands = new List<int>();
        toolbar.Execute = command => { commands.Add(command); return Task.FromResult(5); };
        Assert.Same(UiTheme.Accent, toolbar.Buttons[1].Background);

        await toolbar.ReturnToBaseForTestAsync();

        Assert.Equal([SceneToolbar.RecallCommandFor(1)], commands);
        Assert.Same(UiTheme.Accent, toolbar.BaseButton.Background);
    }

    [AvaloniaFact]
    public void The_window_scene_bar_has_the_caption_the_buttons_and_the_explanation()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        var bar = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "SceneBar");
        var texts = bar.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("ESCENAS", texts);
        Assert.Contains(texts, t => t?.Contains("es el preset guardado") == true);
        Assert.Contains(bar.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "BASE" && b.IsVisible);
        Assert.Equal(UiTheme.SceneBarHeight, bar.Bounds.Height, 1);
        window.Close();
    }
}
