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
    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    const int AgentPid = 4242;
    string LockPath => Path.Combine(folder, "pedal.lock");

    EditorWindow HeldByAgent(out string lockBefore)
    {
        var agent = new PedalLock(LockPath, _ => true) { Pid = AgentPid };
        Assert.True(agent.TryAcquire(PedalLock.Gateway, out _));
        lockBefore = File.ReadAllText(LockPath);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.PedalLock = new PedalLock(LockPath, pid => pid == AgentPid);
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
        Assert.Equal(before, File.ReadAllText(LockPath));
    }

    [AvaloniaFact]
    public async Task Automatic_connect_waits_and_says_why_while_an_agent_holds_the_pedal()
    {
        var window = HeldByAgent(out string before);
        await window.AutoConnectForTestAsync();
        Assert.Equal("Pedal en uso por un agente", window.StatusText);
        Assert.False(window.IsLive);
        Assert.Equal(before, File.ReadAllText(LockPath));
    }

    [AvaloniaFact]
    public void Disconnected_releases_only_the_apps_own_lock()
    {
        var window = HeldByAgent(out string before);
        window.ReleasePedalLockForTest();
        Assert.Equal(before, File.ReadAllText(LockPath));

        var own = new PedalLock(LockPath, _ => false) { Pid = Environment.ProcessId };
        Assert.True(own.TryAcquire(PedalLock.App, out _)); // the agent pid is dead now: stale lock replaced
        window.PedalLock = new PedalLock(LockPath, _ => true);
        window.ReleasePedalLockForTest();
        Assert.False(File.Exists(LockPath));
    }
}
