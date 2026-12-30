// Our own (odd/tasks/studio-scene-badges.md S1-S3): the scene badge data of the pedal list. The firmware has no per-slot table
// (see Studio/Device/SceneBadgeStore.cs), so the window reads the ACTIVE preset's snapshot when it changes or after a scene
// command, remembers the answer per slot and forgets it when the pedal may differ (write, change on the pedal, reconnect).
using System.Runtime.CompilerServices;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    readonly SceneBadgeStore sceneBadges = new(new SceneBadgeFile());
    readonly ConditionalWeakTable<LibraryEntry, StrongBox<int>> localSceneCounts = new();
    bool sceneBadgesHooked;
    DateTime nextSceneBadgeProbe;

    /// <summary>Reads the active preset's snapshot (one transaction). Tests replace it: no MIDI is opened from them.</summary>
    internal Func<Task<SceneHead?>> SceneBadgeRead { get; set; } = SceneBadgeStore.ReadActiveAsync;

    internal SceneBadgeStore SceneBadgesForTest => sceneBadges;
    internal LibraryPanel? LibraryPanelForTest => libraryPanel;

    /// <summary>Connected on a pedal with the Scenes capability: stock firmware and offline report nothing (S3).</summary>
    IReadOnlyDictionary<int, int> ILibraryHost.SceneCounts =>
        live is not null && Firmware.Scenes.Enabled ? sceneBadges.Counts : SceneBadgeStore.None;

    void ILibraryHost.PedalListRead(bool changedOnPedal)
    {
        // The list was read again: the active preset's bank too; what was learned about other slots only survives if the
        // pedal did not change its presets on its own.
        if (changedOnPedal) sceneBadges.Forget();
        else sceneBadges.MarkDirty();
        // S5: the remembered counts come back for the slots whose preset is unchanged and are dropped for the ones that changed.
        if (libraryPanel is { } panel) sceneBadges.ListRead(panel.PedalSlots);
        nextSceneBadgeProbe = default;
    }

    void ILibraryHost.PedalSlotsWritten(IReadOnlyCollection<int> slots) => sceneBadges.Wrote(slots);

    /// <summary>Repaints the list when a count changes (subscribed once, when the library panel is built).</summary>
    void HookSceneBadges()
    {
        if (sceneBadgesHooked) return;
        sceneBadgesHooked = true;
        sceneBadges.Changed += () => libraryPanel?.RefreshSceneBadges();
    }

    /// <summary>
    /// After the scene status poll, while idle: reads the active preset's snapshot when it is not the one read last or a scene
    /// command / list read marked the data stale. A failure is logged and retried later; it never touches the scene toolbar.
    /// </summary>
    async Task ProbeSceneBadgeAsync(LiveEditing session, LibraryEntry entry, int slot)
    {
        if (!sceneBadges.NeedsProbe(slot) || DateTime.UtcNow < nextSceneBadgeProbe || sceneStatusPolling
            || live != session || liveEntry != entry || liveBusy || liveEdits.Running)
            return;
        sceneStatusPolling = true; // a scene command waits for this read like it waits for the status poll
        try
        {
            await sceneBadges.ProbeAsync(SceneBadgeRead);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write("scene badge read failed", error);
            nextSceneBadgeProbe = DateTime.UtcNow.AddSeconds(30);
        }
        finally { sceneStatusPolling = false; }
    }

    /// <summary>The scene count to badge a local file with, read once per entry (only .gpscene files carry scenes).</summary>
    int LocalSceneCount(LibraryEntry entry)
    {
        if (entry.SceneFile is null) return 0;
        if (!localSceneCounts.TryGetValue(entry, out var count))
            localSceneCounts.Add(entry, count = new StrongBox<int>(SceneBadgeStore.CountInFile(entry.Path)));
        return count.Value;
    }

    // ---------- S4: "Buscar escenas" ----------

    /// <summary>Replaces what the window knows about the pedal for the scan in tests (a fake live session cannot be built).</summary>
    internal Func<SceneScanState>? SceneScanStateForTest { get; set; }

    /// <summary>Selects a slot on the pedal like a click on the list does (<see cref="BankService.SelectAsync"/>). Tests replace it.</summary>
    internal Func<int, Task<PresetDocument?>> SceneScanSelect { get; set; } = async slot => await new BankService().SelectAsync(slot);

    SceneScanState ScanState() => SceneScanStateForTest?.Invoke()
        ?? new SceneScanState(live?.IsConnected == true, Firmware.Scenes.Enabled, liveEntry?.DeviceSlot, liveEntry?.Dirty == true);

    bool ILibraryHost.SceneScanAvailable => ScanState() is { Connected: true, Scenes: true };

    /// <summary>
    /// Reads the Scene bank of every non-empty slot of the list: holds the window's device-busy flag, selects each slot, reads its
    /// snapshot through <see cref="SceneBadgeRead"/> (which takes the operation gate), updates the badges live and puts the pedal
    /// back on the preset that was active. Writes nothing. Refuses, changing nothing, when the open preset has unsaved changes,
    /// another device operation runs, or the pedal is not connected on Custom with Scenes.
    /// </summary>
    async Task<SceneScanResult?> ILibraryHost.ScanScenesAsync(Action<int, int> progress, CancellationToken cancel)
    {
        var state = ScanState();
        bool busy = liveBusy || polling || sceneStatusPolling || liveEdits.Running || liveEdits.Pending is not null
            || activeArea?.IsBusy == true || LiveEditRefusal() is not null;
        if (SceneScan.Refusal(state.Connected, state.Scenes, state.Dirty, busy) is { } refusal)
        {
            status.Text = MacText.T(refusal);
            return new SceneScanResult(SceneScanOutcome.Refused, 0, 0, 0, null, false, null);
        }
        var slots = libraryPanel?.PedalSlots.Where(slot => !slot.Empty).Select(slot => slot.Slot).Order().ToList() ?? [];
        if (slots.Count == 0)
        {
            status.Text = MacText.T("No hay presets en la lista para buscar escenas. Actualiza la lista.");
            return new SceneScanResult(SceneScanOutcome.Refused, 0, 0, 0, null, false, null);
        }
        var session = live;
        var entry = liveEntry;
        PresetDocument? lastSelected = null;
        liveBusy = true; // polls, edits and list writes wait: this scan owns the pedal until it is back where it was
        try
        {
            var result = await SceneScan.RunAsync(slots, state.Active,
                async slot => lastSelected = await SceneScanSelect(slot),
                SceneBadgeRead, sceneBadges, progress,
                () => ScanState().Connected && (session is null || live == session), cancel);
            await FollowPedalAfterScanAsync(session, entry, state.Active, lastSelected);
            status.Text = ScanMessage(result);
            if (result.Outcome == SceneScanOutcome.Disconnected && session is not null && live == session)
            {
                HandleLiveFailure(session, new IOException(MacText.T("La GP-200 se desconectó: búsqueda de escenas detenida.")), MacText.T("Buscar escenas"));
                status.Text = ScanMessage(result);
            }
            if (result.Error is { } error) ConnectionLog.Write("scene scan failed", error);
            if (result.RestoreError is { } restore) ConnectionLog.Write("scene scan could not return to the active preset", restore);
            return result;
        }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
    }

    /// <summary>The pedal is on the original preset again: the window's session and open preset take its state, as after a click on the list.</summary>
    async Task FollowPedalAfterScanAsync(LiveEditing? session, LibraryEntry? entry, int? original, PresetDocument? lastSelected)
    {
        if (session is null || entry is null || live != session || lastSelected is null || lastSelected.Index != original) return;
        try
        {
            session.AcceptSnapshot(lastSelected);
            await ApplyPedalStateAsync(entry, lastSelected);
            devicePollSchedule.Complete(DateTime.UtcNow, true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write("scene scan could not refresh the open preset", error);
        }
    }

    static string ScanMessage(SceneScanResult result)
    {
        string text = result.Outcome switch
        {
            SceneScanOutcome.Completed => $"{MacText.T("Búsqueda de escenas terminada:")} {result.WithScenes} {MacText.T("presets con escenas")} ({result.Done}/{result.Total}).",
            SceneScanOutcome.Cancelled => $"{MacText.T("Búsqueda de escenas cancelada")} ({result.Done}/{result.Total}).",
            SceneScanOutcome.Disconnected => MacText.T("La GP-200 se desconectó: búsqueda de escenas detenida."),
            _ => $"{MacText.T("No se pudo completar la búsqueda de escenas:")} {result.Error?.Message}",
        };
        return result.RestoreError is { } restore ? $"{text} {MacText.T("No se pudo volver al preset activo:")} {restore.Message}" : text;
    }
}
