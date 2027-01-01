// Our own (odd/tasks/concert-mode.md T2, S3): a concert file (presets/concerts/*.json) as a song writer request. app/Ai ConcertFile validates and resolves
// it (the same rules and texts as tools/lib/concert.mjs and the gateway's load_concert); each song is then read from the songs file it points to, relative
// to the repository root, which is two folders above the concert's own folder (presets/concerts). No pedal here: the writer does the rest.
using Gp200.Ai.Concert;
using Gp200.Ai.Song;
using Gp200.Replica.Songs;

namespace Gp200.Replica;

internal static class ConcertSongs
{
    /// <summary>The repository root a concert's <c>songsFile</c> paths count from: two folders above the folder of the concert file.</summary>
    internal static string RepoRootOf(string concertFile) =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(concertFile)) ?? ".", "..", ".."));

    /// <summary>
    /// The request that writes a whole concert, or null with the refusal text (always ending with "No se escribió nada."): an invalid concert carries the
    /// ConcertFile message as is, an unreadable file or songs file says which.
    /// </summary>
    internal static SongWriteRequest? TryRequestFor(string concertFile, bool scenes, bool drums, out string? refusal)
    {
        refusal = null;
        string nothing = MacText.T("No se escribió nada.");
        try
        {
            string full = Path.GetFullPath(concertFile);
            string root = RepoRootOf(full);
            var plan = ConcertFile.Load(full, root);
            var files = new Dictionary<string, SongsFile>();
            var placements = new List<SongPlacement>();
            foreach (var song in plan.Songs)
            {
                if (song.IsPedal)
                {
                    // A preset that already sits in the pedal (T8, S7): the scene letters of its sections are checked against its bank at load time.
                    placements.Add(SongPlacement.FromPedal(song.SourceSlot!.Value, song.Slot, song.Sections.Select(s => s.Scene).Where(scene => scene != "BASE").Distinct()));
                    continue;
                }
                if (!files.TryGetValue(song.SongsFile, out var file))
                    files[song.SongsFile] = file = SongsFile.Load(Path.Combine([root, .. song.SongsFile.Split('/')]));
                placements.Add(new SongPlacement(file, song.Song, song.Slot));
            }
            return SongWriteRequest.ForConcert(plan.Name, placements, scenes, drums);
        }
        catch (ConcertException bad) { refusal = string.Format(MacText.T("Concierto no válido: {0}."), bad.Message) + " " + nothing; }
        catch (SongException bad) { refusal = string.Format(MacText.T("Archivo de canciones no válido: {0}."), SongText.Clean(bad.Message, 200).TrimEnd('.')) + " " + nothing; }
        catch (Exception bad) when (bad is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            refusal = string.Format(MacText.T("No se pudo leer el concierto {0}: {1}."), concertFile, SongText.Clean(bad.Message, 200).TrimEnd('.')) + " " + nothing;
        }
        return null;
    }
}
