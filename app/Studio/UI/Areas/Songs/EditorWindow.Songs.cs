// Our own (odd/tasks/roadmap-songs-live.md T15, S11): "Cargar canción…" and "Cargar setlist…" hosted by the main window. The window gathers the choice
// (SongLoadDialog), lends its connection, its ONE confirmation dialog and its full-backup path to the writer (SongHost, like PedalSyncHost for the sync
// run) and shows the result. What is written, and how, is Studio/Device/SongWriter over the app's own device primitives: no protocol code here.
// The entries live in the library panel (ILibraryHost.LoadSongAsync / LoadSetlistAsync); the header's "…" menu is pinned to seven rows by
// ShellLayoutTests, so adding them there is one line in EditorWindow.BuildHeader plus that test.
using Avalonia.Controls;
using Gp200.Replica.Songs;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    bool songLoading;

    /// <summary>Answers the dialog in tests (the argument is "setlist"): the choice, or null for "cancelled". Null asks the real dialog.</summary>
    internal Func<bool, Task<SongLoadChoice?>>? SongChoiceForTest { get; set; }
    /// <summary>Answers the one confirmation in tests (true = confirmed). Null asks the real dialog.</summary>
    internal Func<string, Task<bool>>? SongConfirmForTest { get; set; }
    /// <summary>Receives the result text in tests instead of the result dialog.</summary>
    internal Func<string, Task>? SongResultForTest { get; set; }
    /// <summary>Replaces the window's connection, device and dialogs as a whole in tests (a fake live session cannot be built).</summary>
    internal ISongWriterHost? SongHostForTest { get; set; }
    /// <summary>The songs file the real dialog starts with; tests point it at a file of their own.</summary>
    internal string? SongsFileForTest { get; set; }

    /// <summary>"Cargar canción…": one song of a songs file to a slot.</summary>
    internal Task LoadSongAsync() => LoadSongsAsync(setlist: false);

    /// <summary>"Cargar setlist…": several songs, in order, to consecutive slots, with a full backup first.</summary>
    internal Task LoadSetlistAsync() => LoadSongsAsync(setlist: true);

    Task ILibraryHost.LoadSongAsync() => GuardAsync(LoadSongAsync, MacText.T("Cargar canción…"));
    Task ILibraryHost.LoadSetlistAsync() => GuardAsync(LoadSetlistAsync, MacText.T("Cargar setlist…"));

    async Task LoadSongsAsync(bool setlist)
    {
        if (songLoading) return;
        if (SongHostForTest is null && live is null)
        {
            status.Text = MacText.T("Conecta la GP-200 para cargar canciones.");
            return;
        }
        string caption = MacText.T(setlist ? "Cargar setlist en la GP-200" : "Cargar canción en la GP-200");
        songLoading = true;
        try
        {
            var choice = SongChoiceForTest is { } given ? await given(setlist)
                : await new SongLoadDialog(setlist, SongsFileForTest ?? SongsFileLocator.Default()).ShowAsync(this);
            if (choice is null) return;

            var host = SongHostForTest ?? new SongHost(this, caption);
            var result = await new SongWriter(host).RunAsync(new SongWriteRequest(choice.File, choice.Songs, choice.FirstSlot, choice.Scenes, choice.Drums, setlist));
            string text = SongWriter.Describe(result);
            status.Text = text.Split('\n', 2)[0].TrimEnd();
            if (result.Cancelled) return;
            if (result.Ran && libraryPanel is { } panel) await panel.RefreshPedalSafeAsync();
            await (SongResultForTest?.Invoke(text) ?? LibraryDialogs.InfoAsync(this, caption, text));
        }
        finally { songLoading = false; }
    }

    /// <summary>The window's lending of its connection, its one confirmation and its full-backup path to the song writer.</summary>
    sealed class SongHost(EditorWindow window, string caption) : ISongWriterHost
    {
        public bool Connected => window.live is not null;
        public bool Busy => ((ILibraryHost)window).Busy;

        public ISongDevice Device => new UsbSongDevice(window.Firmware.Detected ?? DetectedFirmware.NotDetected(FirmwareSession.ReasonOffline, []));

        // Like the scene scan: polls, live edits and list writes wait while the run owns the pedal.
        public void Begin() => window.liveBusy = true;

        public void End()
        {
            window.liveBusy = false;
            window.PumpQueuedLive();
        }

        public Task<bool> ConfirmAsync(string message) =>
            window.SongConfirmForTest?.Invoke(message) ?? LibraryDialogs.ConfirmListAsync(window, caption, message, MacText.T("Escribir en la GP-200"));

        // The window itself is the ILibraryHost: the full backup does not depend on the library panel being built.
        public Task<string?> BackupAsync() => SyncBackup.RunAsync(window);

        public void Progress(string message) => window.status.Text = message;

        public void SlotsWritten(IReadOnlyCollection<int> slots) => ((ILibraryHost)window).PedalSlotsWritten(slots);

        public async Task AfterWritesAsync()
        {
            // The window rereads the active preset, and that read is skipped while liveBusy is set (the scan's own guard): lend it back for the reread.
            window.liveBusy = false;
            try { await ((ILibraryHost)window).AfterPedalWriteAsync(); }
            finally { window.liveBusy = true; }
        }
    }
}
