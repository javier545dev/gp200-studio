using System.Runtime.ExceptionServices;

namespace Gp200.Replica;

/// <summary>
/// The persisting step of a Scene name (Custom 0.8.5, odd/tasks/firmware-0.8.5.md T4, L11/L12). Upstream 7/9 is volatile
/// (<c>Transport/DeviceOperationKind.cs:32</c>; <c>UI/SceneLabelSettings.cs</c>: "Name edits apply in RAM", <c>docs/LIMITATIONS.md</c>): a name set by
/// 7/9 lives in the pedal's RAM and is lost the next time the preset is loaded, unless the preset is STOREd with it.
/// <c>Mx42PresetTransactions.Write</c> (<c>Services/Mx42PresetTransactions.cs:191-206</c>) sets the names and then live-applies the EXP/tempo
/// staging before its STORE, and verifies them with a reload that the pedal answers from RAM: on the real pedal the .gpscene v2 import of
/// write_scene 01-A A "Dry" passed its own check and the next transactional read (after the pedal had gone to another preset) returned every
/// Scene as "letter". The app's own Save flow is the other order: name (7/9), then STORE at once (<c>Services/BankService.cs:181-216, StoreActive</c>).
/// This is that order: stage the stored EXP/tempo first (STORE samples LIVE, 5570107), then the names, then the STORE with nothing in between.
/// </summary>
internal static class SceneNamePersistence
{
    /// <summary>The preset has edits that a STORE would save with the name (or that leaving it would drop): nothing was sent.</summary>
    internal sealed class UnsavedEditsException(string message) : InvalidOperationException(message);

    /// <summary>
    /// Stores preset <paramref name="slot"/> with the Scene names <paramref name="ids"/> so a reload returns them. When another preset is
    /// active it is selected for the step and the original one selected again afterwards (refused when that one has unsaved edits: selecting
    /// away would drop them). Throws <see cref="UnsavedEditsException"/> before anything is sent when the preset (or the one to return to)
    /// has unsaved edits; any other failure is final, the STORE is never repeated.
    /// </summary>
    internal static async Task PersistAsync(int slot, byte[] ids, bool selectSlot)
    {
        var bank = new BankService();
        var original = await bank.ActiveAsync();
        bool moved = original.Index != slot;
        if (moved)
        {
            if (!selectSlot) throw new InvalidOperationException(MacText.T("El preset activo cambió. No se guardó ningún nombre."));
            if (HasUnsavedEdits(original, await bank.ReadAsync(original.Index)))
                throw new UnsavedEditsException(string.Format(MacText.T("El preset activo ({0}) tiene cambios sin guardar y se perderían al ir a otra posición. No se guardó el nombre."), BankService.Position(original.Index)));
            await bank.SelectAsync(slot);
        }
        Exception? failure = null;
        try { await StoreActiveAsync(bank, slot, ids); }
        catch (Exception error) { failure = error; }
        if (moved)
        {
            try { await bank.SelectAsync(original.Index); }
            catch (Exception back) when (failure is null) { failure = back; }
            catch (Exception) { /* the first failure is the one to report */ }
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>
    /// The check <see cref="PersistAsync"/> makes before sending anything, done before a bank import so a write that will need the persisting
    /// step is refused while nothing has been written (review R4-001): the active preset must have no unsaved edits, whether the step selects
    /// another slot (they would be dropped) or stores the active one (they would be stored with the names).
    /// </summary>
    internal static async Task RequirePersistableAsync(int slot)
    {
        var bank = new BankService();
        var active = await bank.ActiveAsync();
        if (!HasUnsavedEdits(active, await bank.ReadAsync(active.Index))) return;
        throw new UnsavedEditsException(active.Index == slot
            ? MacText.T("El preset tiene cambios sin guardar: no se guardan con el nombre.")
            : string.Format(MacText.T("El preset activo ({0}) tiene cambios sin guardar y se perderían al ir a otra posición. No se guardó el nombre."), BankService.Position(active.Index)));
    }

    /// <summary>The live preset differs from the stored one in more than what the pedal's EXP position and clock tempo change on their own.</summary>
    internal static bool HasUnsavedEdits(PresetDocument live, PresetDocument stored) =>
        !BankService.Equivalent(Mx42PresetTransactions.StageForStore(live, stored) ?? live, stored);

    static async Task StoreActiveAsync(BankService bank, int slot, byte[] ids)
    {
        if (!SceneLabels.Supported) throw new NotSupportedException(MacText.T("Este firmware no guarda nombres de escena."));
        var live = await LiveEditing.ConnectCurrentAsync();
        var active = live.Baseline;
        if (active.Index != slot) throw new InvalidOperationException(MacText.T("El preset activo cambió. No se guardó ningún nombre."));
        var stored = await bank.ReadAsync(slot);
        var staged = Mx42PresetTransactions.StageForStore(active, stored);
        if (!BankService.Equivalent(staged ?? active, stored))
            throw new UnsavedEditsException(MacText.T("El preset tiene cambios sin guardar: no se guardan con el nombre."));
        // STORE samples LIVE: selecting the preset applied the physical EXP position and the clock tempo to it (5570107). First the stored values.
        if (staged is not null) await live.ApplyAsync(staged);

        // Then the names, and the STORE right after them: nothing between a 7/9 and the save that keeps it.
        var names = await ReadNamesAsync();
        if (names.Slot != slot || names.Count == 0)
            throw new IOException(MacText.T("El preset no tiene escenas o cambió. No se guardó ningún nombre."));
        SceneLabels.Validate(ids, names.Count);
        if (!names.Ids.SequenceEqual(ids)) await SetNamesAsync(names, ids);
        await bank.SaveActiveAsync(slot);

        var after = await ReadNamesAsync();
        if (after.Slot != slot || !after.Ids.SequenceEqual(ids))
            throw new IOException(MacText.T("Los nombres no se conservaron al guardar el preset. No se repitió nada."));
    }

    static async Task<SceneLabels> ReadNamesAsync()
    {
        await DeviceMidi.OperationGate.WaitAsync();
        try { return await SceneLabels.Read(); }
        finally { DeviceMidi.OperationGate.Release(); }
    }

    static async Task SetNamesAsync(SceneLabels names, byte[] ids)
    {
        await DeviceMidi.OperationGate.WaitAsync();
        try { _ = await names.Set(ids); }
        finally { DeviceMidi.OperationGate.Release(); }
    }
}
