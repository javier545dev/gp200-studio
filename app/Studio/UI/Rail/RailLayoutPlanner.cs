// Rail overflow (odd/tasks/studio-rail-overflow.md S1): which top-group areas fit and which go to the "…" menu.
// Pure arithmetic over heights, no controls, so it is tested without a window.
namespace Gp200.Replica;

/// <summary>One top-group rail item as the planner sees it: its key, its height (the rule after it included) and whether it is pinned.</summary>
internal readonly record struct RailItem(string Key, double Height, bool Pinned);

/// <summary>The planner's answer: keys in user order, split into what the rail shows and what the "…" menu lists.</summary>
internal sealed record RailPlan(IReadOnlyList<string> Visible, IReadOnlyList<string> Overflow, bool SelectedHidden)
{
    /// <summary>True when the "…" button is needed (something does not fit).</summary>
    internal bool ShowMore => Overflow.Count > 0;
}

internal static class RailLayoutPlanner
{
    /// <summary>
    /// Splits <paramref name="items"/> (user order) for <paramref name="available"/> px of room, items separated by
    /// <paramref name="spacing"/>. Everything fits: no "…". Otherwise the "…" button (<paramref name="moreHeight"/>) takes
    /// its room first, pinned items are kept whatever the room (never overflow), and the rest fill the remaining room in
    /// order; the first one that does not fit starts the overflow, so the menu keeps the user order. The selected area is
    /// never moved: when it overflows it is reported by <see cref="RailPlan.SelectedHidden"/>.
    /// </summary>
    internal static RailPlan Plan(IReadOnlyList<RailItem> items, double available, double moreHeight, double spacing, string? selectedKey)
    {
        // Every item carries its trailing gap: the last visible one is then separated from "…" by the same gap.
        double total = items.Sum(item => item.Height + spacing) - (items.Count > 0 ? spacing : 0);
        if (total <= available) return new RailPlan([.. items.Select(item => item.Key)], [], false);

        double budget = available - moreHeight;
        double used = items.Where(item => item.Pinned).Sum(item => item.Height + spacing);
        var shown = new bool[items.Count];
        bool stopped = false;
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Pinned) shown[i] = true;
            else if (!stopped && used + item.Height + spacing <= budget)
            {
                shown[i] = true;
                used += item.Height + spacing;
            }
            else stopped = true;
        }
        var visible = new List<string>();
        var overflow = new List<string>();
        for (int i = 0; i < items.Count; i++) (shown[i] ? visible : overflow).Add(items[i].Key);
        if (overflow.Count == 0) return new RailPlan(visible, [], false); // everything pinned: nothing to hide
        return new RailPlan(visible, overflow, selectedKey is not null && overflow.Contains(selectedKey));
    }
}
