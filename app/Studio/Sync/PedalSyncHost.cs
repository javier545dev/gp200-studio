// odd/tasks/roadmap-songs-live.md S9 / T12: the production <see cref="ISyncHost"/>. It adds no write path of its own: every kind goes
// through the one the app already uses (presets: the library's IPedalBank -> upstream BankService; NAM: NamLoader -> upstream
// Mx42NamService.Upload; IR: IrService + DeviceMidi.SendIrAsync like the IR area; globals: DeviceSettings.ApplyAsync like Ajustes).
// The window supplies the UI-owned parts (connection, busy flag, the one confirmation, the full backup) as ports, so this class
// is testable without a window. What this build cannot send yet (drum patterns, SnapTone, a preset's scenes) is reported as
// "unsupported" in the snapshot, so those items show as invalid with the reason instead of being sent half-way.
namespace Gp200.Replica;

/// <summary>What the main window lends the sync host.</summary>
internal sealed record PedalSyncPorts(
    Func<bool> Connected, Func<bool> Busy, Func<IPedalBank?> Bank, Func<string, Task<bool>> Confirm, Func<Task<string?>> Backup,
    Action<IReadOnlyCollection<int>> SlotsWritten, Func<Task> AfterWrites);

internal sealed class PedalSyncHost(PedalSyncPorts ports, PedalSyncDevice? device = null) : ISyncHost
{
    readonly PedalSyncDevice device = device ?? PedalSyncDevice.Real;

    public bool Connected => ports.Connected();
    public bool Busy => ports.Busy();

    public Task<bool> ConfirmAsync(string message) => ports.Confirm(message);
    public Task<string?> BackupAsync() => ports.Backup();
    public Task AfterWritesAsync(IReadOnlyList<SyncItem> attempted) => ports.AfterWrites();

    // ---------- reading ----------

    public async Task<PedalSnapshot> ReadSnapshotAsync(IReadOnlyCollection<SyncKind> kinds)
    {
        var unsupported = new Dictionary<SyncKind, string>();
        IReadOnlyList<PedalSlot>? presets = null;
        IReadOnlyList<SyncResourceSlot>? ir = null, nam = null;
        IReadOnlyDictionary<int, int>? globals = null;

        if (kinds.Contains(SyncKind.Drum)) unsupported[SyncKind.Drum] = MacText.T("La app todavía no envía patrones de batería desde la cola; el patrón sigue guardado aquí.");
        if (kinds.Contains(SyncKind.SnapTone)) unsupported[SyncKind.SnapTone] = MacText.T("La app todavía no envía SnapTone desde la cola (primero hay que convertir el audio); el archivo sigue guardado aquí.");

        // Each group is read on its own: a read that fails only holds back the items of that kind (with the reason), so presets,
        // settings and the other inventories still plan and send.
        var unreadable = new Dictionary<SyncKind, string>();
        async Task<T?> Read<T>(SyncKind kind, Func<Task<T>> read) where T : class
        {
            try { return await read(); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                ConnectionLog.Write($"sync snapshot: {kind} read failed", error);
                unreadable[kind] = string.Format(MacText.T("No se pudo leer la GP-200: {0}"), error.Message);
                return null;
            }
        }

        if (kinds.Contains(SyncKind.Preset))
            presets = await Read(SyncKind.Preset, async () => await (ports.Bank() ?? throw new InvalidOperationException(MacText.T("Conecta la GP-200 para sincronizar."))).ReadAllAsync());
        if (kinds.Contains(SyncKind.Ir))
            ir = await Read(SyncKind.Ir, async () => ResourceSlots(IrService.Catalog(await device.ReadIrCatalog()).Select(s => (s.Index, new SyncResourceSlot(s.State != 1, s.Name, s.Checksum))), 20));
        if (kinds.Contains(SyncKind.Nam))
        {
            if (!device.NamSupported()) unsupported[SyncKind.Nam] = MacText.T("Este firmware no sube ni lista NAM (hace falta Custom con NamUpload, NamRecovery y NamNames).");
            else nam = await Read(SyncKind.Nam, async () => (IReadOnlyList<SyncResourceSlot>)[.. (await device.ReadNam()).Select(s => new SyncResourceSlot(s.Occupied, s.Name))]);
        }
        if (kinds.Contains(SyncKind.Setting))
            globals = await Read(SyncKind.Setting, device.ReadGlobals);
        return new PedalSnapshot(presets, ir, null, nam, globals, unsupported,
            ScenesUnsupported: MacText.T("La app todavía no escribe escenas desde la cola. Envía el preset sin escenas o usa el agente (load_song)."),
            Unreadable: unreadable);
    }

