// Our own (odd/tasks/concert-mode.md T2, S3): "Cargar concierto…". The Conciertos area calls LoadConcertAsync with the concert file it shows; the window
// asks for no dialog of its own. What is written, and how, is the song writer of "Cargar setlist…" (Studio/Device/SongWriter*.cs) with an explicit slot per
// song: the same ONE confirmation, the same full backup first, the same readback, the same result dialog. The connection, the confirmation and the backup
// path are lent by the SongHost of EditorWindow.Songs.cs, and the same re-entrancy flag keeps one song load at a time.
using Gp200.Replica.Songs;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    /// <summary>"Cargar concierto…": every song of the concert file to its own slot, with a full backup first and ONE confirmation.</summary>
    internal Task LoadConcertAsync(string concertPath) => LoadConcertAsync(concertPath, scenes: true, drums: true);

    /// <summary>"Cargar concierto…" with the scenes and drums choices (both on by default, like the setlist).</summary>
    internal async Task LoadConcertAsync(string concertPath, bool scenes, bool drums)
    {
        if (songLoading) return;
        if (SongHostForTest is null && live is null)
        {
            status.Text = MacText.T("Conecta la GP-200 para cargar canciones.");
            return;
        }
        string caption = MacText.T("Cargar concierto en la GP-200");
        songLoading = true;
        try
        {
            var request = ConcertSongs.TryRequestFor(concertPath, scenes, drums, out string? refusal);
            var host = SongHostForTest ?? new SongHost(this, caption);
            var result = request is null ? SongWriteResult.Refused(refusal!) : await new SongWriter(host).RunAsync(request);
            string text = SongWriter.Describe(result);
            status.Text = text.Split('\n', 2)[0].TrimEnd();
            if (result.Cancelled) return;
            if (result.Ran && libraryPanel is { } panel) await panel.RefreshPedalSafeAsync();
            await (SongResultForTest?.Invoke(text) ?? LibraryDialogs.InfoAsync(this, caption, text));
        }
        finally { songLoading = false; }
    }
}
