// Our own (odd/tasks/firmware-0.8.5.md T2, S3): the Scene names Custom 0.8.5 stores on the pedal. The firmware keeps one of 32
// words per Scene of the active bank (0 = no name, the Scene letter alone; 1-31 = the predefined names). Upstream owns the wire
// (SceneLabels: MXE1 7/8 read, 7/9 write, CRC and generation checks) and the .gpscene v2 schema; this file is the UI-free layer the
// scene bar, "En vivo", practice mode and the gateway share. Nothing here opens MIDI except UsbSceneNamesDevice.

namespace Gp200.Replica;

/// <summary>The firmware's Scene names and how text maps onto them.</summary>
internal static class SceneNameCatalog
{
    /// <summary>What the gateway accepts for "no name": the Scene letter alone.</summary>
    internal const string Letter = "letter";

    /// <summary>Every word the firmware knows, indexed by its wire ID: "Default" (0, the letter alone) then the 31 names.</summary>
    internal static IReadOnlyList<string> Ids => SceneLabels.Words;

    /// <summary>The 31 predefined names, in firmware order.</summary>
    internal static IReadOnlyList<string> Names => [.. SceneLabels.Words.Skip(1)];

    /// <summary>The name of wire ID <paramref name="id"/>; null for 0 (letter only) and for anything outside the list.</summary>
    internal static string? NameOf(byte id) => id > 0 && id < SceneLabels.Words.Length ? SceneLabels.Words[id] : null;

    /// <summary>One of the 31 names (exact, case-insensitive, outer spaces ignored) or "letter" (ID 0).</summary>
    internal static bool TryParse(string? text, out byte id)
    {
        id = 0;
        string trimmed = (text ?? "").Trim();
        if (trimmed.Equals(Letter, StringComparison.OrdinalIgnoreCase)) return true;
        for (int i = 1; i < SceneLabels.Words.Length; i++)
        {
            if (!SceneLabels.Words[i].Equals(trimmed, StringComparison.OrdinalIgnoreCase)) continue;
            id = (byte)i;
            return true;
        }
        return false;
    }

    /// <summary>
    /// The name a song spec scene label maps to: its short name ("Chorus" of "Chorus: MOD on.", the same text the scene bar shows) must
    /// be one of the 31 names exactly, ignoring case. Anything else (a free phrase, a name the firmware lacks) maps to nothing: the
    /// scene keeps its letter.
    /// </summary>
    internal static byte? ForSpecLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        string shortName = SceneToolbar.ShortName(label);
        return !shortName.Equals(Letter, StringComparison.OrdinalIgnoreCase) && TryParse(shortName, out byte id) && id > 0 ? id : null;
    }
}

/// <summary>
/// The names of the active preset's Scene bank as the pedal reports them: <paramref name="Count"/> Scenes (0 = no bank, 4 or 8) and one ID per
/// Scene. <paramref name="Source"/> is upstream's own record (its revision and generation guard the write); tests leave it null.
/// </summary>
internal sealed record PedalSceneNames(int Slot, int Count, byte[] Ids, SceneLabels? Source = null)
{
    /// <summary>The name of Scene <paramref name="scene"/> (0 = A), or null when it only has its letter or is not in the bank.</summary>
    internal string? NameOf(int scene) => scene >= 0 && scene < Count && scene < Ids.Length ? SceneNameCatalog.NameOf(Ids[scene]) : null;

    /// <summary>One entry per Scene A-H (null = letter only); a four-Scene bank leaves E-H null.</summary>
    internal IReadOnlyList<string?> Names => [.. Enumerable.Range(0, 8).Select(NameOf)];
}

/// <summary>The device calls the rename flow needs; tests replace it with a fake (no MIDI).</summary>
internal interface ISceneNamesDevice
{
    /// <summary>The active bank's names; null when the firmware does not store Scene names.</summary>
    Task<PedalSceneNames?> ReadAsync();
    /// <summary>Writes Scene <paramref name="scene"/>'s name through the upstream path (revision-checked, verified by a fresh read) and returns the verified names.</summary>
    Task<PedalSceneNames> SetAsync(PedalSceneNames source, int scene, byte id);
    /// <summary>
    /// The step after <see cref="SetAsync"/> (7/9 is volatile: the name lives in the pedal's RAM and a reload of the preset loses it): stores the
    /// active preset <paramref name="slot"/> with <paramref name="ids"/> so they survive. False = nothing was stored because the preset has
    /// unsaved edits the rename must not save with it; the name then stays in RAM until the user saves.
    /// </summary>
    Task<bool> PersistAsync(int slot, byte[] ids);
}

