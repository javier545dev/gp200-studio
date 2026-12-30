// Our own: reading what the backup inventory says about IR slots. The pedal never sends the IR audio back, so the only
// link between a .wav on disk and a slot is the sum field the upload writes (IrService.FromPcm24) and the catalog reports.
namespace Gp200.Replica;

/// <summary>One .wav in a folder: the upload sum it would get, the 1-based IR slots reporting that sum, or why it was skipped.</summary>
internal sealed record IrWavMatch(string File, uint? Sum, IReadOnlyList<int> Slots, string? Error);

internal static class IrInventory
{
    /// <summary>Same rule as the IR area: state 1 or no name is an empty slot.</summary>
    internal static bool Occupied(IrSlot slot) => slot.State != 1 && slot.Name.Length > 0;

    /// <summary>
    /// For every .wav in <paramref name="folder"/>, the sum the upload would write (computed by the existing
    /// IrService.ReadWav conversion, nothing reimplemented) and the occupied slots whose catalog sum matches.
    /// </summary>
    internal static IReadOnlyList<IrWavMatch> MatchWavs(string folder, IReadOnlyList<IrSlot> slots)
    {
        var result = new List<IrWavMatch>();
        foreach (string path in Directory.GetFiles(folder, "*.wav").Order(StringComparer.Ordinal))
        {
            try
            {
                var record = IrService.ReadWav(path, 0, "inventario").Record;
                uint sum = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(record.Value.AsSpan(4));
                result.Add(new(path, sum, slots.Where(s => Occupied(s) && s.Checksum == sum).Select(s => s.Index + 1).ToList(), null));
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException or IOException or EndOfStreamException or ArgumentException)
            {
                result.Add(new(path, null, [], error.Message));
            }
        }
        return result;
    }
}
