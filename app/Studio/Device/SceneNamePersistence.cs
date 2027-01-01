using System.Runtime.ExceptionServices;

namespace Gp200.Replica;

/// <summary>
/// The persisting step of a Scene name (Custom 0.8.5, odd/tasks/firmware-0.8.5.md T4, L11/L12). Upstream 7/9 is volatile
/// (<c>Transport/DeviceOperationKind.cs:32</c>; <c>UI/SceneLabelSettings.cs</c>: "Name edits apply in RAM", <c>docs/LIMITATIONS.md</c>): a name set by
/// 7/9 lives in the pedal's RAM and is lost the next time the preset is loaded, unless the preset is STOREd with it.
/// <c>Mx42PresetTransactions.Write</c> (<c>Services/Mx42PresetTransactions.cs:191-206</c>) sets the names and then live-applies the EXP/tempo
/// staging before its STORE, and verifies them with a reload: on the real pedal the .gpscene v2 import of write_scene 01-A A "Dry" passed its
/// own check and the next transactional read returned every Scene as "letter". L12 blamed a volatile 7/9; research/scene-names-0.8.5.md shows the
/// pedal kept the names and the local <c>WithStoredBase</c> patch dropped them from the export (fixed there). This step stays as the documented
/// persisting order and its check now reloads the preset (select another slot and back) before the 7/8 read. The app's own Save flow is the other order: name (7/9), then STORE at once (<c>Services/BankService.cs:181-216, StoreActive</c>).
/// This is that order: stage the stored EXP/tempo first (STORE samples LIVE, 5570107), then the names, then the STORE with nothing in between.
/// </summary>
internal static class SceneNamePersistence
{
    /// <summary>The preset has edits that a STORE would save with the name (or that leaving it would drop): nothing was sent.</summary>
    internal sealed class UnsavedEditsException(string message) : InvalidOperationException(message);

    /// <summary>
    /// The pedal was moved to another preset for the step and could not be taken back (review R4-001): the message says which preset is now active
    /// so the user returns by hand. <see cref="Exception.InnerException"/> is the failure that is the primary cause (the STORE error when the
    /// STORE failed too, otherwise the select-back error).
    /// </summary>
    internal sealed class LeftOnAnotherPresetException(string message, Exception cause) : IOException(message, cause);

    /// <summary>
    /// Stores preset <paramref name="slot"/> with the Scene names <paramref name="ids"/> so a reload returns them. When another preset is
    /// active it is selected for the step and the original one selected again afterwards (refused when that one has unsaved edits: selecting
    /// away would drop them). Throws <see cref="UnsavedEditsException"/> before anything is sent when the preset (or the one to return to)
    /// has unsaved edits; any other failure is final, the STORE is never repeated.
    /// </summary>
    internal static Task PersistAsync(int slot, byte[] ids, bool selectSlot) => PersistAsync(new UsbScenePersistenceDevice(), slot, ids, selectSlot);

    /// <summary>The same step over <paramref name="device"/> (tests replace it: nothing opens MIDI).</summary>
    internal static async Task PersistAsync(IScenePersistenceDevice device, int slot, byte[] ids, bool selectSlot)
    {
        var original = await device.ActiveAsync();
        bool moved = original.Index != slot;
        PresetInfo? selected = null;
        if (moved)
        {
            if (!selectSlot) throw new InvalidOperationException(MacText.T("El preset activo cambió. No se guardó ningún nombre."));
            var stored = await device.ReadAsync(original.Index);
            if (HasUnsavedEdits(device, original, stored))
                throw new UnsavedEditsException(string.Format(MacText.T("El preset activo ({0}) tiene cambios sin guardar y se perderían al ir a otra posición. No se guardó el nombre."), BankService.Position(original.Index)));
            // R1-001: the check above took two reads; look again right before the select so an edit or a footswitch press in between is refused
            // with nothing sent (selecting away drops the edits).
            var again = await device.ActiveAsync();
            if (again.Index != original.Index)
                throw new InvalidOperationException(MacText.T("El preset activo cambió. No se guardó ningún nombre."));
            if (HasUnsavedEdits(device, again, stored))
                throw new UnsavedEditsException(string.Format(MacText.T("El preset activo ({0}) tiene cambios sin guardar y se perderían al ir a otra posición. No se guardó el nombre."), BankService.Position(original.Index)));
            selected = await device.SelectAsync(slot);
        }
        Exception? failure = null;
        try { await StoreActiveAsync(device, slot, ids); }
        catch (Exception error) { failure = error; }
        Exception? backFailure = null;
        if (moved)
        {
            try { await device.SelectAsync(original.Index); }
            catch (Exception back) { backFailure = back; }
        }
        if (backFailure is null)
        {
            if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
            return;
        }
        // Moved for the step and could not return (R4-001): the first failure stays the cause, the message says where the pedal is.
        var cause = failure ?? backFailure;
        string now = $"{BankService.Position(slot)} «{selected?.Name ?? ""}»";
        throw new LeftOnAnotherPresetException(
            cause.Message.TrimEnd() + " " + string.Format(MacText.T("La pedalera quedó en {0}: vuelve a tu preset a mano."), now), cause);
    }

