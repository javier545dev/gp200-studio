using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Gp200.Ai.Providers;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/studio-ai-area.md S1/S3: the AI draft lives in the area rail and opens inside the main window.</summary>
[Collection("UiLanguage")]
public sealed class AiAreaTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    static EditorWindow Open(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static Control Rail(Window window) => window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "AreaRail");

    static Button RailItem(Window window) =>
        Rail(window).GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "IA");

    static List<string> HeaderButtons(Window window)
    {
        var header = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "HeaderBar");
        return header.GetVisualDescendants().OfType<Button>().Select(SceneBarTests.TextOf).OfType<string>().ToList();
    }

    static string ValidDraftText()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "fixtures", "ai", "drafts.json");
            if (!File.Exists(file)) continue;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.EnumerateArray().First(v => v.GetProperty("name").GetString() == "valid").GetProperty("text").GetString()!;
        }
        throw new DirectoryNotFoundException("fixtures/ai not found");
    }

    [AvaloniaFact]
    public void The_header_no_longer_has_the_ai_preset_button()
    {
        var window = Open();
        Assert.DoesNotContain("Preset con IA", HeaderButtons(window));
        window.Close();
        var english = Open("en");
        Assert.DoesNotContain("AI preset", HeaderButtons(english));
        english.Close();
    }

    [AvaloniaFact]
    public void The_rail_has_an_IA_item_with_a_line_icon_in_the_top_group()
    {
        var window = Open();
        var rail = Rail(window);
        var item = RailItem(window);
        Assert.Equal("IA", Assert.Single(item.GetVisualDescendants().OfType<TextBlock>()).Text);
        // Same style and size as the other rail icons: one 20x20 line path, stroke 1.6, round caps, no fill.
        var viewbox = Assert.Single(item.GetVisualDescendants().OfType<Viewbox>());
        Assert.Equal(20, viewbox.Bounds.Width, 1);
        Assert.Equal(20, viewbox.Bounds.Height, 1);
        var path = Assert.Single(item.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>());
        Assert.Equal(1.6, path.StrokeThickness, 3);
        Assert.Equal(Avalonia.Media.PenLineCap.Round, path.StrokeLineCap);
        Assert.Null(path.Fill);
        Assert.Equal(50, item.Bounds.Height, 1);
        // The editing group, not the docked Perfil / Ajustes group.
        double Top(Control c) => c.TranslatePoint(new Point(0, 0), rail)!.Value.Y;
        var perfil = rail.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Perfil");
        var effects = rail.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Efectos");
        Assert.True(Top(item) > Top(effects) - 1);
        Assert.DoesNotContain(rail.GetVisualDescendants().OfType<Button>(), b => Avalonia.Automation.AutomationProperties.GetName(b) == "Firmware");
        Assert.True(Top(perfil) - Top(item) > 40, "IA sits with the editing areas, apart from Perfil and Ajustes");
        window.Close();
    }

    [AvaloniaFact]
    public void The_IA_label_is_translated_to_AI_in_english()
    {
        var window = Open("en");
        Assert.Equal("AI", Assert.Single(RailItem(window).GetVisualDescendants().OfType<TextBlock>()).Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Selecting_IA_shows_the_draft_inside_the_main_window_without_a_new_window()
    {
        var window = Open();
        Assert.Null(window.ActiveArea);
        RailItem(window).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Task.Yield();
        window.UpdateLayout();

        var view = Assert.IsType<AiDraftWindow>(window.ActiveArea);
        Assert.False(typeof(Window).IsAssignableFrom(view.GetType()), "the AI draft is an area view, not a window");
        var content = window.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "AreaContent");
        Assert.True(content.IsVisible);
        Assert.Same(view, Assert.Single(content.GetVisualDescendants().OfType<AiDraftWindow>()));
        Assert.Same(window, TopLevel.GetTopLevel(view));
        // The draft form is there: request, provider, generate.
        Assert.Contains(view.GetVisualDescendants().OfType<Button>(), b => SceneBarTests.TextOf(b) == "Generar");
        // The rail marks it as the selected area.
        var marked = Rail(window).GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("rail-bar") && b.IsVisible).ToList();
        Assert.Single(marked);
        Assert.Same(Gp200.Replica.UiTheme.Text, RailItem(window).Foreground);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Open_in_editor_from_the_hosted_view_adds_the_draft_and_returns_to_the_editor()
    {
        var window = Open();
        string songs = Directory.CreateTempSubdirectory("gp200-ai-area-").FullName;
        window.AreaFactoryForTest = key => key == AiDraftWindow.WindowKey
            ? window.CreateAiDraftView(new AiDraftService(environment: _ => null), songs)
            : null;
        Assert.True(await window.NavigateAsync(AiDraftWindow.WindowKey));
        var view = Assert.IsType<AiDraftWindow>(window.ActiveArea);
        view.RequestBox.Text = "Chocolate - The 1975";
        view.ProviderBox.SelectedItem = "prompt";
        view.ResponseBox.Text = ValidDraftText();
        await view.GenerateAsync(refine: false);

        view.OpenInEditor();
        await Task.Yield();

        Assert.Null(window.ActiveArea);
        Assert.EndsWith("01-Chocolate.prst", window.CurrentPath);
        window.Close();
    }
}