/// <summary>Production: upstream SceneLabels over the live session, under the app's operation gate.</summary>
internal sealed class UsbSceneNamesDevice : ISceneNamesDevice
{
    public async Task<PedalSceneNames?> ReadAsync()
    {
        if (!SceneLabels.Supported) return null;
        await DeviceMidi.OperationGate.WaitAsync();
        try { return Wrap(await SceneLabels.Read()); }
        finally { DeviceMidi.OperationGate.Release(); }
    }

    public async Task<PedalSceneNames> SetAsync(PedalSceneNames source, int scene, byte id)
    {
        var labels = source.Source ?? throw new InvalidOperationException(MacText.T("Los nombres de escena no se leyeron de la GP-200."));
        var ids = (byte[])source.Ids.Clone();
        ids[scene] = id;
        await DeviceMidi.OperationGate.WaitAsync();
        try { return Wrap(await labels.Set(ids)); }
        finally { DeviceMidi.OperationGate.Release(); }
    }

    public async Task<bool> PersistAsync(int slot, byte[] ids)
    {
        try
        {
            await SceneNamePersistence.PersistAsync(slot, ids, selectSlot: false);
            return true;
        }
        catch (SceneNamePersistence.UnsavedEditsException) { return false; } // the name stays in RAM; the screen says so
    }

    internal static PedalSceneNames Wrap(SceneLabels labels) => new(labels.Slot, labels.Count, labels.Ids, labels);
}

internal enum SceneRenameOutcome { Written, Declined, Unchanged }

/// <param name="PersistFailure">7/9 succeeded and was verified but the persisting step failed (not for unsaved edits, which is a plain <c>Persisted = false</c>): the name is in the pedal's RAM only.</param>
internal sealed record SceneRenameResult(SceneRenameOutcome Outcome, PedalSceneNames? Names, bool Persisted = false, Exception? PersistFailure = null);

/// <summary>
/// "Nombre de escena…" without the window: read the names fresh (the revision upstream checks must be current), refuse a missing bank, another
/// preset or a Scene the bank does not have, ask once, write once through the device and return what it verified. A failed write is never retried.
/// </summary>
internal static class SceneRename
{
    internal static async Task<SceneRenameResult> RunAsync(ISceneNamesDevice device, int expectedSlot, int scene, byte id, Func<string, Task<bool>> confirm)
    {
        if (id >= SceneNameCatalog.Ids.Count) throw new ArgumentOutOfRangeException(nameof(id));
        if (scene is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(scene));
        var fresh = await device.ReadAsync() ?? throw new NotSupportedException(MacText.T("Este firmware no guarda nombres de escena."));
        if (fresh.Count == 0) throw new InvalidOperationException(MacText.T("El preset no tiene escenas: captura una escena antes de ponerle nombre. No se envió ningún nombre."));
        if (fresh.Slot != expectedSlot) throw new InvalidOperationException(MacText.T("El preset activo cambió. No se envió ningún nombre."));
        if (scene >= fresh.Count)
            throw new InvalidOperationException(string.Format(MacText.T("El preset tiene {0} escenas: A … {1}. No se envió ningún nombre."), fresh.Count, (char)('A' + fresh.Count - 1)));
        if (fresh.Ids[scene] == id) return new(SceneRenameOutcome.Unchanged, fresh);

        char letter = (char)('A' + scene);
        string question = SceneNameCatalog.NameOf(id) is { } name
            ? string.Format(MacText.T("¿Poner el nombre «{0}» a la escena {1}? Se escribe en la GP-200 y se guarda en el preset; si el preset tiene cambios sin guardar, el nombre queda en la memoria hasta que lo guardes."), name, letter)
            : string.Format(MacText.T("¿Dejar la escena {0} solo con la letra, sin nombre? Se escribe en la GP-200 y se guarda en el preset; si el preset tiene cambios sin guardar, el cambio queda en la memoria hasta que lo guardes."), letter);
        if (!await confirm(question)) return new(SceneRenameOutcome.Declined, fresh);
        var written = await device.SetAsync(fresh, scene, id);
        // 7/9 is volatile (L11/L12): the name is only in the pedal's RAM until the preset is stored with it, and a reload loses it.
        // Once, never retried. A failed step (R4-002) does not discard the write: the verified name is in RAM, so it is returned with the
        // failure and the window shows it as unsaved with the reason.
        try
        {
            bool persisted = await device.PersistAsync(expectedSlot, written.Ids);
            return new(SceneRenameOutcome.Written, written, persisted);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new(SceneRenameOutcome.Written, written, Persisted: false, PersistFailure: error);
        }
    }
}
