using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md S9 / T12: the local queue of pending changes (<c>Studio/Sync/SyncQueue.cs</c>). One folder
/// under the app data folder, one <c>&lt;id&gt;.json</c> per item next to its payload files, so an agent can append an item
/// without rewriting anything. A missing folder, a corrupt item or a damaged payload never throws.
/// </summary>
public sealed class SyncQueueTests
{
    static SyncQueue Open(out string root)
    {
        root = SyncSupport.TempRoot();
        return new SyncQueue(root);
    }

    [Fact]
    public void A_missing_folder_is_an_empty_queue()
    {
        var queue = new SyncQueue(Path.Combine(SyncSupport.TempRoot(), "never-created"));
        Assert.Empty(queue.Items());
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void Every_kind_round_trips_through_a_new_instance_on_the_same_folder()
    {
        var first = Open(out var root);
        byte[] scenes = [9, 8, 7];
        var preset = first.Add(SyncSupport.PresetDraft(12, "Chocolate", pedalFingerprint: "abc", pedalName: "Viejo", scenes: scenes));
        var nam = first.Add(SyncSupport.NamDraft(5, "Clean A2", pedalFingerprint: "empty"));
        var ir = first.Add(SyncSupport.IrDraft(3, "Room"));
        var drum = first.Add(new SyncDraft(SyncKind.Drum, SyncSource.App, 7, "Mi patrón", Payload: [1, 1, 2, 3]));
        var setting = first.Add(SyncSupport.SettingDraft(3, 4, pedalFingerprint: "value:1"));
        var snap = first.Add(new SyncDraft(SyncKind.SnapTone, SyncSource.Agent, 2, "Cap", Payload: [5, 5], Note: "nota del agente"));

        var second = new SyncQueue(root);
        var items = second.Items();

        Assert.Equal(6, items.Count);
        Assert.Equal([preset.Id, nam.Id, ir.Id, drum.Id, setting.Id, snap.Id], items.Select(i => i.Id).ToArray());
        var back = items.Single(i => i.Id == preset.Id);
        Assert.Equal(SyncKind.Preset, back.Kind);
        Assert.Equal(SyncSource.App, back.Source);
        Assert.Equal(12, back.Slot);
        Assert.Equal("Chocolate", back.Name);
        Assert.Equal("abc", back.Fingerprint);
        Assert.Equal("Viejo", back.PedalName);
        Assert.Equal(DateTimeKind.Utc, back.CreatedUtc.Kind);
        Assert.Equal(preset.CreatedUtc, back.CreatedUtc);
        Assert.Equal(SyncSupport.Preset("Chocolate"), second.ReadPayload(back));
        Assert.Equal(scenes, second.ReadScenes(back));
        Assert.Null(back.Problem);
        var settingBack = items.Single(i => i.Id == setting.Id);
        Assert.Equal(4, settingBack.Value);
        Assert.Equal("value:1", settingBack.Fingerprint);
        Assert.Null(second.ReadPayload(settingBack));
        Assert.Equal(SyncSource.Agent, items.Single(i => i.Id == ir.Id).Source);
        Assert.Equal("nota del agente", items.Single(i => i.Id == snap.Id).Note);
        Assert.Equal([1, 1, 2, 3], second.ReadPayload(items.Single(i => i.Id == drum.Id)));
    }

    [Fact]
    public void Items_come_back_oldest_first_whatever_the_order_they_were_added_in()
    {
        var queue = Open(out _);
        var late = queue.Add(SyncSupport.NamDraft(1, "Late"), new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc));
        var early = queue.Add(SyncSupport.NamDraft(2, "Early"), new DateTime(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc));
        var middle = queue.Add(SyncSupport.NamDraft(3, "Middle"), new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc));

