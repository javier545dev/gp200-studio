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

    /// <summary>Readback check: same name and the same 11 effects (model, on/off, every parameter bit).</summary>
    internal static bool SameContent(PresetDocument expected, PresetDocument actual)
    {
        if (expected.Name != actual.Name) return false;
        for (int module = 0; module < PresetDocument.Modules.Length; module++)
        {
            var a = expected.GetEffect(module);
            var b = actual.GetEffect(module);
            if (a.Enabled != b.Enabled || a.Code != b.Code) return false;
            if (!a.Parameters.Select(BitConverter.SingleToInt32Bits).SequenceEqual(b.Parameters.Select(BitConverter.SingleToInt32Bits))) return false;
        }
        return true;
    }
}

/// <summary>A refusal: the agent gets the message and nothing was changed on the pedal.</summary>
internal sealed class GatewayRefusal(string message) : Exception(message);
