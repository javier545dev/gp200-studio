// Our own (odd/tasks/usb-fixes.md S4): decides when the 256-preset list must be read again because the pedal itself
// saved, renamed or moved a preset. Pure timing logic; the editor window does the reads.
namespace Gp200.Replica;

internal sealed class PedalListWatch(TimeSpan debounce)
{
    /// <summary>Spacing of the "was it saved?" read of the active slot while the pedal holds unsaved changes.</summary>
    internal static readonly TimeSpan SavedCheckInterval = TimeSpan.FromSeconds(3);

    (int Slot, string Name)? active;
    DateTime? due;
    DateTime? nextSavedCheck;

    /// <summary>A full read is pending: the list may not match the pedal.</summary>
    internal bool Stale => due is not null;

    /// <summary>The active preset was edited on the pedal and its stored copy has not been seen equal to it yet.</summary>
    internal bool EditedOnPedal { get; private set; }

    /// <summary>
    /// Each poll: a change of the active slot or name (the pedal moved to another preset, renamed it or saved it under
    /// another name) asks for a full read once the polls go quiet. <paramref name="editedOnPedal"/> means the active
    /// preset changed on the pedal at the same slot, so a later save there must be looked for.
    /// </summary>
    internal void ObserveActive(int slot, string name, bool editedOnPedal, DateTime now)
    {
        var seen = (slot, name);
        if (active is { } previous && previous != seen)
        {
            Request(now);
            if (previous.Slot != slot) EditedOnPedal = false;
            else editedOnPedal = true; // renamed in place: its saved state must be checked too
        }
        active = seen;
        if (editedOnPedal && !EditedOnPedal)
        {
            EditedOnPedal = true;
            nextSavedCheck = now;
        }
    }

    /// <summary>True when the stored copy of the active slot should be read now to know whether it was saved.</summary>
    internal bool SavedCheckDue(DateTime now) => EditedOnPedal && nextSavedCheck is { } at && now >= at;

    /// <summary>The stored copy was read: equal to the active preset means it was saved on the pedal.</summary>
    internal void ObserveSaved(bool matchesStored, DateTime now)
    {
        if (!EditedOnPedal) return;
        if (matchesStored)
        {
            EditedOnPedal = false;
            nextSavedCheck = null;
            Request(now);
        }
        else nextSavedCheck = now + SavedCheckInterval;
    }

    /// <summary>Asks for a full read; every new request restarts the debounce.</summary>
    internal void Request(DateTime now) => due = now + debounce;

    /// <summary>True once when the debounce has elapsed; the caller reads the whole list then.</summary>
    internal bool TakeDue(DateTime now)
    {
        if (due is not { } at || now < at) return false;
        due = null;
        return true;
    }
}
