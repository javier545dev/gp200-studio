namespace Gp200.Replica;

/// <summary>Reassembles complete SysEx messages from arbitrary CoreMIDI or driver chunks.</summary>
internal sealed class SysExReassembler
{
    readonly List<byte> current = new();
    bool inside;

    public IReadOnlyList<byte[]> Push(ReadOnlySpan<byte> chunk)
    {
        var completed = new List<byte[]>();
        foreach (byte value in chunk)
        {
            if (value >= 0xf8) continue; // MIDI realtime may be interleaved inside SysEx.
            if (value == 0xf0)
            {
                current.Clear();
                current.Add(value);
                inside = true;
                continue;
            }
            if (!inside) continue;
            current.Add(value);
            if (value != 0xf7) continue;
            completed.Add(current.ToArray());
            current.Clear();
            inside = false;
        }
        return completed;
    }
}
