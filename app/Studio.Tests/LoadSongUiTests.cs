using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Gp200.Replica.Songs;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md T15, S11: the dialog of "Cargar canción…" / "Cargar setlist…", where it starts, and the window's flow around the song
/// writer (dialog -> ONE confirmation -> write -> result), driven with a fake host and fake device (never MIDI, never a real dialog).
/// </summary>
[Collection("UiLanguage")]
public sealed class LoadSongUiTests : IDisposable
{
    public LoadSongUiTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose() => MacText.SetLanguage("es", persist: false);

    static string The1975Path => SongFixtures.RepoFile("presets", "songs", "the-1975.json");

    static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static SongLoadDialog Shown(bool setlist, string? path = null, Func<Window, Task<string?>>? pick = null)
    {
        var dialog = new SongLoadDialog(setlist, path ?? The1975Path, pick);
        dialog.Show();
        return dialog;
    }

    // ---------- where the dialog starts ----------

    [Fact]
    public void The_default_songs_file_is_the_repositorys_the_1975_found_from_the_app_folder()
    {
        string? found = SongsFileLocator.Default(AppContext.BaseDirectory);

        Assert.Equal(Path.GetFullPath(The1975Path), Path.GetFullPath(found!));
        Assert.Equal(Path.GetFullPath(The1975Path), Path.GetFullPath(SongsFileLocator.Default(null, "", AppContext.BaseDirectory)!));
    }

    [Fact]
    public void Outside_a_checkout_there_is_no_default_file()
    {
        string lonely = Directory.CreateTempSubdirectory("gp200-songs-").FullName;
        try { Assert.Null(SongsFileLocator.Default(lonely)); }
        finally { Directory.Delete(lonely, recursive: true); }
    }

    // ---------- "Cargar canción…" ----------

    [AvaloniaFact]
    public void The_song_dialog_starts_with_the_default_file_its_songs_and_a_first_song_selected()
    {
        var dialog = Shown(setlist: false);

        Assert.Equal("Cargar canción en la GP-200", dialog.Title);
        Assert.Equal(The1975Path, dialog.PathBox.Text);
        Assert.Equal("15 canciones de The 1975", dialog.FileStatus.Text);
        var songs = dialog.Available.ItemsSource!.Cast<string>().ToList();
        Assert.Equal(15, songs.Count);
        Assert.StartsWith("01-Chocolate", songs[0]);
        Assert.Equal(0, dialog.Available.SelectedIndex);
        Assert.Null(dialog.Picked); // a single song has no setlist list
        Assert.Equal(true, dialog.ScenesBox.IsChecked);
        Assert.Equal(true, dialog.DrumsBox.IsChecked);
        // Nothing is chosen for the user: without a slot the button stays off and says what is missing.
        Assert.False(dialog.OkButton.IsEnabled);
        Assert.Equal("Elige la posición de la GP-200 donde empieza la carga.", dialog.Hint.Text);
        dialog.Close();
    }

    [AvaloniaFact]
    public void Choosing_a_slot_enables_the_button_and_returns_the_choice_with_the_switches()
    {
        var dialog = Shown(setlist: false);
        dialog.Available.SelectedIndex = 2; // 03-Robbers
        dialog.SlotBox.SelectedIndex = 37;
        dialog.ScenesBox.IsChecked = false;
        dialog.DrumsBox.IsChecked = false;
        Assert.True(dialog.OkButton.IsEnabled);
        Assert.Equal("", dialog.Hint.Text);

        Click(dialog.OkButton);

        var choice = Assert.IsType<SongLoadChoice>(dialog.Result);
        Assert.Equal(["03-Robbers"], choice.Songs);
        Assert.Equal((37, false, false), (choice.FirstSlot, choice.Scenes, choice.Drums));
        Assert.Equal(15, choice.File.Songs.Count);
    }

    [AvaloniaFact]
    public void Cancel_returns_nothing()
    {
        var dialog = Shown(setlist: false);
        dialog.SlotBox.SelectedIndex = 3;

        Click(dialog.CancelButton);

        Assert.Null(dialog.Result);
    }

