using System.Text.Json;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/agent-gateway.md S5: one exclusive owner of the pedal (the app or the agent gateway).</summary>
public sealed class PedalLockTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), $"gp200-lock-{Guid.NewGuid():N}");
    string LockPath => Path.Combine(folder, "pedal.lock");
    public void Dispose()
    {
        if (!Directory.Exists(folder)) return;
        foreach (string entry in Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Append(folder))
            File.SetUnixFileMode(entry, Directory.Exists(entry) ? (UnixFileMode)0b111_000_000 : (UnixFileMode)0b110_000_000);
        Directory.Delete(folder, true);
    }

    PedalLock Lock(int pid) => new(LockPath) { Pid = pid };

    [Fact]
    public void A_free_lock_is_taken_and_names_its_owner_and_pid()
    {
        using var mine = Lock(10);
        Assert.True(mine.TryAcquire(PedalLock.Gateway, out var holder));
        Assert.Null(holder);
        Assert.True(mine.IsHeld);
        var stored = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(mine.OwnerPath));
        Assert.Equal(10, stored.GetProperty("Pid").GetInt32());
        Assert.Equal("gateway", stored.GetProperty("Owner").GetString());
    }

    [Fact]
    public void A_foreign_holder_refuses_and_leaves_its_files_untouched()
    {
        using var app = Lock(10);
        Assert.True(app.TryAcquire(PedalLock.App, out _));
        string before = File.ReadAllText(app.OwnerPath);

        using var other = Lock(20);
        Assert.False(other.TryAcquire(PedalLock.Gateway, out var holder));
        Assert.Equal(10, holder!.Pid);
        Assert.Equal(PedalLock.App, holder.Owner);
        Assert.False(other.IsHeld);
        Assert.Equal(before, File.ReadAllText(app.OwnerPath));
        Assert.Equal(10, other.ForeignHolder()!.Pid);
        Assert.True(app.IsHeld);
    }

    [Fact]
    public void Release_frees_only_a_lock_this_instance_holds_and_never_deletes_the_lock_file()
    {
        using var app = Lock(10);
        using var other = Lock(20);
        Assert.True(app.TryAcquire(PedalLock.App, out _));
        other.Release();
        Assert.False(other.TryAcquire(PedalLock.Gateway, out _));
        app.Release();
        Assert.True(File.Exists(LockPath));
        Assert.False(File.Exists(app.OwnerPath));
        Assert.Null(other.ForeignHolder());
        Assert.True(other.TryAcquire(PedalLock.Gateway, out _));
    }

    [Fact]
    public void The_same_instance_can_take_its_own_lock_again()
    {
        using var mine = Lock(10);
        Assert.True(mine.TryAcquire(PedalLock.App, out _));
        Assert.True(mine.TryAcquire(PedalLock.App, out _));
        Assert.Null(mine.ForeignHolder());
    }

    [Fact]
    public void A_holder_without_a_readable_name_is_busy_and_a_garbage_file_without_holder_is_free()
    {
        using var holder = Lock(10);
        Assert.True(holder.TryAcquire(PedalLock.Gateway, out _));
        File.WriteAllText(holder.OwnerPath, "{not json");
        using var other = Lock(20);
        Assert.False(other.TryAcquire(PedalLock.Gateway, out var seen));
        Assert.Equal(0, seen!.Pid);
        Assert.Equal(PedalLock.BusyByOther, PedalLock.BusyText(seen));
        holder.Release();
        File.WriteAllText(other.OwnerPath, "{not json");
        Assert.True(other.TryAcquire(PedalLock.Gateway, out _));
    }

    [Fact]
    public void A_holder_keeps_the_pedal_until_it_releases_whatever_its_pid_looks_like()
    {
        using var holder = Lock(10);
        Assert.True(holder.TryAcquire(PedalLock.App, out _));
        using var other = Lock(20); // a pid probe would call 10 dead
        Assert.False(other.TryAcquire(PedalLock.Gateway, out var seen));
        Assert.Equal(10, seen!.Pid);
        Assert.Equal(PedalLock.App, seen.Owner);
        holder.Release();
        Assert.True(other.TryAcquire(PedalLock.Gateway, out _));
    }

    [Fact]
    public void A_file_left_by_a_crashed_holder_is_free_even_when_its_pid_was_reused()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(LockPath, JsonSerializer.Serialize(new PedalLockHolder(1, PedalLock.Gateway, DateTime.UtcNow)));
        File.WriteAllText(LockPath + ".owner", JsonSerializer.Serialize(new PedalLockHolder(1, PedalLock.Gateway, DateTime.UtcNow)));
        var mine = Lock(20); // pid 1 belongs to another live process now
        Assert.Null(mine.ForeignHolder());
        Assert.True(mine.TryAcquire(PedalLock.App, out var holder));
        Assert.Null(holder);
    }

    [Fact]
    public void Two_instances_racing_never_hold_the_pedal_at_the_same_time()
    {
        int inside = 0, both = 0, wins = 0;
        using var start = new Barrier(4);
        void Run(PedalLock mine, string owner)
        {
            start.SignalAndWait();
            for (int i = 0; i < 5000; i++)
            {
                if (!mine.TryAcquire(owner, out _)) continue;
                if (Interlocked.Increment(ref inside) > 1) Interlocked.Increment(ref both);
                Interlocked.Increment(ref wins);
                Thread.SpinWait(50);
                Interlocked.Decrement(ref inside);
                mine.Release();
            }
        }
        Task.WaitAll([.. Enumerable.Range(1, 4).Select(n => Task.Factory.StartNew(
            () => Run(Lock(n), n % 2 == 0 ? PedalLock.App : PedalLock.Gateway), TaskCreationOptions.LongRunning))]);
        Assert.True(wins > 0);
        Assert.Equal(0, both);
    }

    // ---------- N6: no lock means no pedal, and never an exception ----------

    [Fact]
    public void A_lock_that_excludes_nobody_is_refused_and_nothing_stays_held()
    {
        using var blind = new PedalLock(LockPath) { Pid = 10, Excludes = _ => false };
        Assert.False(blind.TryAcquire(PedalLock.App, out var holder));
        Assert.Equal(PedalLock.Unavailable, holder!.Owner);
        Assert.Equal(PedalLock.BusyUnavailable, PedalLock.BusyText(holder));
        Assert.False(blind.IsHeld);
        using var other = Lock(20);
        Assert.True(other.TryAcquire(PedalLock.Gateway, out _));
    }

    [Fact]
    public void On_this_Mac_a_second_exclusive_open_of_the_held_file_is_refused()
    {
        using var mine = Lock(10);
        Assert.True(mine.TryAcquire(PedalLock.App, out _));
        Assert.Throws<IOException>(() => new FileStream(LockPath, FileMode.Open, FileAccess.Read, FileShare.None).Dispose());
    }

    [Fact]
    public void A_lock_folder_that_cannot_be_created_is_refused_without_throwing()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "file"), "x");
        using var mine = new PedalLock(Path.Combine(folder, "file", "pedal.lock")) { Pid = 10 };
        Assert.False(mine.TryAcquire(PedalLock.App, out var holder));
        Assert.Equal(PedalLock.Unavailable, holder!.Owner);
        Assert.False(mine.IsHeld);
    }

    [Fact]
    public void A_lock_folder_without_permission_is_refused_without_throwing()
    {
        string locked = Path.Combine(folder, "cerrada");
        Directory.CreateDirectory(locked);
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        using var inside = new PedalLock(Path.Combine(locked, "sub", "pedal.lock")) { Pid = 10 };
        Assert.False(inside.TryAcquire(PedalLock.App, out var holder));
        Assert.Equal(PedalLock.Unavailable, holder!.Owner);

        Directory.CreateDirectory(Path.Combine(folder, "abierta"));
        string file = Path.Combine(folder, "abierta", "pedal.lock");
        File.WriteAllText(file, "");
        File.SetUnixFileMode(file, UnixFileMode.UserRead);
        using var readOnly = new PedalLock(file) { Pid = 10 };
        Assert.False(readOnly.TryAcquire(PedalLock.App, out holder));
        Assert.Equal(PedalLock.Unavailable, holder!.Owner);
        Assert.False(readOnly.IsHeld);
    }

    // ---------- N7: another program's brief ForeignHolder probe ----------

    [Fact]
    public void A_brief_probe_by_another_program_does_not_refuse_the_pedal()
    {
        Directory.CreateDirectory(folder);
        var probe = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.Read, FileShare.None);
        var end = Task.Run(async () => { await Task.Delay(80); probe.Dispose(); });
        using var mine = Lock(10);
        Assert.True(mine.TryAcquire(PedalLock.Gateway, out var holder), holder?.Owner);
        end.Wait();
    }

    [Fact]
    public void Tests_never_use_the_users_real_lock_file()
    {
        Assert.NotEqual(PedalLock.UserPath, PedalLock.DefaultPath);
        Assert.EndsWith(Path.Combine("GP200 Replica", "pedal.lock"), PedalLock.UserPath);
    }
}
