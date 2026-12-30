using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Gp200.Ai.Providers;
using Xunit;

namespace Gp200.Replica;

/// <summary>The AI panel in prompt mode (no network): generate, preview, refine state, errors and open in the editor.</summary>
public sealed class AiDraftWindowTests
{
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

    static AiDraftWindow NewWindow(string songs, Action<byte[], string>? open = null) =>
        new(new AiDraftService(environment: _ => null), songs, open);

    [AvaloniaFact]
    public async Task Prompt_mode_answer_is_validated_saved_and_previewed()
    {
        string songs = Directory.CreateTempSubdirectory("gp200-ai-panel-").FullName;
        var window = NewWindow(songs);
        Assert.False(window.RefineButton.IsEnabled);
        window.RequestBox.Text = "Chocolate - The 1975";
        window.ProviderBox.SelectedItem = "prompt";
        window.ResponseBox.Text = ValidDraftText();

        await window.GenerateAsync(refine: false);

        Assert.NotNull(window.Current);
        Assert.True(File.Exists(window.Current!.OutPath));
        Assert.StartsWith(Path.Combine(songs, "ai"), window.Current.OutPath);
        Assert.Contains($"{MacText.T("Borrador IA")} \"75 Chocolate\"", window.Status.Text);
        Assert.Contains(window.Preview.Children.OfType<TextBlock>(), t => t.Text!.StartsWith("AMP  J-120 CL  on", StringComparison.Ordinal));
        Assert.True(window.RefineButton.IsEnabled);
        Assert.True(window.OpenButton.IsEnabled);
    }

    [AvaloniaFact]
    public async Task Open_in_editor_hands_over_a_valid_preset()
    {
        byte[]? opened = null;
        string? name = null;
        var window = NewWindow(Directory.CreateTempSubdirectory("gp200-ai-panel-").FullName, (bytes, n) => { opened = bytes; name = n; });
        window.RequestBox.Text = "Chocolate - The 1975";
        window.ProviderBox.SelectedItem = "prompt";
        window.ResponseBox.Text = ValidDraftText();
        await window.GenerateAsync(refine: false);

        window.OpenInEditor();

        Assert.NotNull(opened);
        Assert.Equal(1224, opened!.Length);
        Assert.Equal("TSRP", System.Text.Encoding.ASCII.GetString(opened, 0, 4));
        Assert.Equal("01-Chocolate.prst", name);
    }

    [AvaloniaFact]
    public async Task Invalid_options_show_the_error_and_write_nothing()
    {
        string songs = Directory.CreateTempSubdirectory("gp200-ai-panel-").FullName;
        var window = NewWindow(songs);
        window.RequestBox.Text = "Chocolate - The 1975";
        window.ProviderBox.SelectedItem = "claude";
        window.YoutubeBox.Text = "https://youtu.be/x";

        await window.GenerateAsync(refine: false);

        Assert.Null(window.Current);
        Assert.Equal("--youtube needs --provider gemini", window.Status.Text);
        Assert.False(Directory.Exists(Path.Combine(songs, "ai")));
    }

    [AvaloniaFact]
    public void The_copyable_prompt_has_the_request_and_the_schema()
    {
        var window = NewWindow(Directory.CreateTempSubdirectory("gp200-ai-panel-").FullName);
        window.RequestBox.Text = "Robbers - The 1975";
        string prompt = window.PromptText();
        Assert.Contains("recreates the main guitar tone of: Robbers - The 1975.", prompt);
        Assert.Contains("JSON schema:", prompt);
    }
}
