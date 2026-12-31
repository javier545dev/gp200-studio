using Xunit;
using static Gp200.Replica.SyncSupport;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md S9 / T12: "Sincronizar seleccionados". Only the chosen ready items are sent, after a full
/// backup and ONE confirmation that lists everything, each through the host's existing guarded write seam, in queue order.
/// Sent items leave the queue, failures stay with their reason, and nothing is ever sent offline, unconfirmed or by itself.
/// </summary>
[Collection("UiLanguage")]
public sealed class SyncRunnerTests : IDisposable
{
    readonly string original = UiText.Language;

    public SyncRunnerTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose() => UiText.Language = original;

    static (SyncQueue Queue, FakeHost Host, SyncRunner Runner) Setup(PedalSnapshot? pedal = null)
    {
        var queue = new SyncQueue(TempRoot());
        var host = new FakeHost { Snapshot = pedal ?? Pedal(nam: [.. Enumerable.Range(0, 32).Select(_ => Empty())], ir: [.. Enumerable.Range(0, 20).Select(_ => Empty())]) };
        return (queue, host, new SyncRunner(queue, host));
    }

    static SyncChoice Pick(SyncItem item, bool overwrite = false) => new(item.Id, overwrite);

    [Fact]
    public async Task Sends_only_the_selected_ready_items_in_queue_order_after_one_backup_and_one_confirmation()
    {
        var (queue, host, runner) = Setup();
        var first = queue.Add(PresetDraft(5, "Primero"));
        var skipped = queue.Add(PresetDraft(6, "Sin elegir"));
        var second = queue.Add(NamDraft(3, "Segundo"));
        var third = queue.Add(SettingDraft(3, 1));
        host.Snapshot = Pedal(nam: [.. Enumerable.Range(0, 32).Select(_ => Empty())], globals: new Dictionary<int, int> { [3] = 0 });

        // The selection arrives in another order than the queue's: the queue order wins.
        var result = await runner.RunAsync([Pick(third), Pick(first), Pick(second)]);

        Assert.Null(result.Refusal);
        Assert.False(result.Cancelled);
        Assert.Equal(["snapshot", "confirm", "backup", "write:Preset:5", "write:Nam:3", "write:Setting:3", "after:3"], host.Calls);
        Assert.Single(host.Questions);
        Assert.Equal([first.Id, second.Id, third.Id], result.Sent.Select(i => i.Id).ToArray());
        Assert.Empty(result.Failed);
        Assert.Equal("/tmp/gp200-backup", result.BackupFolder);
        Assert.Equal([skipped.Id], queue.Items().Select(i => i.Id).ToArray());
    }

    [Fact]
    public async Task The_write_seam_gets_the_stored_bytes_and_scenes()
    {
        var (queue, host, runner) = Setup();
        var item = queue.Add(PresetDraft(5, "Con escenas", scenes: [7, 7, 7]));

        await runner.RunAsync([Pick(item)]);

        var write = Assert.Single(host.Writes);
        Assert.Equal(Preset("Con escenas"), write.Payload);
        Assert.Equal([7, 7, 7], write.Scenes);
        Assert.Equal(item.Id, write.Item.Id);
    }

    [Fact]
    public async Task The_one_confirmation_lists_every_item_and_says_a_full_backup_comes_first()
    {
        var (queue, host, runner) = Setup(Pedal([Slot(5, "Lo viejo")], nam: [.. Enumerable.Range(0, 32).Select(_ => Empty())]));
        var a = queue.Add(PresetDraft(5, "Chocolate"));
        var b = queue.Add(NamDraft(7, "Clean A2"));

        await runner.RunAsync([Pick(a), Pick(b)]);

        var question = Assert.Single(host.Questions);
        Assert.Contains("Chocolate", question);
        Assert.Contains("02-B", question);
        Assert.Contains("Lo viejo", question);   // what it replaces
        Assert.Contains("Clean A2", question);
        Assert.Contains("NAM 07", question);
        Assert.Contains("respaldo completo", question);
    }

    [Fact]
    public async Task Nothing_is_sent_when_the_confirmation_is_declined()
    {
        var (queue, host, runner) = Setup();
        var item = queue.Add(PresetDraft(5, "Nada"));
        host.Answer = false;

        var result = await runner.RunAsync([Pick(item)]);

        Assert.True(result.Cancelled);
        Assert.Equal(["snapshot", "confirm"], host.Calls);   // no backup, no write, no refresh
        Assert.Empty(host.Writes);
        Assert.Equal([item.Id], queue.Items().Select(i => i.Id).ToArray());
    }