    /// <summary>
    /// The check <see cref="PersistAsync"/> makes before sending anything, done before a bank import so a write that will need the persisting
    /// step is refused while nothing has been written (review R4-001): the active preset must have no unsaved edits, whether the step selects
    /// another slot (they would be dropped) or stores the active one (they would be stored with the names).
    /// </summary>
    internal static Task RequirePersistableAsync(int slot) => RequirePersistableAsync(new UsbScenePersistenceDevice(), slot);

    internal static async Task RequirePersistableAsync(IScenePersistenceDevice device, int slot)
    {
        var active = await device.ActiveAsync();
        if (!HasUnsavedEdits(device, active, await device.ReadAsync(active.Index))) return;
        throw new UnsavedEditsException(active.Index == slot
            ? MacText.T("El preset tiene cambios sin guardar: no se guardan con el nombre.")
            : string.Format(MacText.T("El preset activo ({0}) tiene cambios sin guardar y se perderían al ir a otra posición. No se guardó el nombre."), BankService.Position(active.Index)));
    }

    /// <summary>The live preset differs from the stored one in more than what the pedal's EXP position and clock tempo change on their own.</summary>
    internal static bool HasUnsavedEdits(PresetDocument live, PresetDocument stored) => HasUnsavedEdits(new UsbScenePersistenceDevice(), PresetInfo.Of(live), PresetInfo.Of(stored));

    static bool HasUnsavedEdits(IScenePersistenceDevice device, PresetInfo live, PresetInfo stored) =>
        !device.Equivalent(device.StageForStore(live.Document, stored.Document) ?? live.Document, stored.Document);

    static async Task StoreActiveAsync(IScenePersistenceDevice device, int slot, byte[] ids)
    {
        if (!device.NamesSupported) throw new NotSupportedException(MacText.T("Este firmware no guarda nombres de escena."));
        var active = await device.LiveBaselineAsync();
        if (active.Index != slot) throw new InvalidOperationException(MacText.T("El preset activo cambió. No se guardó ningún nombre."));
        var stored = await device.ReadAsync(slot);
        var staged = device.StageForStore(active.Document, stored.Document);
        if (!device.Equivalent(staged ?? active.Document, stored.Document))
            throw new UnsavedEditsException(MacText.T("El preset tiene cambios sin guardar: no se guardan con el nombre."));
        // STORE samples LIVE: selecting the preset applied the physical EXP position and the clock tempo to it (5570107). First the stored values.
        if (staged is not null) await device.ApplyLiveAsync(staged);

        // Then the names, and the STORE right after them: nothing between a 7/9 and the save that keeps it.
        var names = await device.ReadNamesAsync();
        if (names.Slot != slot || names.Count == 0)
            throw new IOException(MacText.T("El preset no tiene escenas o cambió. No se guardó ningún nombre."));
        SceneLabels.Validate(ids, names.Count);
        if (!names.Ids.SequenceEqual(ids)) await device.SetNamesAsync(names, ids);
        await device.SaveActiveAsync(slot);

        // Verify what the pedal keeps, not what its RAM still holds (research/scene-names-0.8.5.md §3-4, upstream Mx42PresetTransactions.Write
        // reloads before its 7/8 check): select another preset and come back, then read the names again. Nothing is sent twice.
        await device.SelectAsync(slot == 0 ? 1 : 0);
        await device.SelectAsync(slot);
        var after = await device.ReadNamesAsync();
        if (after.Slot != slot || !after.Ids.SequenceEqual(ids))
            throw new IOException(MacText.T("Los nombres no se conservaron al guardar el preset. No se repitió nada."));
    }
}