        Assert.Equal([early.Id, middle.Id, late.Id], queue.Items().Select(i => i.Id).ToArray());
    }

    [Fact]
    public void A_corrupt_or_unreadable_item_file_is_skipped_and_the_others_still_load()
    {
        var queue = Open(out var root);
        var good = queue.Add(SyncSupport.PresetDraft(1, "Bueno"));
        File.WriteAllText(Path.Combine(root, "aaaa.json"), "{ this is not json");
        File.WriteAllText(Path.Combine(root, "bbbb.json"), "");
        File.WriteAllText(Path.Combine(root, "cccc.json"), "[1,2,3]");
        File.WriteAllText(Path.Combine(root, "dddd.json"), """{"version":99,"id":"dddd","kind":"preset","source":"app","created":"2026-12-30T10:00:00Z","slot":1,"name":"x"}""");
        File.WriteAllText(Path.Combine(root, "eeee.json"), """{"version":1,"id":"eeee","kind":"toaster","source":"app","created":"2026-12-30T10:00:00Z","slot":1,"name":"x"}""");
        File.WriteAllBytes(Path.Combine(root, "ffff.json"), [0xFF, 0xFE, 0x00, 0x01]);
        File.WriteAllText(Path.Combine(root, "notes.txt"), "not an item");
        File.WriteAllText(Path.Combine(root, "gggg.json.tmp"), "{}");

        var items = queue.Items();

        Assert.Equal([good.Id], items.Select(i => i.Id).ToArray());
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void A_queue_whose_every_file_is_corrupt_is_just_empty()
    {
        var queue = Open(out var root);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "x.json"), "garbage");
        Assert.Empty(queue.Items());
    }

    [Fact]
    public void An_item_whose_id_does_not_match_its_file_name_is_ignored()
    {
        var queue = Open(out var root);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "real.json"), """{"version":1,"id":"../escape","kind":"setting","source":"agent","created":"2026-12-30T10:00:00Z","slot":3,"name":"x","value":2}""");
        File.WriteAllText(Path.Combine(root, "other.json"), """{"version":1,"id":"different","kind":"setting","source":"agent","created":"2026-12-30T10:00:00Z","slot":3,"name":"x","value":2}""");
        Assert.Empty(queue.Items());
    }

    [Fact]
    public void A_missing_or_changed_payload_keeps_the_item_but_marks_it_damaged()
    {
        var queue = Open(out var root);
        var missing = queue.Add(SyncSupport.NamDraft(1, "Gone"));
        var changed = queue.Add(SyncSupport.NamDraft(2, "Changed"));
        var scenesGone = queue.Add(SyncSupport.PresetDraft(3, "SinEscenas", scenes: [1, 2, 3]));
        File.Delete(Path.Combine(root, missing.Id + ".payload"));
        File.WriteAllBytes(Path.Combine(root, changed.Id + ".payload"), [9, 9, 9, 9]); // same length, other content
        File.Delete(Path.Combine(root, scenesGone.Id + ".scenes"));

        var items = queue.Items().ToDictionary(i => i.Id);

        Assert.NotNull(items[missing.Id].Problem);
        Assert.Null(queue.ReadPayload(items[missing.Id]));
        Assert.NotNull(items[changed.Id].Problem);
        Assert.Null(queue.ReadPayload(items[changed.Id]));
        Assert.NotNull(items[scenesGone.Id].Problem);
    }

    [Fact]
    public void A_preset_payload_that_is_not_1224_bytes_is_damaged()
    {
        var queue = Open(out _);
        var item = queue.Add(new SyncDraft(SyncKind.Preset, SyncSource.Agent, 4, "Corto", Payload: [1, 2, 3]));
        Assert.NotNull(queue.Items().Single(i => i.Id == item.Id).Problem);
    }

    [Fact]
    public void Remove_deletes_the_item_and_its_files_and_unknown_ids_are_harmless()
    {
        var queue = Open(out var root);
        var keep = queue.Add(SyncSupport.NamDraft(1, "Keep"));
        var drop = queue.Add(SyncSupport.PresetDraft(2, "Drop", scenes: [1]));

        Assert.True(queue.Remove(drop.Id));
        Assert.False(queue.Remove(drop.Id));
        Assert.False(queue.Remove("../outside"));
        Assert.False(queue.Remove("nope"));

        Assert.Equal([keep.Id], queue.Items().Select(i => i.Id).ToArray());
        Assert.Equal([keep.Id + ".json", keep.Id + ".payload"], Directory.GetFiles(root).Select(Path.GetFileName).Order().ToArray());
    }

    [Fact]
    public void Changed_fires_once_per_add_and_per_successful_remove()
    {
        var queue = Open(out _);
        int fired = 0;
        queue.Changed += () => fired++;
        var item = queue.Add(SyncSupport.NamDraft(1, "A"));
        Assert.Equal(1, fired);
        queue.Remove("missing");
        Assert.Equal(1, fired);
        queue.Remove(item.Id);
        Assert.Equal(2, fired);
    }

    [Fact]
    public void A_draft_that_cannot_work_is_refused_without_leaving_files()
    {
        var queue = Open(out var root);
        Assert.Throws<ArgumentException>(() => queue.Add(new SyncDraft(SyncKind.Setting, SyncSource.App, 3, "x")));          // no value
        Assert.Throws<ArgumentException>(() => queue.Add(new SyncDraft(SyncKind.Nam, SyncSource.App, 3, "x")));              // no payload
        Assert.Throws<ArgumentException>(() => queue.Add(new SyncDraft(SyncKind.Nam, SyncSource.App, 3, "x", Payload: []))); // empty payload
        Assert.Throws<ArgumentException>(() => queue.Add(new SyncDraft(SyncKind.Ir, SyncSource.App, 3, "  ", Payload: [1]))); // no name
        Assert.False(Directory.Exists(root) && Directory.GetFiles(root).Length > 0);
        Assert.Empty(queue.Items());
    }

    // The format the gateway will append (documented in Studio/Sync/SyncQueue.cs): payload files first, then <id>.json.
    [Fact]
    public void An_item_written_by_hand_in_the_documented_format_is_read_like_one_the_app_added()
    {
        var queue = Open(out var root);
        Directory.CreateDirectory(root);
        byte[] wav = [0x52, 0x49, 0x46, 0x46, 1, 2, 3, 4];
        File.WriteAllBytes(Path.Combine(root, "agent-0001.payload"), wav);
        var json = new Dictionary<string, object?>
        {
            ["version"] = 1, ["id"] = "agent-0001", ["kind"] = "ir", ["source"] = "agent", ["created"] = "2026-12-30T18:30:00Z",
            ["slot"] = 4, ["name"] = "Cabina", ["note"] = "para la canción", ["pedalFingerprint"] = "empty",
            ["payload"] = new { bytes = wav.Length, sha256 = Convert.ToHexStringLower(SHA256.HashData(wav)) },
        };
        File.WriteAllText(Path.Combine(root, "agent-0001.json"), JsonSerializer.Serialize(json));

        var item = Assert.Single(queue.Items());

        Assert.Equal(("agent-0001", SyncKind.Ir, SyncSource.Agent, 4, "Cabina", "empty"), (item.Id, item.Kind, item.Source, item.Slot, item.Name, item.Fingerprint));
        Assert.Equal(new DateTime(2026, 12, 30, 18, 30, 0, DateTimeKind.Utc), item.CreatedUtc);
        Assert.Null(item.Problem);
        Assert.Equal(wav, queue.ReadPayload(item));
    }

    [Fact]
    public void The_default_root_lives_under_the_historical_app_data_folder()
    {
        // Captured by SyncSupport before the whole test assembly was redirected to a temp folder.
        Assert.EndsWith(Path.Combine("GP200 Replica", "sync-queue"), SyncSupport.ProductionDefaultRoot);
    }
}
