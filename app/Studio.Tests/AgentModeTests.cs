using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Xunit;

namespace Gp200.Replica;

/// <summary>agent-gateway S16 in the app (T4 D1/D8): the served grant, the "Modo agente" switch, the banner and the action list.</summary>
[Collection("UiLanguage")]
public sealed class AgentModeTests : IDisposable
{
    readonly string original = UiText.Language;
    // Unix socket paths are limited to 104 bytes: a short folder.
    readonly string folder = Path.Combine("/tmp", $"gpam-{Guid.NewGuid().ToString("N")[..8]}");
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
    string LegacyPath => Path.Combine(folder, AgentGrants.LegacyFileName);
    string Channel => Path.Combine(folder, AgentGrantChannel.DirectoryName);
    string SocketPath => AgentGrantChannel.SocketIn(Channel);

    /// <summary>What the gateway would get: the client trusting this process as the app.</summary>
    GrantFetch Fetch()
    {
        var client = new AgentGrantClient(Channel) { PeerProblem = peer => peer.Pid == Environment.ProcessId ? null : "no es la app" };
        return Task.Run(() => client.FetchAsync()).GetAwaiter().GetResult(); // off the UI thread's context
    }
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

    // ---------- served grant ----------

    [Fact]
    public void Start_serves_the_grant_over_a_private_socket_and_stop_closes_it()
    {
        var mode = new AgentMode(LockPath);
        mode.Start([AgentActions.Edit], [new SlotRange(0, 9)]);

        Assert.Equal(AgentGrantChannel.PrivateDirectory, File.GetUnixFileMode(Channel));
        Assert.Equal(AgentGrantChannel.PrivateSocket, File.GetUnixFileMode(SocketPath));
        var fetch = Fetch();
        Assert.Null(fetch.Refusal);
        Assert.Equal([AgentActions.Edit], fetch.Grant!.Actions);
        Assert.Equal([new SlotRange(0, 9)], fetch.Grant.Slots);
        Assert.Null(AgentGrants.Refusal(fetch.Grant, "edit_preset", [5]));
        Assert.NotNull(AgentGrants.Refusal(fetch.Grant, "write_preset", [5]));
        Assert.False(File.Exists(LegacyPath)); // no file is written as an authority

        mode.Stop();
        Assert.False(mode.IsOn);
        Assert.False(Path.Exists(SocketPath));
        Assert.Equal("no hay modo agente activo", Fetch().Refusal);
    }

    [Fact]
    public void An_edit_grant_covers_create_scenes_inside_its_slots_and_nothing_else_does()
    {
        var edit = new AgentGrant(AgentGrants.Version, [AgentActions.Edit], [new SlotRange(0, 9)], DateTime.UtcNow);
        var write = new AgentGrant(AgentGrants.Version, [AgentActions.Write], [new SlotRange(0, 9)], DateTime.UtcNow);

        Assert.Null(AgentGrants.Refusal(edit, "create_scenes", [5]));
        Assert.NotNull(AgentGrants.Refusal(edit, "create_scenes", [10]));
        Assert.NotNull(AgentGrants.Refusal(write, "create_scenes", [5]));
        Assert.NotNull(AgentGrants.Refusal(edit, "undo_last_write", [5]));
    }

    [Fact]
    public void A_second_app_cannot_start_agent_mode_while_another_one_serves_it()
    {
        var first = new AgentMode(LockPath);
        first.Start(AgentActions.All, [new SlotRange(0, 255)]);
        var second = new AgentMode(LockPath);
        Assert.Throws<InvalidOperationException>(() => second.Start(AgentActions.All, [new SlotRange(0, 255)]));
        Assert.False(second.IsOn);
        second.Stop(); // never touches the first app's socket
        Assert.Null(Fetch().Refusal);
        first.Stop();
    }

