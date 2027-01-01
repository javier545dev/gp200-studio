// Our own (odd/tasks/roadmap-songs-live.md T15, S11): what the song writer needs from the pedal (ISongDevice) and from the window (ISongWriterHost).
// The production device adds NO protocol code: the preset goes through BankPedal -> upstream BankService (automatic backup, STORE, its own readback),
// the Scene bank through upstream Mx42PresetTransactions (export / import), the 0.8.5 names through SceneNamePersistence, the drums through
// upstream DeviceSettings, exactly as the gateway's UsbPedalSession does. Tests replace both seams with fakes: nothing here opens MIDI by itself.
namespace Gp200.Replica;

/// <summary>The pedal as the song writer uses it. Every call is one of the app's existing primitives.</summary>
internal interface ISongDevice
{
    /// <summary>The firmware this connection detected (flags, Scene count, Scene names).</summary>
    DetectedFirmware Detected { get; }
    /// <summary>The catalog this process runs (Stock or Custom MX42).</summary>
    Catalog Catalog { get; }
    /// <summary>Why the pedal cannot be written with this catalog (Custom catalog on a pedal that does not answer as Custom, or the reverse), else null.</summary>
    string? WriteRefusal { get; }
    /// <summary>The Scene bank can be read and imported: the MX42 catalog with SceneSnapshot, SceneRestore and PresetAdmission.</summary>
    bool ScenesAvailable { get; }

    Task<bool> IsEmptyAsync(int slot);
    Task<byte[]> ReadPresetAsync(int slot);
    /// <summary>Phase 1: a plain preset write (upstream BankService.ReplaceManyAsync: automatic backup, STORE and its own readback).</summary>
    Task WritePresetAsync(int slot, byte[] preset);
    /// <summary>The Scene bank the pedal reports for the slot now (upstream export).</summary>
    Task<Mx42PresetBundle> ReadBankAsync(int slot);
    /// <summary>Phase 2: the preset and its bank together (upstream import: STORE, persisted bank verified after the reload).</summary>
    Task WriteBankAsync(int slot, Mx42PresetBundle bank);
    /// <summary>Throws <see cref="SceneNamePersistence.UnsavedEditsException"/> (nothing sent) when the names' persisting step would be refused.</summary>
    Task RequireNamesPersistableAsync(int slot);
    /// <summary>Custom 0.8.5: the import leaves the names in RAM; this stores the preset with them.</summary>
    Task PersistNamesAsync(int slot, byte[] ids);
    Task<SongDrumsState> ReadDrumsAsync();
    /// <summary>The pattern, then the tempo, each read back by the settings service; returns the state the pedal reports afterwards.</summary>
    Task<SongDrumsState> SetDrumsAsync(SongDrumsState wanted);
}

/// <summary>What the main window lends the song writer (the seam of <see cref="SongWriter"/>, like <c>ISyncHost</c> for the sync run).</summary>
internal interface ISongWriterHost
{
    bool Connected { get; }
    /// <summary>A live edit or another pedal operation is running: pedal writes must wait.</summary>
    bool Busy { get; }
    ISongDevice Device { get; }
    /// <summary>The run owns the pedal from here (the window stops its polls and live edits) until <see cref="End"/>.</summary>
    void Begin();
    void End();
    /// <summary>The one confirmation of a run. False = declined.</summary>
    Task<bool> ConfirmAsync(string message);
    /// <summary>A full backup of the pedal through the existing full-backup path (the folder), or null when none could be made. May throw.</summary>
    Task<string?> BackupAsync();
    /// <summary>What the run tells while it goes ("2 de 12: 01-C «75 Robbers»").</summary>
    void Progress(string message);
    /// <summary>Called before the first send: what the app remembered about these slots (scene counts, fingerprints) is stale from now on.</summary>
    void SlotsWritten(IReadOnlyCollection<int> slots);
    /// <summary>Called once after the run (also when it stopped half way) so the window rereads what it shows.</summary>
    Task AfterWritesAsync();
}