    [Fact]
    public async Task Offline_nothing_is_read_asked_or_sent()
    {
        var (queue, host, runner) = Setup();
        var item = queue.Add(PresetDraft(5, "Nada"));
        host.Connected = false;

        var result = await runner.RunAsync([Pick(item)]);

        Assert.NotNull(result.Refusal);
        Assert.Contains("Conecta", result.Refusal);
        Assert.Empty(host.Calls);
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public async Task A_busy_pedal_refuses_before_reading_or_asking()
    {
        var (queue, host, runner) = Setup();
        var item = queue.Add(PresetDraft(5, "Nada"));
        host.Busy = true;

        var result = await runner.RunAsync([Pick(item)]);

        Assert.NotNull(result.Refusal);
        Assert.Empty(host.Calls);
    }

    [Fact]
    public async Task An_empty_selection_is_refused_without_asking_anything()
    {
        var (queue, host, runner) = Setup();
        queue.Add(PresetDraft(5, "Nada"));

        var result = await runner.RunAsync([]);

        Assert.NotNull(result.Refusal);
        Assert.Empty(host.Calls);
    }

    [Fact]
    public async Task A_conflict_is_skipped_unless_that_item_is_explicitly_overwritten()
    {
        var pedal = Pedal([Slot(5, "Cambio en pedal")]);
        var (queue, host, runner) = Setup(pedal);
        var stale = queue.Add(PresetDraft(5, "Viejo plan", pedalFingerprint: Fp(Preset("Lo que habia"))));
        var fine = queue.Add(PresetDraft(9, "Libre", pedalFingerprint: "empty"));

        var withoutOverwrite = await runner.RunAsync([Pick(stale), Pick(fine)]);

        Assert.Equal([fine.Id], withoutOverwrite.Sent.Select(i => i.Id).ToArray());
        Assert.Equal([stale.Id], withoutOverwrite.Skipped.Select(s => s.Item.Id).ToArray());
        Assert.Contains("cambió", withoutOverwrite.Skipped[0].Reason);
        Assert.Equal([stale.Id], queue.Items().Select(i => i.Id).ToArray());

        host.Calls.Clear();
        var overwrite = await runner.RunAsync([Pick(stale, overwrite: true)]);

        Assert.Equal([stale.Id], overwrite.Sent.Select(i => i.Id).ToArray());
        Assert.Contains("Sobrescribir", host.Questions[^1]);
        Assert.Contains("Cambio en pedal", host.Questions[^1]);
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public async Task An_invalid_item_is_never_sent_even_when_chosen_and_overwritten()
    {
        var (queue, host, runner) = Setup();
        var bad = queue.Add(PresetDraft(300, "Fuera de rango"));
        var good = queue.Add(PresetDraft(1, "Bien"));

        var result = await runner.RunAsync([Pick(bad, overwrite: true), Pick(good)]);

        Assert.Equal([good.Id], result.Sent.Select(i => i.Id).ToArray());
        Assert.Equal([bad.Id], result.Skipped.Select(s => s.Item.Id).ToArray());
        Assert.DoesNotContain(host.Writes, w => w.Item.Id == bad.Id);
    }

    [Fact]
    public async Task When_only_unsendable_items_are_chosen_nothing_is_asked()
    {
        var (queue, host, runner) = Setup();
        var bad = queue.Add(PresetDraft(300, "Fuera de rango"));

        var result = await runner.RunAsync([Pick(bad)]);

        Assert.NotNull(result.Refusal);
        Assert.Equal(["snapshot"], host.Calls);
    }

    [Fact]
    public async Task The_pedal_is_read_again_so_an_item_that_turned_into_a_conflict_since_the_list_was_painted_is_not_overwritten_silently()
    {
        var (queue, host, runner) = Setup();
        var item = queue.Add(PresetDraft(5, "Plan", pedalFingerprint: "empty"));
        var painted = SyncPlanner.Evaluate(queue.Items(), host.Snapshot);
        Assert.Equal(SyncStatus.Ready, painted[0].Status);

        host.Snapshot = Pedal([Slot(5, "Otro lo escribio")]);   // the pedal changed after the list was shown
        var result = await runner.RunAsync([Pick(item)]);

        Assert.Empty(result.Sent);
        Assert.Single(result.Skipped);
        Assert.Empty(host.Writes);
    }

    [Fact]
    public async Task No_write_happens_when_the_backup_fails_or_returns_nothing()
    {
        foreach (var throws in new[] { true, false })
        {
            var (queue, host, runner) = Setup();
            var item = queue.Add(PresetDraft(5, "Nada"));
            if (throws) host.BackupThrows = true; else host.BackupFolder = null;

            var result = await runner.RunAsync([Pick(item)]);

            Assert.NotNull(result.Refusal);
            Assert.Contains("respaldo", result.Refusal);
            Assert.Empty(host.Writes);
            Assert.Equal(1, queue.Count);
        }
    }

    [Fact]
    public async Task A_failed_item_stays_in_the_queue_with_its_reason_and_the_rest_still_go()
    {
        var (queue, host, runner) = Setup();
        var a = queue.Add(PresetDraft(1, "A"));
        var b = queue.Add(PresetDraft(2, "B"));
        var c = queue.Add(PresetDraft(3, "C"));
        host.FailOn.Add(b.Id);

        var result = await runner.RunAsync([Pick(a), Pick(b), Pick(c)]);

        Assert.Equal([a.Id, c.Id], result.Sent.Select(i => i.Id).ToArray());
        var failure = Assert.Single(result.Failed);
        Assert.Equal(b.Id, failure.Item.Id);
        Assert.Contains("la pedalera no respondió", failure.Reason);
        Assert.Equal([b.Id], queue.Items().Select(i => i.Id).ToArray());
        Assert.EndsWith("after:3", host.Calls[^1]);
    }

    [Fact]
    public async Task An_item_whose_stored_payload_is_gone_fails_without_reaching_the_pedal()
    {
        var root = TempRoot();
        var queue = new SyncQueue(root);
        var host = new FakeHost { Snapshot = Pedal(nam: [.. Enumerable.Range(0, 32).Select(_ => Empty())]) };
        var runner = new SyncRunner(queue, host);
        var item = queue.Add(NamDraft(3, "Se perderá"));
        File.Delete(Path.Combine(root, item.Id + ".payload"));

        var result = await runner.RunAsync([Pick(item)]);

        Assert.Empty(host.Writes);
        Assert.Empty(result.Sent);
        Assert.Equal(1, queue.Count);   // damaged items are skipped as invalid
        Assert.Single(result.Skipped);
    }

    [Fact]
    public async Task Nothing_runs_on_its_own_creating_a_runner_or_adding_items_sends_nothing()
    {
        var (queue, host, _) = Setup();
        queue.Add(PresetDraft(5, "Quieto"));
        queue.Add(NamDraft(1, "Quieto"));
        await Task.Delay(50);
        Assert.Empty(host.Calls);
    }
}
