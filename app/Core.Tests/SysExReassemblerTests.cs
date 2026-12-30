using Gp200.Replica;
using Xunit;

namespace Gp200.Replica.Tests;

public class SysExReassemblerTests
{
    [Fact]
    public void ReassemblesMessageSplitAcrossChunks()
    {
        var reassembler = new SysExReassembler();

        Assert.Empty(reassembler.Push([0xf0, 1, 2]));
        Assert.Equal(new byte[] { 0xf0, 1, 2, 3, 0xf7 }, Assert.Single(reassembler.Push([3, 0xf7])));
    }

    [Fact]
    public void ReassemblesTwoMessagesFromOneChunk()
    {
        var reassembler = new SysExReassembler();

        var messages = reassembler.Push([0xf0, 1, 0xf7, 0xf0, 2, 0xf7]);

        Assert.Equal(new byte[] { 0xf0, 1, 0xf7 }, messages[0]);
        Assert.Equal(new byte[] { 0xf0, 2, 0xf7 }, messages[1]);
    }

    [Fact]
    public void IgnoresRealtimeBytesInterleavedInSysEx()
    {
        var reassembler = new SysExReassembler();

        Assert.Equal(new byte[] { 0xf0, 1, 2, 0xf7 }, Assert.Single(reassembler.Push([0xf0, 1, 0xf8, 2, 0xf7])));
    }

    [Fact]
    public void IgnoresGarbageBeforeMessageStart()
    {
        var reassembler = new SysExReassembler();

        Assert.Equal(new byte[] { 0xf0, 1, 0xf7 }, Assert.Single(reassembler.Push([1, 2, 0xf7, 0xf0, 1, 0xf7])));
    }

    [Fact]
    public void NewStartReplacesUnterminatedMessage()
    {
        var reassembler = new SysExReassembler();

        Assert.Empty(reassembler.Push([0xf0, 1, 2]));
        Assert.Equal(new byte[] { 0xf0, 3, 0xf7 }, Assert.Single(reassembler.Push([0xf0, 3, 0xf7])));
    }
}
