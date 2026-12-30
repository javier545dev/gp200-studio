// Our own (odd/tasks/usb-fixes.md S5): what a full backup saves next to the 256 .prst files. Nothing is decoded or
// invented: the records are written as the connected firmware answered them, and a part that could not be read is
// listed in the manifest with its reason. The IR and SnapTone inventory (slot, occupied, name, IR sum) is saved too:
// the pedal cannot send the audio back, so it records what was in each slot, not the sound.
using System.Security.Cryptography;
using System.Text.Json;

namespace Gp200.Replica;

internal static class FullBackup
{
    internal const string IdentityFile = "identidad.json";
    internal const string SettingsFile = "ajustes-globales.json";
    internal const string FootswitchFile = "footswitch.json";
    internal const string ManifestFile = "manifest.json";
    internal const string IrInventoryFile = "inventario-ir.json";
    internal const string SnapToneInventoryFile = "inventario-snaptone.json";
    internal const string InventoryNote = "El pedal no permite descargar el audio de los IR ni de SnapTone; guarda tus archivos originales. Este inventario sirve para saber qué había en cada ranura.";
    const int IrSlotCount = 20, SnapToneSlotCount = 10;
    /// <summary>Footswitch templates in the state reply (DeviceSettings.Footswitch reads them).</summary>
    const ushort FootswitchRecord = 0x100e;

    // Readable accents in the files (they are only written to disk, never embedded in HTML).
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    sealed record RecordFile(string Type, string Hex);
    sealed record Part(string File, int Bytes, string Sha256);

    static object Records(IEnumerable<WireRecord> records) =>
        new { records = records.Select(r => new RecordFile($"0x{r.Type:x4}", Convert.ToHexString(r.Value))).ToList() };

    /// <summary>File name of one preset in a full backup ("000 01-A.prst").</summary>
    internal static string PresetFile(int slot) => $"{slot:000} {BankService.Position(slot)}.prst";

    /// <summary>
    /// The whole full backup into an existing <paramref name="folder"/>: the 256 presets, then the parts the connected
    /// firmware answers and the manifest (usb-fixes S5). Shared by the library panel and the agent gateway.
    /// </summary>
    internal static async Task WriteAllAsync(string folder, IPedalBank pedal, Func<Task<DeviceBackupParts>> readParts, DateTime made, bool beforeFirmware)
    {
        for (int slot = 0; slot < 256; slot++)
            await File.WriteAllBytesAsync(Path.Combine(folder, PresetFile(slot)), await pedal.ReadAsync(slot));
        DeviceBackupParts parts;
        try { parts = await readParts(); }
        catch (Exception error) when (error is not OutOfMemoryException) { parts = new(null, null, error.Message); }
        await WritePartsAsync(folder, parts, made, beforeFirmware);
    }

    internal static async Task WritePartsAsync(string folder, DeviceBackupParts parts, DateTime made, bool beforeFirmware)
    {
        var saved = new List<Part>();
        var missing = new Dictionary<string, string>();

        async Task Write(string file, object content)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(content, Indented);
            await File.WriteAllBytesAsync(Path.Combine(folder, file), bytes);
            saved.Add(new Part(file, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes))));
        }

        if (parts.Identity is { } identity) await Write(IdentityFile, new { type = "0x2001", hex = Convert.ToHexString(identity) });
        else missing[IdentityFile] = "La identidad no se leyó en esta conexión.";

        if (parts.Settings is { } records)
        {
            await Write(SettingsFile, Records(records.Where(r => r.Type != FootswitchRecord)));
            var footswitch = records.Where(r => r.Type == FootswitchRecord).ToList();
            if (footswitch.Count > 0) await Write(FootswitchFile, Records(footswitch));
            else missing[FootswitchFile] = "El firmware conectado no devolvió plantillas de footswitch.";
        }
        else
        {
            string reason = parts.SettingsError ?? "Sin respuesta de la pedalera.";
            missing[SettingsFile] = reason;
            missing[FootswitchFile] = reason;
        }

        // IR and SnapTone: the pedal only reports slot, state, name (and the IR sum); the audio cannot be downloaded.
        string Unread(string? error) => error ?? parts.SettingsError ?? "Sin respuesta de la pedalera.";
        async Task Inventory<TSlot>(string file, IReadOnlyList<WireRecord>? records, string? error, string emptyReason,
            Func<IEnumerable<WireRecord>, IReadOnlyList<TSlot>> parse, Func<TSlot, int> index, int count, Func<int, TSlot?, object> row) where TSlot : class
        {
            if (records is null) { missing[file] = Unread(error); return; }
            if (records.Count == 0) { missing[file] = emptyReason; return; }
            IReadOnlyList<TSlot> slots;
            try { slots = parse(records); }
            catch (Exception bad) when (bad is InvalidDataException or ArgumentException) { missing[file] = bad.Message; return; }
            var byIndex = slots.ToDictionary(index);
            await Write(file, new { note = MacText.T(InventoryNote), slots = Enumerable.Range(0, count).Select(i => row(i, byIndex.GetValueOrDefault(i))).ToList() });
        }

        await Inventory<IrSlot>(IrInventoryFile, parts.IrCatalog, parts.IrError, "El firmware conectado no devolvió el catálogo IR.", IrService.Catalog, s => s.Index, IrSlotCount,
            (i, s) => s is null
                ? (object)new { slot = i + 1, reported = false }
                : new { slot = i + 1, reported = true, occupied = IrInventory.Occupied(s), state = (int)s.State, name = s.Name, sum = s.Checksum, sumHex = $"0x{s.Checksum:x8}" });
        await Inventory<SnapToneSlot>(SnapToneInventoryFile, parts.SnapToneCatalog, parts.SnapToneError, "El firmware conectado no devolvió el catálogo SnapTone.", SnapToneSlots.Catalog, s => s.Index, SnapToneSlotCount,
            (i, s) => s is null
                ? (object)new { slot = i + 1, reported = false }
                : new { slot = i + 1, reported = true, occupied = s.State == 0, state = (int)s.State, name = s.Name });

        var presets = Directory.GetFiles(folder, "*.prst").Order().Select(path => new Part(Path.GetFileName(path), (int)new FileInfo(path).Length, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))).ToList();
        var manifest = new
        {
            created = made.ToString("yyyy-MM-dd HH:mm:ss"),
            kind = beforeFirmware ? LibraryPanel.BeforeFirmwareFolder : "completo",
            presets = presets.Count,
            files = saved,
            notSaved = missing,
            presetFiles = presets,
        };
        await File.WriteAllBytesAsync(Path.Combine(folder, ManifestFile), JsonSerializer.SerializeToUtf8Bytes(manifest, Indented));
    }
}
