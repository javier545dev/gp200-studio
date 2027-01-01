using Avalonia.Headless.XUnit;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/live-studio-ideas.md T2, S1: how the main window opens the leveler from the library's bank menu and from a concert file (fake host, no real dialog).</summary>
[Collection("UiLanguage")]
public sealed class LevelerWindowTests
{
    static EditorWindow Window(FakeLevelHost? host, List<LevelSession> shown)
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false)
        {
            LevelHostForTest = host,
            LevelShowForTest = session => { shown.Add(session); return Task.CompletedTask; },
        };
        return window;
    }

    [AvaloniaFact]
    public async Task A_bank_opens_the_leveler_over_its_four_slots()
    {
        var host = new FakeLevelHost();
        host.DeviceFake.Put(16, "Chocolate", 70);
        var shown = new List<LevelSession>();
        var window = Window(host, shown);

        await ((ILibraryHost)window).LevelBankAsync(16); // the library's bank menu calls this

        var session = Assert.Single(shown);
        Assert.Equal("Banco 05", session.Title);
        Assert.Equal([16, 17, 18, 19], session.Slots);
        Assert.Equal(["05-A", "05-B", "05-C", "05-D"], session.Rows.Select(r => r.Position));
        Assert.Equal("Chocolate", session.Rows[0].Name);
        Assert.Equal(70, session.Rows[0].Level);
    }

    [AvaloniaFact]
    public async Task A_concert_opens_the_leveler_over_the_slots_of_its_songs_in_order()
    {
        using var repo = new ConcertRepo();
        string path = repo.WriteValid("tour.json", "Tour", "02-Two", "01-One"); // firstSlot 20-A: 20-A, 20-B
        var host = new FakeLevelHost();
        host.DeviceFake.Put(76, "TWO", 60);
        host.DeviceFake.Put(77, "ONE", 72);
        var shown = new List<LevelSession>();
        var window = Window(host, shown);

        await window.LevelConcertAsync(path);

        var session = Assert.Single(shown);
        Assert.Equal("Tour", session.Title);
        Assert.Equal([76, 77], session.Slots);
        Assert.Equal(["TWO", "ONE"], session.Rows.Select(r => r.Name));
        Assert.Equal([60, 72], session.Rows.Select(r => r.Level!.Value));
    }

    [AvaloniaFact]
    public async Task A_concert_file_that_is_not_valid_says_so_and_opens_nothing()
    {
        using var repo = new ConcertRepo();
        string path = repo.Write("bad.json", """{ "name": "Bad", "firstSlot": "20-A", "songs": [ { "songsFile": "presets/songs/demo.json", "song": "99-Nope" } ] }""");
        var shown = new List<LevelSession>();
        var window = Window(new FakeLevelHost(), shown);

        await window.LevelConcertAsync(path);

        Assert.Empty(shown);
        Assert.StartsWith("No se puede nivelar el concierto: ", window.LevelStatusForTest);
    }

    [AvaloniaFact]
    public async Task Without_a_connection_the_window_says_so_and_opens_nothing()
    {
        var shown = new List<LevelSession>();
        var window = Window(null, shown);

        await window.LevelBankAsync(16);

        Assert.Empty(shown);
        Assert.Equal("Conecta la GP-200 para nivelar el volumen.", window.LevelStatusForTest);
    }

    [AvaloniaFact]
    public void A_bank_must_start_at_its_first_slot()
    {
        var window = Window(new FakeLevelHost(), []);

        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = window.LevelBankAsync(17); });
    }
}
