// Our own (odd/tasks/agent-gateway.md S5): the app and the agent gateway never talk to the pedal at the same time (two
// programs sharing it dropped the session). Whoever is connected keeps pedal.lock open with FileShare.None, which .NET
// maps to an exclusive flock(2) on macOS: taking it is atomic (no check-then-create race) and the kernel drops it when
// the holder exits or crashes, so there is no stale-pid guessing. The lock file is never deleted. Who holds it (pid,
// app/gateway) is written next to it in pedal.lock.owner, read only to explain a refusal.
using System.Text.Json;

namespace Gp200.Replica;

/// <summary>Who holds the pedal. Pid 0: a holder that has not written its name yet.</summary>
internal sealed record PedalLockHolder(int Pid, string Owner, DateTime Since);

internal sealed class PedalLock(string path) : IDisposable
{
    internal const string App = "app", Gateway = "gateway";
    internal const string PathVariable = "GP200_PEDAL_LOCK";
    internal const string BusyByAgent = "Pedal en uso por un agente";
    internal const string BusyByOther = "Pedal en uso por otro programa";
    static string? overridePath;
    readonly object gate = new();
    FileStream? held;
    string? heldBy;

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

    /// <summary>This instance holds the pedal now.</summary>
    internal bool IsHeld { get { lock (gate) return held is not null; } }

    internal string OwnerPath => path + ".owner";

    /// <summary>Takes the pedal for <paramref name="owner"/>; false with the holder when another one has it.</summary>
    internal bool TryAcquire(string owner, out PedalLockHolder? holder)
    {
        lock (gate)
        {
            holder = null;
            if (held is not null)
            {
                if (heldBy != owner) WriteOwner(owner);
                return true;
            }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            // A ForeignHolder probe from another program holds the lock for a moment: try again briefly.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    held = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    break;
                }
                catch (IOException) when (attempt < 2) { Thread.Sleep(15); }
                catch (IOException)
                {
                    holder = ReadOwner();
                    return false;
                }
            }
            WriteOwner(owner);
            return true;
        }
    }

    /// <summary>The other instance holding the pedal, or null when it is free or this instance holds it.</summary>
    internal PedalLockHolder? ForeignHolder()
    {
        lock (gate)
        {
            if (held is not null) return null;
            try
            {
                using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return null;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (IOException) { return ReadOwner(); }
            catch (UnauthorizedAccessException) { return ReadOwner(); }
        }
    }

    /// <summary>Gives the pedal back when this instance holds it (closing the file drops the kernel lock).</summary>
    internal void Release()
    {
        lock (gate)
        {
            if (held is null) return;
            try { File.Delete(OwnerPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            held.Dispose();
            held = null;
            heldBy = null;
        }
    }

    public void Dispose() => Release();

    void WriteOwner(string owner)
    {
        var info = JsonSerializer.SerializeToUtf8Bytes(new PedalLockHolder(Pid, owner, DateTime.UtcNow));
        try
        {
            string temporary = OwnerPath + $".{Pid}.tmp";
            File.WriteAllBytes(temporary, info);
            File.Move(temporary, OwnerPath, true);
            held!.SetLength(0);
            held.Write(info);
            held.Flush();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the name only explains refusals */ }
        heldBy = owner;
    }

    PedalLockHolder ReadOwner()
    {
        try
        {
            if (JsonSerializer.Deserialize<PedalLockHolder>(File.ReadAllText(OwnerPath)) is { Owner: not null } stored) return stored;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new PedalLockHolder(0, "", DateTime.UtcNow);
    }
}
