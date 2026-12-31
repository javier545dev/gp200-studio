// Our own (odd/tasks/firmware-detection.md S1): detect on connect whether the pedal answers the Custom (MX42) interface.
// Mac-side copy of the validation in Editor/Source/Transport/Mx42Integration.Probe without its profile precondition,
// so a Stock catalog can find a Custom pedal and an MX42 catalog can find a pedal that does not answer. HELLO, 7/7 and
// 6/9 are queries allowed with capabilities 0 (DeviceOperations.Required). No firmware version exists in the protocol.
using System.Buffers.Binary;

namespace Gp200.Replica;

/// <summary>An MXE1 reply as the detector sees it (Core's Mx42Reply stays internal to Core).</summary>
internal sealed record MxeReply(ushort Status, uint Arg0, uint Arg1, byte[] Payload, uint Revision = 0);

/// <summary>HELLO capability bits (Core's Mx42Capability), readable from the Mac tests.</summary>
internal static class FirmwareFlags
{
    internal const uint CoherentActive = (uint)Mx42Capability.CoherentActive, UniversalSlotSix = (uint)Mx42Capability.UniversalSlotSix;
    internal const uint SlotElevenParameter12 = (uint)Mx42Capability.SlotElevenParameter12, Chain = (uint)Mx42Capability.Chain;
    internal const uint SceneSnapshot = (uint)Mx42Capability.SceneSnapshot, SceneRestore = (uint)Mx42Capability.SceneRestore;
    internal const uint SceneBase = (uint)Mx42Capability.SceneBase, NamNames = (uint)Mx42Capability.NamNames;
    internal const uint PresetAdmission = (uint)Mx42Capability.PresetAdmission, NamUpload = (uint)Mx42Capability.NamUpload;
    internal const uint NamRecovery = (uint)Mx42Capability.NamRecovery, CabMap = (uint)Mx42Capability.CabMap;
    internal const uint BranchPan = (uint)Mx42Capability.BranchPan, DrumLive = (uint)Mx42Capability.DrumLive;
    internal const uint DrumBank = (uint)Mx42Capability.DrumBank, DrumLength = (uint)Mx42Capability.DrumLength;
    internal const uint AutoCabMatch = (uint)Mx42Capability.AutoCabMatch;

    /// <summary>Names of the set bits, lowest first (identifiers, not translated).</summary>
    internal static IReadOnlyList<string> Names(uint flags) =>
        [.. Enum.GetValues<Mx42Capability>().Where(f => (flags & (uint)f) == (uint)f).OrderBy(f => (uint)f).Select(f => f.ToString())];
}

internal enum FirmwareKind { NotDetected, Custom }

/// <summary>What the connection found. NotDetected is never "proven stock": a busy or silent pedal looks the same.</summary>
internal sealed record DetectedFirmware(FirmwareKind Kind, uint Flags, int Chunk, bool EightScenes, bool FxLab, int EqModels, byte[] Identity, string? Reason, bool? SceneNames = null)
{
    /// <param name="sceneNames">
    /// Custom 0.8.5 Scene names (odd/tasks/firmware-0.8.5.md S5), as upstream SceneLabels.Discover finds them: true = a valid 7/8 reply,
    /// false = 7/8 refused with status 2 and no payload (0.8.4), null = not asked (no universal scenes) or not conclusive.
    /// </param>
    internal static DetectedFirmware Custom(uint flags, int chunk, bool eightScenes, bool fxLab, int eqModels, byte[] identity, bool? sceneNames = null) =>
        new(FirmwareKind.Custom, flags, chunk, eightScenes, fxLab, eqModels, identity, null, sceneNames);

    internal static DetectedFirmware NotDetected(string reason, byte[] identity) =>
        new(FirmwareKind.NotDetected, 0, 0, false, false, 0, identity, reason);

    internal bool IsCustom => Kind == FirmwareKind.Custom;
    /// <summary>The pedal stores a name for each Scene (Custom 0.8.5); unknown counts as not supported, like upstream SceneLabels.Supported.</summary>
    internal bool SupportsSceneNames => IsCustom && SceneNames == true;
    internal bool Has(uint flags) => IsCustom && (Flags & flags) == flags;
    /// <summary>0 without SceneSnapshot, 8 when 7/7 matched the universal layout, else 4 (A-D).</summary>
    internal int Scenes => !Has(FirmwareFlags.SceneSnapshot) ? 0 : EightScenes ? 8 : 4;
    internal string IdentityHex => Identity.Length == 0 ? "—" : string.Join(" ", Identity.Select(b => b.ToString("X2")));
}

/// <summary>The device calls the detector needs; tests replace it with simulated replies.</summary>
internal interface IFirmwareProbe
{
    /// <summary>The 4 opaque bytes of the native identity record 0x2001 (a fingerprint, not a version).</summary>
    Task<byte[]> IdentityAsync();
    /// <summary>One MXE1 query; a timeout surfaces as IOException or TimeoutException.</summary>
    Task<MxeReply> RequestAsync(byte service, byte op);
    /// <summary>Wait before the single idle retry (DOC/01 Session ownership 2: after a negotiation failure retry only idle reads).</summary>
    Task WaitIdleAsync();
    /// <summary>EQ model count the catalog knows (0 = unknown, 6 or 7).</summary>
    int EqModels { get; }
}

