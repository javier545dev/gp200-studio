// Our own (odd/tasks/agent-gateway.md S9): chain order and Dual Chain edits on a preset document, UI-free, with an
// explicit catalog. Same rules as upstream ChainRouting (Groups, SetEnabled, MoveToGroup) and the editor's flow view
// (Pre / A / B / Post), without reading the process-wide CatalogRuntime (the gateway knows its catalog per session).
namespace Gp200.Replica;

internal static class ChainEdits
{
    /// <summary>Dual Chain (parallel A/B branches) is on: the Custom CHAIN routing mode.</summary>
    internal static bool Dual(PresetDocument p) => ChainRouting.Enabled(p.FxLoopMode);

    /// <summary>Pre / A / B / Post as ChainRouting.Groups computes them (MX42: the saved CHAIN config).</summary>
    internal static byte[][] Groups(PresetDocument p, bool mx42)
    {
        int s = p.RoutingRaw[0], b = Mx42ChainConfig.GetOrDefault(p).Split, r = p.RoutingRaw[1];
        if (mx42) { var c = Mx42ChainConfig.GetOrDefault(p); s = c.Start; b = c.Split; r = c.End; }
        byte[] chain = p.Chain;
        return [chain[..s], chain[s..b], chain[b..r], chain[r..]];
    }

    /// <summary>A copy with a new order of the eleven blocks; routing positions stay where they are.</summary>
    internal static PresetDocument WithOrder(PresetDocument p, IReadOnlyList<byte> order)
    {
        var copy = new PresetDocument(p.ToBytes());
        copy.SetChain(order);
        return copy;
    }

    /// <summary>
    /// A copy with Dual Chain on and these branches (ChainRouting.MoveToGroup + SetEnabled: chain = Pre+A+B+Post, routing
    /// mode 0x80|Split, Send/Return at Start/End, and the MX42 CHAIN config words with the same Start/Split/End).
    /// </summary>
    internal static PresetDocument WithDual(PresetDocument p, IReadOnlyList<IReadOnlyList<byte>> groups)
    {
        if (groups.Count != 4) throw new ArgumentException("Dual Chain needs Pre, A, B and Post.");
        int s = groups[0].Count, b = s + groups[1].Count, r = b + groups[2].Count;
        var ordered = WithOrder(p, [.. groups.SelectMany(g => g)]);
        var copy = Routed(ordered, 0x80 | b, s, r);
        (Mx42ChainConfig.GetOrDefault(ordered) with { Start = s, Split = b, End = r }).Write(copy);
        return copy;
    }

    /// <summary>A copy with Dual Chain off (ChainRouting.SetEnabled(false)): serial chain in <paramref name="order"/>.</summary>
    internal static PresetDocument WithoutDual(PresetDocument p, IReadOnlyList<byte> order)
    {
        var ordered = WithOrder(p, order);
        var config = Mx42ChainConfig.GetOrDefault(ordered);
        var copy = Routed(ordered, 0, 11, 11);
        config.Write(copy);
        return copy;
    }

    /// <summary>The routing bytes PresetDocument.SetCustomRouting writes: mode (header +18), Send/Return (chain +6/+7).</summary>
    static PresetDocument Routed(PresetDocument p, int mode, int send, int ret)
    {
        if (!ChainRouting.ValidMode(mode) || send < 0 || send > ret || ret > 11) throw new ArgumentException("CHAIN requires 0 ≤ Send ≤ Split ≤ Return ≤ 11.");
        byte[] bytes = p.ToBytes();
        bytes[p.Find(2, 92).Offset + 18] = (byte)mode;
        int chain = p.Find(8, 20).Offset;
        bytes[chain + 6] = (byte)send;
        bytes[chain + 7] = (byte)ret;
        uint sum = 0;
        foreach (byte value in bytes.AsSpan(0, bytes.Length - 4)) sum = unchecked(sum + value);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(bytes.Length - 4), sum);
        return new PresetDocument(bytes);
    }
}
