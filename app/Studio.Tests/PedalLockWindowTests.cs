using Avalonia.Headless.XUnit;
using Xunit;

namespace Gp200.Replica;

/// <summary>agent-gateway S5 in the editor: no connection (manual or automatic) while the gateway holds the pedal.</summary>
[Collection("UiLanguage")]
public sealed class PedalLockWindowTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Path.Combine(Path.GetTempPath(), $"gp200-lockwin-{Guid.NewGuid():N}");
    public PedalLockWindowTests() => MacText.SetLanguage("es", persist: false);
    PedalLock? agent;
    public void Dispose()
    {
        agent?.Dispose();
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    const int AgentPid = 4242;
    string LockPath => Path.Combine(folder, "pedal.lock");

    EditorWindow HeldByAgent(out string lockBefore)
    {
        agent = new PedalLock(LockPath) { Pid = AgentPid };
        Assert.True(agent.TryAcquire(PedalLock.Gateway, out _));
        lockBefore = File.ReadAllText(agent.OwnerPath);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.PedalLock = new PedalLock(LockPath);
        window.Show();
        return window;
    }

    [AvaloniaFact]
    public async Task Manual_connect_is_refused_while_an_agent_holds_the_pedal()
    {
        var window = HeldByAgent(out string before);
        await window.ConnectForTestAsync(automatic: false);
        Assert.Equal("Pedal en uso por un agente", window.StatusText);
        Assert.False(window.IsLive);
        Assert.Equal(before, File.ReadAllText(agent!.OwnerPath));
    }

    [AvaloniaFact]
    public async Task Automatic_connect_waits_and_says_why_while_an_agent_holds_the_pedal()
    {
        var window = HeldByAgent(out string before);
        await window.AutoConnectForTestAsync();
        Assert.Equal("Pedal en uso por un agente", window.StatusText);
        Assert.False(window.IsLive);
        Assert.Equal(before, File.ReadAllText(agent!.OwnerPath));
    }

    [AvaloniaFact]
    public async Task Connect_without_a_usable_lock_says_so_and_does_not_throw()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "file"), "x");
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.PedalLock = new PedalLock(Path.Combine(folder, "file", "pedal.lock"));
        window.Show();
        await window.ConnectForTestAsync(automatic: false);
        Assert.Equal(PedalLock.BusyUnavailable, window.StatusText);
        Assert.False(window.IsLive);
        Assert.False(window.PedalLock.IsHeld);
    }

    [AvaloniaFact]
    public void Disconnected_releases_only_the_apps_own_lock()
    {
        var window = HeldByAgent(out string before);
        window.ReleasePedalLockForTest();
        Assert.Equal(before, File.ReadAllText(agent!.OwnerPath));

        Assert.True(agent!.IsHeld);

        agent.Release(); // the agent is done (or its process ended)
        Assert.True(window.PedalLock.TryAcquire(PedalLock.App, out _));
        window.ReleasePedalLockForTest();
        Assert.False(window.PedalLock.IsHeld);
        Assert.Null(new PedalLock(LockPath).ForeignHolder());
    }
}
