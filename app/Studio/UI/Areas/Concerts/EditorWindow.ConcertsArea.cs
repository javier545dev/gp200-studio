// odd/tasks/concert-mode.md T3 / S4: the "Conciertos" rail area hosted by the main window. The area edits concert files of the repository and works offline;
// the only thing it asks of the window is the connection and, for "Cargar en la GP-200", the guarded write (EditorWindow.Concerts.cs, Areas/Songs).
using Gp200.Replica.Concerts;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void CreateConcertsArea(ref AreaView? view) => view = new ConcertsAreaView(new ConcertsHost(this));

    /// <summary>Tests point the area at a temporary repository instead of the checkout the app runs from.</summary>
    internal string? ConcertsRepoRootForTest { get; set; }

    sealed class ConcertsHost(EditorWindow editor) : IConcertsHost
    {
        public string? RepoRoot => editor.ConcertsRepoRootForTest ?? ConcertLocator.RepoRoot();
        public bool Connected => editor.live is not null;
        public Task LoadConcertAsync(string path) => editor.LoadConcertAsync(path);
        public Task LevelConcertAsync(string path) => editor.LevelConcertAsync(path);
        public Task<IReadOnlyList<PedalSlot>?> ReadPedalSlotsAsync() => editor.ReadConcertSlotsAsync();
    }
}