internal sealed class FirmwareDetector(IFirmwareProbe probe)
{
    internal const string NoAnswer = "La pedalera no respondió a HELLO.";
    internal const string InvalidAnswer = "Respuesta HELLO no válida.";
    const uint FxLabProfile = 0x52333238, FxLabDestinations = 124; // FxInventory: 6/9 profile and its 124 destinations

    internal async Task<DetectedFirmware> DetectAsync()
    {
        byte[] identity;
        try { identity = await probe.IdentityAsync(); }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException or InvalidOperationException) { identity = []; }

        MxeReply hello;
        try { hello = await HelloAsync(); }
        catch (Exception e) when (e is IOException or TimeoutException) { return DetectedFirmware.NotDetected(NoAnswer, identity); }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or NotSupportedException or ArgumentException)
        { return DetectedFirmware.NotDetected(InvalidAnswer, identity); }
        if (!IsValidHello(hello)) return DetectedFirmware.NotDetected(InvalidAnswer, identity);

        uint flags = U(hello.Payload, MxeCapabilitiesLayout.Flags);
        int chunk = (int)U(hello.Payload, MxeCapabilitiesLayout.Chunk);
        bool eight = false;
        bool? sceneNames = null;
        if ((flags & FirmwareFlags.SceneSnapshot) != 0)
        {
            try
            {
                var scenes = await probe.RequestAsync(7, 7);
                eight = Mx42SceneUsb.IsUniversal(new Mx42Reply(scenes.Status, 0, scenes.Arg0, scenes.Arg1, scenes.Payload));
            }
            catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException) { /* Legacy devices may ignore discovery. */ }
            if (eight) sceneNames = await DiscoverSceneNamesAsync();
        }
        bool fxLab = false;
        try { fxLab = await probe.RequestAsync(6, 9) is { Status: 0, Arg0: FxLabProfile, Arg1: FxLabDestinations, Payload.Length: 0 }; }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException) { }
        return DetectedFirmware.Custom(flags, chunk, eight, fxLab, probe.EqModels, identity, sceneNames);
    }

    /// <summary>
    /// Upstream SceneLabels.Discover (Mx42Integration.Probe runs it after a universal 7/7): status 2 with no payload = this firmware has no
    /// Scene names (0.8.4); a reply that parses as "SN01" with a matching CRC and valid IDs = supported (0.8.5); a timeout or any other reply
    /// is inconclusive (upstream would fail the connection; the detector only stays unknown, so the names stay off).
    /// </summary>
    async Task<bool?> DiscoverSceneNamesAsync()
    {
        try
        {
            var reply = await probe.RequestAsync(7, 8);
            if (reply.Status == 2 && reply.Payload.Length == 0) return false;
            _ = SceneLabels.Parse(new Mx42Reply(reply.Status, reply.Revision, reply.Arg0, reply.Arg1, reply.Payload));
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or InvalidDataException) { return null; }
    }

    async Task<MxeReply> HelloAsync()
    {
        try { return await probe.RequestAsync(0, 0); }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            await probe.WaitIdleAsync();
            return await probe.RequestAsync(0, 0);
        }
    }

    /// <summary>Exactly the checks of Mx42Integration.Probe.</summary>
    internal static bool IsValidHello(MxeReply r)
    {
        var p = r.Payload;
        return r.Status == 0 && p.Length == MxeCapabilitiesLayout.Size && U(p, MxeCapabilitiesLayout.Version) == MxeLayout.Version
            && U(p, MxeCapabilitiesLayout.NamSlots) == 32 && U(p, MxeCapabilitiesLayout.Footswitches) == 8
            && U(p, MxeCapabilitiesLayout.SceneBytes) == SceneLayout.Size && U(p, MxeCapabilitiesLayout.Chunk) is 128 or 1024
            && U(p, MxeCapabilitiesLayout.Families) == 12 && U(p, MxeCapabilitiesLayout.LayoutId) == MxeCapabilitiesLayout.ExpectedLayoutId;
    }

    static uint U(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));
}

/// <summary>Production probe: the live USB session (Core's Mx42Integration.Request and the native identity read).</summary>
internal sealed class UsbFirmwareProbe : IFirmwareProbe
{
    public async Task<byte[]> IdentityAsync()
    {
        var response = await DeviceSession.Current.Read(ReadQuery.Identity);
        return response.Records.Where(r => r.Type == 0x2001).Select(r => r.Value).FirstOrDefault() ?? [];
    }

    public async Task<MxeReply> RequestAsync(byte service, byte op)
    {
        var r = await Mx42Integration.Request(service, op);
        return new MxeReply(r.Status, r.Arg0, r.Arg1, r.Payload, r.Revision);
    }

    public Task WaitIdleAsync() => Task.Delay(250);

    public int EqModels => CatalogRuntime.Current.IsMx42 ? CatalogRuntime.Current.EqModels : 0;
}
