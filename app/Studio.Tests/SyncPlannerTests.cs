using Xunit;
using static Gp200.Replica.SyncSupport;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md S9 / T12: the status of every pending item against what the pedal holds now:
/// ready, conflict (the pedal content changed since the item was queued; needs an explicit overwrite) or invalid (it cannot be
/// sent as it is). Pure: the pedal is a snapshot value, nothing here opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class SyncPlannerTests : IDisposable
{
    readonly string original = UiText.Language;

    public SyncPlannerTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose() => UiText.Language = original;

    static SyncQueue Queue() => new(TempRoot());

    static SyncEvaluation One(SyncQueue queue, SyncDraft draft, PedalSnapshot? pedal)
    {
        queue.Add(draft);
        return Assert.Single(SyncPlanner.Evaluate(queue.Items(), pedal));
    }

    // ---------- presets ----------

    [Fact]
    public void A_preset_whose_slot_still_holds_what_it_was_prepared_against_is_ready()
    {
        var old = Preset("Viejo");
        var pedal = Pedal([Slot(10, "Viejo", old)]);
        var result = One(Queue(), PresetDraft(10, "Nuevo", pedalFingerprint: Fp(old), pedalName: "Viejo"), pedal);

        Assert.Equal(SyncStatus.Ready, result.Status);
        Assert.Contains("03-C", result.Target);
        Assert.Contains("Nuevo", result.Summary);
        Assert.Contains("Viejo", result.Summary);
    }

    [Fact]
    public void A_preset_whose_slot_changed_since_it_was_queued_is_a_conflict_naming_what_is_there_now()
    {
        var pedal = Pedal([Slot(10, "Otro preset")]);
        var result = One(Queue(), PresetDraft(10, "Nuevo", pedalFingerprint: Fp(Preset("Viejo")), pedalName: "Viejo"), pedal);

        Assert.Equal(SyncStatus.Conflict, result.Status);
        Assert.Contains("Otro preset", result.Reason);
        Assert.Contains("Viejo", result.Reason);
    }

    [Fact]
    public void A_preset_queued_against_an_empty_slot_that_is_now_taken_is_a_conflict_and_still_empty_is_ready()
    {
        var queue = Queue();
        var empty = One(queue, PresetDraft(3, "Nuevo", pedalFingerprint: "empty"), Pedal());
        Assert.Equal(SyncStatus.Ready, empty.Status);

        var taken = One(Queue(), PresetDraft(3, "Nuevo", pedalFingerprint: "empty"), Pedal([Slot(3, "Ocupado")]));
        Assert.Equal(SyncStatus.Conflict, taken.Status);
    }

    [Fact]
    public void A_preset_queued_without_a_known_fingerprint_is_ready_and_says_what_it_will_replace()
    {
        var result = One(Queue(), PresetDraft(10, "Nuevo"), Pedal([Slot(10, "Lo que hay")]));

        Assert.Equal(SyncStatus.Ready, result.Status);
        Assert.Contains("Lo que hay", result.Summary);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(256)]
    public void A_preset_slot_outside_the_256_is_invalid(int slot)
    {
        var result = One(Queue(), PresetDraft(slot, "Nuevo"), Pedal());
        Assert.Equal(SyncStatus.Invalid, result.Status);
    }

    [Fact]
    public void A_preset_with_scenes_is_invalid_when_this_build_cannot_write_scenes_and_ready_otherwise()
    {
        var withoutScenes = One(Queue(), PresetDraft(1, "ConEscenas", scenes: [1, 2, 3]), Pedal(scenesUnsupported: "Esta versión de la app todavía no escribe escenas."));
        Assert.Equal(SyncStatus.Invalid, withoutScenes.Status);
        Assert.Contains("escenas", withoutScenes.Reason);

        var supported = One(Queue(), PresetDraft(1, "ConEscenas", scenes: [1, 2, 3]), Pedal());
        Assert.Equal(SyncStatus.Ready, supported.Status);
    }

    [Fact]
    public void A_preset_without_scenes_does_not_care_that_scenes_are_unsupported()
    {
        var result = One(Queue(), PresetDraft(1, "Simple"), Pedal(scenesUnsupported: "no escenas"));
        Assert.Equal(SyncStatus.Ready, result.Status);
    }

    // ---------- resources ----------

    [Fact]
    public void A_resource_slot_that_was_empty_when_queued_and_is_occupied_now_is_invalid()
    {
        var pedal = Pedal(ir: [.. Enumerable.Range(0, 20).Select(i => i == 2 ? Taken("Cabina vieja") : Empty())]);
        var result = One(Queue(), IrDraft(3, "Room", pedalFingerprint: SyncFingerprint.Resource(Empty())), pedal);

        Assert.Equal(SyncStatus.Invalid, result.Status);
        Assert.Contains("Cabina vieja", result.Reason);
        Assert.Contains("vacía", result.Reason);
    }

    [Fact]
    public void An_occupied_resource_slot_that_now_holds_something_else_is_a_conflict_and_unchanged_is_ready()
    {
        var before = SyncFingerprint.Resource(Taken("Original", 0x1234));
        Assert.Equal(SyncStatus.Ready, One(Queue(), IrDraft(5, "Nuevo", before), SyncSupport.Pedal(ir: Slots(Taken("Original", 0x1234)))).Status);
        Assert.Equal(SyncStatus.Conflict, One(Queue(), IrDraft(5, "Nuevo", before), SyncSupport.Pedal(ir: Slots(Taken("Otro")))).Status);
        Assert.Equal(SyncStatus.Conflict, One(Queue(), IrDraft(5, "Nuevo", before), SyncSupport.Pedal(ir: Slots(Empty()))).Status);
        Assert.Equal(SyncStatus.Conflict, One(Queue(), IrDraft(5, "Nuevo", before), SyncSupport.Pedal(ir: Slots(Taken("Original", 0x9999)))).Status);

        static IReadOnlyList<SyncResourceSlot> Slots(SyncResourceSlot slot) => [.. Enumerable.Range(0, 20).Select(i => i == 4 ? slot : Empty())];
    }

    [Fact]
    public void A_sum_the_pedal_reports_as_zero_is_not_a_content_check_so_the_name_decides()
    {
        // "IR sum reads 0" on the user's pedal (app/AGENTS.md): a missing or zero sum on either side compares by name only.
        var queuedWithoutSum = SyncFingerprint.Resource(Taken("Original", 0));
        IReadOnlyList<SyncResourceSlot> now = [.. Enumerable.Range(0, 20).Select(i => i == 0 ? Taken("Original", 0xABCD) : Empty())];
        Assert.Equal(SyncStatus.Ready, One(Queue(), IrDraft(1, "Nuevo", queuedWithoutSum), SyncSupport.Pedal(ir: now)).Status);
    }

    [Fact]
    public void A_resource_queued_without_a_fingerprint_is_ready_and_says_what_it_replaces()
    {
        IReadOnlyList<SyncResourceSlot> slots = [.. Enumerable.Range(0, 32).Select(i => i == 4 ? Taken("Amp viejo") : Empty())];
        var result = One(Queue(), NamDraft(5, "Nuevo"), SyncSupport.Pedal(nam: slots));

        Assert.Equal(SyncStatus.Ready, result.Status);
        Assert.Contains("Amp viejo", result.Summary);
        Assert.Contains("NAM 05", result.Target);
    }

    [Fact]
    public void A_resource_kind_the_firmware_lacks_is_invalid_with_the_firmware_reason()
    {
        var pedal = Pedal(nam: [.. Enumerable.Range(0, 32).Select(_ => Empty())], unsupported: new Dictionary<SyncKind, string> { [SyncKind.Nam] = "Este firmware no sube NAM." });
        var result = One(Queue(), NamDraft(5, "Nuevo"), pedal);

        Assert.Equal(SyncStatus.Invalid, result.Status);
        Assert.Equal("Este firmware no sube NAM.", result.Reason);
    }

    [Theory]
    [InlineData((int)SyncKind.Ir, 0)]
    [InlineData((int)SyncKind.Ir, 21)]
    [InlineData((int)SyncKind.Nam, 0)]
    [InlineData((int)SyncKind.Nam, 33)]
    [InlineData((int)SyncKind.SnapTone, 11)]
    [InlineData((int)SyncKind.Drum, 101)]
    public void A_resource_slot_out_of_range_is_invalid(int kind, int slot)
    {
        var result = One(Queue(), new SyncDraft((SyncKind)kind, SyncSource.App, slot, "Algo", Payload: [1, 2, 3, 4]), Pedal());
        Assert.Equal(SyncStatus.Invalid, result.Status);
    }

    [Fact]
    public void A_nam_name_the_pedal_would_refuse_is_invalid_before_anything_is_sent()
    {
        var result = One(Queue(), NamDraft(1, "Nombre demasiado largo para la ranura"), Pedal(nam: [.. Enumerable.Range(0, 32).Select(_ => Empty())]));
        Assert.Equal(SyncStatus.Invalid, result.Status);
        Assert.Contains("nombre", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_resource_group_the_pedal_could_not_be_read_for_is_invalid_with_that_reason()
    {
        var result = One(Queue(), IrDraft(1, "Room"), Pedal(ir: null)); // snapshot without the IR inventory
        Assert.Equal(SyncStatus.Invalid, result.Status);
        Assert.Contains("inventario", result.Reason);
    }

    // ---------- settings ----------

    [Fact]
    public void A_global_setting_is_ready_when_unchanged_and_a_conflict_when_the_pedal_moved_it()
    {
        // Selector 3 is "No CAB L" (0 OFF, 1 ON).
        var queued = SyncFingerprint.Setting(0);
        var ready = One(Queue(), SettingDraft(3, 1, queued), Pedal(globals: new Dictionary<int, int> { [3] = 0 }));
        Assert.Equal(SyncStatus.Ready, ready.Status);
        Assert.Contains("No CAB L", ready.Summary);

        var moved = One(Queue(), SettingDraft(3, 1, queued), Pedal(globals: new Dictionary<int, int> { [3] = 1 }));
        Assert.Equal(SyncStatus.Conflict, moved.Status);
    }

    [Theory]
    [InlineData(999, 1)]  // unknown selector
    [InlineData(3, 7)]    // out of range for the setting
    public void An_unknown_setting_or_an_out_of_range_value_is_invalid(int selector, int value)
    {
        var result = One(Queue(), SettingDraft(selector, value), Pedal(globals: new Dictionary<int, int> { [3] = 0 }));
        Assert.Equal(SyncStatus.Invalid, result.Status);
    }

    // ---------- common ----------

    [Fact]
    public void Offline_every_healthy_item_is_unchecked_and_a_damaged_one_is_still_invalid()
    {
        var queue = Queue();
        var good = queue.Add(PresetDraft(1, "Bueno"));
        var damaged = queue.Add(new SyncDraft(SyncKind.Preset, SyncSource.Agent, 2, "Corto", Payload: [1, 2, 3]));

        var results = SyncPlanner.Evaluate(queue.Items(), pedal: null).ToDictionary(r => r.Item.Id);

        Assert.Equal(SyncStatus.Unchecked, results[good.Id].Status);
        Assert.Equal(SyncStatus.Invalid, results[damaged.Id].Status);
    }

    [Fact]
    public void A_kind_this_build_cannot_send_is_invalid_even_when_the_slot_is_free()
    {
        var pedal = Pedal(unsupported: new Dictionary<SyncKind, string> { [SyncKind.Drum] = "La app todavía no envía patrones de batería desde la cola." });
        var result = One(Queue(), new SyncDraft(SyncKind.Drum, SyncSource.App, 5, "Patrón", Payload: [1, 2, 3, 4]), pedal);

        Assert.Equal(SyncStatus.Invalid, result.Status);
        Assert.Contains("batería", result.Reason);
    }

    [Fact]
    public void Evaluations_keep_the_queue_order_and_name_the_target_in_the_users_words()
    {
        var queue = Queue();
        queue.Add(PresetDraft(0, "Uno"));
        queue.Add(NamDraft(2, "Dos"));
        queue.Add(IrDraft(7, "Tres"));
        queue.Add(SettingDraft(3, 1));

        var pedal = Pedal(nam: [.. Enumerable.Range(0, 32).Select(_ => Empty())], ir: [.. Enumerable.Range(0, 20).Select(_ => Empty())], globals: new Dictionary<int, int> { [3] = 0 });
        var results = SyncPlanner.Evaluate(queue.Items(), pedal);

        Assert.Equal(["01-A", "NAM 02", "IR 07", "No CAB L"], results.Select(r => r.Target).ToArray());
    }
}
