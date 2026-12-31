using System.Buffers.Binary;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/firmware-detection.md S1, S6: HELLO 0/0 with simulated replies (valid, timeout, invalid, retry).</summary>
public sealed class FirmwareDetectorTests
{
    internal sealed class FakeProbe : IFirmwareProbe
    {
        readonly Dictionary<(byte, byte), Queue<Func<MxeReply>>> replies = [];
        public List<(byte Service, byte Op)> Sent { get; } = [];
        public int Idles { get; private set; }
        public byte[] Identity { get; set; } = [0x01, 0x02, 0xA0, 0xFF];
        public int EqModels { get; set; }

        public FakeProbe On(byte service, byte op, params Func<MxeReply>[] answers)
        {
            replies[(service, op)] = new Queue<Func<MxeReply>>(answers);
            return this;
        }

        public Task<byte[]> IdentityAsync() => Task.FromResult(Identity);

        public Task<MxeReply> RequestAsync(byte service, byte op)
        {
            Sent.Add((service, op));
            if (!replies.TryGetValue((service, op), out var queue) || queue.Count == 0) throw Timeout();
            return Task.FromResult(queue.Dequeue()());
        }

        public Task WaitIdleAsync() { Idles++; return Task.CompletedTask; }
    }

    internal static IOException Timeout() => new("No llegó la respuesta esperada de GP-200.");

    internal static MxeReply Hello(uint flags = FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission, uint chunk = 1024, uint layout = 0x3149584D, uint version = 1, ushort status = 0)
    {
        var p = new byte[32];
        uint[] words = [version, flags, 32, 8, 4144, chunk, 12, layout];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(i * 4), words[i]);
        return new MxeReply(status, 0, 0, p);
    }

    internal static MxeReply EightScenes()
    {
        var p = new byte[20];
        uint[] words = [0x3253424D, 6800, 380, 77, 8];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(i * 4), words[i]);
        return new MxeReply(0, 0, 0, p);
    }

    internal static MxeReply FxLabProfile() => new(0, 0x52333238, 124, []);

    [Fact]
    public async Task A_valid_hello_detects_custom_with_its_flags_scenes_and_fx_lab()
    {
        var probe = new FakeProbe { EqModels = 7 }.On(0, 0, () => Hello()).On(7, 7, EightScenes).On(6, 9, FxLabProfile);
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.Equal(FirmwareKind.Custom, found.Kind);
        Assert.Equal(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission, found.Flags);
        Assert.Equal(1024, found.Chunk);
        Assert.True(found.EightScenes);
        Assert.Equal(8, found.Scenes);
        Assert.True(found.FxLab);
        Assert.Equal(7, found.EqModels);
        Assert.Equal("01 02 A0 FF", found.IdentityHex);
        Assert.Equal([(0, 0), (7, 7), (7, 8), (6, 9)], probe.Sent.Select(s => ((int)s.Service, (int)s.Op)));
        Assert.Equal(0, probe.Idles);
    }

    [Fact]
    public async Task Without_scene_snapshot_the_scene_discovery_is_not_sent()
    {
        var probe = new FakeProbe().On(0, 0, () => Hello(flags: FirmwareFlags.NamNames)).On(6, 9, () => new MxeReply(8, 0, 0, []));
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.Equal(FirmwareKind.Custom, found.Kind);
        Assert.Equal(0, found.Scenes);
        Assert.False(found.FxLab);
        Assert.Equal([(0, 0), (6, 9)], probe.Sent.Select(s => ((int)s.Service, (int)s.Op)));
    }

    [Fact]
    public async Task A_legacy_scene_reply_keeps_four_scenes()
    {
        var probe = new FakeProbe().On(0, 0, () => Hello()).On(7, 7, () => new MxeReply(8, 0, 0, [])).On(6, 9, FxLabProfile);
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.Equal(4, found.Scenes);
        Assert.False(found.EightScenes);
    }

    [Fact]
    public async Task A_timeout_twice_is_not_detected_after_one_idle_retry()
    {
        var probe = new FakeProbe();
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.Equal(FirmwareKind.NotDetected, found.Kind);
        Assert.Equal("La pedalera no respondió a HELLO.", found.Reason);
        Assert.Equal(0u, found.Flags);
        Assert.Equal(1, probe.Idles);
        Assert.Equal([(0, 0), (0, 0)], probe.Sent.Select(s => ((int)s.Service, (int)s.Op)));
        Assert.Equal("01 02 A0 FF", found.IdentityHex);
    }

    [Fact]
    public async Task A_timeout_then_a_valid_reply_detects_custom()
    {
        var probe = new FakeProbe().On(0, 0, () => throw Timeout(), () => Hello()).On(7, 7, EightScenes).On(6, 9, FxLabProfile);
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.Equal(FirmwareKind.Custom, found.Kind);
        Assert.Equal(1, probe.Idles);
        Assert.Equal(2, probe.Sent.Count(s => s == (0, 0)));
    }

    public static TheoryData<string> InvalidHellos => new() { "status", "layout", "chunk", "version", "short" };

    [Theory]
    [MemberData(nameof(InvalidHellos))]
    public async Task An_invalid_hello_is_not_detected_and_not_retried(string defect)
    {
        MxeReply reply = defect switch
        {
            "status" => Hello(status: 3),
            "layout" => Hello(layout: 0x2149584D),
            "chunk" => Hello(chunk: 512),
            "version" => Hello(version: 2),
            _ => new MxeReply(0, 0, 0, new byte[16]),
        };
        var probe = new FakeProbe().On(0, 0, () => reply);
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.Equal(FirmwareKind.NotDetected, found.Kind);
        Assert.Equal("Respuesta HELLO no válida.", found.Reason);
        Assert.Equal(0, probe.Idles);
        Assert.Single(probe.Sent);
    }

    [Fact]
    public async Task An_unreadable_identity_still_detects()
    {
        var probe = new ThrowingIdentity();
        probe.On(0, 0, () => Hello()).On(7, 7, EightScenes).On(6, 9, FxLabProfile);
        var found = await new FirmwareDetector(probe).DetectAsync();
        Assert.Equal(FirmwareKind.Custom, found.Kind);
        Assert.Equal("—", found.IdentityHex);
    }

    sealed class ThrowingIdentity : IFirmwareProbe
    {
        readonly FakeProbe inner = new();
        public FakeProbe On(byte s, byte o, params Func<MxeReply>[] a) => inner.On(s, o, a);
        public int EqModels => 0;
        public Task<byte[]> IdentityAsync() => throw Timeout();
        public Task<MxeReply> RequestAsync(byte service, byte op) => inner.RequestAsync(service, op);
        public Task WaitIdleAsync() => inner.WaitIdleAsync();
    }
}
