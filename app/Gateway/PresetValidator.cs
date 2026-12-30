// Our own (odd/tasks/agent-gateway.md S3): a .prst is checked before anything is asked or sent: size, checksum, that it
// decodes as a complete preset, and that every model exists in the catalog of the detected firmware.
namespace Gp200.Replica.Gateway;

internal static class PresetValidator
{
    internal const int MinBytes = 44, MaxBytes = 64 * 1024;
    const string NothingSent = " No se escribió nada.";

    /// <summary>Size, checksum and decoding (no pedal needed). Throws <see cref="GatewayRefusal"/> with the reason.</summary>
    internal static PresetDocument Decode(byte[] bytes)
    {
        if (bytes.Length is < MinBytes or > MaxBytes)
            throw new GatewayRefusal($"Tamaño no válido para un .prst: {bytes.Length} bytes (de {MinBytes} a {MaxBytes})." + NothingSent);
        PresetDocument document;
        try
        {
            document = new PresetDocument(bytes);
            _ = document.Name;
            for (int module = 0; module < PresetDocument.Modules.Length; module++) _ = document.GetEffect(module);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            throw new GatewayRefusal($"El .prst no es válido: {e.Message}" + NothingSent);
        }
        // Same completeness rules as BankService.Replacement (one preset header, 11 effects, 9 EXP, 3 quick, 4 or 8 CTRL).
        int Count(ushort type) => document.Records.Count(r => r.Type == type);
        if (Count(2) != 1 || Count(8) != 1 || Count(20) != 11 || Count(12) != 9 || Count(16) != 3 || Count(15) is not (4 or 8))
            throw new GatewayRefusal("El .prst no contiene un preset completo." + NothingSent);
        return document;
    }

    /// <summary>Every module's model must exist in <paramref name="catalog"/> (the firmware the pedal answered as).</summary>
    internal static void RequireModels(PresetDocument document, Catalog catalog)
    {
        var unknown = Enumerable.Range(0, PresetDocument.Modules.Length)
            .Select(module => (module, code: document.GetEffect(module).Code))
            .Where(m => catalog.Find(m.module, m.code) is null)
            .Select(m => $"{PresetDocument.Modules[m.module]} (código 0x{m.code:x8})")
            .ToList();
        if (unknown.Count > 0)
            throw new GatewayRefusal($"Modelos que no existen en el catálogo {(catalog.IsMx42 ? "Custom (MX42)" : "Stock")} de la pedalera: {string.Join(", ", unknown)}." + NothingSent);
    }

    /// <summary>The catalog in use must match what the pedal answered (writes on a mismatch cannot work).</summary>
    internal static void RequireMatchingFirmware(DetectedFirmware detected, Catalog catalog)
    {
        if (catalog.IsMx42 && !detected.IsCustom)
            throw new GatewayRefusal("La pedalera no responde como Custom y la app usa el catálogo Custom (MX42): la escritura no funcionaría con este firmware. Usa «Pasar a Stock y reiniciar» en la app." + NothingSent);
        if (!catalog.IsMx42 && detected.IsCustom)
            throw new GatewayRefusal("La pedalera responde como Custom pero la app usa el catálogo Stock: abre la app y reiníciala con el perfil Custom antes de escribir." + NothingSent);
    }

    /// <summary>
    /// Readback check over every record of the preset (header, chain, 11 effects, EXP, quick, CTRL), with the editor's
    /// own comparison (the functional one on the Custom catalog, as BankService does). Only what the pedal sets by
    /// itself is ignored: the slot index in the header and chain records and the CTRL padding to eight assignments.
    /// On Custom (MX42), an expected preset without a saved CHAIN config takes the pedal's VOL CHAIN words 13/14: the
    /// native STORE upgrades legacy Stock CHAIN metadata to them, as Mx42PresetTransactions.WritePlain predicts.
    /// A preset that already has a saved config is compared strictly.
    /// </summary>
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

    /// <summary>
    /// A copy of <paramref name="expected"/> with the pedal's VOL CHAIN words 13/14 when SameContent accepts that
    /// normalization (Custom, expected without a saved config, actual with one); otherwise an unchanged copy.
    /// </summary>
    internal static PresetDocument WithChainNormalization(PresetDocument expected, PresetDocument actual, Catalog catalog)
    {
        var copy = new PresetDocument(expected.ToBytes());
        if (catalog.IsMx42 && SavedChain(copy) is null && SavedChain(actual) is { } normalized) normalized.Write(copy);
        return copy;
    }

    /// <summary>The saved MX42 CHAIN config (VOL words 13/14), or null: the rule of Mx42ChainUsb.HasSavedConfig.</summary>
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

/// <summary>A refusal: the agent gets the message and nothing was changed on the pedal.</summary>
internal sealed class GatewayRefusal(string message) : Exception(message);