    [Fact]
    public void Start_repairs_a_channel_folder_that_is_not_private()
    {
        Directory.CreateDirectory(Channel);
        File.SetUnixFileMode(Channel, AgentGrantChannel.PrivateDirectory | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        var mode = new AgentMode(LockPath);
        mode.Start(AgentActions.All, [new SlotRange(0, 255)]);
        Assert.Equal(AgentGrantChannel.PrivateDirectory, File.GetUnixFileMode(Channel));
        mode.Stop();
    }

    [Fact]
    public void Startup_clears_a_dead_apps_socket_and_the_legacy_file_but_keeps_a_live_one()
    {
        var live = new AgentMode(LockPath);
        live.Start(AgentActions.All, [new SlotRange(0, 255)]);
        Assert.False(new AgentMode(LockPath).ClearStale());
        Assert.True(Path.Exists(SocketPath));
        live.Stop();

        // A crashed app leaves its socket file behind: nobody accepts on it.
        using (var dead = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.Unix, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Unspecified))
            dead.Bind(new System.Net.Sockets.UnixDomainSocketEndPoint(SocketPath));
        File.WriteAllText(LegacyPath, "{}");
        Assert.True(new AgentMode(LockPath).ClearStale());
        Assert.False(Path.Exists(SocketPath));
        Assert.False(File.Exists(LegacyPath));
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

    // ---------- editor window ----------

    [AvaloniaFact]
    public async Task Agent_mode_releases_the_pedal_refuses_connecting_serves_the_grant_and_shows_the_banner()
    {
        var window = Window();
        Assert.False(Named<Border>(window, "AgentBanner").IsVisible);

        Assert.Null(window.StartAgentMode(AgentActions.All, [new SlotRange(0, 255)]));

        Assert.Null(Fetch().Refusal);
        Assert.False(File.Exists(LegacyPath));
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
    public void Ending_the_mode_stops_serving_the_grant_and_hides_the_banner()
    {
        var window = Window();
        window.StartAgentMode(AgentActions.All, [new SlotRange(0, 255)]);
        Click(window, "EndAgentMode");
        Assert.NotNull(Fetch().Refusal);
        Assert.False(Path.Exists(SocketPath));
        Assert.False(Named<Border>(window, "AgentBanner").IsVisible);
        Assert.False(window.Agents.IsOn);
        Assert.NotEqual("Pedal en uso por un agente", window.StatusText);
        window.Close();
    }

    [AvaloniaFact]
    public void Closing_the_app_stops_serving_the_grant()
    {
        var window = Window();
        window.StartAgentMode(AgentActions.All, [new SlotRange(0, 255)]);
        window.Close();
        Assert.NotNull(Fetch().Refusal);
        Assert.False(Path.Exists(SocketPath));
    }

    [AvaloniaFact]
    public void Startup_deletes_the_legacy_grant_file()
    {
        File.WriteAllText(LegacyPath, "{\"Version\":1}");
        var window = Window();
        Assert.False(File.Exists(LegacyPath));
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

    /// <summary>Label of a Settings nav item (icon + text, studio-settings-firmware.md S2).</summary>
    static string NavLabel(Control window, int row) =>
        ((Panel)((ListBoxItem)Named<ListBox>(window, "SettingsNav").Items[row]!).Content!).Children.OfType<TextBlock>().Single().Text!;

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
        Assert.Equal("Agentes", NavLabel(window, SettingsAreaWindow.AgentsRow));
        // studio-settings-firmware.md S2: it carries a 16 px line icon like the other items.
        var agentItem = (ListBoxItem)Named<ListBox>(window, "SettingsNav").Items[SettingsAreaWindow.AgentsRow]!;
        Assert.Equal(16, Assert.Single(((Panel)agentItem.Content!).Children.OfType<Avalonia.Controls.Viewbox>()).Width);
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
        Assert.Equal("Agents", NavLabel(window, SettingsAreaWindow.AgentsRow));
        var agentSwitch = Named<ToggleSwitch>(window, "AgentModeSwitch");
        // The label sits in the row, left of the switch; a switch header overflowed the card.
        Assert.Null(agentSwitch.Content);
        Assert.Contains(((Panel)agentSwitch.Parent!).Children.OfType<TextBlock>(), label => label.Text == "Agent mode");
        Assert.Equal("Prevents writes by mistake; it does not protect against a malicious program on your Mac.", Named<TextBlock>(window, "AgentThreatModel").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_agents_page_says_what_agent_mode_does_not_protect_against()
    {
        var (window, _) = await OpenSettings();
        Assert.Equal("Evita escrituras por error; no protege contra un programa malicioso en tu Mac.", Named<TextBlock>(window, "AgentThreatModel").Text);
        window.Close();
    }

    // ---------- T4 re-verification R5 (translated refusal) and R6 (pedal kept when the mode cannot start) ----------

    [AvaloniaFact]
    public void A_refused_start_keeps_the_pedal_and_explains_it_in_the_ui_language()
    {
        var other = new AgentMode(LockPath);
        other.Start(AgentActions.All, [new SlotRange(0, 255)]);
        MacText.SetLanguage("en", persist: false);
        var window = Window();
        Assert.True(window.PedalLock.TryAcquire(PedalLock.App, out _));

        string? refusal = window.StartAgentMode(AgentActions.All, [new SlotRange(0, 255)]);

        Assert.Equal("Agent mode could not be turned on: another GP200 app already has agent mode on", refusal);
        Assert.True(window.PedalLock.IsHeld); // R6: nothing released when the mode did not start
        Assert.False(window.Agents.IsOn);
        window.Close();
        other.Stop();
    }
}
