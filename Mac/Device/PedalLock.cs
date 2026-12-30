// Our own (odd/tasks/agent-gateway.md S5): the app and the agent gateway never talk to the pedal at the same time (two
// programs sharing it dropped the session). Whoever is connected holds a small lock file with its pid; a lock whose
// pid is gone is ignored, so a crash never blocks the pedal.
using System.Text.Json;

namespace Gp200.Replica;

/// <summary>Who holds the pedal. Pid 0: a lock file that could not be read yet (being written).</summary>
internal sealed record PedalLockHolder(int Pid, string Owner, DateTime Since);

internal sealed class PedalLock(string path, Func<int, bool>? isAlive = null)
{
    internal const string App = "app", Gateway = "gateway";
    internal const string PathVariable = "GP200_PEDAL_LOCK";
    internal const string BusyByAgent = "Pedal en uso por un agente";
    internal const string BusyByOther = "Pedal en uso por otro programa";
    /// <summary>An unreadable lock older than this is a leftover, not a write in progress.</summary>
    static readonly TimeSpan UnreadableGrace = TimeSpan.FromSeconds(5);
    static string? overridePath;

    /// <summary>~/Library/Application Support/GP200 Replica/pedal.lock.</summary>
    internal static string UserPath => System.IO.Path.Combine(AppPaths.Root, "pedal.lock");

    /// <summary>The value set here (tests), else GP200_PEDAL_LOCK, else <see cref="UserPath"/>.</summary>
    internal static string DefaultPath
    {
        get => !string.IsNullOrWhiteSpace(overridePath) ? overridePath
            : Environment.GetEnvironmentVariable(PathVariable) is { Length: > 0 } env && !string.IsNullOrWhiteSpace(env) ? env
            : UserPath;
        set => overridePath = value;
    }

    internal PedalLock() : this(DefaultPath) { }

    internal string Path => path;
    /// <summary>This process (tests set another one).</summary>
    internal int Pid { get; init; } = Environment.ProcessId;

    internal static string BusyText(PedalLockHolder holder) => holder.Owner == Gateway ? BusyByAgent : BusyByOther;

    /// <summary>Takes the pedal for <paramref name="owner"/>; false with the live holder when another process has it.</summary>
    internal bool TryAcquire(string owner, out PedalLockHolder? holder)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            holder = ForeignHolder();
            if (holder is not null) return false;
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                if (File.Exists(path)) File.Delete(path); // stale, unreadable leftover or our own
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                JsonSerializer.Serialize(stream, new PedalLockHolder(Pid, owner, DateTime.UtcNow));
                return true;
            }
            catch (IOException) { /* another process created it between the check and the create: look again */ }
        }
        holder = ForeignHolder() ?? new PedalLockHolder(0, "", DateTime.UtcNow);
        return false;
    }

    /// <summary>The other live process holding the pedal, or null when it is free, stale or ours.</summary>
    internal PedalLockHolder? ForeignHolder()
    {
        FileInfo file = new(path);
        if (!file.Exists) return null;
        PedalLockHolder? stored;
        try { stored = JsonSerializer.Deserialize<PedalLockHolder>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { stored = null; }
        if (stored is null || stored.Pid <= 0)
            return DateTime.UtcNow - file.LastWriteTimeUtc < UnreadableGrace ? new PedalLockHolder(0, "", file.LastWriteTimeUtc) : null;
        if (stored.Pid == Pid || !(isAlive ?? ProcessAlive)(stored.Pid)) return null;
        return stored;
    }

    /// <summary>Deletes the lock only when this process holds it.</summary>
    internal void Release()
    {
        try
        {
            if (!File.Exists(path)) return;
            var stored = JsonSerializer.Deserialize<PedalLockHolder>(File.ReadAllText(path));
            if (stored?.Pid == Pid) File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    static bool ProcessAlive(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }
}
