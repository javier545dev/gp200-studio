using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Xunit;

namespace Gp200.Replica;

/// <summary>agent-gateway S16 in the app: the grant file, the "Modo agente" switch, the banner and the action list.</summary>
[Collection("UiLanguage")]
public sealed class AgentModeTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Path.Combine(Path.GetTempPath(), $"gp200-agentmode-{Guid.NewGuid():N}");
    public AgentModeTests()
    {
        MacText.SetLanguage("es", persist: false);
        Directory.CreateDirectory(folder);
    }
    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    string LockPath => Path.Combine(folder, "pedal.lock");
    string GrantPath => Path.Combine(folder, AgentGrants.FileName);
    string Journal => Path.Combine(folder, "diario");

    static T Named<T>(Control root, string name) where T : Control => SettingsAreaTests.Named<T>(root, name);
    static void Click(Control root, string name) => SettingsAreaTests.Click(root, name);

    EditorWindow Window()
    {
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.PedalLock = new PedalLock(LockPath);
        window.Agents.JournalRoot = Journal;
        window.Show();
        return window;
    }

    void JournalEntry(int sequence, string position, string tool, string approval)
    {
        string entry = Path.Combine(Journal, $"{sequence:D6}-20261230-101500-write-{position}");
        Directory.CreateDirectory(entry);
        File.WriteAllText(Path.Combine(entry, "entrada.json"),
            $$"""{"Id":"x","Kind":"write","Slot":2,"Position":"{{position}}","BeforeName":"Viejo","NewName":"Nuevo","Source":"s","Status":"aplicado","Created":"2026-12-30T10:15:00","Tool":"{{tool}}","Approval":"{{approval}}"}""");
    }

    // ---------- grant file ----------

    [Fact]
    public void Start_writes_the_grant_with_actions_slots_pid_and_start_time_and_stop_deletes_it()
    {
        var mode = new AgentMode(GrantPath) { Pid = 77, StartOf = pid => pid == 77 ? 123456 : null };
        mode.Start([AgentActions.Edit, AgentActions.Write], [new SlotRange(0, 255)]);

        var grant = AgentGrants.Read(GrantPath)!;
        Assert.Equal([AgentActions.Edit, AgentActions.Write], grant.Actions);
        Assert.Equal([new SlotRange(0, 255)], grant.Slots);
        Assert.Equal(77, grant.Pid);
        Assert.Equal(123456, grant.ProcessStart);
        Assert.Null(AgentGrants.Refusal(GrantPath, "edit_preset", [5], mode.StartOf));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));

        mode.Stop();
        Assert.False(File.Exists(GrantPath));
        Assert.False(mode.IsOn);
    }

    [Fact]
    public void Stop_never_deletes_another_live_apps_grant()
    {
        var other = new AgentMode(GrantPath) { Pid = 88, StartOf = _ => 1 };
        other.Start(AgentActions.All, [new SlotRange(0, 255)]);
        new AgentMode(GrantPath) { Pid = 77, StartOf = _ => 1 }.Stop();
        Assert.True(File.Exists(GrantPath));
    }

    [Fact]
    public void Startup_clears_a_dead_apps_grant_or_an_unreadable_one_but_keeps_a_live_one()
    {
        var live = new AgentMode(GrantPath) { Pid = 77, StartOf = pid => pid == 77 ? 5 : null };
        live.Start(AgentActions.All, [new SlotRange(0, 255)]);
        Assert.False(live.ClearStale());
        Assert.True(File.Exists(GrantPath));

        Assert.True(new AgentMode(GrantPath) { StartOf = _ => null }.ClearStale()); // app gone
        Assert.False(File.Exists(GrantPath));

        live.Start(AgentActions.All, [new SlotRange(0, 255)]);
        Assert.True(new AgentMode(GrantPath) { StartOf = _ => 6 }.ClearStale()); // pid reused by another process
        File.WriteAllText(GrantPath, "{ roto");
        Assert.True(new AgentMode(GrantPath) { StartOf = _ => 5 }.ClearStale());
        Assert.False(File.Exists(GrantPath));
    }

    [Theory]
    [InlineData("01-A..64-D", 0, 255)]
    [InlineData("10-B", 37, 37)]
    [InlineData(" 02-a .. 03-d ", 4, 11)]
    public void Ranges_are_pedal_positions(string text, int from, int to) =>
        Assert.Equal([new SlotRange(from, to)], AgentGrants.ParseRanges(text));

    [Theory]
    [InlineData("")]
    [InlineData("65-A")]
    [InlineData("01-E")]
    [InlineData("03-A..01-A")]
    [InlineData("1..2")]
    public void Bad_ranges_are_refused(string text) => Assert.Throws<FormatException>(() => AgentGrants.ParseRanges(text));

    [Fact]
    public void The_real_process_start_time_matches_itself_and_a_dead_pid_has_none()
    {
        Assert.Equal(AgentGrants.ProcessStartOf(Environment.ProcessId), AgentGrants.ProcessStartOf(Environment.ProcessId));
        Assert.NotNull(AgentGrants.ProcessStartOf(Environment.ProcessId));
        Assert.Null(AgentGrants.ProcessStartOf(int.MaxValue));
    }

    // ---------- editor window ----------

    [AvaloniaFact]
    public async Task Agent_mode_releases_the_pedal_refuses_connecting_and_shows_the_banner()
    {
        var window = Window();
        Assert.False(Named<Border>(window, "AgentBanner").IsVisible);

        Assert.Null(window.StartAgentMode(AgentActions.All, [new SlotRange(0, 255)]));

        Assert.True(File.Exists(GrantPath));
        Assert.Equal(Environment.ProcessId, AgentGrants.Read(GrantPath)!.Pid);
        Assert.True(Named<Border>(window, "AgentBanner").IsVisible);
        Assert.Equal("Agente con permiso", Named<TextBlock>(window, "AgentBannerTitle").Text);
        Assert.Equal("Terminar modo agente", Named<Button>(window, "EndAgentMode").Content);
        Assert.Equal("Pedal en uso por un agente", window.StatusText);

        await window.ConnectForTestAsync(automatic: false);
        Assert.False(window.IsLive);
        Assert.Equal("Pedal en uso por un agente", window.StatusText);
        await window.AutoConnectForTestAsync();
        Assert.False(window.IsLive);
        Assert.False(window.PedalLock.IsHeld);
        window.Close();
    }

    [AvaloniaFact]
    public void Ending_the_mode_deletes_the_grant_and_hides_the_banner()
    {
        var window = Window();
        window.StartAgentMode(AgentActions.All, [new SlotRange(0, 255)]);
        Click(window, "EndAgentMode");
        Assert.False(File.Exists(GrantPath));
        Assert.False(Named<Border>(window, "AgentBanner").IsVisible);
        Assert.False(window.Agents.IsOn);
        Assert.NotEqual("Pedal en uso por un agente", window.StatusText);
        window.Close();
    }

    [AvaloniaFact]
    public void Closing_the_app_deletes_the_grant()
    {
        var window = Window();
        window.StartAgentMode(AgentActions.All, [new SlotRange(0, 255)]);
        window.Close();
        Assert.False(File.Exists(GrantPath));
    }

    [AvaloniaFact]
    public void Startup_deletes_a_stale_grant()
    {
        AgentGrants.Write(GrantPath, new AgentGrant(AgentGrants.Version, AgentActions.All, [new SlotRange(0, 255)], int.MaxValue, 1, DateTime.UtcNow));
        var window = Window();
        Assert.False(File.Exists(GrantPath));
        window.Close();
    }

    [AvaloniaFact]
    public void The_banner_lists_the_agent_actions_since_the_mode_started()
    {
        JournalEntry(1, "01-A", "write_preset", "aprobado en el diálogo"); // before: not listed
        var window = Window();
        window.StartAgentMode(AgentActions.All, [new SlotRange(0, 255)]);
        JournalEntry(2, "01-C", "edit_preset", "aprobado por permiso");
        window.RefreshAgentActions();

        var items = Named<StackPanel>(window, "AgentActions").Children.OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        string line = Assert.Single(items);
        Assert.Contains("01-C", line);
        Assert.Contains("edit_preset", line);
        Assert.Contains("aprobado por permiso", line);
        window.Close();
    }

    // ---------- Ajustes -> Agentes ----------

    sealed class Agents : IAgentModeHost
    {
        public bool IsOn { get; private set; }
        public List<(IReadOnlyList<string> Actions, IReadOnlyList<SlotRange> Slots)> Started { get; } = [];
        public int Stopped { get; private set; }
        public string? Refuse { get; set; }
        public string? Start(IReadOnlyList<string> actions, IReadOnlyList<SlotRange> slots)
        {
            if (Refuse is not null) return Refuse;
            Started.Add((actions, slots));
            IsOn = true;
            return null;
        }
        public void Stop() { Stopped++; IsOn = false; }
    }

    static async Task<(SettingsAreaWindow Window, Agents Agents)> OpenSettings(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var agents = new Agents();
        var window = new SettingsAreaWindow(new SettingsHostStub(), agents);
        window.Show();
        await window.Idle();
        Named<ListBox>(window, "SettingsNav").SelectedIndex = SettingsAreaWindow.AgentsRow;
        return (window, agents);
    }

    sealed class SettingsHostStub : ISettingsHost
    {
        public bool Connected => false;
        public bool Busy => false;
        public Task<DeviceSettings> ReadAsync() => throw new InvalidOperationException();
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change) => throw new InvalidOperationException();
        public Task<bool> ConfirmAsync(string message) => Task.FromResult(false);
        public void SetLanguage(string language) { }
    }

    [AvaloniaFact]
    public async Task The_switch_starts_agent_mode_with_the_chosen_groups_and_positions()
    {
        var (window, agents) = await OpenSettings();
        Assert.Equal("Agentes", ((ListBoxItem)Named<ListBox>(window, "SettingsNav").Items[SettingsAreaWindow.AgentsRow]!).Content);
        Assert.Equal("01-A..64-D", Named<TextBox>(window, "AgentSlots").Text);
        Named<CheckBox>(window, "AgentAllowBank").IsChecked = false;
        Named<TextBox>(window, "AgentSlots").Text = "01-A..10-D";

        Named<ToggleSwitch>(window, "AgentModeSwitch").IsChecked = true;

        var (actions, slots) = Assert.Single(agents.Started);
        Assert.Equal([AgentActions.Edit, AgentActions.Write, AgentActions.Resources], actions);
        Assert.Equal([new SlotRange(0, 39)], slots);
        Assert.False(Named<CheckBox>(window, "AgentAllowEdit").IsEnabled);
        Assert.False(Named<TextBox>(window, "AgentSlots").IsEnabled);

        Named<ToggleSwitch>(window, "AgentModeSwitch").IsChecked = false;
        Assert.Equal(1, agents.Stopped);
        Assert.True(Named<TextBox>(window, "AgentSlots").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Bad_positions_or_no_group_keep_the_mode_off_and_say_why()
    {
        var (window, agents) = await OpenSettings();
        Named<TextBox>(window, "AgentSlots").Text = "65-A";
        Named<ToggleSwitch>(window, "AgentModeSwitch").IsChecked = true;
        Assert.Empty(agents.Started);
        Assert.False(Named<ToggleSwitch>(window, "AgentModeSwitch").IsChecked);
        Assert.StartsWith("Posiciones no válidas", Named<TextBlock>(window, "SettingsStatus").Text);

        Named<TextBox>(window, "AgentSlots").Text = "01-A..64-D";
        foreach (string name in new[] { "AgentAllowEdit", "AgentAllowWrite", "AgentAllowBank", "AgentAllowResources" })
            Named<CheckBox>(window, name).IsChecked = false;
        Named<ToggleSwitch>(window, "AgentModeSwitch").IsChecked = true;
        Assert.Empty(agents.Started);
        Assert.Equal("Elige al menos un grupo de acciones.", Named<TextBlock>(window, "SettingsStatus").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_agents_page_is_translated()
    {
        var (window, _) = await OpenSettings("en");
        Assert.Equal("Agents", ((ListBoxItem)Named<ListBox>(window, "SettingsNav").Items[SettingsAreaWindow.AgentsRow]!).Content);
        Assert.Equal("Agent mode", Named<ToggleSwitch>(window, "AgentModeSwitch").Content);
        window.Close();
    }
}
