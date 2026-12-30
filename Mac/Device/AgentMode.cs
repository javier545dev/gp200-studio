// Our own (odd/tasks/agent-gateway.md S16): the app side of agent mode. Turning it on writes the grant (see
// AgentGrant.cs) with this process's pid and start time; turning it off, closing the app, or starting a new app over a
// dead one's grant deletes it. While it is on, the app lists the agent's journal entries written since it started.
using System.Text.Json;

namespace Gp200.Replica;

/// <summary>One agent write read from the gateway journal (entrada.json).</summary>
internal sealed record AgentActionEntry(string Id, string Tool, string Position, string BeforeName, string NewName, string Status, string? Approval, DateTime Created);

internal sealed class AgentMode(string grantPath)
{
    static string? overrideJournal;

    /// <summary>~/Documents/GP200 Respaldos/agente/diario (the gateway's journal); tests set another folder.</summary>
    internal static string DefaultJournal
    {
        get => overrideJournal ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 Respaldos", "agente", "diario");
        set => overrideJournal = value;
    }

    internal string GrantPath => grantPath;
    internal string JournalRoot { get; set; } = DefaultJournal;
    /// <summary>This process (tests set another one).</summary>
    internal int Pid { get; init; } = Environment.ProcessId;
    internal Func<int, long?> StartOf { get; init; } = AgentGrants.ProcessStartOf;

    internal bool IsOn => Grant is not null;
    internal AgentGrant? Grant { get; private set; }
    int firstSequence = int.MaxValue;

    /// <summary>Writes the grant for <paramref name="actions"/> on <paramref name="slots"/> (throws when it cannot).</summary>
    internal void Start(IReadOnlyList<string> actions, IReadOnlyList<SlotRange> slots)
    {
        if (actions.Count == 0 || actions.Any(a => !AgentActions.All.Contains(a)))
            throw new ArgumentException("elige al menos un grupo de acciones");
        if (slots.Count == 0 || slots.Any(s => !s.Valid)) throw new ArgumentException("posiciones no válidas");
        long start = StartOf(Pid) ?? throw new InvalidOperationException("no se pudo leer la hora de inicio de la app");
        var grant = new AgentGrant(AgentGrants.Version, [.. actions], [.. slots], Pid, start, DateTime.UtcNow);
        firstSequence = LastSequence() + 1;
        AgentGrants.Write(grantPath, grant);
        Grant = grant;
    }

    /// <summary>Deletes this app's grant (never another live app's) and ends the mode.</summary>
    internal void Stop()
    {
        if (File.Exists(grantPath) && (AgentGrants.Read(grantPath) is not { } stored || stored.Pid == Pid))
            AgentGrants.Delete(grantPath);
        Grant = null;
        firstSequence = int.MaxValue;
    }

    /// <summary>Startup: deletes a grant left by an app that is not running any more.</summary>
    internal bool ClearStale() => AgentGrants.ClearStale(grantPath, StartOf);

    static int Sequence(string folder)
    {
        string name = Path.GetFileName(folder);
        return name.Length > 6 && name[6] == '-' && int.TryParse(name.AsSpan(0, 6), System.Globalization.NumberStyles.None, null, out int n) ? n : 0;
    }

    int LastSequence() => Directory.Exists(JournalRoot) ? Directory.GetDirectories(JournalRoot).Select(Sequence).DefaultIfEmpty(0).Max() : 0;

    /// <summary>The agent's journal entries since the mode started, newest first (unreadable ones are skipped).</summary>
    internal IReadOnlyList<AgentActionEntry> Actions()
    {
        if (!IsOn || !Directory.Exists(JournalRoot)) return [];
        var list = new List<(int, AgentActionEntry)>();
        foreach (string folder in Directory.GetDirectories(JournalRoot))
        {
            int sequence = Sequence(folder);
            if (sequence < firstSequence) continue;
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "entrada.json")));
                var root = json.RootElement;
                string Text(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
                list.Add((sequence, new AgentActionEntry(Path.GetFileName(folder), Text("Tool") is { Length: > 0 } tool ? tool : Text("Kind"), Text("Position"),
                    Text("BeforeName"), Text("NewName"), Text("Status"), Text("Approval") is { Length: > 0 } approval ? approval : null,
                    root.TryGetProperty("Created", out var created) && created.TryGetDateTime(out var when) ? when : default)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return [.. list.OrderByDescending(item => item.Item1).Select(item => item.Item2)];
    }
}