/// <summary>
/// The readback comparison of a written preset: the editor's own functional comparison over every record, ignoring only what the pedal sets by itself
/// (slot index in the header and chain records, CTRL padding to eight) and, on Custom, the CHAIN words 13/14 the native STORE adds to a preset that had
/// none. The same rule as the gateway's <c>PresetValidator.SameContent</c> (which the Studio cannot reference).
/// </summary>
internal static class SongReadback
{
    internal static bool SameContent(PresetDocument expected, PresetDocument actual, Catalog catalog)
    {
        try
        {
            var left = Comparable(expected);
            var right = Comparable(actual);
            if (catalog.IsMx42 && SavedChain(left) is null && SavedChain(right) is { } normalized) normalized.Write(left);
            return catalog.IsMx42 ? PresetComparison.EquivalentFunctional(left, right, catalog) : PresetComparison.Equivalent(left, right);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException) { return false; }
    }

    static Mx42ChainConfig? SavedChain(PresetDocument document)
    {
        try { return Mx42ChainConfig.Read(document); }
        catch (InvalidDataException) { return null; }
    }

    static PresetDocument Comparable(PresetDocument document)
    {
        var records = document.SnapshotRecords().Where(r => r.Type is not (0 or 1)).Select(r => new WireRecord(r.Type, (byte[])r.Value.Clone())).ToList();
        foreach (var record in records.Where(r => r.Type is 2 or 8 && r.Value.Length >= 2)) record.Value[0] = record.Value[1] = 0;
        for (int index = records.Count(r => r.Type == 15); index < 8; index++)
        {
            byte[] blank = new byte[8];
            blank[0] = (byte)index;
            records.Add(new WireRecord(15, blank));
        }
        return PresetDocument.FromSnapshot([new WireRecord(0, new byte[4]), .. records], 0x200);
    }
}

/// <summary>Production <see cref="ISongDevice"/>: the app's own primitives, one call each. Used only while the window is connected.</summary>
internal sealed class UsbSongDevice(DetectedFirmware detected) : ISongDevice
{
    readonly BankPedal bank = new();

    public DetectedFirmware Detected => detected;
    public Catalog Catalog => CatalogRuntime.Current;

    public string? WriteRefusal =>
        Catalog.IsMx42 && !detected.IsCustom ? MacText.T("La pedalera no responde como Custom y la app usa el catálogo Custom (MX42): la escritura no funcionaría con este firmware. Usa «Pasar a Stock y reiniciar». No se escribió nada.")
        : !Catalog.IsMx42 && detected.IsCustom ? MacText.T("La pedalera responde como Custom pero la app usa el catálogo Stock: reinicia la app con el perfil Custom antes de escribir. No se escribió nada.")
        : null;

    public bool ScenesAvailable =>
        Catalog.IsMx42 && detected.Has(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission);

    public Task<bool> IsEmptyAsync(int slot) => bank.IsEmptyAsync(slot);
    public Task<byte[]> ReadPresetAsync(int slot) => bank.ReadAsync(slot);
    public Task WritePresetAsync(int slot, byte[] preset) => bank.ReplaceManyAsync(slot, [preset]);
    public Task<Mx42PresetBundle> ReadBankAsync(int slot) => new Mx42PresetTransactions("studio-songs-read").ExportAsync(slot);
    public Task WriteBankAsync(int slot, Mx42PresetBundle bundle) => new Mx42PresetTransactions("studio-songs-write").ImportAsync(slot, bundle);
    public Task RequireNamesPersistableAsync(int slot) => SceneNamePersistence.RequirePersistableAsync(slot);
    public Task PersistNamesAsync(int slot, byte[] ids) => SceneNamePersistence.PersistAsync(slot, ids, selectSlot: true);

    public async Task<SongDrumsState> ReadDrumsAsync() => Drums(await DeviceSettings.ReadAsync());

    public async Task<SongDrumsState> SetDrumsAsync(SongDrumsState wanted)
    {
        await DeviceSettings.ApplyAsync(DeviceSettings.SetDrum(0, wanted.Pattern - 1));
        return Drums(await DeviceSettings.ApplyAsync(DeviceSettings.SetDrum(2, wanted.Bpm)));
    }

    static SongDrumsState Drums(DeviceSettings settings) => new(settings.Drum(0) + 1, settings.Drum(2));
}
