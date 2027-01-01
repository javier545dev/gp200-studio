using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/live-studio-ideas.md T2, S1: "Nivelar volumen" in the "Conciertos" area (list and editor), through a fake host (no pedal, no MIDI).</summary>
[Collection("UiLanguage")]
public sealed class ConcertsAreaLevelTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly List<ConcertRepo> repos = [];

    public void Dispose()
    {
        UiText.Language = original;
        foreach (var repo in repos) repo.Dispose();
    }

    sealed class LevelHost : IConcertsHost
    {
        public string? RepoRoot { get; set; }
        public bool Connected { get; set; }
        public List<string> Leveled { get; } = [];
        public Task LoadConcertAsync(string path) => Task.CompletedTask;
        public Task LevelConcertAsync(string path) { Leveled.Add(path); return Task.CompletedTask; }
    }

    (ConcertsAreaView View, Window Window, LevelHost Host, ConcertRepo Repo) Open(Action<ConcertRepo> seed, bool connected, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var repo = new ConcertRepo();
        repos.Add(repo);
        seed(repo);
        var host = new LevelHost { RepoRoot = repo.Root, Connected = connected };
        var view = new ConcertsAreaView(host);
        var window = view.Show();
        window.UpdateLayout();
        return (view, window, host, repo);
    }

    static T Named<T>(Visual root, string name) where T : Control
    {
        (TopLevel.GetTopLevel(root) as Window)?.UpdateLayout();
        return root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    }

    static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); (TopLevel.GetTopLevel(button) as Window)?.UpdateLayout(); }

    static void Select(ConcertsAreaView view, string fileName)
    {
        view.Reload();
        (TopLevel.GetTopLevel(view) as Window)?.UpdateLayout();
        var row = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ConcertRow" && Path.GetFileName((string)b.Tag!) == fileName);
        row.FindAncestorOfType<ListBoxItem>()!.IsSelected = true;
        (TopLevel.GetTopLevel(view) as Window)?.UpdateLayout();
    }

    const string OfflineHint = "Conecta la GP-200 para nivelar el volumen.";

    [AvaloniaFact]
    public async Task The_list_offers_Level_volume_offline_it_is_disabled_with_the_hint()
    {
        var s = Open(repo => repo.WriteValid("tour.json", "Tour"), connected: false);
        Select(s.View, "tour.json");

        var level = Named<Button>(s.View, "ConcertListLevel");
        Assert.Equal("Nivelar volumen", SceneBarTests.TextOf(level));
        Assert.False(level.IsEnabled);
        Assert.Equal(OfflineHint, ToolTip.GetTip(level));
        Click(level);
        await s.View.IdleForTest;
        Assert.Empty(s.Host.Leveled);
    }

    [AvaloniaFact]
    public async Task Connected_the_selected_concert_is_handed_to_the_host_to_be_leveled()
    {
        var s = Open(repo => repo.WriteValid("tour.json", "Tour"), connected: true);
        Select(s.View, "tour.json");

        var level = Named<Button>(s.View, "ConcertListLevel");
        Assert.True(level.IsEnabled);
        Click(level);
        await s.View.IdleForTest;

        Assert.Equal([Path.Combine(s.Repo.Concerts, "tour.json")], s.Host.Leveled);
    }

    [AvaloniaFact]
    public void A_concert_with_errors_cannot_be_leveled_and_says_why()
    {
        var s = Open(repo => repo.Write("bad.json", """{ "name": "Bad", "firstSlot": "20-A", "songs": [ { "songsFile": "presets/songs/demo.json", "song": "99-Nope" } ] }"""), connected: true);
        Select(s.View, "bad.json");

        var level = Named<Button>(s.View, "ConcertListLevel");
        Assert.False(level.IsEnabled);
        Assert.Equal("El concierto no es válido: corrige los errores antes de nivelarlo.", ToolTip.GetTip(level));
    }

    [AvaloniaFact]
    public async Task The_editor_levels_a_saved_valid_concert_and_asks_to_save_first_otherwise()
    {
        var s = Open(repo => repo.WriteValid("tour.json", "Tour"), connected: true);
        Select(s.View, "tour.json");
        Click(Named<Button>(s.View, "ConcertEdit"));
        await s.View.IdleForTest;

        var level = Named<Button>(s.View, "ConcertLevel");
        Assert.True(level.IsEnabled);
        Click(level);
        await s.View.IdleForTest;
        Assert.Equal([Path.Combine(s.Repo.Concerts, "tour.json")], s.Host.Leveled);

        s.Host.Connected = false;
        s.View.RefreshConnection();
        Assert.False(Named<Button>(s.View, "ConcertLevel").IsEnabled);
        Assert.Equal(OfflineHint, ToolTip.GetTip(Named<Button>(s.View, "ConcertLevel")));
    }

    [AvaloniaFact]
    public void The_buttons_follow_the_language()
    {
        var s = Open(repo => repo.WriteValid("tour.json", "Tour"), connected: false, language: "en");
        Select(s.View, "tour.json");

        var level = Named<Button>(s.View, "ConcertListLevel");
        Assert.Equal("Level volume", SceneBarTests.TextOf(level));
        Assert.Equal("Connect the GP-200 to level the volume.", ToolTip.GetTip(level));
    }
}
