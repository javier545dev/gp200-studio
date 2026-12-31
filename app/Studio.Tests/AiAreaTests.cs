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

        var view = Assert.IsType<AiAreaView>(window.ActiveArea);
        Assert.False(typeof(Window).IsAssignableFrom(view.GetType()), "the AI draft is an area view, not a window");
        var content = window.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "AreaContent");
        Assert.True(content.IsVisible);
        Assert.Same(view, Assert.Single(content.GetVisualDescendants().OfType<AiAreaView>()));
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
        window.AreaFactoryForTest = key => key == AiAreaView.WindowKey
            ? window.CreateAiDraftView(new AiDraftService(environment: _ => null), songs)
            : null;
        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        var view = Assert.IsType<AiAreaView>(window.ActiveArea);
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

    // ---------- odd/tasks/roadmap-songs-live.md S7: the AI form survives leaving the area ----------

    static EditorWindow OpenWithAiFactory(string songs, Func<DraftRequest, Task<DraftResult>>? run = null)
    {
        var window = Open();
        window.AreaFactoryForTest = key => key == AiAreaView.WindowKey
            ? window.CreateAiDraftView(new AiDraftService(environment: _ => null), songs, run)
            : null;
        return window;
    }

    [AvaloniaFact]
    public async Task Leaving_and_returning_keeps_every_form_field()
    {
        var window = OpenWithAiFactory(Directory.CreateTempSubdirectory("gp200-ai-area-").FullName);
        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        var first = Assert.IsType<AiAreaView>(window.ActiveArea);
        first.RequestBox.Text = "Chocolate - The 1975";
        first.ProviderBox.SelectedItem = "claude";
        first.ModelBox.Text = "claude-test";
        first.KeyBox.Text = "not-a-real-key";
        first.AudioBox.Text = "/tmp/song.mp3";
        first.YoutubeBox.Text = "https://youtu.be/x";
        first.SectionBox.Text = "0:10-0:40";
        first.ResponseBox.Text = "pasted answer";
        first.FeedbackBox.Text = "más oscuro";

        Assert.True(await window.NavigateAsync(null));
        Assert.Null(window.ActiveArea);
        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        var second = Assert.IsType<AiAreaView>(window.ActiveArea);

        Assert.NotSame(first, second);
        Assert.Equal("Chocolate - The 1975", second.RequestBox.Text);
        Assert.Equal("claude", second.ProviderBox.SelectedItem);
        Assert.Equal("claude-test", second.ModelBox.Text);
        Assert.Equal("not-a-real-key", second.KeyBox.Text);
        Assert.Equal("/tmp/song.mp3", second.AudioBox.Text);
        Assert.Equal("https://youtu.be/x", second.YoutubeBox.Text);
        Assert.Equal("0:10-0:40", second.SectionBox.Text);
        Assert.Equal("pasted answer", second.ResponseBox.Text);
        Assert.Equal("más oscuro", second.FeedbackBox.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Leaving_and_returning_keeps_the_draft_its_preview_and_the_buttons()
    {
        var window = OpenWithAiFactory(Directory.CreateTempSubdirectory("gp200-ai-area-").FullName);
        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        var first = Assert.IsType<AiAreaView>(window.ActiveArea);
        first.RequestBox.Text = "Chocolate - The 1975";
        first.ProviderBox.SelectedItem = "prompt";
        first.ResponseBox.Text = ValidDraftText();
        await first.GenerateAsync(refine: false);
        string status = first.Status.Text!;
        var lines = first.Preview.Children.OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.NotEmpty(lines);

        Assert.True(await window.NavigateAsync(null));
        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        var second = Assert.IsType<AiAreaView>(window.ActiveArea);

        Assert.NotNull(second.Current);
        Assert.Equal(first.Current!.OutPath, second.Current!.OutPath);
        Assert.Equal(lines, second.Preview.Children.OfType<TextBlock>().Select(t => t.Text).ToList());
        Assert.Equal(status, second.Status.Text);
        Assert.True(second.RefineButton.IsEnabled);
        Assert.True(second.OpenButton.IsEnabled);
        Assert.True(second.GenerateButton.IsEnabled);
        // "Refinar" still works from the restored draft: it targets the saved spec.
        Assert.Equal(first.Current.OutPath, second.BuildRequest(refine: true).RefineSpecPath);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_generation_in_progress_keeps_running_and_shows_its_result_on_return()
    {
        string songs = Directory.CreateTempSubdirectory("gp200-ai-area-").FullName;
        var service = new AiDraftService(environment: _ => null);
        var gate = new TaskCompletionSource();
        var window = OpenWithAiFactory(songs, async request =>
        {
            await gate.Task;
            return await service.RunAsync(request);
        });
        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        var first = Assert.IsType<AiAreaView>(window.ActiveArea);
        first.RequestBox.Text = "Chocolate - The 1975";
        first.ProviderBox.SelectedItem = "prompt";
        first.ResponseBox.Text = ValidDraftText();
        var running = first.GenerateAsync(refine: false);
        Assert.False(first.GenerateButton.IsEnabled);

        // Generating does not hold the area: leave and come back while it is still running.
        Assert.True(await window.NavigateAsync(null));
        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        var second = Assert.IsType<AiAreaView>(window.ActiveArea);
        Assert.False(second.GenerateButton.IsEnabled);
        Assert.False(second.OpenButton.IsEnabled);
        Assert.Equal(MacText.T("Generando el borrador…"), second.Status.Text);
        Assert.Null(second.Current);

        gate.SetResult();
        await running;

        Assert.NotNull(second.Current);
        Assert.Contains($"{MacText.T("Borrador IA")} \"75 Chocolate\"", second.Status.Text);
        Assert.Contains(second.Preview.Children.OfType<TextBlock>(), t => t.Text!.StartsWith("AMP  J-120 CL  on", StringComparison.Ordinal));
        Assert.True(second.GenerateButton.IsEnabled);
        Assert.True(second.RefineButton.IsEnabled);
        Assert.True(second.OpenButton.IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_generation_leaves_no_draft_after_returning_but_keeps_the_error()
    {
        var window = OpenWithAiFactory(Directory.CreateTempSubdirectory("gp200-ai-area-").FullName);
        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        var first = Assert.IsType<AiAreaView>(window.ActiveArea);
        first.RequestBox.Text = "Chocolate - The 1975";
        first.ProviderBox.SelectedItem = "claude";
        first.YoutubeBox.Text = "https://youtu.be/x";
        await first.GenerateAsync(refine: false);

        Assert.True(await window.NavigateAsync(null));
        Assert.True(await window.NavigateAsync(AiAreaView.WindowKey));
        var second = Assert.IsType<AiAreaView>(window.ActiveArea);

        Assert.Null(second.Current);
        Assert.Equal("--youtube needs --provider gemini", second.Status.Text);
        Assert.False(second.RefineButton.IsEnabled);
        Assert.Equal("https://youtu.be/x", second.YoutubeBox.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_form_of_one_window_does_not_leak_into_another()
    {
        var one = OpenWithAiFactory(Directory.CreateTempSubdirectory("gp200-ai-area-").FullName);
        Assert.True(await one.NavigateAsync(AiAreaView.WindowKey));
        Assert.IsType<AiAreaView>(one.ActiveArea).RequestBox.Text = "Robbers - The 1975";
        var other = OpenWithAiFactory(Directory.CreateTempSubdirectory("gp200-ai-area-").FullName);
        Assert.True(await other.NavigateAsync(AiAreaView.WindowKey));
        Assert.True(string.IsNullOrEmpty(Assert.IsType<AiAreaView>(other.ActiveArea).RequestBox.Text));
        one.Close();
        other.Close();
    }

    [AvaloniaFact]
    public void The_old_class_name_is_kept_as_an_alias_with_the_same_rail_key()
    {
        Assert.Equal("AiDraftWindow", AiAreaView.WindowKey);
        Assert.Equal(AiAreaView.WindowKey, AiDraftWindow.WindowKey);
        Assert.IsAssignableFrom<AiAreaView>(new AiDraftWindow());
    }
}
