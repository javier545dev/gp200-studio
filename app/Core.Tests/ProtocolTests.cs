using Gp200.Replica;
using Xunit;

namespace Gp200.Replica.Tests;

public class ProtocolTests
{
    [Fact]
    public void IdentityRequestIsTheExpectedSysExFrame()
    {
        byte[] expected = [0xf0, 0x21, 0x25, 0x7e, 0x47, 0x50, 0x2d, 0x32, 0x11, 4, 0, 0, 0, 0, 1, 2, 0, 0, 0, 0, 0, 0xf7];
        Assert.Equal(expected, Protocol.ReadRequest(ReadQuery.Identity));
    }

    [Fact]
    public void EncodedRecordsRoundTripThroughDecodeAndReassemble()
    {
        var records = new[] { new WireRecord(0x1009, Enumerable.Range(0, 300).Select(i => (byte)i).ToArray()), new WireRecord(2, [1, 2, 3]) };
        var frames = Protocol.Encode(0x12, records);
        Assert.Equal(2, frames.Count); // 311-byte payload is split at 183 bytes
        Assert.All(frames, f => Assert.All(f.AsSpan(1, f.Length - 2).ToArray(), b => Assert.True(b < 0x80)));
        var decoded = Protocol.Records(Protocol.Reassemble(frames));
        Assert.Equal(records.Select(r => (r.Type, r.Value)), decoded.Select(r => (r.Type, r.Value)));
        Assert.Equal(0x12, Protocol.Decode(frames[0]).Command);
    }

    [Fact]
    public void DecodeRejectsForeignSysEx()
    {
        var ex = Assert.Throws<InvalidDataException>(() => Protocol.Decode([0xf0, 0x7e, 0, 6, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0xf7]));
        Assert.Equal("Unrecognized SysEx frame.", ex.Message);
    }

    [Fact]
    public void ReassembleRejectsOutOfOrderFragments()
    {
        var frames = Protocol.Encode(0x12, [new WireRecord(1, new byte[400])]);
        var ex = Assert.Throws<InvalidDataException>(() => Protocol.Reassemble([frames[1], frames[0]]));
        Assert.Equal("Incomplete, duplicate or out-of-order response.", ex.Message);
    }
}

public class PortSelectionTests
{
    [Fact]
    public void PicksTheMainGp200PortIgnoringSubdevicesAndOtherDevices()
    {
        (uint, string)[] ports = [(0, "IAC Driver Bus 1"), (1, "GP-200"), (2, "GP-200 Subdevice 2"), (3, "GP-2000X")];
        Assert.Equal(1u, ReadOnlyMidi.SelectGp200Port(ports, "input"));
    }

    [Fact]
    public void ReportsMissingPortWithTheAvailableList()
    {
        var ex = Assert.Throws<IOException>(() => ReadOnlyMidi.SelectGp200Port([(0, "IAC Driver Bus 1")], "output"));
        Assert.Equal("No main GP-200 MIDI output port found. Available ports: 0: IAC Driver Bus 1", ex.Message);
    }
}
