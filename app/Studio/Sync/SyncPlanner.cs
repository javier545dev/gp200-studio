// odd/tasks/roadmap-songs-live.md S9 / T12: the status of every pending change against what the pedal holds now. Pure (a snapshot
// value in, evaluations out): it never opens MIDI, so the view, the runner and the tests all share it.
namespace Gp200.Replica;

/// <summary>Unchecked = not compared with the pedal yet (offline). Conflict = the pedal content changed since the item was queued
/// (needs an explicit overwrite). Invalid = it cannot be sent as it is.</summary>
internal enum SyncStatus { Unchecked, Ready, Conflict, Invalid }

/// <summary>An item with its status: <see cref="Target"/> in the user's words ("03-C", "NAM 05"), a before/after
/// <see cref="Summary"/> and, unless it is ready, the <see cref="Reason"/>.</summary>
internal sealed record SyncEvaluation(SyncItem Item, SyncStatus Status, string Target, string Summary, string Reason);

internal static class SyncPlanner
{
    static string F(string spanish, params object[] args) => string.Format(MacText.T(spanish), args);

    internal static int SlotCount(SyncKind kind) => kind switch
    {
        SyncKind.Preset => 256, SyncKind.Drum => 100, SyncKind.Ir => 20, SyncKind.SnapTone => 10, SyncKind.Nam => 32, _ => 0,
    };

    /// <summary>The kinds an evaluation (and so the snapshot behind it) needs to know about.</summary>
    internal static IReadOnlyCollection<SyncKind> KindsOf(IEnumerable<SyncItem> items) => [.. items.Select(i => i.Kind).Distinct()];

    /// <summary>One evaluation per item, in the given order. <paramref name="pedal"/> null = offline (nothing to compare with).</summary>
    internal static IReadOnlyList<SyncEvaluation> Evaluate(IReadOnlyList<SyncItem> items, PedalSnapshot? pedal) => [.. items.Select(item => Evaluate(item, pedal))];

    static SyncEvaluation Evaluate(SyncItem item, PedalSnapshot? pedal)
    {
        string target = Target(item);
        SyncEvaluation Make(SyncStatus status, string summary, string reason = "") => new(item, status, target, summary, reason);
        string plain = item.Kind == SyncKind.Setting ? item.Name : F("«{0}» → {1}", item.Name, target);

        if (item.Problem is { } problem) return Make(SyncStatus.Invalid, plain, problem);
        if (pedal?.Unsupported is { } unsupported && unsupported.TryGetValue(item.Kind, out var reason)) return Make(SyncStatus.Invalid, plain, reason);
        if (StaticProblem(item) is { } bad) return Make(SyncStatus.Invalid, plain, bad);
        if (item.Scenes is not null && pedal?.ScenesUnsupported is { } noScenes) return Make(SyncStatus.Invalid, plain, noScenes);
        if (pedal?.Unreadable is { } unreadable && unreadable.TryGetValue(item.Kind, out var readFailure)) return Make(SyncStatus.Invalid, plain, readFailure);
        if (pedal is null) return Make(SyncStatus.Unchecked, plain, MacText.T("Conecta la GP-200 para revisar este cambio."));

        return item.Kind switch
        {
            SyncKind.Preset => Preset(item, pedal, Make),
            SyncKind.Ir => Resource(item, pedal.Ir, MacText.T("el inventario de IR"), target, Make),
            SyncKind.SnapTone => Resource(item, pedal.SnapTone, MacText.T("el inventario de SnapTone"), target, Make),
            SyncKind.Nam => Resource(item, pedal.Nam, MacText.T("el inventario de NAM"), target, Make),
            SyncKind.Setting => Setting(item, pedal, Make),
            _ => Make(SyncStatus.Ready, plain),
        };
    }

    // ---------- what is wrong whatever the pedal holds ----------

    static string? StaticProblem(SyncItem item)
    {
        if (item.Kind == SyncKind.Setting)
        {
            var definition = DeviceSettings.Globals.FirstOrDefault(g => g.Selector == item.Slot);
            if (definition is null) return F("El ajuste {0} no existe en la GP-200.", item.Slot);
            if (item.Value is not int value || value < definition.Minimum || value > definition.Maximum)
                return F("El valor {0} está fuera del rango de «{1}» ({2} a {3}).", item.Value?.ToString() ?? "?", definition.Name, definition.Minimum, definition.Maximum);
            return null;
        }
        int slots = SlotCount(item.Kind);
        int first = item.Kind == SyncKind.Preset ? 0 : 1;
        if (item.Slot < first || item.Slot > first + slots - 1)
            return F("La posición {0} no existe: va de {1} a {2}.", item.Slot, first, first + slots - 1);
        if (item.Kind == SyncKind.Nam && !NamLoader.ValidName(item.Name))
            return F("El nombre «{0}» no sirve para un NAM: 1 a 16 letras, números, espacio, _ o -.", item.Name);
        return null;
    }

