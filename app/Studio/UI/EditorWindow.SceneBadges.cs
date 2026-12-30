// Our own (odd/tasks/studio-scene-badges.md S1-S3): the scene badge data of the pedal list. The firmware has no per-slot table
// (see Studio/Device/SceneBadgeStore.cs), so the window reads the ACTIVE preset's snapshot when it changes or after a scene
// command, remembers the answer per slot and forgets it when the pedal may differ (write, change on the pedal, reconnect).
using System.Runtime.CompilerServices;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    readonly SceneBadgeStore sceneBadges = new();
    readonly ConditionalWeakTable<LibraryEntry, StrongBox<int>> localSceneCounts = new();
    bool sceneBadgesHooked;
    DateTime nextSceneBadgeProbe;

    /// <summary>Reads the active preset's snapshot (one transaction). Tests replace it: no MIDI is opened from them.</summary>
    internal Func<Task<SceneHead?>> SceneBadgeRead { get; set; } = SceneBadgeStore.ReadActiveAsync;

    internal SceneBadgeStore SceneBadgesForTest => sceneBadges;

    /// <summary>Connected on a pedal with the Scenes capability: stock firmware and offline report nothing (S3).</summary>
    IReadOnlyDictionary<int, int> ILibraryHost.SceneCounts =>
        live is not null && Firmware.Scenes.Enabled ? sceneBadges.Counts : SceneBadgeStore.None;

    void ILibraryHost.PedalListRead(bool changedOnPedal)
    {
        // The list was read again: the active preset's bank too; what was learned about other slots only survives if the
        // pedal did not change its presets on its own.
        if (changedOnPedal) sceneBadges.Forget();
        else sceneBadges.MarkDirty();
        nextSceneBadgeProbe = default;
    }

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
}
