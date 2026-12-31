// Our own (odd/tasks/roadmap-songs-live.md S6): "Restaurar en la GP-200" is never a write path of its own. It runs the library's
// "send a preset from this Mac to the pedal" (LibraryPanel.SendToPedalAsync: the connection and busy checks, the confirmation
// with the automatic-backup note, the write through the bank, the reread afterwards) and only answers that operation's one
// question, "which slot?", with the slot the backup preset came from.
namespace Gp200.Replica;

/// <summary>The one-shot answer to the library's "which slot?" question while a restore runs; nothing else ever receives it.</summary>
internal sealed class HistorySlotAnswer
{
    int? slot;

    /// <summary>Makes the next slot question answer <paramref name="slot"/> until the returned scope ends (or it is asked once).</summary>
    internal IDisposable Offer(int slot)
    {
        this.slot = slot;
        return new Scope(this);
    }

    /// <summary>The offered slot (once), or null: the question goes to the user as usual.</summary>
    internal int? Take()
    {
        int? offered = slot;
        slot = null;
        return offered;
    }

    sealed class Scope(HistorySlotAnswer owner) : IDisposable
    {
        public void Dispose() => owner.slot = null;
    }
}

internal static class HistoryRestore
{
    /// <summary>Sends <paramref name="bytes"/> to <paramref name="slot"/> through the library panel's own guarded write.</summary>
    internal static async Task RunAsync(LibraryPanel panel, HistorySlotAnswer answer, int slot, byte[] bytes)
    {
        using (answer.Offer(slot))
            await panel.SendToPedalAsync([bytes]);
    }
}
