using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Gp200.Replica;

/// <summary>The full backup also saves the IR and SnapTone slot inventory the firmware reports (fakes only, no MIDI).</summary>
[Collection("UiLanguage")]
public sealed class BackupInventoryTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Path.Combine(Path.GetTempPath(), "gp200-inventory-" + Guid.NewGuid().ToString("N"));

    public BackupInventoryTests()
    {
        MacText.SetLanguage("es", persist: false);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "000 1A.prst"), [1, 2, 3]);
    }

    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static WireRecord Slot(ushort type, int index, ushort state, uint sum, string name)
    {
        byte[] value = new byte[24];
        BinaryPrimitives.WriteUInt16LittleEndian(value, (ushort)index);
        BinaryPrimitives.WriteUInt16LittleEndian(value.AsSpan(2), state);
        BinaryPrimitives.WriteUInt32LittleEndian(value.AsSpan(4), sum);
        Encoding.ASCII.GetBytes(name).CopyTo(value, 8);
        return new(type, value);
    }

    static IReadOnlyList<WireRecord> Ir() =>
        Enumerable.Range(0, 20).Select(i => i == 2 ? Slot(0x1009, i, 0, 0xDEADBEEF, "Celestion V30") : Slot(0x1009, i, 1, 0, "")).ToList();

    static IReadOnlyList<WireRecord> SnapTone() =>
        Enumerable.Range(0, 10).Select(i => i == 6 ? Slot(0x1012, i, 0, 0, "Plexi Crunch") : Slot(0x1012, i, 1, 0, "")).ToList();

    JsonElement Json(string file) => JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, file))).RootElement;

    const string Note = "El pedal no permite descargar el audio de los IR ni de SnapTone; guarda tus archivos originales. Este inventario sirve para saber qué había en cada ranura.";

    [Fact]
    public async Task The_backup_writes_the_ir_and_snaptone_inventory_and_lists_it_in_the_manifest()
    {
        var parts = new DeviceBackupParts([1, 0], [], null, Ir(), null, SnapTone(), null);
        await FullBackup.WritePartsAsync(folder, parts, new DateTime(2026, 12, 29, 10, 0, 0), beforeFirmware: true);

        var ir = Json(FullBackup.IrInventoryFile);
        Assert.Equal("inventario-ir.json", FullBackup.IrInventoryFile);
        Assert.Equal(Note, ir.GetProperty("note").GetString());
        var irSlots = ir.GetProperty("slots").EnumerateArray().ToList();
        Assert.Equal(20, irSlots.Count);
        Assert.Equal(3, irSlots[2].GetProperty("slot").GetInt32());
        Assert.True(irSlots[2].GetProperty("occupied").GetBoolean());
        Assert.Equal("Celestion V30", irSlots[2].GetProperty("name").GetString());
        Assert.Equal(0xDEADBEEFu, irSlots[2].GetProperty("sum").GetUInt32());
        Assert.False(irSlots[0].GetProperty("occupied").GetBoolean());
        Assert.Equal("", irSlots[0].GetProperty("name").GetString());

        var snap = Json(FullBackup.SnapToneInventoryFile);
        Assert.Equal("inventario-snaptone.json", FullBackup.SnapToneInventoryFile);
        Assert.Equal(Note, snap.GetProperty("note").GetString());
        var snapSlots = snap.GetProperty("slots").EnumerateArray().ToList();
        Assert.Equal(10, snapSlots.Count);
        Assert.Equal(7, snapSlots[6].GetProperty("slot").GetInt32());
        Assert.True(snapSlots[6].GetProperty("occupied").GetBoolean());
        Assert.Equal("Plexi Crunch", snapSlots[6].GetProperty("name").GetString());
        Assert.False(snapSlots[0].GetProperty("occupied").GetBoolean());
        Assert.False(snapSlots[0].TryGetProperty("sum", out _));

        var manifest = Json(FullBackup.ManifestFile);
        var files = manifest.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("File").GetString()).ToList();
        Assert.Contains("inventario-ir.json", files);
        Assert.Contains("inventario-snaptone.json", files);
        Assert.False(manifest.GetProperty("notSaved").TryGetProperty("inventario-ir.json", out _));
        Assert.Equal(1, manifest.GetProperty("presets").GetInt32());
    }

    [Fact]
    public async Task A_failed_or_silent_catalog_read_is_recorded_in_not_saved_and_the_rest_is_kept()
    {
        var parts = new DeviceBackupParts([1, 0], [new(0x1007, [1])], null, null, "Tiempo de espera agotado", [], null);
        await FullBackup.WritePartsAsync(folder, parts, DateTime.Now, beforeFirmware: false);

        Assert.False(File.Exists(Path.Combine(folder, FullBackup.IrInventoryFile)));
        Assert.False(File.Exists(Path.Combine(folder, FullBackup.SnapToneInventoryFile)));
        Assert.True(File.Exists(Path.Combine(folder, FullBackup.SettingsFile)));
        var notSaved = Json(FullBackup.ManifestFile).GetProperty("notSaved");
        Assert.Equal("Tiempo de espera agotado", notSaved.GetProperty("inventario-ir.json").GetString());
        Assert.Equal("El firmware conectado no devolvió el catálogo SnapTone.", notSaved.GetProperty("inventario-snaptone.json").GetString());

        // A read that never ran (old caller, or the whole parts read threw) gives its reason too.
        Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        await FullBackup.WritePartsAsync(folder, new DeviceBackupParts(null, null, "Sin MIDI"), DateTime.Now, beforeFirmware: false);
        var silent = Json(FullBackup.ManifestFile).GetProperty("notSaved");
        Assert.Equal("Sin MIDI", silent.GetProperty("inventario-ir.json").GetString());
        Assert.Equal("Sin MIDI", silent.GetProperty("inventario-snaptone.json").GetString());
    }

    [Fact]
    public async Task A_malformed_catalog_reply_is_not_saved_with_the_parser_reason()
    {
        var bad = new List<WireRecord> { new(0x1009, [1, 2, 3]) };
        await FullBackup.WritePartsAsync(folder, new DeviceBackupParts(null, [], null, bad, null, SnapTone(), null), DateTime.Now, beforeFirmware: false);
        Assert.False(File.Exists(Path.Combine(folder, FullBackup.IrInventoryFile)));
        Assert.True(File.Exists(Path.Combine(folder, FullBackup.SnapToneInventoryFile)));
        Assert.Equal("Registro de catálogo IR de longitud desconocida.", Json(FullBackup.ManifestFile).GetProperty("notSaved").GetProperty("inventario-ir.json").GetString());
    }

    [Fact]
    public async Task The_inventory_note_is_english_when_the_editor_is_in_english()
    {
        MacText.SetLanguage("en", persist: false);
        await FullBackup.WritePartsAsync(folder, new DeviceBackupParts(null, [], null, Ir(), null, SnapTone(), null), DateTime.Now, beforeFirmware: false);
        string note = Json(FullBackup.IrInventoryFile).GetProperty("note").GetString()!;
        Assert.NotEqual(Note, note);
        Assert.StartsWith("The pedal cannot download", note);
    }

    // ---------- optional helper: match .wav files to slots by the upload sum ----------

    static void Wav(string path, byte[] pcm24)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + pcm24.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((ushort)1); w.Write((ushort)1); w.Write(44100); w.Write(44100 * 3); w.Write((ushort)3); w.Write((ushort)24);
        w.Write("data"u8); w.Write(pcm24.Length); w.Write(pcm24);
    }

    [Fact]
    public void Wav_files_are_matched_to_slots_by_the_same_sum_the_upload_computes()
    {
        string wavs = Path.Combine(folder, "wavs");
        Directory.CreateDirectory(wavs);
        byte[] pcm = [0x10, 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0x00, 0x00, 0x80, 0x01, 0x02, 0x03]; // even size: no RIFF pad byte
        Wav(Path.Combine(wavs, "v30.wav"), pcm);
        Wav(Path.Combine(wavs, "other.wav"), [0x01, 0x00, 0x00, 0x02, 0x00, 0x00]);
        File.WriteAllText(Path.Combine(wavs, "broken.wav"), "nope");
        uint expected = BinaryPrimitives.ReadUInt32LittleEndian(IrService.FromPcm24(pcm, 0, "x").Value.AsSpan(4));
        var slots = new List<IrSlot> { new(0, 1, 0, ""), new(4, 0, expected, "V30") };

        var matches = IrInventory.MatchWavs(wavs, slots);

        Assert.Equal(["broken.wav", "other.wav", "v30.wav"], matches.Select(m => Path.GetFileName(m.File)).ToArray());
        var v30 = matches.Single(m => m.File.EndsWith("v30.wav"));
        Assert.Equal(expected, v30.Sum);
        Assert.Equal([5], v30.Slots);
        var other = matches.Single(m => m.File.EndsWith("other.wav"));
        Assert.Null(other.Error);
        Assert.Empty(other.Slots);
        var broken = matches.Single(m => m.File.EndsWith("broken.wav"));
        Assert.Null(broken.Sum);
        Assert.NotNull(broken.Error);
    }
}