    static IReadOnlyList<SyncResourceSlot> ResourceSlots(IEnumerable<(int Index, SyncResourceSlot Slot)> read, int count)
    {
        var slots = Enumerable.Range(0, count).Select(_ => new SyncResourceSlot(false, "")).ToArray();
        foreach (var (index, slot) in read) if (index >= 0 && index < count) slots[index] = slot;
        return slots;
    }

    // ---------- writing ----------

    public async Task WriteAsync(SyncWrite write)
    {
        if (!Connected) throw new InvalidOperationException(MacText.T("Conecta la GP-200 para sincronizar."));
        var item = write.Item;
        switch (item.Kind)
        {
            case SyncKind.Preset: await WritePresetAsync(item, write); break;
            case SyncKind.Nam: await WriteNamAsync(item, write.Payload!); break;
            case SyncKind.Ir: await WriteIrAsync(item, write.Payload!); break;
            case SyncKind.Setting: await WriteSettingAsync(item); break;
            default: throw new NotSupportedException(MacText.T("La app todavía no envía este tipo de cambio desde la cola."));
        }
    }

    /// <summary>The library's own write: BankPedal -> upstream BankService.ReplaceManyAsync (automatic backup, STORE, readback).</summary>
    async Task WritePresetAsync(SyncItem item, SyncWrite write)
    {
        if (write.Scenes is not null) throw new NotSupportedException(MacText.T("La app todavía no escribe escenas desde la cola. Envía el preset sin escenas o usa el agente (load_song)."));
        var bank = ports.Bank() ?? throw new InvalidOperationException(MacText.T("Conecta la GP-200 para sincronizar."));
        ports.SlotsWritten([item.Slot]);   // whatever happens next, what the app remembered about this slot is stale
        await bank.ReplaceManyAsync(item.Slot, [write.Payload!]);
    }

    /// <summary>The NAM area's own check and upload (NamLoader -> upstream A2LiteModel + Mx42NamService.Upload); the file is a temp copy.</summary>
    static async Task WriteNamAsync(SyncItem item, byte[] file)
    {
        NamLoader.Validate(file);
        await WithTempFile(file, ".nam", path => NamLoader.UploadAsync(path, item.Slot - 1, item.Name));
    }

    /// <summary>The IR area's own import: IrService.ReadWav -> DeviceMidi.SendIrAsync under the shared MIDI gate -> catalog confirmation.</summary>
    async Task WriteIrAsync(SyncItem item, byte[] wav)
    {
        int slot = item.Slot - 1;
        await WithTempFile(wav, ".wav", async path =>
        {
            var import = IrService.ReadWav(path, slot, item.Name, useLeftChannelForStereo24: true);
            await device.SendIr(import.Record);
            // The catalog's answer is the result: the IR counts as sent only when that slot now holds it, under that name.
            var confirmed = await device.ConfirmIr(slot, item.Name);
            if (!IrService.ImportConfirmed(confirmed, slot, item.Name))
                throw new IOException(UiText.T("Envío realizado, pero el catálogo aún no confirma la carga. Usa Comprobar carga; no hace falta reenviar el IR."));
        });
    }

    /// <summary>Ajustes' own write: DeviceSettings.ApplyAsync (it reads the state back), then the value is checked.</summary>
    static async Task WriteSettingAsync(SyncItem item)
    {
        int value = item.Value!.Value;
        var after = await DeviceSettings.ApplyAsync(DeviceSettings.SetGlobal(item.Slot, value));
        if (after.Global(item.Slot) != value) throw new IOException(MacText.T("La GP-200 no confirmó el nuevo valor del ajuste."));
    }

    static async Task WithTempFile(byte[] bytes, string extension, Func<string, Task> use)
    {
        string folder = Directory.CreateTempSubdirectory("gp200-sync-").FullName;
        try
        {
            string path = Path.Combine(folder, "item" + extension);
            await File.WriteAllBytesAsync(path, bytes);
            await use(path);
        }
        finally { try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
