// Our own (odd/tasks/usb-fixes.md S5): what a full backup saves next to the 256 .prst files. Nothing is decoded or
// invented: the records are written as the connected firmware answered them, and a part that could not be read is
// listed in the manifest with its reason.
using System.Security.Cryptography;
using System.Text.Json;

namespace Gp200.Replica;

internal static class FullBackup
{
    internal const string IdentityFile = "identidad.json";
    internal const string SettingsFile = "ajustes-globales.json";
    internal const string FootswitchFile = "footswitch.json";
    internal const string ManifestFile = "manifest.json";
    /// <summary>Footswitch templates in the state reply (DeviceSettings.Footswitch reads them).</summary>
    const ushort FootswitchRecord = 0x100e;

    // Readable accents in the files (they are only written to disk, never embedded in HTML).
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    sealed record RecordFile(string Type, string Hex);
    sealed record Part(string File, int Bytes, string Sha256);

    static object Records(IEnumerable<WireRecord> records) =>
        new { records = records.Select(r => new RecordFile($"0x{r.Type:x4}", Convert.ToHexString(r.Value))).ToList() };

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
