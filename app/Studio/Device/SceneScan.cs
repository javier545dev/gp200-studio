// Our own (odd/tasks/studio-scene-badges.md S4): the on-demand scan of every non-empty pedal slot.
namespace Gp200.Replica;

internal enum SceneScanOutcome { Completed, Cancelled, Failed, Disconnected, Refused }

/// <summary>How a scan ended: what it read, why it stopped and whether the pedal is back on the slot it was on.</summary>
internal sealed record SceneScanResult(
    SceneScanOutcome Outcome, int Done, int Total, int WithScenes, Exception? Error, bool Restored, Exception? RestoreError);

/// <summary>What the window knows about the pedal for the scan (tests replace it: a fake live session cannot be built).</summary>
internal readonly record struct SceneScanState(bool Connected, bool Scenes, int? Active, bool Dirty);

internal static class SceneScan
{
    internal const string NeedsPedalText = "Conecta la GP-200 con firmware Custom para buscar escenas.";
    internal const string DirtyText = "Guarda o descarta los cambios del preset abierto antes de buscar escenas.";
    internal const string BusyText = "Espera a que termine la operación en curso con la GP-200.";

    /// <summary>Why the scan must not start now (nothing changes), or null. Unsaved work is named before a busy pedal.</summary>
    internal static string? Refusal(bool connected, bool scenes, bool dirty, bool busy) =>
        !connected || !scenes ? NeedsPedalText : dirty ? DirtyText : busy ? BusyText : null;

    /// <summary>
    /// Selects each slot (the same primitive a click on the list uses), reads its snapshot and records the count, in the order
    /// given, then puts the pedal back on <paramref name="originalSlot"/> whatever ended the loop (done, cancel, failure). Writes
    /// nothing to the pedal. Cancel and a lost connection are checked between slots; the slot in flight always finishes.
    /// A failure never throws: it ends the scan and is reported in the result.
    /// </summary>
    internal static async Task<SceneScanResult> RunAsync(
        IReadOnlyList<int> slots, int? originalSlot, Func<int, Task> select, Func<Task<SceneHead?>> read,
        SceneBadgeStore store, Action<int, int>? progress, Func<bool>? connected, CancellationToken cancel)
    {
        bool Connected() => connected?.Invoke() ?? true;
        int done = 0, found = 0;
        int? position = originalSlot; // null: unknown, a selection was sent and not confirmed
        var outcome = SceneScanOutcome.Completed;
        Exception? error = null;
        try
        {
            foreach (int slot in slots)
            {
                if (cancel.IsCancellationRequested) { outcome = SceneScanOutcome.Cancelled; break; }
                if (!Connected()) { outcome = SceneScanOutcome.Disconnected; break; }
                position = null;
                await select(slot);
                position = slot;
                var head = await read() ?? throw new NotSupportedException(MacText.T("La GP-200 no ofrece la lectura de escenas."));
                if (head.Slot != slot)
                    throw new IOException(MacText.T("La GP-200 respondió con otro preset al leer las escenas."));
                store.Observe(slot, head.Count);
                if (head.Count > 0) found++;
                done++;
                progress?.Invoke(done, slots.Count);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            outcome = SceneScanOutcome.Cancelled;
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            error = failure;
            outcome = Connected() ? SceneScanOutcome.Failed : SceneScanOutcome.Disconnected;
            if (outcome == SceneScanOutcome.Disconnected) error = null;
        }
        bool restored = false;
        Exception? restoreError = null;
        if (outcome != SceneScanOutcome.Disconnected && originalSlot is int original && position != original)
        {
            try
            {
                await select(original);
                restored = true;
            }
            catch (Exception failure) when (failure is not OutOfMemoryException) { restoreError = failure; }
        }
        return new SceneScanResult(outcome, done, slots.Count, found, error, restored, restoreError);
    }
}
