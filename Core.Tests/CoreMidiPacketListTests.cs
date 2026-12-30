using System.Runtime.InteropServices;
using Xunit;

namespace Gp200.Replica;

// CoreMIDI declares MIDIPacketList and MIDIPacket under #pragma pack(4): numPackets (u32) at 0, the first packet at 4;
// a packet is timeStamp (u64), length (u16), data; the next packet starts at the next 4-byte boundary (MIDIPacketNext).
public sealed class CoreMidiPacketListTests
{
    static IntPtr AppleLayout(params byte[][] packets)
    {
        int size = 4;
        foreach (var p in packets) size = ((size + 10 + p.Length) + 3) & ~3;
        IntPtr list = Marshal.AllocHGlobal(size + 16);
        for (int i = 0; i < size + 16; i++) Marshal.WriteByte(list, i, 0xEE); // garbage around, as real memory
        Marshal.WriteInt32(list, packets.Length);
        int at = 4;
        foreach (var p in packets)
        {
            Marshal.WriteInt64(list, at, 0x1122334455667788);   // a real, non-zero timestamp
            Marshal.WriteInt16(list, at + 8, (short)p.Length);
            Marshal.Copy(p, 0, IntPtr.Add(list, at + 10), p.Length);
            at = (at + 10 + p.Length + 3) & ~3;
        }
        return list;
    }

    [Fact]
    public void Received_packets_are_read_with_the_apple_layout()
    {
        byte[] a = [0xF0, 0x21, 0x25, 0x7F, 0x01], b = [0x02, 0x03, 0xF7];
        IntPtr list = AppleLayout(a, b);
        try { Assert.Equal([a, b], CoreMidiBackend.ReadPackets(list)); }
        finally { Marshal.FreeHGlobal(list); }
    }

    [Fact]
    public void A_sent_packet_uses_the_apple_layout()
    {
        byte[] frame = [0xF0, 0x7E, 0x00, 0x06, 0x01, 0xF7];
        IntPtr list = CoreMidiBackend.BuildPacketList(frame);
        try
        {
            Assert.Equal(1, Marshal.ReadInt32(list));
            Assert.Equal(frame.Length, Marshal.ReadInt16(list, 4 + 8));
            var data = new byte[frame.Length];
            Marshal.Copy(IntPtr.Add(list, 4 + 10), data, 0, data.Length);
            Assert.Equal(frame, data);
            Assert.Equal([frame], CoreMidiBackend.ReadPackets(list));
        }
        finally { Marshal.FreeHGlobal(list); }
    }

    // macOS stops MIDIServer when no client is open; a process that opened and closed a client per query was left with
    // a stale server connection (garbage errors -2/-304 after ~10 s). One client stays open for the process lifetime.
    [Fact]
    public void One_coremidi_client_is_kept_for_the_whole_process()
    {
        if (!OperatingSystem.IsMacOS()) return;
        uint first = CoreMidiBackend.SharedClient(), second = CoreMidiBackend.SharedClient();
        Assert.NotEqual(0u, first);
        Assert.Equal(first, second);
    }
}
