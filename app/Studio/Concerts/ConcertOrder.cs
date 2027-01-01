// Our own (odd/tasks/concert-mode.md T5, S6): the show follows the pedal, and the pedal's Patch + only walks the concert when the slots of the songs
// are consecutive in concert order. This finds where they are not, so the "Conciertos" area can warn (a warning only: saving and loading stay allowed).
using Gp200.Ai.Concert;

namespace Gp200.Replica.Concerts;

internal static class ConcertOrder
{
    /// <summary>The steps of the concert that Patch + would not take, as "20-B -> 21-D" (a slot that is not the previous one plus one), in concert order.</summary>
    internal static IReadOnlyList<string> Breaks(ConcertPlan plan)
    {
        var breaks = new List<string>();
        for (int i = 1; i < plan.Songs.Count; i++)
            if (plan.Songs[i].Slot != plan.Songs[i - 1].Slot + 1)
                breaks.Add($"{plan.Songs[i - 1].Position} -> {plan.Songs[i].Position}");
        return breaks;
    }

    /// <summary>"Patch + no recorrerá el concierto en orden: 20-B -> 21-D." or null when every step is consecutive.</summary>
    internal static string? Warning(ConcertPlan plan) =>
        Breaks(plan) is { Count: > 0 } breaks ? string.Format(MacText.T("Patch + no recorrerá el concierto en orden: {0}."), string.Join(", ", breaks)) : null;
}