    [AvaloniaFact]
    public void A_missing_or_invalid_file_is_said_under_the_box_and_nothing_can_be_chosen()
    {
        string folder = Directory.CreateTempSubdirectory("gp200-songs-").FullName;
        try
        {
            string notSongs = Path.Combine(folder, "other.json");
            File.WriteAllText(notSongs, "{ \"nope\": 1 }");
            string text = Path.Combine(folder, "songs.txt");
            File.WriteAllText(text, "x");
            var dialog = Shown(setlist: false);
            dialog.SlotBox.SelectedIndex = 1;

            foreach (var (path, expected) in new[] { (Path.Combine(folder, "missing.json"), "No existe ese archivo."), (text, "Solo se aceptan archivos .json."), (notSongs, "No se pudo leer el archivo de canciones:"), ("", "Elige un archivo de canciones (.json)") })
            {
                dialog.PathBox.Text = path;
                dialog.Load(path);
                Assert.StartsWith(expected, dialog.FileStatus.Text);
                Assert.Empty(dialog.Available.ItemsSource!.Cast<object>());
                Assert.False(dialog.OkButton.IsEnabled);
            }
            dialog.Close();
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [AvaloniaFact]
    public async Task The_file_button_loads_the_file_the_picker_returns()
    {
        string folder = Directory.CreateTempSubdirectory("gp200-songs-").FullName;
        try
        {
            string own = Path.Combine(folder, "mine.json");
            File.WriteAllText(own, new System.Text.Json.Nodes.JsonObject
            {
                ["artist"] = "My Band", ["author"] = "me",
                ["songs"] = new System.Text.Json.Nodes.JsonArray((System.Text.Json.Nodes.JsonNode)SongFixtures.Spec("01-Chocolate")),
            }.ToJsonString());
            var dialog = Shown(setlist: false, pick: _ => Task.FromResult<string?>(own));

            Click(dialog.PickButton);
            await Task.Yield();

            Assert.Equal(own, dialog.PathBox.Text);
            Assert.Equal("1 canciones de My Band", dialog.FileStatus.Text);
            Assert.Single(dialog.Available.ItemsSource!.Cast<object>());
            dialog.Close();
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    // ---------- "Cargar setlist…" ----------

    [AvaloniaFact]
    public void The_setlist_dialog_builds_an_ordered_list_without_repeats()
    {
        var dialog = Shown(setlist: true);
        Assert.Equal("Cargar setlist en la GP-200", dialog.Title);
        Assert.NotNull(dialog.Picked);
        dialog.SlotBox.SelectedIndex = 0;
        Assert.False(dialog.OkButton.IsEnabled);
        Assert.Equal("Añade al menos una canción al setlist.", dialog.Hint.Text);

        foreach (int index in new[] { 2, 0, 5 }) { dialog.Available.SelectedIndex = index; Click(dialog.AddButton!); }
        dialog.Available.SelectedIndex = 0;
        Assert.False(dialog.AddButton!.IsEnabled); // already in the list
        Click(dialog.AddButton);
        Assert.Equal(["03-Robbers", "01-Chocolate", "06-Girls"], dialog.Chosen.Select(s => s.File));
        Assert.StartsWith("1. 03-Robbers", dialog.Picked!.ItemsSource!.Cast<string>().First());

        dialog.Picked.SelectedIndex = 2; Click(dialog.UpButton!);   // 06-Girls goes up
        Assert.Equal(["03-Robbers", "06-Girls", "01-Chocolate"], dialog.Chosen.Select(s => s.File));
        dialog.Picked.SelectedIndex = 0; Click(dialog.DownButton!); // 03-Robbers goes down
        Assert.Equal(["06-Girls", "03-Robbers", "01-Chocolate"], dialog.Chosen.Select(s => s.File));
        dialog.Picked.SelectedIndex = 1; Click(dialog.RemoveButton!);
        Assert.Equal(["06-Girls", "01-Chocolate"], dialog.Chosen.Select(s => s.File));

        Assert.True(dialog.OkButton.IsEnabled);
        Click(dialog.OkButton);
        var choice = Assert.IsType<SongLoadChoice>(dialog.Result);
        Assert.Equal(["06-Girls", "01-Chocolate"], choice.Songs);
        Assert.Equal(0, choice.FirstSlot);
    }

    [AvaloniaFact]
    public void A_setlist_that_would_run_past_64_D_cannot_be_confirmed()
    {
        var dialog = Shown(setlist: true);
        foreach (int index in new[] { 0, 1, 2 }) { dialog.Available.SelectedIndex = index; Click(dialog.AddButton!); }
        dialog.SlotBox.SelectedIndex = 254; // 64-C: only two slots left

        Assert.False(dialog.OkButton.IsEnabled);
        Assert.Contains("64-D", dialog.Hint.Text);
        Assert.Contains("3", dialog.Hint.Text);

        dialog.SlotBox.SelectedIndex = 253;
        Assert.True(dialog.OkButton.IsEnabled);
        dialog.Close();
    }

    [AvaloniaFact]
    public void Leaving_the_path_box_unchanged_keeps_the_setlist_and_a_new_path_starts_it_again()
    {
        var dialog = Shown(setlist: true);
        dialog.Available.SelectedIndex = 1;
        Click(dialog.AddButton!);

        // Focus moves from the path box to "Añadir": the text did not change, so the list is not read again.
        dialog.PathBox.RaiseEvent(new RoutedEventArgs(Avalonia.Input.InputElement.LostFocusEvent));
        Assert.Equal(["02-The-Sound"], dialog.Chosen.Select(s => s.File));

        dialog.PathBox.Text = Path.Combine(Path.GetTempPath(), "gp200-missing-songs.json");
        dialog.PathBox.RaiseEvent(new RoutedEventArgs(Avalonia.Input.InputElement.LostFocusEvent));
        Assert.Empty(dialog.Chosen);
        Assert.Equal("No existe ese archivo.", dialog.FileStatus.Text);
        dialog.Close();
    }

    // ---------- language ----------

    [AvaloniaFact]
    public void The_dialog_speaks_English_when_the_app_does()
    {
        MacText.SetLanguage("en", persist: false);
        var dialog = Shown(setlist: true);

        Assert.Equal("Load a setlist into the GP-200", dialog.Title);
        Assert.Equal("15 songs by The 1975", dialog.FileStatus.Text);
        Assert.Equal("Add →", SceneBarTests.TextOf(dialog.AddButton!));
        Assert.Equal("Continue", SceneBarTests.TextOf(dialog.OkButton));
        Assert.Equal("Cancel", SceneBarTests.TextOf(dialog.CancelButton));
        Assert.StartsWith("Scenes", (string)dialog.ScenesBox.Content!);
        Assert.StartsWith("Drums", (string)dialog.DrumsBox.Content!);
        dialog.Close();
    }

    // ---------- the window's flow ----------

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

        internal void Choose(bool setlist, params string[] songs) =>
            Window.SongChoiceForTest = asked => Task.FromResult<SongLoadChoice?>(new SongLoadChoice(SongFixtures.The1975(), songs, 5, true, true));

        public void Dispose() => Window.Close();
    }

    [AvaloniaFact]
    public async Task Offline_the_window_refuses_before_opening_any_dialog()
    {
        var window = new EditorWindow([], autoConnect: false);
        window.Show();
        bool asked = false;
        window.SongChoiceForTest = _ => { asked = true; return Task.FromResult<SongLoadChoice?>(null); };

        await window.LoadSongAsync();
        Assert.Equal("Conecta la GP-200 para cargar canciones.", window.StatusText);
        await window.LoadSetlistAsync();
        Assert.Equal("Conecta la GP-200 para cargar canciones.", window.StatusText);

        Assert.False(asked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_song_goes_from_the_dialog_through_one_confirmation_to_the_pedal_and_the_result_is_shown()
    {
        using var flow = new Flow();
        flow.Choose(false, "01-Chocolate");
        flow.Device.Occupy(5, "Old Tone");

        await flow.Window.LoadSongAsync();

        Assert.Equal("75 Chocolate", new PresetDocument(flow.Device.Slots[5]).Name);
        string message = Assert.Single(flow.Host.Confirmations);
        Assert.Contains("«Old Tone»", message);
        Assert.NotNull(flow.Result);
        Assert.StartsWith("Canción cargada y verificada.", flow.Result);
        Assert.Contains("75 Chocolate", flow.Result);
        Assert.Equal("Canción cargada y verificada.", flow.Window.StatusText);
        // A single song is not a setlist: no full backup of its own.
        Assert.DoesNotContain("backup", flow.Log);
    }

    [AvaloniaFact]
    public async Task A_setlist_goes_through_the_same_flow_with_a_full_backup()
    {
        using var flow = new Flow();
        flow.Choose(true, "01-Chocolate", "02-The-Sound");

        await flow.Window.LoadSetlistAsync();

        Assert.Equal(["75 Chocolate", "75 The Sound"], new[] { 5, 6 }.Select(s => new PresetDocument(flow.Device.Slots[s]).Name));
        Assert.Contains("backup", flow.Log);
        Assert.StartsWith("2 canciones cargadas y verificadas.", flow.Result);
        Assert.Contains("Respaldo completo: /tmp/gp200-respaldo", flow.Result);
    }

    [AvaloniaFact]
    public async Task Cancelling_the_dialog_or_the_confirmation_writes_nothing_and_shows_no_result()
    {
        using var flow = new Flow();
        flow.Window.SongChoiceForTest = _ => Task.FromResult<SongLoadChoice?>(null);
        await flow.Window.LoadSongAsync();
        Assert.Empty(flow.Log);
        Assert.Null(flow.Result);

        flow.Choose(false, "01-Chocolate");
        flow.Host.Answer = false;
        await flow.Window.LoadSongAsync();
        Assert.False(flow.Device.WroteAnything);
        Assert.Null(flow.Result);
        Assert.StartsWith("Carga cancelada.", flow.Window.StatusText);
    }

    [AvaloniaFact]
    public async Task A_refusal_is_shown_as_the_result_and_in_the_status_line()
    {
        using var flow = new Flow();
        flow.Choose(false, "14-I-Always-Wanna-Die");
        flow.Device.Detected = FakeSongDevice.Firmware(chain: false);

        await flow.Window.LoadSongAsync();

        Assert.False(flow.Device.WroteAnything);
        Assert.Contains("Cadena doble", flow.Result);
        Assert.Contains("Cadena doble", flow.Window.StatusText);
    }

    [AvaloniaFact]
    public async Task A_run_that_stops_half_way_says_so_in_the_result()
    {
        using var flow = new Flow();
        flow.Choose(true, "01-Chocolate", "02-The-Sound", "03-Robbers");
        flow.Device.FailWritePresetAt = slot => slot == 6 ? new IOException("STORE refused") : null;

        await flow.Window.LoadSetlistAsync();

        Assert.StartsWith("La carga no terminó:", flow.Result);
        Assert.Contains("STORE refused", flow.Result);
        Assert.Contains($"{BankService.Position(5)} «75 Chocolate»: preset y escenas A, B, C, D escritos y verificados", flow.Result);
        Assert.Contains($"{BankService.Position(7)} «75 Robbers»: sin escribir", flow.Result);
    }

    [AvaloniaFact]
    public async Task The_whole_flow_speaks_English_when_the_app_does()
    {
        using var flow = new Flow();
        flow.Choose(true, "01-Chocolate", "02-The-Sound");
        MacText.SetLanguage("en", persist: false);

        await flow.Window.LoadSetlistAsync();

        Assert.Contains("(empty)", flow.Host.Confirmations.Single());
        Assert.StartsWith("2 songs loaded and verified.", flow.Result);
        Assert.Contains("written and verified", flow.Result);
        Assert.Contains("Full backup:", flow.Result);
        Assert.DoesNotContain("Respaldo completo", flow.Result);
    }

    [AvaloniaFact]
    public async Task The_window_is_not_busy_after_a_run_and_a_second_load_can_start()
    {
        using var flow = new Flow();
        flow.Choose(false, "01-Chocolate");

        await flow.Window.LoadSongAsync();
        flow.Result = null;
        await flow.Window.LoadSongAsync();

        Assert.NotNull(flow.Result); // the re-entrancy guard was released
        Assert.Equal(2, flow.Host.Begins);
        Assert.Equal(2, flow.Host.Ends);
    }
}
