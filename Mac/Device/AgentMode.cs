// Our own (odd/tasks/agent-gateway.md S16, T4 verification D1/D8): the app side of agent mode. Turning it on keeps the
// grant in memory and serves it over the private socket (AgentGrantChannel.cs); turning it off or closing the app stops
// serving. Startup removes a socket left by an app that died and the file the first T4 version wrote. While it is on,
// the app lists the agent's journal entries written since it started.
using System.Text.Json;

namespace Gp200.Replica;

/// <summary>One agent write read from the gateway journal (entrada.json).</summary>
internal sealed record AgentActionEntry(string Id, string Tool, string Position, string BeforeName, string NewName, string Status, string? Approval, DateTime Created);

internal sealed class AgentMode(string lockPath)
{
    static string? overrideJournal;

    /// <summary>~/Documents/GP200 Respaldos/agente/diario (the gateway's journal); tests set another folder.</summary>
    internal static string DefaultJournal
    {
        get => overrideJournal ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 Respaldos", "agente", "diario");
        set => overrideJournal = value;
    }

    /// <summary>The private directory holding the socket, next to pedal.lock.</summary>
    internal string ChannelDirectory => AgentGrantChannel.DirectoryNextTo(lockPath);
    internal string SocketPath => AgentGrantChannel.SocketIn(ChannelDirectory);
    /// <summary>The grant file of the first T4 version: never trusted, deleted at startup.</summary>
    internal string LegacyGrantPath => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(lockPath))!, AgentGrants.LegacyFileName);
    internal string JournalRoot { get; set; } = DefaultJournal;

    internal bool IsOn => Grant is not null;
    internal AgentGrant? Grant { get; private set; }
    AgentGrantServer? server;
    int firstSequence = int.MaxValue;

    /// <summary>
    /// Serves the grant for <paramref name="actions"/> on <paramref name="slots"/>; throws when it cannot (including
    /// InvalidOperationException when another app already serves one).
    /// </summary>
    internal void Start(IReadOnlyList<string> actions, IReadOnlyList<SlotRange> slots)
    {
        if (actions.Count == 0 || actions.Any(a => !AgentActions.All.Contains(a)))
            throw new ArgumentException("elige al menos un grupo de acciones");
        if (slots.Count == 0 || slots.Any(s => !s.Valid)) throw new ArgumentException("posiciones no válidas");
        Stop();
        var grant = new AgentGrant(AgentGrants.Version, [.. actions], [.. slots], DateTime.UtcNow);
        firstSequence = LastSequence() + 1;
        server = AgentGrantServer.Start(ChannelDirectory, () => Grant);
        Grant = grant;
    }

    /// <summary>Stops serving the grant and ends the mode.</summary>
    internal void Stop()
    {
        Grant = null;
        server?.Dispose();
        server = null;
        firstSequence = int.MaxValue;
    }

    /// <summary>Startup: deletes the legacy grant file and a socket nobody serves any more; true when it deleted something.</summary>
    internal bool ClearStale()
    {
        bool deleted = false;
        try
        {
            if (File.Exists(LegacyGrantPath)) { File.Delete(LegacyGrantPath); deleted = true; }
            if (!IsOn && Path.Exists(SocketPath) && Directory.Exists(ChannelDirectory))
            {
                // Only under the channel lock (R5): a live app holds it, so its socket is never deleted here.
                using var channelLock = AgentGrantChannel.TryLock(ChannelDirectory);
                if (channelLock is not null && !AgentGrantChannel.Serving(SocketPath)) { File.Delete(SocketPath); deleted = true; }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return deleted;
    }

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