/// <summary>A preset as the persisting step reads it: where it is, its name and the document the comparisons use.</summary>
internal sealed record PresetInfo(int Index, string Name, PresetDocument Document)
{
    internal static PresetInfo Of(PresetDocument document) => new(document.Index, document.Name, document);
}

/// <summary>The device calls the persisting step makes; tests replace it with a fake (no MIDI).</summary>
internal interface IScenePersistenceDevice
{
    /// <summary>The firmware stores Scene names (SceneLabels.Supported).</summary>
    bool NamesSupported { get; }
    Task<PresetInfo> ActiveAsync();
    Task<PresetInfo> ReadAsync(int slot);
    /// <summary>Selects <paramref name="slot"/> and returns the preset it now shows.</summary>
    Task<PresetInfo> SelectAsync(int slot);
    /// <summary>The live session's current preset (LIVE, with whatever the pedal applied to it).</summary>
    Task<PresetInfo> LiveBaselineAsync();
    /// <summary>LIVE with the stored EXP-controlled words and tempo; null when nothing differs.</summary>
    PresetDocument? StageForStore(PresetDocument live, PresetDocument stored);
    bool Equivalent(PresetDocument a, PresetDocument b);
    Task ApplyLiveAsync(PresetDocument staged);
    Task<PedalSceneNames> ReadNamesAsync();
    Task SetNamesAsync(PedalSceneNames names, byte[] ids);
    /// <summary>The STORE of the active preset <paramref name="slot"/>.</summary>
    Task SaveActiveAsync(int slot);
}

/// <summary>Production: the bank service, the live session and upstream SceneLabels, under the app's operation gate.</summary>
internal sealed class UsbScenePersistenceDevice : IScenePersistenceDevice
{
    readonly BankService bank = new();
    public bool NamesSupported => SceneLabels.Supported;
    public async Task<PresetInfo> ActiveAsync() => PresetInfo.Of(await bank.ActiveAsync());
    public async Task<PresetInfo> ReadAsync(int slot) => PresetInfo.Of(await bank.ReadAsync(slot));
    public async Task<PresetInfo> SelectAsync(int slot) => PresetInfo.Of(await bank.SelectAsync(slot));
    LiveEditing? live;
    public async Task<PresetInfo> LiveBaselineAsync() => PresetInfo.Of((live = await LiveEditing.ConnectCurrentAsync()).Baseline);
    public PresetDocument? StageForStore(PresetDocument live, PresetDocument stored) => Mx42PresetTransactions.StageForStore(live, stored);
    public bool Equivalent(PresetDocument a, PresetDocument b) => BankService.Equivalent(a, b);
    public async Task ApplyLiveAsync(PresetDocument staged) => await (live ?? await LiveEditing.ConnectCurrentAsync()).ApplyAsync(staged);
    public Task SaveActiveAsync(int slot) => bank.SaveActiveAsync(slot);

    public async Task<PedalSceneNames> ReadNamesAsync()
    {
        await DeviceMidi.OperationGate.WaitAsync();
        try { return UsbSceneNamesDevice.Wrap(await SceneLabels.Read()); }
        finally { DeviceMidi.OperationGate.Release(); }
    }

    public async Task SetNamesAsync(PedalSceneNames names, byte[] ids)
    {
        var labels = names.Source ?? throw new InvalidOperationException(MacText.T("Los nombres de escena no se leyeron de la GP-200."));
        await DeviceMidi.OperationGate.WaitAsync();
        try { _ = await labels.Set(ids); }
        finally { DeviceMidi.OperationGate.Release(); }
    }
}
