// Our own (odd/tasks/agent-gateway.md S10): UI-free helpers over the upstream Scene bundle (.gpscene =
// Mx42PresetBundle: stored BASE preset, LIVE preset and the exact Scene snapshot). The gateway reads a bank with the
// upstream export, describes it, and after a plain write (which clears the bank: WritePlain -> WithoutScenes) puts it
// back through the upstream import. Nothing here talks to the pedal.
using System.Buffers.Binary;
using System.Text.Json;

namespace Gp200.Replica;

/// <summary>One block in one Scene state: bypass and its 15 raw words (only the owned ones are Scene data).</summary>
internal sealed record SceneBlockState(bool Enabled, float[] Values);

/// <summary>
/// A Scene bank as data: which parameter words each block's Scenes own (11 bit masks), the saved BASE and the A-H states.
/// </summary>
internal sealed record SceneBankView(bool HasScenes, bool HasBase, int Active, ushort[] Owned, SceneBlockState[]? Base, SceneBlockState[][] Scenes)
{
    internal int Count => Scenes.Length;
    internal bool Owns(int module, int slot) => module is >= 0 and < 11 && slot is >= 0 and < 15 && (Owned[module] & (1 << slot)) != 0;
}

internal static class SceneBanks
{
    internal const int MaxFileBytes = 128 * 1024;
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The .gpscene bytes, as upstream Mx42PresetBundle.Save writes them (upstream validates before importing).</summary>
    internal static byte[] File(Mx42PresetBundle bundle) => JsonSerializer.SerializeToUtf8Bytes(bundle, Indented);

    internal static Mx42PresetBundle Parse(byte[] file)
    {
        if (file.Length > MaxFileBytes) throw new InvalidDataException("Scene backup exceeds 128 KiB.");
        var bundle = JsonSerializer.Deserialize<Mx42PresetBundle>(file) ?? throw new InvalidDataException("Empty Scene backup.");
        if (bundle.Snapshot is null || bundle.BasePreset is null || bundle.LivePreset is null) throw new InvalidDataException("Incomplete Scene backup.");
        _ = new Mx42SceneSnapshot(bundle.Snapshot);
        return bundle;
    }