    // ---------- against the pedal ----------

    static SyncEvaluation Preset(SyncItem item, PedalSnapshot pedal, Func<SyncStatus, string, string, SyncEvaluation> make)
    {
        string position = BankService.Position(item.Slot);
        if (pedal.Presets is not { Count: 256 } slots) return make(SyncStatus.Invalid, F("«{0}» → {1}", item.Name, position), MacText.T("No se pudo leer la lista de presets de la GP-200."));
        var now = slots[item.Slot];
        string scenes = item.Scenes is null ? "" : MacText.T(" + escenas");
        string summary = F("«{0}» → {1}", item.Name, position) + scenes + (now.Empty ? " " + MacText.T("(ranura vacía)") : " " + F("(reemplaza «{0}»)", now.Name));
        // "empty" is stored for a slot that held nothing (the pedal's cleared preset has a hash of its own); any other fingerprint is the slot's SHA-256.
        if (item.Fingerprint is { } queued && (SyncFingerprint.WasEmpty(queued) ? !now.Empty : queued != now.Fingerprint))
        {
            string was = SyncFingerprint.WasEmpty(queued) ? MacText.T("vacía") : item.PedalName is { Length: > 0 } name ? $"«{name}»" : MacText.T("otro contenido");
            string is_ = now.Empty ? MacText.T("vacía") : $"«{now.Name}»";
            return make(SyncStatus.Conflict, summary, F("{0} cambió desde que se puso en cola: ahora {1} (antes {2}).", position, is_, was));
        }
        return make(SyncStatus.Ready, summary, "");
    }

    static SyncEvaluation Resource(SyncItem item, IReadOnlyList<SyncResourceSlot>? slots, string inventory, string target, Func<SyncStatus, string, string, SyncEvaluation> make)
    {
        string summary = F("«{0}» → {1}", item.Name, target);
        int index = item.Slot - 1;
        if (slots is null || index >= slots.Count) return make(SyncStatus.Invalid, summary, F("No se pudo leer {0} de la GP-200.", inventory));
        var now = slots[index];
        summary += now.Occupied ? " " + F("(reemplaza «{0}»)", now.Name) : " " + MacText.T("(ranura vacía)");
        if (item.Fingerprint is { } queued)
        {
            if (SyncFingerprint.WasEmpty(queued) && now.Occupied)
                return make(SyncStatus.Invalid, summary, F("{0} estaba vacía al ponerlo en cola y ahora tiene «{1}»: no se sobrescribe sin revisarlo.", target, now.Name));
            if (!SyncFingerprint.SameResource(queued, now))
            {
                string was = SyncFingerprint.ResourceName(queued) is { } name ? $"«{name}»" : MacText.T("otro contenido");
                string is_ = now.Occupied ? $"«{now.Name}»" : MacText.T("vacía");
                return make(SyncStatus.Conflict, summary, F("{0} cambió desde que se puso en cola: ahora {1} (antes {2}).", target, is_, was));
            }
        }
        return make(SyncStatus.Ready, summary, "");
    }

    static SyncEvaluation Setting(SyncItem item, PedalSnapshot pedal, Func<SyncStatus, string, string, SyncEvaluation> make)
    {
        var definition = DeviceSettings.Globals.First(g => g.Selector == item.Slot);
        string Show(int value) => definition.Choices is { } choices && value - definition.Minimum is int at && at >= 0 && at < choices.Length ? choices[at] : value.ToString();
        string after = Show(item.Value!.Value);
        if (pedal.Globals is not { } globals || !globals.TryGetValue(item.Slot, out int current))
            return make(SyncStatus.Invalid, $"{definition.Name}: → {after}", MacText.T("No se pudieron leer los ajustes globales de la GP-200."));
        string summary = $"{definition.Name}: {Show(current)} → {after}";
        if (SyncFingerprint.SettingValue(item.Fingerprint) is int queued && queued != current)
            return make(SyncStatus.Conflict, summary, F("«{0}» cambió desde que se puso en cola: ahora {1} (antes {2}).", definition.Name, Show(current), Show(queued)));
        return make(SyncStatus.Ready, summary, "");
    }

    // ---------- wording ----------

    /// <summary>The target in the user's words: "03-C", "IR 07", "NAM 05", "Batería 12", or a global setting's name.</summary>
    internal static string Target(SyncItem item) => item.Kind switch
    {
        SyncKind.Preset => item.Slot is >= 0 and < 256 ? BankService.Position(item.Slot) : F("Slot {0}", item.Slot),
        SyncKind.Ir => $"IR {item.Slot:00}",
        SyncKind.SnapTone => $"SnapTone {item.Slot:00}",
        SyncKind.Nam => $"NAM {item.Slot:00}",
        SyncKind.Drum => $"{MacText.T("Batería")} {item.Slot:00}",
        _ => DeviceSettings.Globals.FirstOrDefault(g => g.Selector == item.Slot)?.Name ?? F("Ajuste {0}", item.Slot),
    };
}
