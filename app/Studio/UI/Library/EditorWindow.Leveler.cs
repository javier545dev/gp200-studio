// Our own (odd/tasks/live-studio-ideas.md T2, S1): "Nivelar volumen" hosted by the main window. The entries are the bank menu of the library (ILibraryHost.LevelBankAsync,
// the 4 slots of the bank) and the "Conciertos" area (IConcertsHost.LevelConcertAsync, every slot of a concert file). The window lends its connection, the
// preset-click selection ("Escuchar", never a write), its ONE confirmation dialog and its full-backup path to the LevelSession (LevelHost, like SongHost for the
// song writer) and shows the dialog. What is written, and how, is Studio/Leveler over the app's own device primitives: no protocol code here.
using Avalonia.Controls;
using Gp200.Ai.Concert;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    bool leveling;

    /// <summary>Replaces the window's connection, device and dialogs as a whole in tests (a fake live session cannot be built).</summary>
    internal ILevelHost? LevelHostForTest { get; set; }
    /// <summary>Receives the session in tests instead of the real dialog.</summary>
    internal Func<LevelSession, Task>? LevelShowForTest { get; set; }
    /// <summary>The last window status text about leveling, for tests that have no visible status bar.</summary>
    internal string? LevelStatusForTest => status.Text;

    Task ILibraryHost.LevelBankAsync(int firstSlot) => GuardAsync(() => LevelBankAsync(firstSlot), MacText.T("Nivelar volumen…"));

    /// <summary>"Nivelar volumen…" of a bank: its 4 slots (<paramref name="firstSlot"/> is the bank's first slot, a multiple of 4).</summary>
    internal Task LevelBankAsync(int firstSlot)
    {
        if (firstSlot < 0 || firstSlot > 252 || firstSlot % 4 != 0) throw new ArgumentOutOfRangeException(nameof(firstSlot));
        return LevelAsync(string.Format(MacText.T("Banco {0}"), (firstSlot / 4 + 1).ToString("00")), [firstSlot, firstSlot + 1, firstSlot + 2, firstSlot + 3]);
    }

    /// <summary>"Nivelar volumen" of a concert: the slots its songs are loaded to, in the concert's order. Reads only the concert file.</summary>
    internal Task LevelConcertAsync(string concertPath)
    {
        ConcertPlan plan;
        try
        {
            string full = Path.GetFullPath(concertPath);
            plan = ConcertFile.Load(full, ConcertSongs.RepoRootOf(full));
        }
        catch (Exception error) when (error is ConcertException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            status.Text = string.Format(MacText.T("No se puede nivelar el concierto: {0}"), error.Message);
            return Task.CompletedTask;
        }
        return LevelAsync(plan.Name, [.. plan.Songs.Select(s => s.Slot).Distinct()]);
    }

    async Task LevelAsync(string title, IReadOnlyList<int> slots)
    {
        if (leveling) return;
        if (LevelHostForTest is null && live is null)
        {
            status.Text = MacText.T("Conecta la GP-200 para nivelar el volumen.");
            return;
        }
        leveling = true;
        try
        {
            var host = LevelHostForTest ?? new LevelHost(this);
            var session = new LevelSession(host, title, slots);
            await session.LoadAsync();
            if (LevelShowForTest is { } show) { await show(session); return; }
            var dialog = new LevelerDialog(session);
            (host as LevelHost)?.Attach(dialog);
            await dialog.ShowAsync(this);
        }
        finally { leveling = false; }
    }

    /// <summary>The window's lending of its connection, its selection path, its one confirmation and its full-backup path to the leveler.</summary>
    sealed class LevelHost(EditorWindow window) : ILevelHost
    {
        Window owner = window;
        readonly UsbLevelMeter meter = new();

        /// <summary>The confirmation and the result open over the leveler dialog, not over the window behind it.</summary>
        internal void Attach(Window dialog) => owner = dialog;

        public bool Connected => window.live is not null;
        public bool Busy => ((ILibraryHost)window).Busy;
        public ILevelDevice Device => new UsbLevelDevice(window.Firmware.Detected ?? DetectedFirmware.NotDetected(FirmwareSession.ReasonOffline, []));
        public ILevelMeter? Meter => meter;
        public string JournalRoot => LevelJournal.DefaultRoot;

        // The same primitive a click on a preset of the list takes: keeps unsaved pedal state in a backup, selects, reads back, follows.
        public Task SelectSlotAsync(int slot) => window.SelectPedalSlotAsync(slot);

        // Like the song load: polls, live edits and list writes wait while the run owns the pedal.
        public void Begin() => window.liveBusy = true;

        public void End()
        {
            window.liveBusy = false;
            window.PumpQueuedLive();
        }

        public Task<bool> ConfirmAsync(string message) =>
            LibraryDialogs.ConfirmListAsync(owner, MacText.T("Nivelar volumen"), message, MacText.T("Escribir en la GP-200"));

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
