// Our own (odd/tasks/agent-gateway.md S16, T4 verification D1): agent mode. While the app's "Modo agente" switch is on,
// the app keeps a grant in memory naming the action groups and preset positions the human allows, and serves it over a
// Unix domain socket (AgentGrantChannel.cs). The gateway asks for it on every guarded write and skips the per-write
// macOS dialog only when the peer is verified to be the GP200 app and the grant covers the action and every touched
// slot. No file is ever an authority: anything else falls back to the dialog, so the grant can only fail closed.
using System.Text.RegularExpressions;

namespace Gp200.Replica;

/// <summary>An inclusive range of preset slots, 0 (01-A) to 255 (64-D).</summary>
internal sealed record SlotRange(int From, int To)
{
    internal bool Valid => From is >= 0 and <= 255 && To is >= 0 and <= 255 && From <= To;
    internal bool Contains(int slot) => slot >= From && slot <= To;
}

/// <summary>The grant the app serves while agent mode is on (held in memory, never read from a file).</summary>
internal sealed record AgentGrant(int Version, IReadOnlyList<string> Actions, IReadOnlyList<SlotRange> Slots, DateTime Created);

/// <summary>The four action groups the human can allow, and the gateway tools each one covers.</summary>
internal static class AgentActions
{
    internal const string Edit = "edit", Write = "write", Bank = "bank", Resources = "resources";
    internal static readonly string[] All = [Edit, Write, Bank, Resources];

    static readonly Dictionary<string, string> Groups = new(StringComparer.Ordinal)
    {
        ["edit_preset"] = Edit, ["reorder_chain"] = Edit, ["write_scene"] = Edit,
        // create_scenes (odd/tasks/gateway-create-scenes.md L9): the user put it in the edit group; its undo still asks.
        ["create_scenes"] = Edit,
        // set_block_model / set_block_resource (odd/tasks/gateway-presets-resources.md S6): edits of the stored preset like edit_preset; a plan that
        // clears Scenes or restarts assignments carries a warning, so those still show the dialog.
        ["set_block_model"] = Edit, ["set_block_resource"] = Edit,
        ["write_preset"] = Write, ["rename_preset"] = Write,
        // load_song (odd/tasks/roadmap-songs-live.md T1): it writes a preset (and its Scenes), so it is a write; overwriting a non-empty slot
        // carries a warning with the overwritten name, so that case always shows the dialog.
        ["load_song"] = Write,
        // load_setlist (roadmap-songs-live T2): load_song for consecutive slots. It writes presets from song files (it creates content, it does not
        // reorder existing presets as the bank group does) and the grant's slot ranges already bound every slot it touches. Overwriting any
        // non-empty slot carries a warning naming each overwritten preset, so that case always shows the dialog.
        ["load_setlist"] = Write,
        ["swap_presets"] = Bank, ["move_preset"] = Bank, ["save_drum_pattern"] = Bank,
        // upload_ir only into an empty slot: an overwrite cannot be undone, so it always keeps the dialog.
        // upload_nam is in the group too (S6), but no NAM upload can be undone (the editor cannot read or delete a NAM), so the "cannot be
        // undone -> dialog" rule keeps the dialog for empty and occupied slots alike until the editor can delete a NAM.
        ["upload_ir"] = Resources, ["upload_nam"] = Resources, ["set_setting"] = Resources, ["set_footswitch"] = Resources,
    };

    /// <summary>The group a tool belongs to; null for tools a grant never approves (undo, upload_snaptone...).</summary>
    internal static string? GroupOf(string tool) => Groups.GetValueOrDefault(tool);

    /// <summary>The Spanish label shown in the app (translated with MacText).</summary>
    internal static string Label(string group) => group switch
    {
        Edit => "Editar parámetros, cadena y escenas",
        Write => "Escribir presets y renombrar",
        Bank => "Intercambiar y mover presets, guardar patrones de batería",
        Resources => "Subir IR a ranuras vacías y cambiar ajustes y footswitch",
        _ => group,
    };
}

internal static class AgentGrants
{
    internal const int Version = 1;
    /// <summary>The file the first T4 version wrote; never trusted, only deleted at startup when found.</summary>
    internal const string LegacyFileName = "agent-grant.json";
    /// <summary>The text journaled for a write the grant approved (no dialog was shown).</summary>
    internal const string ApprovedByGrant = "aprobado por permiso";
    internal const string ApprovedInDialog = "aprobado en el diálogo";

    /// <summary>Why <paramref name="grant"/> is not a usable grant (null when it is).</summary>
    internal static string? Invalid(AgentGrant? grant) =>
        grant is null ? "no hay modo agente activo"
        : grant.Version != Version || grant.Actions is null || grant.Slots is null || grant.Slots.Count == 0 || grant.Slots.Any(r => r is null || !r.Valid)
            ? "el permiso no es válido" : null;

    /// <summary>
    /// Null when <paramref name="grant"/> covers <paramref name="tool"/> on every slot in <paramref name="slots"/>;
    /// otherwise why the dialog is still needed. Never throws: any doubt is a refusal.
    /// </summary>
    internal static string? Refusal(AgentGrant? grant, string tool, IReadOnlyCollection<int> slots)
    {
        try
        {
            if (AgentActions.GroupOf(tool) is not { } group) return $"{tool} siempre pide confirmación";
            if (Invalid(grant) is { } invalid) return invalid;
            if (!grant!.Actions.Contains(group, StringComparer.Ordinal)) return $"el permiso no incluye {tool}";
            foreach (int slot in slots)
                if (!grant.Slots.Any(range => range.Contains(slot))) return $"la posición {BankService.Position(slot)} está fuera del permiso";
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return "no se pudo comprobar el permiso: " + e.Message;
        }
    }

    static readonly Regex PositionPattern = new(@"^(\d{1,2})-([A-Da-d])$", RegexOptions.CultureInvariant);

    static int ParsePosition(string text)
    {
        var match = PositionPattern.Match(text.Trim());
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out int bank) || bank is < 1 or > 64)
            throw new FormatException(text.Trim());
        return (bank - 1) * 4 + (char.ToUpperInvariant(match.Groups[2].Value[0]) - 'A');
    }

    /// <summary>Parses "01-A..64-D, 10-B" (positions, ".." for a range); FormatException names the bad part.</summary>
    internal static IReadOnlyList<SlotRange> ParseRanges(string text)
    {
        var ranges = new List<SlotRange>();
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] ends = part.Split("..", StringSplitOptions.TrimEntries);
            if (ends.Length is < 1 or > 2) throw new FormatException(part);
            var range = new SlotRange(ParsePosition(ends[0]), ParsePosition(ends[^1]));
            if (!range.Valid) throw new FormatException(part);
            ranges.Add(range);
        }
        if (ranges.Count == 0) throw new FormatException(text);
        return ranges;
    }

    /// <summary>The ranges as the app shows them ("01-A..64-D").</summary>
    internal static string FormatRanges(IEnumerable<SlotRange> ranges) =>
        string.Join(", ", ranges.Select(r => r.From == r.To ? BankService.Position(r.From) : $"{BankService.Position(r.From)}..{BankService.Position(r.To)}"));
}
