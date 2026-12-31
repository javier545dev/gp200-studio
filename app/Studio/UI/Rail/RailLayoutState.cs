// The user's rail order and pins (odd/tasks/studio-rail-overflow.md S2). Keys are stable area ids ("Editor" for the editor,
// the window key for every other area); only the top group is customizable.
namespace Gp200.Replica;

internal sealed class RailLayoutState
{
    readonly IReadOnlyList<string> defaults;
    readonly List<string> order;
    readonly HashSet<string> pinned;

    /// <summary>
    /// <paramref name="savedOrder"/> and <paramref name="savedPinned"/> come from the file: keys this version does not know
    /// are dropped, duplicates ignored, and areas missing from the saved order (new in this version) go to the end in
    /// their default order.
    /// </summary>
    internal RailLayoutState(IReadOnlyList<string> defaultOrder, IEnumerable<string>? savedOrder = null, IEnumerable<string>? savedPinned = null)
    {
        defaults = defaultOrder;
        var known = new HashSet<string>(defaultOrder);
        order = [];
        foreach (var key in (savedOrder ?? []).Where(known.Contains))
            if (!order.Contains(key)) order.Add(key);
        order.AddRange(defaultOrder.Where(key => !order.Contains(key)));
        pinned = [.. (savedPinned ?? []).Where(known.Contains)];
    }

    /// <summary>Every customizable area in the user's order.</summary>
    internal IReadOnlyList<string> Order => order;

    /// <summary>The pinned areas, in the user's order.</summary>
    internal IReadOnlyList<string> Pinned => [.. order.Where(pinned.Contains)];

    internal bool IsPinned(string key) => pinned.Contains(key);

    /// <summary>The default order and nothing pinned.</summary>
    internal bool IsDefault => pinned.Count == 0 && order.SequenceEqual(defaults);

    /// <summary>Pins or unpins <paramref name="key"/>; returns whether it is pinned afterwards (false for an unknown key).</summary>
    internal bool TogglePin(string key)
    {
        if (!order.Contains(key)) return false;
        if (!pinned.Remove(key)) pinned.Add(key);
        return pinned.Contains(key);
    }

    /// <summary>Whether <paramref name="key"/> has a neighbour at <paramref name="delta"/> (-1 up, +1 down).</summary>
    internal bool CanMove(string key, int delta)
    {
        int index = order.IndexOf(key);
        return index >= 0 && index + delta >= 0 && index + delta < order.Count;
    }

    /// <summary>Swaps <paramref name="key"/> with its neighbour; false when it does not move.</summary>
    internal bool Move(string key, int delta)
    {
        if (!CanMove(key, delta)) return false;
        int index = order.IndexOf(key);
        (order[index], order[index + delta]) = (order[index + delta], order[index]);
        return true;
    }

    /// <summary>Back to the default order with nothing pinned.</summary>
    internal void Reset()
    {
        order.Clear();
        order.AddRange(defaults);
        pinned.Clear();
    }
}
