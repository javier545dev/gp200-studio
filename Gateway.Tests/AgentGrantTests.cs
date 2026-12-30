using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// S16: a valid grant from the app's agent mode replaces the per-write dialog; anything doubtful (no grant, dead or
/// reused pid, corrupt file, action or slot not allowed, never-skipped cases) keeps the dialog. S17: dialog timing.
/// </summary>
public sealed class AgentGrantTests : IDisposable
{
    const int AppPid = 4242;
    const long AppStart = 1_798_000_000_000;
    readonly Harness h = new();

    public AgentGrantTests()
    {
        h.Tools.ProcessStart = pid => pid == AppPid ? AppStart : null;
    }

    public void Dispose() => h.Dispose();

    string GrantPath => Path.Combine(h.Folder, AgentGrants.FileName);

    void Grant(string[]? actions = null, SlotRange[]? slots = null, int pid = AppPid, long start = AppStart) =>
        AgentGrants.Write(GrantPath, new AgentGrant(AgentGrants.Version, actions ?? AgentActions.All, slots ?? [new SlotRange(0, 255)], pid, start, DateTime.UtcNow));

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static JsonNode Entry(JsonNode json) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(json["journal"]!.GetValue<string>(), WriteJournal.EntryFile)))!;

    Task<ToolResult> WritePreset(int slot = 2) =>
        h.Call("write_preset", new { slot, prstPath = h.File("nuevo.prst", Presets.Named("Nuevo")) });

    [Fact]
    public async Task A_valid_grant_writes_without_the_dialog_and_journals_aprobado_por_permiso()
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
    public async Task Without_a_grant_the_dialog_asks_and_the_journal_says_so()
    {
        var json = Json(await WritePreset());
        Assert.Single(h.Approver.Requests);
        Assert.Equal("aprobado en el diálogo", Entry(json)["Approval"]!.GetValue<string>());
    }

    public static TheoryData<string> Invalid => ["stale-pid", "wrong-start", "corrupt", "slot-out", "action-not-allowed", "bad-range", "old-version"];

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task An_invalid_grant_falls_back_to_the_dialog_and_a_no_writes_nothing(string why)
    {
        switch (why)
        {
            case "stale-pid": Grant(pid: 999_999); break;
            case "wrong-start": Grant(start: AppStart + 1); break;
            case "corrupt": File.WriteAllText(GrantPath, "{ \"Version\": 1, \"Actions\": [\"wri"); break;
            case "slot-out": Grant(slots: [new SlotRange(10, 20)]); break;
            case "action-not-allowed": Grant(actions: [AgentActions.Edit, AgentActions.Bank, AgentActions.Resources]); break;
            case "bad-range": Grant(slots: [new SlotRange(0, 300)]); break;
            case "old-version":
                File.WriteAllText(GrantPath, JsonSerializer.Serialize(new AgentGrant(0, AgentActions.All, [new SlotRange(0, 255)], AppPid, AppStart, DateTime.UtcNow)));
                break;
        }
        byte[] before = h.Link.Bank.Slots[2];
        h.Approver.Answer = false;

        var result = await WritePreset();

        Assert.True(result.IsError);
        Assert.Single(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(before, h.Link.Bank.Slots[2]);
    }

    [Fact]
    public async Task Every_touched_slot_of_a_bank_operation_must_be_inside_the_ranges()
    {
        Grant(slots: [new SlotRange(0, 1)]);
        h.Approver.Answer = false;
        var outside = await h.Call("swap_presets", new { first = "01-A", second = "01-C" });
        Assert.True(outside.IsError);
        Assert.Single(h.Approver.Requests);

        h.Approver.Requests.Clear();
        Grant(slots: [new SlotRange(0, 2)]);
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

    [Fact]
    public async Task A_grant_written_by_the_app_is_honored_and_ends_when_the_app_deletes_it()
    {
        Grant();
        Json(await WritePreset());
        Assert.Empty(h.Approver.Requests);

        Assert.True(AgentGrants.Delete(GrantPath)); // "Terminar modo agente"
        h.Approver.Answer = false;
        Assert.True((await WritePreset(1)).IsError);
        Assert.Single(h.Approver.Requests);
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
}
