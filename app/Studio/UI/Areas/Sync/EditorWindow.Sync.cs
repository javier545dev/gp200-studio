// odd/tasks/roadmap-songs-live.md S9 / T12: the "Sincronizar" rail area hosted by the main window, the "N cambios pendientes"
// header badge and the ways to queue a change from the app without a pedal. The queue itself is Studio/Sync/SyncQueue; what is
// sent, and how, is Studio/Sync/SyncRunner over the app's existing guarded write paths (PedalSyncHost).
using Avalonia.Controls;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void CreateSyncArea(ref AreaView? view) => view = new SyncAreaView(SyncHost, syncQueue);

    SyncQueue syncQueue = new(SyncQueue.DefaultRoot);
    Action? syncRepaint;
    Button? syncBadge;

    /// <summary>The queue of pending changes (one folder under the app data folder; tests redirect <see cref="SyncQueue.DefaultRoot"/>).</summary>
    internal SyncQueue SyncQueue => syncQueue;

    /// <summary>The window's lending of its connection, confirmation and full-backup path to the sync run.</summary>
    ISyncHost SyncHost => new PedalSyncHost(new PedalSyncPorts(
        Connected: () => live is not null,
        Busy: () => ((ILibraryHost)this).Busy,
        Bank: () => ((ILibraryHost)this).Pedal,
        Confirm: message => LibraryDialogs.ConfirmAsync(this, message),
        Backup: () => SyncBackup.RunAsync(this),   // the window itself is the ILibraryHost: no dependence on the library panel
        SlotsWritten: slots => ((ILibraryHost)this).PedalSlotsWritten(slots),
        AfterWrites: () => ((ILibraryHost)this).AfterPedalWriteAsync()));

    // ---------- header badge ----------

    /// <summary>"N cambios pendientes" next to the connection button; hidden while the queue is empty. It opens the Sync area.</summary>
    Button BuildSyncBadge()
    {
        syncBadge = HeaderButton("", () => _ = GuardAsync(() => NavigateAsync(SyncAreaView.WindowKey), MacText.T("Sincronizar")));
        syncBadge.Name = "SyncBadge";
        ToolTip.SetTip(syncBadge, MacText.T("Hay cambios preparados para enviar a la GP-200. Abre «Sincronizar» para revisarlos."));
        PaintSyncBadge();
        return syncBadge;
    }

    void HookSyncQueue()
    {
        syncRepaint = () =>
        {
            if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) PaintSyncBadge();
            else Avalonia.Threading.Dispatcher.UIThread.Post(PaintSyncBadge);
        };
        syncQueue.Changed += syncRepaint;
        Closed += (_, _) => syncQueue.Changed -= syncRepaint;
    }

    /// <summary>Tests give each window its own queue folder (the default one is shared by the whole test process).</summary>
    internal void UseSyncQueueForTest(SyncQueue queue)
    {
        syncQueue.Changed -= syncRepaint;
        syncQueue = queue;
        syncQueue.Changed += syncRepaint;
        PaintSyncBadge();
    }

    void PaintSyncBadge()
    {
        if (syncBadge is null) return;
        int count = syncQueue.Count;
        syncBadge.IsVisible = count > 0;
        syncBadge.Content = count == 1 ? MacText.T("1 cambio pendiente") : string.Format(MacText.T("{0} cambios pendientes"), count);
        Avalonia.Automation.AutomationProperties.SetName(syncBadge, syncBadge.Content as string);
    }

    /// <summary>The pedal connected: the badge already says how many changes wait; the Sync area, if open, compares them again.</summary>
    void OnSyncConnected()
    {
        PaintSyncBadge();
        int count = syncQueue.Count;
        if (count > 0) status.Text = $"{status.Text} " + (count == 1 ? MacText.T("Hay 1 cambio pendiente: abre «Sincronizar» para enviarlo.") : string.Format(MacText.T("Hay {0} cambios pendientes: abre «Sincronizar» para enviarlos."), count));
        if (activeArea is SyncAreaView view) _ = view.RefreshAsync();
    }

    // ---------- queueing from the app ----------

    /// <summary>Answers the "which slot" question in tests: a slot (0-255), or -1 for "cancelled". Null asks the real dialog.</summary>
    internal int? SyncSlotAnswerForTest { get; set; }

    /// <summary>What the pedal holds in a slot, to record next to a queued preset. Tests replace it (a fake live session cannot be built).</summary>
    internal Func<int, Task<PedalSlot?>>? SyncSlotReadForTest { get; set; }

    internal LibraryEntry? CurrentEntryForTest => current;
    internal IReadOnlyList<(string Header, Action Run)> LocalActionsForTest(LibraryEntry entry) => LocalActions(entry);

    TaskCompletionSource? syncQueueing;

    /// <summary>Completes when the last "enviar al conectar" started from a menu has finished (tests await it).</summary>
    internal Task SyncIdleForTest() => syncQueueing?.Task ?? Task.CompletedTask;

    /// <summary>The "⋯" action of a preset on this Mac: queue it for a slot of the pedal, to be sent when the GP-200 connects.</summary>
    void QueueForSyncFromMenu(LibraryEntry entry)
    {
        var done = syncQueueing = new TaskCompletionSource();
        _ = GuardAsync(async () =>
        {
            try { await QueueEntryForSyncAsync(entry); }
            finally { done.TrySetResult(); }
        }, MacText.T("Enviar a la GP-200 al conectar…"));
    }

    internal Task QueueCurrentForSyncAsync() => current is { } entry ? QueueEntryForSyncAsync(entry) : Task.CompletedTask;

    /// <summary>A .gpscene entry carries its scene file next to the preset; a .prst has none.</summary>
    Task QueueEntryForSyncAsync(LibraryEntry entry)
    {
        byte[]? scenes = null;
        if (entry.SceneFile is not null && File.Exists(entry.Path)) scenes = File.ReadAllBytes(entry.Path);
        return QueueForSyncAsync(entry.Document.ToBytes(), entry.LibraryName, scenes);
    }

    /// <summary>
    /// Asks the target slot and stores the preset (and its scenes) in the queue. Nothing is sent and no pedal is needed; when the
    /// pedal is connected the slot's current content is recorded so a later change on the pedal shows as a conflict.
    /// </summary>
    internal async Task QueueForSyncAsync(byte[] preset, string name, byte[]? scenes = null)
    {
        int? answer = SyncSlotAnswerForTest is int fake ? fake : await LibraryDialogs.AskSlotAsync(this, MacText.T("Enviar a la GP-200 al conectar…"));
        if (answer is not int slot || slot < 0) return;
        string? fingerprint = null, pedalName = null;
        try
        {
            if (await ReadSlotForSyncAsync(slot) is { } held)
            {
                fingerprint = held.Empty ? "empty" : held.Fingerprint;
                pedalName = held.Empty ? null : held.Name;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { ConnectionLog.Write("sync: could not read the target slot", error); }
        syncQueue.Add(new SyncDraft(SyncKind.Preset, SyncSource.App, slot, name, Payload: preset, Scenes: scenes, Fingerprint: fingerprint, PedalName: pedalName));
        status.Text = string.Format(MacText.T("«{0}» queda en cola para {1}: se enviará al conectar la GP-200, cuando lo confirmes en «Sincronizar»."), name, BankService.Position(slot));
    }

    async Task<PedalSlot?> ReadSlotForSyncAsync(int slot)
    {
        if (SyncSlotReadForTest is { } read) return await read(slot);
        if (live is null || ((ILibraryHost)this).Busy || ((ILibraryHost)this).Pedal is not { } pedal) return null;
        return await pedal.ReadSlotAsync(slot);
    }
}
