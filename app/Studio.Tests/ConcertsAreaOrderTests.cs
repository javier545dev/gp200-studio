using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Gp200.Ai.Concert;
using Gp200.Replica.Concerts;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/concert-mode.md T5 / S6: the "Conciertos" area warns when the resolved slots are not consecutive in concert order, because the pedal's
/// Patch + then does not walk the concert ("Patch + no recorrerá el concierto en orden: 20-B -> 21-D."). A warning only: saving stays allowed.
/// Temp repositories and a fake host: nothing opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class ConcertsAreaOrderTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly List<ConcertRepo> repos = [];

    public void Dispose()
    {
        UiText.Language = original;
        foreach (var repo in repos) repo.Dispose();
    }

    static ConcertPlan Plan(params int[] slots) =>
        new("Plan", [.. slots.Select((slot, index) => new ConcertSong(slot, ConcertFile.PositionLabel(slot), "presets/songs/demo.json", $"s{index}", $"Song {index}", "", []))]);

    // ---------- Model ----------

    [Fact]
    public void Consecutive_slots_and_a_single_song_have_no_break()
    {
        Assert.Empty(ConcertOrder.Breaks(Plan(78, 79, 80, 81, 82)));   // across a bank boundary: 20-C, 20-D, 21-A
        Assert.Null(ConcertOrder.Warning(Plan(76, 77, 78)));
        Assert.Empty(ConcertOrder.Breaks(Plan(37)));
        Assert.Empty(ConcertOrder.Breaks(Plan()));
    }

    [Fact]
    public void Each_break_names_the_two_positions_in_concert_order()
    {
        Assert.Equal(["20-B -> 21-D"], ConcertOrder.Breaks(Plan(76, 77, 83)));
        Assert.Equal(["20-B -> 21-D", "21-D -> 30-A"], ConcertOrder.Breaks(Plan(76, 77, 83, 116)));
        Assert.Equal(["20-B -> 20-A"], ConcertOrder.Breaks(Plan(77, 76)));     // backwards is a break too
        Assert.Equal(["20-A -> 20-A"], ConcertOrder.Breaks(Plan(76, 76)));     // a repeated slot as well
    }

    [Fact]
    public void The_warning_has_the_documented_text_in_both_languages()
    {
        MacText.SetLanguage("es", persist: false);
        Assert.Equal("Patch + no recorrerá el concierto en orden: 20-B -> 21-D.", ConcertOrder.Warning(Plan(76, 77, 83)));
        Assert.Equal("Patch + no recorrerá el concierto en orden: 20-B -> 21-D, 21-D -> 30-A.", ConcertOrder.Warning(Plan(76, 77, 83, 116)));
        MacText.SetLanguage("en", persist: false);
        Assert.Equal("Patch + will not walk the concert in order: 20-B -> 21-D.", ConcertOrder.Warning(Plan(76, 77, 83)));
    }

    // ---------- View ----------

    sealed class FakeHost : IConcertsHost
    {
        public string? RepoRoot { get; set; }
        public bool Connected { get; set; }
        public Task LoadConcertAsync(string path) => Task.CompletedTask;
    }

    (ConcertsAreaView View, Window Window, ConcertRepo Repo) Open(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var repo = new ConcertRepo();
        repos.Add(repo);
        var view = new ConcertsAreaView(new FakeHost { RepoRoot = repo.Root });
        var window = view.Show();
        window.UpdateLayout();
        return (view, window, repo);
    }

    static string Entry(string song, string? slot) =>
        "{ \"songsFile\": \"presets/songs/demo.json\", \"song\": \"" + song + "\"" + (slot is null ? "" : ", \"slot\": \"" + slot + "\"") + " }";

    static T Named<T>(Visual root, string name) where T : Control
    {
        (TopLevel.GetTopLevel(root) as Window)?.UpdateLayout();
        return root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    }

    static async Task Edit((ConcertsAreaView View, Window Window, ConcertRepo Repo) s, string fileName)
    {
        s.View.Reload();
        s.Window.UpdateLayout();
        var row = s.View.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ConcertRow" && Path.GetFileName((string)b.Tag!) == fileName);
        row.FindAncestorOfType<ListBoxItem>()!.IsSelected = true;
        s.Window.UpdateLayout();
        Named<Button>(s.View, "ConcertEdit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await s.View.IdleForTest;
        s.Window.UpdateLayout();
    }

    [AvaloniaFact]
    public async Task A_concert_whose_slots_are_not_consecutive_shows_the_warning_and_can_still_be_saved()
    {
        var s = Open();
        s.Repo.Write("gap.json", $$"""{ "name": "Gap", "songs": [ {{Entry("01-One", "20-A")}}, {{Entry("02-Two", "20-B")}}, {{Entry("03-Three", "21-D")}} ] }""");
        await Edit(s, "gap.json");
        var warning = Named<TextBlock>(s.View, "ConcertOrderWarning");
        Assert.True(warning.IsVisible);
        Assert.Equal("Patch + no recorrerá el concierto en orden: 20-B -> 21-D.", warning.Text);
        Assert.Equal("Concierto válido: 3 canciones.", Named<TextBlock>(s.View, "ConcertValidation").Text); // still a valid concert

        Named<TextBox>(s.View, "ConcertName").Text = "Gap 2";
        var save = Named<Button>(s.View, "ConcertSave");
        Assert.True(save.IsEnabled);                                                          // a warning never blocks saving
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await s.View.IdleForTest;
        var saved = Assert.Single(Directory.GetFiles(s.Repo.Concerts, "*.json"));            // saving renames the file after the new name
        Assert.Equal("Gap 2", s.Repo.Read(saved)["name"]!.GetValue<string>());
        Assert.True(Named<TextBlock>(s.View, "ConcertOrderWarning").IsVisible);
    }

    [AvaloniaFact]
    public async Task Making_the_slots_consecutive_clears_the_warning()
    {
        var s = Open();
        s.Repo.Write("gap.json", $$"""{ "name": "Gap", "songs": [ {{Entry("01-One", "20-A")}}, {{Entry("02-Two", "20-B")}}, {{Entry("03-Three", "21-D")}} ] }""");
        await Edit(s, "gap.json");
        Assert.True(Named<TextBlock>(s.View, "ConcertOrderWarning").IsVisible);
        var rows = s.View.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "ConcertSongRow").ToList();
        rows[2].FindAncestorOfType<ListBoxItem>()!.IsSelected = true;
        s.Window.UpdateLayout();
        Named<TextBox>(s.View, "SongSlot").Text = "20-C";
        Assert.False(Named<TextBlock>(s.View, "ConcertOrderWarning").IsVisible);              // 20-A, 20-B, 20-C
        Assert.Equal("", Named<TextBlock>(s.View, "ConcertOrderWarning").Text ?? "");
    }

    [AvaloniaFact]
    public async Task An_invalid_concert_shows_its_error_and_no_order_warning_and_the_warning_is_translated()
    {
        var s = Open("en");
        s.Repo.Write("gap.json", $$"""{ "name": "Gap", "songs": [ {{Entry("01-One", "20-A")}}, {{Entry("02-Two", "40-D")}} ] }""");
        await Edit(s, "gap.json");
        Assert.Equal("Patch + will not walk the concert in order: 20-A -> 40-D.", Named<TextBlock>(s.View, "ConcertOrderWarning").Text);

        var t = Open("en");
        t.Repo.Write("bad.json", $$"""{ "name": "Bad", "songs": [ {{Entry("01-One", "20-A")}}, {{Entry("99-Nope", null)}} ] }""");
        await Edit(t, "bad.json");
        Assert.False(Named<TextBlock>(t.View, "ConcertOrderWarning").IsVisible);
        Assert.NotEqual("Valid concert: 2 songs.", Named<TextBlock>(t.View, "ConcertValidation").Text);
    }
}
