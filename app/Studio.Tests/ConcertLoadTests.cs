using Avalonia.Headless.XUnit;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/concert-mode.md T2, S3: "Cargar concierto…" (EditorWindow.LoadConcertAsync). A concert file goes through the song writer with an explicit slot
/// per song, ONE confirmation and a full backup first; an invalid concert refuses with the ConcertFile text before anything is read from the pedal.
/// Driven with the fake host and device of the song writer tests (never MIDI, never a real dialog); the repository is a temporary copy.
/// </summary>
[Collection("UiLanguage")]
public sealed class ConcertLoadTests : IDisposable
{
    readonly string repo = Path.Combine(Path.GetTempPath(), $"gp200-concert-load-{Guid.NewGuid():N}");

    public ConcertLoadTests()
    {
        MacText.SetLanguage("es", persist: false);
        Directory.CreateDirectory(Path.Combine(repo, "presets", "songs"));
        Directory.CreateDirectory(Path.Combine(repo, "presets", "concerts"));
        File.Copy(SongFixtures.RepoFile("presets", "songs", "the-1975.json"), Path.Combine(repo, "presets", "songs", "the-1975.json"));
    }

    public void Dispose()
    {
        MacText.SetLanguage("es", persist: false);
        if (Directory.Exists(repo)) Directory.Delete(repo, true);
    }

    string Concert(string json, string file = "show.json")
    {
        string path = Path.Combine(repo, "presets", "concerts", file);
        File.WriteAllText(path, json);
        return path;
    }

    const string Valid = """
        { "name": "Show", "songs": [
          { "songsFile": "presets/songs/the-1975.json", "song": "01-Chocolate", "slot": "11-A" },
          { "songsFile": "presets/songs/the-1975.json", "song": "02-The-Sound", "slot": 3 } ] }
        """;

    sealed class Flow : IDisposable
    {
        internal readonly List<string> Log = [];
        internal readonly FakeSongDevice Device;
        internal readonly FakeSongHost Host;
        internal readonly EditorWindow Window;
        internal string? Result;

        internal Flow()
        {
            Device = new FakeSongDevice(Log);
            Host = new FakeSongHost(Device, Log);
            Window = new EditorWindow([], autoConnect: false);
            Window.Show();
            Window.SongHostForTest = Host;
            Window.SongResultForTest = text => { Result = text; return Task.CompletedTask; };
        }

        public void Dispose() => Window.Close();
    }

    // ---------- the request from a concert file (no window) ----------

    [Fact]
    public void A_concert_file_becomes_a_request_with_each_songs_own_slot_and_the_repository_root_two_folders_up()
    {
        string path = Concert(Valid);

        var request = ConcertSongs.TryRequestFor(path, true, true, out string? refusal);

        Assert.Null(refusal);
        Assert.NotNull(request);

        Assert.True(request!.IsConcert);
        Assert.Equal("Show", request.Concert);
        Assert.True(request.Setlist); // a concert takes the full backup first
        Assert.Equal(["01-Chocolate", "02-The-Sound"], request.Items.Select(i => i.Song));
        Assert.Equal([40, 3], request.Items.Select(i => i.Slot));
        Assert.Equal(Path.GetFullPath(repo), ConcertSongs.RepoRootOf(path));
    }

    [Fact]
    public void An_invalid_concert_has_no_request_and_the_refusal_carries_the_concert_file_text()
    {
        string path = Concert("""{ "name": "Bad", "songs": [ { "songsFile": "presets/songs/the-1975.json", "song": "01-Chocolate", "slot": 5 }, { "songsFile": "presets/songs/the-1975.json", "song": "02-The-Sound", "slot": "02-B" } ] }""");

        Assert.Null(ConcertSongs.TryRequestFor(path, true, true, out string? refusal));

        Assert.Equal("Concierto no válido: songs[1]: slot 02-B is already used by songs[0]. No se escribió nada.", refusal);
    }

    // ---------- the window's flow ----------

    [AvaloniaFact]
    public async Task Offline_the_window_refuses_before_reading_the_concert()
    {
        var window = new EditorWindow([], autoConnect: false);
        window.Show();

        await window.LoadConcertAsync(Concert(Valid));

        Assert.Equal("Conecta la GP-200 para cargar canciones.", window.StatusText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_concert_goes_through_one_confirmation_and_a_full_backup_to_the_pedal_and_the_result_is_shown()
    {
        using var flow = new Flow();
        flow.Device.Occupy(3, "Old Tone");

        await flow.Window.LoadConcertAsync(Concert(Valid));

        Assert.Equal("75 Chocolate", new PresetDocument(flow.Device.Slots[40]).Name);
        Assert.Equal("75 The Sound", new PresetDocument(flow.Device.Slots[3]).Name);
        string message = Assert.Single(flow.Host.Confirmations);
        Assert.Contains("concierto «Show»", message);
        Assert.Contains("«Old Tone»", message);
        Assert.Contains("backup", flow.Log);
        Assert.True(flow.Log.IndexOf("backup") < flow.Log.IndexOf("write-preset 40"));
        Assert.StartsWith("2 canciones cargadas y verificadas.", flow.Result);
        Assert.Contains("Respaldo completo: /tmp/gp200-respaldo", flow.Result);
        Assert.Equal("2 canciones cargadas y verificadas.", flow.Window.StatusText);
    }

    [AvaloniaFact]
    public async Task Declining_the_confirmation_writes_nothing_and_shows_no_result()
    {
        using var flow = new Flow();
        flow.Host.Answer = false;

        await flow.Window.LoadConcertAsync(Concert(Valid));

        Assert.False(flow.Device.WroteAnything);
        Assert.DoesNotContain("backup", flow.Log);
        Assert.Null(flow.Result);
        Assert.StartsWith("Carga cancelada.", flow.Window.StatusText);
    }

    [AvaloniaFact]
    public async Task An_invalid_concert_is_shown_as_a_refusal_and_the_pedal_is_never_touched()
    {
        using var flow = new Flow();
        string path = Concert("""{ "name": "Bad", "songs": [ { "songsFile": "presets/songs/the-1975.json", "song": "No-Such", "slot": 5 } ] }""");

        await flow.Window.LoadConcertAsync(path);

        Assert.Empty(flow.Log);
        Assert.StartsWith("Concierto no válido: songs[0]: song \"No-Such\" not found", flow.Result);
        Assert.EndsWith("No se escribió nada.", flow.Result);
        Assert.Equal(flow.Result!.Split('\n', 2)[0].TrimEnd(), flow.Window.StatusText);
    }

    [AvaloniaFact]
    public async Task A_missing_concert_file_is_refused_with_the_path()
    {
        using var flow = new Flow();
        string path = Path.Combine(repo, "presets", "concerts", "nope.json");

        await flow.Window.LoadConcertAsync(path);

        Assert.Empty(flow.Log);
        Assert.Contains("nope.json", flow.Result);
        Assert.EndsWith("No se escribió nada.", flow.Result);
    }

    [AvaloniaFact]
    public async Task A_run_that_stops_half_way_says_so_in_the_result()
    {
        using var flow = new Flow();
        flow.Device.FailWritePresetAt = slot => slot == 3 ? new IOException("STORE refused") : null;

        await flow.Window.LoadConcertAsync(Concert(Valid));

        Assert.Contains("La carga no terminó:", flow.Result);
        Assert.Contains("se detuvo en 01-D: STORE refused", flow.Result);
        Assert.Contains("escritas: 11-A", flow.Result);
    }
}
