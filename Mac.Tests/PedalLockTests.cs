using System.Text.Json;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/agent-gateway.md S5: one exclusive owner of the pedal (the app or the agent gateway).</summary>
public sealed class PedalLockTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), $"gp200-lock-{Guid.NewGuid():N}");
    string LockPath => Path.Combine(folder, "pedal.lock");
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    PedalLock Lock(int pid, params int[] alive) => new(LockPath, p => alive.Contains(p)) { Pid = pid };

    [Fact]
    public void A_free_lock_is_taken_and_names_its_owner_and_pid()
    {
        var mine = Lock(10, 10);
        Assert.True(mine.TryAcquire(PedalLock.Gateway, out var holder));
        Assert.Null(holder);
        var stored = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(LockPath));
        Assert.Equal(10, stored.GetProperty("Pid").GetInt32());
        Assert.Equal("gateway", stored.GetProperty("Owner").GetString());
    }

    [Fact]
    public void A_live_foreign_holder_refuses_and_leaves_its_file_untouched()
    {
        Assert.True(Lock(10, 10).TryAcquire(PedalLock.App, out _));
        string before = File.ReadAllText(LockPath);

        var other = Lock(20, 10, 20);
        Assert.False(other.TryAcquire(PedalLock.Gateway, out var holder));
        Assert.Equal(10, holder!.Pid);
        Assert.Equal(PedalLock.App, holder.Owner);
        Assert.Equal(before, File.ReadAllText(LockPath));
        Assert.Equal(10, other.ForeignHolder()!.Pid);
    }

    [Fact]
    public void A_lock_left_by_a_dead_pid_is_ignored_and_replaced()
    {
        Assert.True(Lock(10, 10).TryAcquire(PedalLock.App, out _));
        var other = Lock(20, 20); // pid 10 is dead now
        Assert.Null(other.ForeignHolder());
        Assert.True(other.TryAcquire(PedalLock.Gateway, out var holder));
        Assert.Null(holder);
        Assert.Contains("\"Pid\":20", File.ReadAllText(LockPath));
    }

    [Fact]
    public void Release_deletes_only_a_lock_this_process_holds()
    {
        Assert.True(Lock(10, 10, 20).TryAcquire(PedalLock.App, out _));
        Lock(20, 10, 20).Release();
        Assert.True(File.Exists(LockPath));
        Lock(10, 10, 20).Release();
        Assert.False(File.Exists(LockPath));
    }

    [Fact]
    public void The_same_process_can_take_its_own_lock_again()
    {
        var mine = Lock(10, 10);
        Assert.True(mine.TryAcquire(PedalLock.App, out _));
        Assert.True(mine.TryAcquire(PedalLock.App, out _));
        Assert.Null(mine.ForeignHolder());
    }

    [Fact]
    public void An_unreadable_recent_file_counts_as_busy_and_an_old_one_as_stale()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(LockPath, "{not json");
        Assert.False(Lock(20, 20).TryAcquire(PedalLock.Gateway, out var holder));
        Assert.Equal(0, holder!.Pid);
        File.SetLastWriteTimeUtc(LockPath, DateTime.UtcNow.AddMinutes(-1));
        Assert.True(Lock(20, 20).TryAcquire(PedalLock.Gateway, out _));
    }

    [Fact]
    public void Busy_text_names_the_agent_when_the_gateway_holds_the_pedal()
    {
        Assert.Equal("Pedal en uso por un agente", PedalLock.BusyText(new PedalLockHolder(5, PedalLock.Gateway, DateTime.UtcNow)));
        Assert.Equal("Pedal en uso por otro programa", PedalLock.BusyText(new PedalLockHolder(5, PedalLock.App, DateTime.UtcNow)));
    }

    [Fact]
    public void Tests_never_use_the_users_real_lock_file()
    {
        Assert.NotEqual(PedalLock.UserPath, PedalLock.DefaultPath);
        Assert.EndsWith(Path.Combine("GP200 Replica", "pedal.lock"), PedalLock.UserPath);
    }
}
