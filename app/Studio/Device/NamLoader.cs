// Our own (odd/tasks/gateway-presets-resources.md S5): the app's own NAM loading, shared with the agent gateway. Nothing is
// implemented here: the check is upstream A2LiteModel (what the NAM area's CheckModel runs: WaveNet A2 Lite, 48 kHz, 1871
// finite weights, head_scale equal to the last weight) and the upload is upstream Mx42NamService.Upload (preflight, previous
// record kept in the recovery folder, begin / chunks / commit, full physical readback, no automatic retry). The gateway
// validates the bytes with <see cref="Validate"/> before anything is asked or sent.
using System.Text.Json;

namespace Gp200.Replica;

internal static class NamLoader
{
    /// <summary>Upstream's limit for a NAM file (A2LiteModel.ReadWeights).</summary>
    internal const long MaxBytes = 8 * 1024 * 1024;

    /// <summary>
    /// The upstream NAM check on the file's bytes, without touching the pedal. InvalidDataException says what is wrong (the
    /// upstream message, or why the JSON could not be read); a valid file returns normally.
    /// </summary>
    internal static void Validate(byte[] file)
    {
        if (file.Length is 0 || file.Length > MaxBytes) throw new InvalidDataException("NAM must be between 1 byte and 8 MiB.");
        try
        {
            using var document = JsonDocument.Parse(file);
            A2LiteModel.ParseWeights(document.RootElement);
        }
        catch (InvalidDataException) { throw; }
        catch (Exception bad) when (bad is JsonException or InvalidOperationException or FormatException or ArgumentException or KeyNotFoundException)
        {
            throw new InvalidDataException($"not a NAM JSON model ({bad.Message}).", bad);
        }
    }

    /// <summary>The NAM name rule upstream enforces when it builds the slot record (Mx42NamCodec.Name).</summary>
    internal static bool ValidName(string name) =>
        name.Length is >= 1 and <= 16 && name.Any(c => c != ' ') && name.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '-');

    /// <summary>
    /// Uploads the model file at <paramref name="path"/> to NAM <paramref name="slot"/> (0-31) through upstream
    /// <c>Mx42NamService.Upload</c>; the result is its recovery folder (previous record, stages, readback). Needs the
    /// NamUpload and NamRecovery capabilities (upstream refuses before sending anything without them).
    /// </summary>
    internal static Task<string> UploadAsync(string path, int slot, string name) => Mx42NamService.Upload(path, slot, name);
}