    internal static SceneBankView View(Mx42PresetBundle bundle)
    {
        var snapshot = new Mx42SceneSnapshot(bundle.Snapshot);
        byte[] data = snapshot.ToBytes();
        uint U(int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
        SceneBlockState[] State(int offset) => [.. Enumerable.Range(0, 11).Select(m => new SceneBlockState(
            (U(offset + SceneLayout.BypassInState) & (1u << m)) != 0,
            [.. Enumerable.Range(0, 15).Select(i => BitConverter.UInt32BitsToSingle(U(offset + SceneLayout.BlockWordBytes * m + 4 * i)))]))];
        return new(snapshot.HasScenes, snapshot.HasBase, snapshot.Active,
            [.. Enumerable.Range(0, 11).Select(m => snapshot.Mask(m))],
            snapshot.HasBase ? State(snapshot.BaseWords) : null,
            snapshot.HasScenes ? [.. Enumerable.Range(0, snapshot.Count).Select(i => State(SceneLayout.SceneAt(i)))] : []);
    }

    /// <summary>
    /// The bank rebuilt around <paramref name="stored"/> (the preset the pedal stored, same blocks): every Scene A-H keeps
    /// its own words, BASE and LIVE become the stored preset (all 15 words and bypass of each block), the chain order is
    /// the stored one (Scene words are indexed by block, not by position) and BASE is recalled (no Scene active).
    /// </summary>
    internal static Mx42PresetBundle Rebase(Mx42PresetBundle bundle, PresetDocument stored)
    {
        var snapshot = new Mx42SceneSnapshot(bundle.Snapshot).WithLive(stored, 255);
        byte[] p = snapshot.ToBytes();
        uint on = 0;
        for (int m = 0; m < 11; m++)
        {
            var effect = stored.GetEffect(m);
            if (effect.Enabled) on |= 1u << m;
            for (int i = 0; i < 15; i++)
                Put(p, snapshot.BaseWords + SceneLayout.BlockWordBytes * m + 4 * i, BitConverter.SingleToUInt32Bits(effect.Parameters[i]));
        }
        Put(p, snapshot.BaseWords + SceneLayout.BypassInState, on);
        Put(p, SceneLayout.HasBase, 1);
        stored.Chain.CopyTo(p, SceneLayout.Order);
        return Mx42PresetBundle.Create(stored, Sealed(p));
    }

    /// <summary>
    /// The first Scene bank of a preset that has none (odd/tasks/gateway-create-scenes.md S2): what the app builds on its first
    /// capture (SceneMailbox.UniversalCommand: Seed, then Capture), with LIVE = BASE = the stored preset so every Scene A-H is
    /// a copy of BASE (LIVE must equal the stored preset: EXP1 -> VOL staging, 5570107). Also the SC10 bytes the bank needs
    /// and the pedal's limit. The bundle is what the upstream import writes; nothing here talks to the pedal.
    /// </summary>
    internal static (Mx42PresetBundle Bundle, int Bytes, int Limit) FirstBank(Mx42PresetBundle bundle, PresetDocument stored)
    {
        var rebased = new Mx42SceneSnapshot(Rebase(bundle, stored).Snapshot);
        // Seed refuses anything but a legacy bank without Scenes and with BASE; Capture(0) widens it to eight Scenes (LIVE = BASE
        // is copied into A) and AtBase puts it where the import leaves it: BASE recalled, no Scene active.
        var first = rebased.Seed().Capture(0);
        return (Mx42PresetBundle.Create(stored, first.AtBase()), Sc10Capacity.WideSize(first), SceneLayout.Sc10Capacity);
    }

    /// <summary>
    /// The bank without its Scenes (upstream WithoutScenes, what a plain write leaves), BASE kept: the legacy shape a first bank is built from.
    /// A bank that has none is returned as is. load_song replaces a whole preset, so the old Scenes are not carried over.
    /// </summary>
    internal static Mx42PresetBundle WithoutScenes(Mx42PresetBundle bundle)
    {
        var snapshot = new Mx42SceneSnapshot(bundle.Snapshot);
        return snapshot.HasScenes ? Mx42PresetBundle.Create(new PresetDocument(bundle.BasePreset), snapshot.WithoutScenes()) : bundle;
    }

    /// <summary>The scene memory a bank needs (upstream SC10 estimate for eight Scenes) and the pedal's limit.</summary>
    internal static (int Bytes, int Limit) Size(Mx42PresetBundle bundle) => (Sc10Capacity.WideSize(new Mx42SceneSnapshot(bundle.Snapshot)), SceneLayout.Sc10Capacity);

    /// <summary>One Scene (0 = A … 7 = H) with new owned words and block switches; BASE and LIVE stay as they are.</summary>
    internal static Mx42PresetBundle WithScene(Mx42PresetBundle bundle, int scene, IReadOnlyList<(int Module, int Slot, float Value)> values, IReadOnlyList<(int Module, bool Enabled)> switches)
    {
        var snapshot = new Mx42SceneSnapshot(bundle.Snapshot);
        if (!snapshot.HasScenes || scene < 0 || scene >= snapshot.Count) throw new ArgumentOutOfRangeException(nameof(scene));
        byte[] p = snapshot.ToBytes();
        int state = SceneLayout.SceneAt(scene);
        foreach (var (module, slot, value) in values)
        {
            if (module is < 0 or >= 11 || slot is < 0 or >= 15 || (snapshot.Mask(module) & (1 << slot)) == 0 || !float.IsFinite(value))
                throw new InvalidOperationException($"Scene does not own word {slot} of block {module + 1}.");
            Put(p, state + SceneLayout.BlockWordBytes * module + 4 * slot, BitConverter.SingleToUInt32Bits(value));
        }
        uint on = BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(state + SceneLayout.BypassInState));
        foreach (var (module, enabled) in switches)
        {
            if (module is < 0 or >= 11) throw new ArgumentOutOfRangeException(nameof(switches));
            on = enabled ? on | (1u << module) : on & ~(1u << module);
        }
        Put(p, state + SceneLayout.BypassInState, on);
        return Mx42PresetBundle.Create(new PresetDocument(bundle.LivePreset), Sealed(p));
    }

    /// <summary>Same persisted Scenes and BASE (upstream comparison; LIVE may follow physical EXP).</summary>
    internal static bool SameBank(Mx42PresetBundle a, Mx42PresetBundle b) =>
        new Mx42SceneSnapshot(a.Snapshot).SamePersistentBank(new Mx42SceneSnapshot(b.Snapshot));

    static Mx42SceneSnapshot Sealed(byte[] p)
    {
        Put(p, SceneLayout.Revision, Mx42SceneSnapshot.Crc(p));
        return new Mx42SceneSnapshot(p);
    }

    static void Put(byte[] p, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(at), value);
}
