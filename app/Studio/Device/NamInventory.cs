// Our own (odd/tasks/gateway-presets-resources.md S2): the installed NAM names, read the way upstream
// Mx42Integration.ReadNamNames reads them (service 3, op 0, one request per slot, same validation) but keeping the
// "occupied" flag the reply carries instead of folding it into a label ("NAM 05 · empty" cannot tell an empty slot from a
// NAM literally named "empty"). Read-only; needs the NamNames capability. Shared with the agent gateway.
using System.Buffers.Binary;
using System.Text;

namespace Gp200.Replica;

/// <summary>One NAM slot of the pedal: <see cref="Slot"/> is 1-32 (the pedal's "NAM 05"), <see cref="Name"/> is empty when it is not occupied.</summary>
internal sealed record NamSlotName(int Slot, bool Occupied, string Name);

internal static class NamInventory
{
    internal const int Slots = 32;
    const uint A2LiteTag = 0x41324c31; // "A2L1" in the slot metadata, as upstream checks it

    /// <summary>
    /// One slot from its reply (status and payload), validated like upstream ReadNamNames: 48-byte payload, same slot
    /// index, occupied flag 0/1, and for an occupied slot the A2 Lite tag and a 1-16 character letters/digits/space/_/- name.
    /// </summary>
    internal static NamSlotName Row(int index, ushort status, byte[] payload)
    {
        uint U(int at) => BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(at));
        if (status != 0 || payload.Length != 48 || U(0) != index || U(4) > 1) throw new InvalidDataException("Invalid NAM device inventory reply.");
        string name = Encoding.ASCII.GetString(payload.AsSpan(16, 32)).Split('\0')[0];
        bool occupied = U(4) != 0;
        if (occupied && (U(12) != A2LiteTag || name.Length is < 1 or > 16 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not (' ' or '_' or '-'))))
            throw new InvalidDataException("Invalid installed NAM metadata.");
        return new(index + 1, occupied, occupied ? name : "");
    }

    /// <summary>The 32 slots, one request each. NotSupportedException when the firmware does not report NAM names.</summary>
    internal static async Task<IReadOnlyList<NamSlotName>> ReadAsync()
    {
        if (!Mx42Integration.Supports(Mx42Capability.NamNames))
            throw new NotSupportedException("Este firmware no informa los nombres NAM (capacidad NamNames) o el catálogo en uso no es Custom.");
        await DeviceMidi.OperationGate.WaitAsync();
        try
        {
            var rows = new List<NamSlotName>(Slots);
            for (int i = 0; i < Slots; i++)
            {
                var reply = await Mx42Integration.Request(3, 0, arg0: (uint)i);
                rows.Add(Row(i, reply.Status, reply.Payload));
            }
            return rows;
        }
        finally { DeviceMidi.OperationGate.Release(); }
    }
}
