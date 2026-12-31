using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// S16 (with T4 verification D1-D5): the app's agent mode replaces the per-write dialog only through a grant served over
/// the app's private socket by a peer verified to be the GP200 app; no file, pid or forged peer ever skips the dialog.
/// Never-skipped cases, warnings and the per-call budget keep the dialog (or refuse). S17: dialog timing.
/// </summary>
public sealed class AgentGrantTests : IDisposable
{
    readonly Harness h = new();
    // Unix socket paths are limited to 104 bytes: a short private folder per test.
    readonly string root = Path.Combine("/tmp", $"gpg-{Guid.NewGuid().ToString("N")[..8]}");
    string Channel => Path.Combine(root, AgentGrantChannel.DirectoryName);
    AgentGrant? served;
    AgentGrantServer? app;

    /// <summary>The test stands in for the app: the only accepted peer is this test process.</summary>
    static string? ThisProcessIsTheApp(AuditToken peer) => peer.Pid == Environment.ProcessId ? null : "no es la app";

    public AgentGrantTests()
    {
        Directory.CreateDirectory(root);
        h.Tools.Grants = new AgentGrantClient(Channel) { PeerProblem = ThisProcessIsTheApp };
    }

    public void Dispose()
    {
        app?.Dispose();
        h.Dispose();
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    static AgentGrant NewGrant(string[]? actions = null, SlotRange[]? slots = null, int version = AgentGrants.Version) =>
        new(version, actions ?? AgentActions.All, slots ?? [new SlotRange(0, 255)], DateTime.UtcNow);

    /// <summary>"Modo agente" on: the real server serves <paramref name="grant"/> from this process.</summary>
    void Grant(AgentGrant? grant = null)
    {
        served = grant ?? NewGrant();
        app ??= AgentGrantServer.Start(Channel, () => served);
    }

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static JsonNode Entry(JsonNode json) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(json["journal"]!.GetValue<string>(), WriteJournal.EntryFile)))!;

    static JsonNode EntryIn(string text)
    {
        int at = text.IndexOf("Diario: ", StringComparison.Ordinal);
        string folder = text[(at + "Diario: ".Length)..].Trim();
        return JsonNode.Parse(File.ReadAllText(Path.Combine(folder, WriteJournal.EntryFile)))!;
    }

    Task<ToolResult> WritePreset(int slot = 2) =>
        h.Call("write_preset", new { slot, prstPath = h.File("nuevo.prst", Presets.Named("Nuevo")) });

    async Task AssertAskedAndNothingWritten(int slot = 2)
    {
        byte[] before = h.Link.Bank.Slots[slot];
        h.Approver.Answer = false;
        var result = await WritePreset(slot);
        Assert.True(result.IsError);
        Assert.Single(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(before, h.Link.Bank.Slots[slot]);
    }

    [Fact]
    public async Task A_grant_served_by_the_verified_app_writes_without_the_dialog_and_journals_aprobado_por_permiso()
    {
        Grant();
        h.Approver.Answer = false; // a dialog would refuse: the write proves it was not asked
        var json = Json(await WritePreset());

        Assert.Empty(h.Approver.Requests);
        Assert.Equal(Presets.Named("Nuevo"), h.Link.Bank.Slots[2]);
        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.Equal("aprobado por permiso", Entry(json)["Approval"]!.GetValue<string>());
        Assert.Equal(WriteJournal.Applied, Entry(json)["Status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Without_agent_mode_the_dialog_asks_and_the_journal_says_so()
    {
        var json = Json(await WritePreset());
        Assert.Single(h.Approver.Requests);
        Assert.Equal("aprobado en el diálogo", Entry(json)["Approval"]!.GetValue<string>());
    }

    // ---------- D1: authority never comes from a file or an unverified peer ----------

    public static TheoryData<string> Forged => ["legacy-file", "socket-path-is-a-file", "grant-json-in-the-folder"];

    [Theory]
    [MemberData(nameof(Forged))]
    public async Task A_forged_grant_file_naming_any_pid_never_skips_the_dialog(string how)
    {
        // The strongest forgery: the private folder exists with the right mode, and the file names this very process
        // (the accepted peer), its start time and every group and slot.
        Directory.CreateDirectory(Channel, AgentGrantChannel.PrivateDirectory);
        long start = new DateTimeOffset(System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime()).ToUnixTimeMilliseconds();
        string json = $$"""{"Version":1,"Actions":["edit","write","bank","resources"],"Slots":[{"From":0,"To":255}],"Pid":{{Environment.ProcessId}},"ProcessStart":{{start}},"Created":"2026-12-30T10:00:00Z"}""";
        string path = how switch
        {
            "legacy-file" => Path.Combine(Path.GetDirectoryName(h.Lock.Path)!, AgentGrants.LegacyFileName),
            "socket-path-is-a-file" => AgentGrantChannel.SocketIn(Channel),
            _ => Path.Combine(Channel, AgentGrants.LegacyFileName),
        };
        File.WriteAllText(path, json);
        if (how == "legacy-file")
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(h.Lock.Path)!, AgentGrants.LegacyFileName), json); // next to the real lock too
        await AssertAskedAndNothingWritten();
    }

    [Fact]
    public async Task A_legacy_grant_file_next_to_the_harness_lock_is_ignored_by_the_default_client()
    {
        h.Tools.Grants = new AgentGrantClient(AgentGrantChannel.DirectoryNextTo(h.Lock.Path)) { PeerProblem = ThisProcessIsTheApp };
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(h.Lock.Path)!, AgentGrants.LegacyFileName),
            JsonSerializer.Serialize(NewGrant()));
        await AssertAskedAndNothingWritten();
    }

    [Fact]
    public async Task A_peer_that_is_not_the_GP200_app_is_rejected_by_the_real_verifier()
    {
        Grant(); // served by the test host (dotnet), not by the "GP200 Studio" app host
        h.Tools.Grants = new AgentGrantClient(Channel); // default verifier: proc_pidpath must be the app host
        await AssertAskedAndNothingWritten();
    }

    [Fact]
    public async Task A_rejecting_verifier_is_honored_even_when_the_grant_is_perfect()
    {
        Grant();
        h.Tools.Grants = new AgentGrantClient(Channel) { PeerProblem = _ => "no es la app" };
        await AssertAskedAndNothingWritten();
    }

    [Fact]
    public async Task A_channel_folder_that_is_not_private_or_is_a_link_keeps_the_dialog()
    {
        Grant();
        File.SetUnixFileMode(Channel, AgentGrantChannel.PrivateDirectory | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        await AssertAskedAndNothingWritten();

        File.SetUnixFileMode(Channel, AgentGrantChannel.PrivateDirectory);
        string link = Path.Combine(root, "link");
        Directory.CreateSymbolicLink(link, Channel);
        h.Tools.Grants = new AgentGrantClient(link) { PeerProblem = ThisProcessIsTheApp };
        h.Approver.Requests.Clear();
        await AssertAskedAndNothingWritten();
    }

    [Fact]
    public async Task A_peer_sending_garbage_or_nothing_keeps_the_dialog()
    {
        AgentGrantChannel.PrepareDirectory(Channel);
        using var raw = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        raw.Bind(new UnixDomainSocketEndPoint(AgentGrantChannel.SocketIn(Channel)));
        raw.Listen(4);
        _ = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                using var client = await raw.AcceptAsync();
                if (i == 0) await client.SendAsync(Encoding.UTF8.GetBytes("{ \"Version\": 1, \"Actions\": [\"wri"), SocketFlags.None);
                client.Shutdown(SocketShutdown.Both);
            }
        });
        await AssertAskedAndNothingWritten();
        h.Approver.Requests.Clear();
        await AssertAskedAndNothingWritten();
    }

    [Fact]
    public async Task The_kernel_reports_the_real_peer_pid_and_uid()
    {
        Grant();
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(app!.SocketPath));
        Assert.Equal(Environment.ProcessId, PeerCredentials.Pid(socket));
        Assert.Equal(PeerCredentials.EffectiveUid(), PeerCredentials.Uid(socket));
        Assert.Equal(AgentGrantChannel.PrivateSocket, File.GetUnixFileMode(app.SocketPath));
        Assert.Equal(AgentGrantChannel.PrivateDirectory, File.GetUnixFileMode(Channel));
    }

    // ---------- T4 re-verification R3: the peer is the audit token (pid + pid version), checked after the read ----------

    [Fact]
    public async Task The_kernel_audit_token_names_this_process_and_a_reused_pid_version_resolves_to_no_executable()
    {
        Grant();
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(app!.SocketPath));
        var token = PeerCredentials.Token(socket);
        Assert.NotNull(token);
        Assert.Equal(Environment.ProcessId, token.Value.Pid);
        Assert.Equal(PeerCredentials.EffectiveUid(), token.Value.Euid);
        Assert.NotNull(AppHostIdentity.PathOf(token.Value)); // live process, same pid version
        var reused = token.Value with { PidVersion = token.Value.PidVersion + 1 };
        Assert.Null(AppHostIdentity.PathOf(reused)); // same pid, another process generation: rejected by the kernel
        Assert.NotNull(AppHostIdentity.Problem(reused));
    }

    [Fact]
    public async Task A_peer_whose_audit_token_changes_while_the_grant_is_read_never_skips_the_dialog()
    {
        Grant();
        int calls = 0;
        var verified = new List<AuditToken>();
        h.Tools.Grants = new AgentGrantClient(Channel)
        {
            TokenOf = socket =>
            {
                var token = PeerCredentials.Token(socket)!.Value;
                return ++calls % 2 == 1 ? token : token with { PidVersion = token.PidVersion + 1 }; // changes on every re-read
            },
            PeerProblem = peer => { verified.Add(peer); return ThisProcessIsTheApp(peer); },
        };
        var fetch = await h.Tools.Grants.FetchAsync();
        Assert.Null(fetch.Grant);
        Assert.Equal("la app del modo agente cambió durante la lectura", fetch.Refusal);
        Assert.Equal(2, calls); // the token is read again after the grant bytes
        Assert.Empty(verified);
        h.Approver.Requests.Clear();
        await AssertAskedAndNothingWritten();
    }

    [Fact]
    public async Task The_peer_is_verified_with_the_token_taken_after_the_grant_was_read()
    {
        Grant();
        var order = new List<string>();
        h.Tools.Grants = new AgentGrantClient(Channel)
        {
            TokenOf = socket => { order.Add(socket.Available > 0 ? "token-before-read" : "token"); return PeerCredentials.Token(socket); },
            PeerProblem = peer => { order.Add("verify"); return ThisProcessIsTheApp(peer); },
        };
        var fetch = await h.Tools.Grants.FetchAsync();
        Assert.Null(fetch.Refusal);
        Assert.Equal("verify", order[^1]);
        Assert.Equal("token", order[^2]); // nothing left unread when the token is verified
    }

    // ---------- T4 re-verification R4: directory and socket owned by this user ----------

    [Fact]
    public void A_private_folder_or_socket_owned_by_another_user_is_refused()
    {
        Grant();
        uint me = PeerCredentials.EffectiveUid();
        Assert.Null(AgentGrantChannel.DirectoryProblem(Channel, me));
        Assert.Equal("la carpeta del modo agente no pertenece a este usuario", AgentGrantChannel.DirectoryProblem(Channel, me + 1));
        Assert.Null(AgentGrantChannel.SocketProblem(app!.SocketPath, me));
        Assert.Equal("el socket del modo agente no pertenece a este usuario", AgentGrantChannel.SocketProblem(app.SocketPath, me + 1));
        string plain = Path.Combine(root, "plain");
        File.WriteAllText(plain, "{}");
        Assert.Equal("el socket del modo agente no es válido", AgentGrantChannel.SocketProblem(plain, me));
        Assert.Equal("no hay modo agente activo", AgentGrantChannel.SocketProblem(Path.Combine(root, "missing"), me));
    }

    // ---------- T4 re-verification R5: starting the server is serialized by a lock, not check-then-delete ----------

    [Fact]
    public void A_server_cannot_start_while_another_holds_the_channel_lock_and_leaves_its_socket_alone()
    {
        AgentGrantChannel.PrepareDirectory(Channel);
        string socketPath = AgentGrantChannel.SocketIn(Channel);
        File.WriteAllText(socketPath, ""); // stands for the other app's socket, not yet accepting
        using (new FileStream(Path.Combine(Channel, "grant.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var error = Assert.Throws<InvalidOperationException>(() => AgentGrantServer.Start(Channel, () => NewGrant()));
            Assert.Equal("otra app GP200 ya tiene el modo agente activo", error.Message);
            Assert.True(File.Exists(socketPath)); // not deleted under the other app
        }
        using var server = AgentGrantServer.Start(Channel, () => NewGrant()); // lock free: the stale file is replaced
        Assert.True(AgentGrantChannel.Serving(socketPath));
    }

    [Fact]
    public void The_app_host_is_identified_by_name_neighbour_dll_and_known_location()
    {
        string bin = Path.Combine(root, "repo", "Studio", "bin", "Release", "net10.0");
        Directory.CreateDirectory(bin);
        string host = Path.Combine(bin, AppHostIdentity.HostName);
        File.WriteAllText(host, "");
        string[] roots = [Path.Combine(root, "repo", "Studio", "bin") + "/"];

        Assert.NotNull(AppHostIdentity.Problem(host, roots)); // no "GP200 Studio.dll" next to it
        File.WriteAllText(Path.Combine(bin, AppHostIdentity.HostName + ".dll"), "");
        Assert.Null(AppHostIdentity.Problem(host, roots));
        Assert.NotNull(AppHostIdentity.Problem(host, ["/Applications/GP200 Studio.app/Contents/MacOS/"])); // copy elsewhere
        Assert.NotNull(AppHostIdentity.Problem("/usr/local/share/dotnet/dotnet", roots));
        Assert.NotNull(AppHostIdentity.Problem(null, roots));

        Assert.NotNull(AppHostIdentity.PathOf(Environment.ProcessId)); // proc_pidpath works
        Assert.Contains(AppHostIdentity.AllowedRoots(), r => r.EndsWith("/Studio/bin/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Ending_the_mode_closes_the_socket_and_the_next_write_asks()
    {
        Grant();
        Json(await WritePreset());
        Assert.Empty(h.Approver.Requests);

        app!.Dispose(); // "Terminar modo agente"
        Assert.False(Path.Exists(AgentGrantChannel.SocketIn(Channel)));
        h.Approver.Answer = false;
        Assert.True((await WritePreset(1)).IsError);
        Assert.Single(h.Approver.Requests);
    }

    public static TheoryData<string> Invalid => ["slot-out", "action-not-allowed", "bad-range", "old-version", "no-slots"];

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task An_invalid_or_insufficient_grant_falls_back_to_the_dialog_and_a_no_writes_nothing(string why)
    {
        Grant(why switch
        {
            "slot-out" => NewGrant(slots: [new SlotRange(10, 20)]),
            "action-not-allowed" => NewGrant(actions: [AgentActions.Edit, AgentActions.Bank, AgentActions.Resources]),
            "bad-range" => NewGrant(slots: [new SlotRange(0, 300)]),
            "old-version" => NewGrant(version: 0),
            _ => NewGrant(slots: []),
        });
        await AssertAskedAndNothingWritten();
    }

    [Fact]
    public async Task Every_touched_slot_of_a_bank_operation_must_be_inside_the_ranges()
    {
        Grant(NewGrant(slots: [new SlotRange(0, 1)]));
        h.Approver.Answer = false;
        var outside = await h.Call("swap_presets", new { first = "01-A", second = "01-C" });
        Assert.True(outside.IsError);
        Assert.Single(h.Approver.Requests);

        h.Approver.Requests.Clear();
        served = NewGrant(slots: [new SlotRange(0, 2)]);
        Json(await h.Call("swap_presets", new { first = "01-A", second = "01-C" }));
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task Upload_ir_into_an_empty_slot_uses_the_grant_but_an_occupied_one_always_asks()
    {
        Grant();
        Json(await h.Call("upload_ir", new { slot = 3, wavPath = T3ToolsTests.Wav(h, "a.wav"), name = "Vacia" }));
        Assert.Empty(h.Approver.Requests);

        h.Approver.Answer = false;
        var occupied = await h.Call("upload_ir", new { slot = 1, wavPath = T3ToolsTests.Wav(h, "b.wav") });
        Assert.True(occupied.IsError);
        Assert.Contains("sobrescribe «Mesa 1»", Assert.Single(h.Approver.Requests).Message);
        Assert.Equal("Mesa 1", h.Link.Resources.Ir[0].Name);
    }

    [Fact]
    public async Task Upload_snaptone_and_undo_always_ask_even_with_every_group_granted()
    {
        Grant();
        h.Approver.Answer = false;
        var snap = await h.Call("upload_snaptone", new { slot = 2, cloPath = T3ToolsTests.Clo(h, "tone.clo"), name = "Plexi" });
        Assert.True(snap.IsError);
        Assert.Single(h.Approver.Requests);

        h.Approver.Answer = true;
        h.Approver.Requests.Clear();
        Json(await WritePreset()); // by grant
        Assert.Empty(h.Approver.Requests);
        h.Approver.Answer = false;
        var undo = await h.Call("undo_last_write");
        Assert.True(undo.IsError);
        Assert.Single(h.Approver.Requests);
        Assert.Equal(Presets.Named("Nuevo"), h.Link.Bank.Slots[2]);
    }

    // ---------- odd/tasks/gateway-create-scenes.md S3, L9: create_scenes belongs to the edit group ----------

    /// <summary>Slot 2 (01-C) has no Scenes; the firmware reports the words Scenes own (as in CreateScenesTests).</summary>
    void SceneLessPreset()
    {
        var owned = new ushort[11];
        owned[8] = 1; // DLY Mix
        h.Link.Scenes!.EmptyOwned = owned;
    }

    [Fact]
    public void Create_scenes_is_in_the_edit_group_and_undo_is_in_none()
    {
        Assert.Equal(AgentActions.Edit, AgentActions.GroupOf("create_scenes"));
        Assert.Null(AgentActions.GroupOf("undo_last_write"));
    }

    [Fact]
    public async Task Create_scenes_on_a_preset_without_scenes_is_approved_by_an_edit_grant_without_the_dialog()
    {
        SceneLessPreset();
        Grant(NewGrant(actions: [AgentActions.Edit], slots: [new SlotRange(2, 2)]));
        h.Approver.Answer = false; // a dialog would refuse: the write proves it was not asked

        var json = Json(await h.Call("create_scenes", new { slot = 2 }));

        Assert.Empty(h.Approver.Requests);
        Assert.True(json["verified"]!.GetValue<bool>());
        Assert.True(h.Link.Scenes!.Banks[2].View.HasScenes);
        Assert.Equal("aprobado por permiso", Entry(json)["Approval"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("no-edit")]
    [InlineData("slot-outside")]
    public async Task Create_scenes_without_an_edit_grant_covering_the_slot_still_shows_the_dialog(string why)
    {
        SceneLessPreset();
        Grant(why == "no-edit"
            ? NewGrant(actions: [AgentActions.Write, AgentActions.Bank, AgentActions.Resources])
            : NewGrant(actions: [AgentActions.Edit], slots: [new SlotRange(10, 20)]));
        h.Approver.Answer = false;

        var result = await h.Call("create_scenes", new { slot = 2 });

        Assert.True(result.IsError);
        Assert.Single(h.Approver.Requests);
        Assert.False(h.Link.Scenes!.Banks.ContainsKey(2));
    }

    [Fact]
    public async Task Undo_after_create_scenes_by_grant_still_asks_the_dialog()
    {
        SceneLessPreset();
        Grant();
        Json(await h.Call("create_scenes", new { slot = 2 }));
        Assert.Empty(h.Approver.Requests);
        h.Approver.Answer = false;

        var undo = await h.Call("undo_last_write");

        Assert.True(undo.IsError);
        Assert.Single(h.Approver.Requests);
        Assert.True(h.Link.Scenes!.Banks[2].View.HasScenes); // refused: the bank is still there
    }

    // ---------- D2, D3: not undoable or warned -> the dialog ----------

    [Fact]
    public async Task A_write_that_would_destroy_unreadable_scenes_always_asks_even_with_a_grant()
    {
        Grant();
        h.Link.Scenes = null; // the firmware has Scenes but this session cannot read or restore them
        h.Approver.Answer = false;
        byte[] before = h.Link.Bank.Slots[2];
        var result = await WritePreset();
        Assert.True(result.IsError);
        Assert.Contains("no se pueden conservar las escenas", Assert.Single(h.Approver.Requests).Message);
        Assert.Equal(before, h.Link.Bank.Slots[2]);
    }

    [Fact]
    public async Task A_plan_warning_forces_the_dialog_even_with_a_grant()
    {
        Grant();
        const int Dly = 8;
        var owned = new ushort[11];
        owned[Dly] = 1; // the Scenes own DLY Mix
        h.Link.Scenes!.Bank(2, 4, owned);
        // Other DLY model: the blocks change, so the Scenes would be cleared (copy kept in the journal).
        var incoming = new PresetDocument(Presets.Named("Otros bloques"));
        var catalog = Presets.Mx42();
        uint other = catalog.ForModule(Dly).First(a => a.Code != incoming.GetEffect(Dly).Code && a.ParametersKnown && !a.IsNone && catalog.Find(Dly, a.Code) is not null).Code;
        byte[] bytes = incoming.ToBytes();
        var record = incoming.Records.Single(r => r.Type == 20 && r.Length >= 72 && bytes[r.Offset + 4] == Dly);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(record.Offset + 8), other);
        h.Approver.Answer = false;
        byte[] before = h.Link.Bank.Slots[2];

        var result = await h.Call("write_preset", new { slot = 2, prstPath = h.File("otros.prst", Presets.Resum(bytes)) });

        Assert.True(result.IsError);
        Assert.Contains("las escenas se borrarán", Assert.Single(h.Approver.Requests).Message);
        Assert.Equal(before, h.Link.Bank.Slots[2]);
    }

    // ---------- D4: re-checked right before the write ----------

    [Fact]
    public async Task A_grant_withdrawn_after_approval_stops_the_write_before_anything_is_sent()
    {
        Grant();
        h.Link.OnOpen = opened => { if (opened == 2) app!.Dispose(); }; // "Terminar modo agente" while re-opening the pedal
        byte[] before = h.Link.Bank.Slots[2];
        var result = await WritePreset();

        Assert.True(result.IsError);
        Assert.Contains("ya no cubre", result.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(before, h.Link.Bank.Slots[2]);
        Assert.Equal(WriteJournal.Cancelled, EntryIn(result.Text)["Status"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_grant_narrowed_after_approval_also_stops_the_write()
    {
        Grant();
        h.Link.OnOpen = opened => { if (opened == 2) served = NewGrant(slots: [new SlotRange(10, 20)]); };
        var result = await WritePreset();
        Assert.True(result.IsError);
        Assert.False(h.Link.Bank.Wrote);
    }

    // ---------- S17, D5 ----------

    sealed class SteppingTime(TimeSpan step) : TimeProvider
    {
        long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks += step.Ticks; // every read moves the clock
    }

    [Fact]
    public async Task The_dialog_gets_only_what_is_left_of_the_call_budget()
    {
        h.Tools.Time = new SteppingTime(TimeSpan.FromSeconds(20)); // the call arrived 20 s before the dialog
        Json(await WritePreset());
        Assert.Equal(OsascriptApprover.Seconds - 20, Assert.Single(h.Approver.Requests).Seconds);
    }

    [Fact]
    public async Task With_no_time_left_in_the_call_budget_nothing_is_asked_or_written()
    {
        h.Tools.Time = new SteppingTime(TimeSpan.FromSeconds(OsascriptApprover.Seconds - 2));
        byte[] before = h.Link.Bank.Slots[2];
        var result = await WritePreset();
        Assert.True(result.IsError);
        Assert.Empty(h.Approver.Requests);
        Assert.Equal(before, h.Link.Bank.Slots[2]);
        Assert.Contains($"{OsascriptApprover.Seconds} s", result.Text);
    }

    [Fact]
    public async Task A_cancelled_call_never_writes_even_with_a_grant()
    {
        Grant();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        byte[] before = h.Link.Bank.Slots[2];
        var result = await h.Tools.CallAsync("write_preset",
            JsonSerializer.SerializeToElement(new { slot = 2, prstPath = h.File("nuevo.prst", Presets.Named("Nuevo")) }), cancel.Token);
        Assert.True(result.IsError);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(before, h.Link.Bank.Slots[2]);
    }

    [Fact]
    public void The_dialog_gives_up_at_50_seconds_by_default_before_the_60_second_client_timeout()
    {
        Assert.Equal(50, OsascriptApprover.DefaultSeconds);
        Assert.Equal(50, OsascriptApprover.SecondsFrom(null));
        Assert.Equal(50, OsascriptApprover.SecondsFrom("nope"));
        Assert.Equal(50, OsascriptApprover.SecondsFrom("1"));
        Assert.Equal(30, OsascriptApprover.SecondsFrom("30"));
        Assert.True(OsascriptApprover.DefaultSeconds + OsascriptApprover.KillMargin < 60);
        Assert.Equal(12, OsascriptApprover.WaitOf(new ApprovalRequest("t", "m", 12)));
        Assert.Equal(OsascriptApprover.Seconds, OsascriptApprover.WaitOf(new ApprovalRequest("t", "m", 999)));
        Assert.Contains("giving up after 12", OsascriptApprover.Arguments(new ApprovalRequest("t", "m", 12))[1]);
    }

    [Fact]
    public async Task A_dialog_that_times_out_writes_nothing()
    {
        var approver = new OsascriptApprover((_, _, _) => Task.FromResult((0, "button returned:, gave up:true")));
        using var other = new Harness(approver);
        byte[] before = other.Link.Bank.Slots[2];
        var result = await other.Call("write_preset", new { slot = 2, prstPath = other.File("n.prst", Presets.Named("Nuevo")) });
        Assert.True(result.IsError);
        Assert.Contains("50 s", result.Text);
        Assert.Equal(before, other.Link.Bank.Slots[2]);
    }

    // ---------- odd/tasks/gateway-presets-resources.md S6: block model / resource are `edit`, upload_nam is `resources` ----------

    string OtherAmp()
    {
        var catalog = Presets.Mx42();
        uint current = new PresetDocument(h.Link.Bank.Slots[2]).GetEffect(3).Code;
        return catalog.ForModule(3).First(a => a.Code != current && a.ParametersKnown && !a.IsNone && a.Code >> 24 != 0xeb && GatewayTools.ResourceOf(3, a.Code) is null).Name;
    }

    void NamLoaderFirmware() => h.Link.Detected = DetectedFirmware.Custom(
        FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission | FirmwareFlags.NamNames | FirmwareFlags.NamUpload | FirmwareFlags.NamRecovery,
        1024, true, true, 7, [1, 2, 3, 4]);

    [Fact]
    public void Block_model_and_resource_assignment_are_in_the_edit_group_and_upload_nam_in_resources()
    {
        Assert.Equal(AgentActions.Edit, AgentActions.GroupOf("set_block_model"));
        Assert.Equal(AgentActions.Edit, AgentActions.GroupOf("set_block_resource"));
        Assert.Equal(AgentActions.Resources, AgentActions.GroupOf("upload_nam"));
    }

    [Fact]
    public async Task Set_block_model_and_resource_with_an_edit_grant_inside_its_slots_skip_the_dialog_and_journal_the_permission()
    {
        Grant(NewGrant(actions: [AgentActions.Edit], slots: [new SlotRange(2, 2)]));
        h.Approver.Answer = false; // a dialog would refuse: the write proves it was not asked

        var model = Json(await h.Call("set_block_model", new { slot = 2, module = "AMP", model = OtherAmp() }));
        var resource = Json(await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1 }));

        Assert.Empty(h.Approver.Requests);
        Assert.Equal("aprobado por permiso", Entry(model)["Approval"]!.GetValue<string>());
        Assert.Equal("aprobado por permiso", Entry(resource)["Approval"]!.GetValue<string>());
        Assert.Equal(0x0a100000u, new PresetDocument(h.Link.Bank.Slots[2]).GetEffect(5).Code);
    }

    [Theory]
    [InlineData("no-edit")]
    [InlineData("slot-outside")]
    public async Task Set_block_model_and_resource_without_an_edit_grant_covering_the_slot_still_show_the_dialog(string why)
    {
        Grant(why == "no-edit"
            ? NewGrant(actions: [AgentActions.Write, AgentActions.Bank, AgentActions.Resources])
            : NewGrant(actions: [AgentActions.Edit], slots: [new SlotRange(10, 20)]));
        h.Approver.Answer = false;
        byte[] before = h.Link.Bank.Slots[2];

        Assert.True((await h.Call("set_block_model", new { slot = 2, module = "AMP", model = OtherAmp() })).IsError);
        Assert.True((await h.Call("set_block_resource", new { slot = 2, module = "CAB", ir = 1 })).IsError);

        Assert.Equal(2, h.Approver.Requests.Count);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(before, h.Link.Bank.Slots[2]);
    }

    [Fact]
    public async Task A_model_change_on_a_preset_with_scenes_shows_the_dialog_even_with_an_edit_grant_because_the_scenes_are_cleared()
    {
        Grant();
        var owned = new ushort[11];
        owned[8] = 1;
        h.Link.Scenes!.Bank(2, 4, owned);
        h.Approver.Answer = false;

        var result = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = OtherAmp() });

        Assert.True(result.IsError);
        Assert.Contains("las escenas se borrarán", Assert.Single(h.Approver.Requests).Message);
        Assert.False(h.Link.Bank.Wrote);
        Assert.True(h.Link.Scenes.Banks[2].View.HasScenes);
    }

    [Fact]
    public async Task A_model_change_that_restarts_assignments_shows_the_dialog_even_with_an_edit_grant()
    {
        Grant();
        var catalog = Presets.Mx42();
        var document = new PresetDocument(h.Link.Bank.Slots[2]);
        var parameter = catalog.Find(3, document.GetEffect(3).Code)!.Parameters.First(p => p.Slot > 0);
        document.SetDestination(false, document.Expression[0].Slot, 3, (ushort)parameter.Slot, catalog);
        h.Link.Bank.Slots[2] = document.ToBytes();
        h.Approver.Answer = false;

        var result = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = OtherAmp() });

        Assert.True(result.IsError);
        Assert.Contains("Atención", Assert.Single(h.Approver.Requests).Message);
        Assert.False(h.Link.Bank.Wrote);
    }

    [Fact]
    public async Task Upload_nam_always_asks_the_dialog_with_every_group_granted_whether_the_slot_is_occupied_or_empty()
    {
        NamLoaderFirmware();
        Grant();
        h.Approver.Answer = false;
        string nam = h.File("amp.nam", NamUploadTests.ValidNam());

        var occupied = await h.Call("upload_nam", new { slot = 1, file = nam, name = "Nuevo" });
        var empty = await h.Call("upload_nam", new { slot = 2, file = nam });

        Assert.True(occupied.IsError);
        Assert.True(empty.IsError);
        Assert.Equal(2, h.Approver.Requests.Count);
        Assert.Contains("sobrescribe «Plexi Crunch»", h.Approver.Requests[0].Message);
        Assert.DoesNotContain(h.Link.Resources.Calls, c => c.StartsWith("upload-nam", StringComparison.Ordinal));
        Assert.Equal("Plexi Crunch", h.Link.Resources.Nam[0].Name);
        Assert.False(h.Link.Resources.Nam[1].Occupied);
    }
}
