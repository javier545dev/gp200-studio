// Our own (odd/tasks/agent-gateway.md S16): agent mode. While the app's "Modo agente" switch is on, the app writes a
// grant next to pedal.lock naming the action groups and preset positions the human allows, plus the app's pid and
// process start time. The gateway reads it on every write and skips the per-write macOS dialog only when the grant is
// valid (file present and parseable, the app process alive with the same start time, the action allowed, every touched
// slot inside the ranges). Anything else falls back to the dialog: the grant can only fail closed.
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gp200.Replica;

/// <summary>An inclusive range of preset slots, 0 (01-A) to 255 (64-D).</summary>
internal sealed record SlotRange(int From, int To)
{
    internal bool Valid => From is >= 0 and <= 255 && To is >= 0 and <= 255 && From <= To;
    internal bool Contains(int slot) => slot >= From && slot <= To;
}

/// <summary>The grant file the app writes while agent mode is on.</summary>
internal sealed record AgentGrant(int Version, IReadOnlyList<string> Actions, IReadOnlyList<SlotRange> Slots, int Pid, long ProcessStart, DateTime Created);

/// <summary>The four action groups the human can allow, and the gateway tools each one covers.</summary>
internal static class AgentActions
{
    internal const string Edit = "edit", Write = "write", Bank = "bank", Resources = "resources";
    internal static readonly string[] All = [Edit, Write, Bank, Resources];

    static readonly Dictionary<string, string> Groups = new(StringComparer.Ordinal)
    {
        ["edit_preset"] = Edit, ["reorder_chain"] = Edit, ["write_scene"] = Edit,
        ["write_preset"] = Write, ["rename_preset"] = Write,
        ["swap_presets"] = Bank, ["move_preset"] = Bank, ["save_drum_pattern"] = Bank,
        // upload_ir only into an empty slot: an overwrite cannot be undone, so it always keeps the dialog.
        ["upload_ir"] = Resources, ["set_setting"] = Resources, ["set_footswitch"] = Resources,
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
    internal const string FileName = "agent-grant.json";
    /// <summary>The text journaled for a write the grant approved (no dialog was shown).</summary>
    internal const string ApprovedByGrant = "aprobado por permiso";
    internal const string ApprovedInDialog = "aprobado en el diálogo";

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>The grant next to the given pedal.lock.</summary>
    internal static string PathNextTo(string lockPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(lockPath))!, FileName);

    /// <summary>The start time of a live process in Unix milliseconds (UTC); null when it does not exist or ended.</summary>
    internal static long? ProcessStartOf(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.HasExited) return null;
            return new DateTimeOffset(process.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Writes the grant atomically (temporary file, then rename over the old one).</summary>
    internal static void Write(string path, AgentGrant grant)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + $".{Environment.ProcessId}.tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(grant, Options));
        File.Move(temporary, path, true);
    }

    internal static AgentGrant? Read(string path)
    {
        try { return JsonSerializer.Deserialize<AgentGrant>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return null; }
    }

    /// <summary>Deletes the grant; false when it could not be deleted.</summary>
    internal static bool Delete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Why the grant does not belong to a live process (null when it does).</summary>
    static string? Dead(AgentGrant grant, Func<int, long?> startOf) =>
        startOf(grant.Pid) is { } start && start == grant.ProcessStart ? null : "la app que dio el permiso ya no está abierta";

    /// <summary>
    /// Null when a valid grant at <paramref name="path"/> covers <paramref name="tool"/> on every slot in
    /// <paramref name="slots"/>; otherwise why the dialog is still needed. Never throws: any doubt is a refusal.
    /// </summary>
    internal static string? Refusal(string path, string tool, IReadOnlyCollection<int> slots, Func<int, long?> startOf)
    {
        try
        {
            if (AgentActions.GroupOf(tool) is not { } group) return $"{tool} siempre pide confirmación";
            if (!File.Exists(path)) return "no hay modo agente activo";
            if (Read(path) is not { } grant) return "el permiso no se puede leer";
            if (grant.Version != Version || grant.Actions is null || grant.Slots is null || grant.Pid <= 0 || grant.Slots.Any(r => r is null || !r.Valid))
                return "el permiso no es válido";
            if (Dead(grant, startOf) is { } dead) return dead;
            if (!grant.Actions.Contains(group, StringComparer.Ordinal)) return $"el permiso no incluye {tool}";
            foreach (int slot in slots)
                if (!grant.Slots.Any(range => range.Contains(slot))) return $"la posición {BankService.Position(slot)} está fuera del permiso";
            return null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return "no se pudo comprobar el permiso: " + e.Message;
        }
    }

    /// <summary>Deletes a grant left by an app that is no longer running (or an unreadable one); true when it deleted one.</summary>
    internal static bool ClearStale(string path, Func<int, long?> startOf)
    {
        if (!File.Exists(path)) return false;
        if (Read(path) is { Pid: > 0 } grant && Dead(grant, startOf) is null) return false;
        return Delete(path);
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
