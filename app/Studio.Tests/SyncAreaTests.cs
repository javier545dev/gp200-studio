using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;
using static Gp200.Replica.SyncSupport;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/roadmap-songs-live.md S9 / T12: the "Sincronizar" rail area (pending items with target, summary and status,
/// checkboxes, "Sincronizar seleccionados", "Quitar", "Sobrescribir igual"), the "N cambios pendientes" header badge and the
/// ways to queue from the app without a pedal. The pedal is a fake host everywhere: nothing opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class SyncAreaTests : IDisposable
{
    readonly string original = UiText.Language;

    public void Dispose() => UiText.Language = original;

    static EditorWindow Open(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.UseSyncQueueForTest(new SyncQueue(TempRoot()));   // the default folder is shared by the whole test process
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static SyncAreaView Show(EditorWindow window, FakeHost host, SyncQueue queue)
    {
        var view = new SyncAreaView(host, queue);
        window.AreaFactoryForTest = key => key == SyncAreaView.WindowKey ? view : null;
        Assert.True(window.NavigateAsync(SyncAreaView.WindowKey).GetAwaiter().GetResult());
        window.UpdateLayout();
        return view;
    }

    static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static IReadOnlyList<Border> Rows(Visual root) => [.. root.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "SyncRow")];

    static Border RowOf(Visual root, SyncItem item) => Rows(root).Single(r => (string?)r.Tag == item.Id);

    static T In<T>(Border row, string name) where T : Control => row.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static string Joined(Visual visual) => string.Join(" | ", visual.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? ""));

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static (SyncQueue Queue, FakeHost Host) Setup(bool connected = true)
    {
        var queue = new SyncQueue(TempRoot());
        var host = new FakeHost
        {
            Connected = connected,
            Snapshot = Pedal([Slot(10, "Cambiado")], nam: [.. Enumerable.Range(0, 32).Select(_ => Empty())], ir: [.. Enumerable.Range(0, 20).Select(_ => Empty())]),
        };
        return (queue, host);
    }

    // ---------- the list ----------

    [AvaloniaFact]
    public void Offline_the_rows_show_target_and_summary_with_an_unchecked_status_and_nothing_is_read()
    {
        var (queue, host) = Setup(connected: false);
        var preset = queue.Add(PresetDraft(0, "Chocolate"));
        var nam = queue.Add(NamDraft(5, "Clean A2"));
        var window = Open();

        var view = Show(window, host, queue);

        Assert.Equal(2, Rows(view).Count);
        var text = Joined(RowOf(view, preset));
        Assert.Contains("01-A", text);
        Assert.Contains("Chocolate", text);
        Assert.Contains("Sin revisar", text);
        Assert.Contains("NAM 05", Joined(RowOf(view, nam)));
        Assert.Empty(host.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Connected_the_rows_get_their_status_and_the_default_selection_follows_it()
    {
        var (queue, host) = Setup();
        var ready = queue.Add(PresetDraft(1, "Listo", pedalFingerprint: "empty"));
        var conflict = queue.Add(PresetDraft(10, "Conflicto", pedalFingerprint: Fp(Preset("Antes"))));
        var invalid = queue.Add(PresetDraft(300, "Invalido"));
        var window = Open();
        var view = Show(window, host, queue);

        await view.RefreshAsync();
        window.UpdateLayout();

        Assert.Equal([SyncKind.Preset], host.LastKinds!.ToArray());
        Assert.Contains("Listo", Joined(RowOf(view, ready)));
        Assert.Contains("Conflicto", Joined(RowOf(view, conflict)));
        Assert.Contains("No válido", Joined(RowOf(view, invalid)));
        Assert.True(In<CheckBox>(RowOf(view, ready), "SyncCheck").IsChecked);
        Assert.False(In<CheckBox>(RowOf(view, conflict), "SyncCheck").IsChecked);
        Assert.False(In<CheckBox>(RowOf(view, invalid), "SyncCheck").IsEnabled);
        Assert.False(In<CheckBox>(RowOf(view, invalid), "SyncCheck").IsChecked);
        // Only a conflict offers "Sobrescribir igual".
        Assert.True(In<CheckBox>(RowOf(view, conflict), "SyncOverwrite").IsVisible);
        Assert.Empty(RowOf(view, ready).GetVisualDescendants().OfType<CheckBox>().Where(c => c.Name == "SyncOverwrite" && c.IsVisible));
        Assert.Contains("Cambiado", Joined(RowOf(view, conflict)));   // why: what the pedal holds now
        window.Close();
    }

    [AvaloniaFact]
    public void An_empty_queue_shows_the_empty_state_and_no_rows()
    {
        var (queue, host) = Setup();
        var window = Open();

        var view = Show(window, host, queue);

        Assert.Empty(Rows(view));
        Assert.True(Named<Control>(view, "SyncEmpty").IsVisible);
        window.Close();
    }

    // ---------- sending ----------

    [AvaloniaFact]
    public async Task Run_sends_the_checked_rows_with_one_confirmation_and_the_sent_ones_leave_the_list()
    {
        var (queue, host) = Setup();
        var a = queue.Add(PresetDraft(1, "A", pedalFingerprint: "empty"));
        var b = queue.Add(PresetDraft(2, "B", pedalFingerprint: "empty"));
        var c = queue.Add(PresetDraft(3, "C", pedalFingerprint: "empty"));
        var window = Open();
        var view = Show(window, host, queue);
        await view.RefreshAsync();
        In<CheckBox>(RowOf(view, b), "SyncCheck").IsChecked = false;

        await view.RunSelectedAsync();
        window.UpdateLayout();

        Assert.Equal(["write:Preset:1", "write:Preset:3"], host.Calls.Where(c => c.StartsWith("write")).ToArray());
        Assert.Single(host.Questions);
        Assert.Equal([b.Id], queue.Items().Select(i => i.Id).ToArray());
        Assert.Equal([b.Id], Rows(view).Select(r => (string?)r.Tag).ToArray());
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_row_stays_with_its_reason_shown()
    {
        var (queue, host) = Setup();
        var good = queue.Add(PresetDraft(1, "Bien", pedalFingerprint: "empty"));
        var bad = queue.Add(PresetDraft(2, "Mal", pedalFingerprint: "empty"));
        host.FailOn.Add(bad.Id);
        var window = Open();
        var view = Show(window, host, queue);
        await view.RefreshAsync();

        await view.RunSelectedAsync();
        window.UpdateLayout();

        Assert.Equal([bad.Id], Rows(view).Select(r => (string?)r.Tag).ToArray());
        Assert.Contains("la pedalera no respondió", Joined(RowOf(view, bad)));
        Assert.Contains("No se envió", Joined(RowOf(view, bad)));
        Assert.Equal([bad.Id], queue.Items().Select(i => i.Id).ToArray());
        Assert.DoesNotContain(good.Id, queue.Items().Select(i => i.Id));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_run_button_offline_sends_nothing_and_says_to_connect()
    {
        var (queue, host) = Setup(connected: false);
        queue.Add(PresetDraft(1, "Nada"));
        var window = Open();
        var view = Show(window, host, queue);

        Click(Named<Button>(view, "SyncRun"));
        await Task.Delay(50);

        Assert.Empty(host.Calls);
        Assert.Equal(1, queue.Count);
        Assert.Contains("Conecta", Named<TextBlock>(view, "AreaStatus").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_declined_confirmation_leaves_every_row_in_place()
    {
        var (queue, host) = Setup();
        queue.Add(PresetDraft(1, "A", pedalFingerprint: "empty"));
        host.Answer = false;
        var window = Open();
        var view = Show(window, host, queue);
        await view.RefreshAsync();

        await view.RunSelectedAsync();

        Assert.Empty(host.Writes);
        Assert.Equal(1, queue.Count);
        Assert.Single(Rows(view));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_conflict_is_sent_only_after_its_own_Sobrescribir_igual()
    {
        var (queue, host) = Setup();
        var conflict = queue.Add(PresetDraft(10, "Conflicto", pedalFingerprint: Fp(Preset("Antes"))));
        var window = Open();
        var view = Show(window, host, queue);
        await view.RefreshAsync();

        await view.RunSelectedAsync();   // nothing is checked: refused, nothing asked
        Assert.Empty(host.Calls.Where(c => c is "confirm" or "backup"));

        var overwrite = In<CheckBox>(RowOf(view, conflict), "SyncOverwrite");
        overwrite.IsChecked = true;
        Assert.True(In<CheckBox>(RowOf(view, conflict), "SyncCheck").IsChecked);   // overwriting selects the row
        await view.RunSelectedAsync();

        Assert.Equal(["write:Preset:10"], host.Calls.Where(c => c.StartsWith("write")).ToArray());
        Assert.Equal(0, queue.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Quitar_removes_one_item_without_touching_the_pedal()
    {
        var (queue, host) = Setup();
        var a = queue.Add(PresetDraft(1, "A", pedalFingerprint: "empty"));
        var b = queue.Add(PresetDraft(2, "B", pedalFingerprint: "empty"));
        var window = Open();
        var view = Show(window, host, queue);
        await view.RefreshAsync();
        host.Calls.Clear();

        Click(In<Button>(RowOf(view, a), "SyncRemove"));
        window.UpdateLayout();

        Assert.Equal([b.Id], queue.Items().Select(i => i.Id).ToArray());
        Assert.Equal([b.Id], Rows(view).Select(r => (string?)r.Tag).ToArray());
        Assert.DoesNotContain(host.Calls, c => c.StartsWith("write") || c == "confirm" || c == "backup");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Reloading_picks_up_an_item_an_agent_added_to_the_folder_meanwhile()
    {
        var (queue, host) = Setup(connected: false);
        var window = Open();
        var view = Show(window, host, queue);
        Assert.Empty(Rows(view));

        new SyncQueue(queue.Root).Add(IrDraft(2, "Del agente"));   // another writer, same folder
        await view.RefreshAsync();
        window.UpdateLayout();

        Assert.Single(Rows(view));
        Assert.Contains("Del agente", Joined(view));
        window.Close();
    }

    // ---------- the badge and the rail ----------

    [AvaloniaFact]
    public void The_header_badge_counts_pending_changes_and_opens_the_Sync_area()
    {
        var window = Open();
        var badge = Named<Button>(window, "SyncBadge");
        Assert.False(badge.IsVisible);

        window.SyncQueue.Add(PresetDraft(1, "Uno"));
        window.UpdateLayout();
        Assert.True(badge.IsVisible);
        Assert.Equal("1 cambio pendiente", badge.Content);

        window.SyncQueue.Add(PresetDraft(2, "Dos"));
        window.UpdateLayout();
        Assert.Equal("2 cambios pendientes", badge.Content);

        Click(badge);
        window.UpdateLayout();
        Assert.IsType<SyncAreaView>(window.ActiveArea);

        foreach (var item in window.SyncQueue.Items()) window.SyncQueue.Remove(item.Id);
        window.UpdateLayout();
        Assert.False(badge.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_badge_reads_in_English_after_the_language_switch()
    {
        var window = Open();
        window.SyncQueue.Add(PresetDraft(1, "Uno"));
        window.SyncQueue.Add(PresetDraft(2, "Dos"));

        window.SwitchLanguageForTest();
        window.UpdateLayout();

        Assert.Equal("2 pending changes", Named<Button>(window, "SyncBadge").Content);
        window.Close();
    }

    [AvaloniaFact]
    public void The_area_reads_in_English()
    {
        var (queue, host) = Setup(connected: false);
        queue.Add(PresetDraft(0, "Chocolate"));
        var window = Open("en");

        var view = Show(window, host, queue);

        var text = Joined(view);
        Assert.Contains("Sync", text);
        Assert.Contains("Not checked", text);
        Assert.Contains("Send selected", Joined(Named<Button>(view, "SyncRun")));
        Assert.Contains("Remove", Joined(Named<Button>(view, "SyncRemove")));
        window.Close();
    }

    // ---------- queueing from the app ----------

    [AvaloniaFact]
    public async Task Queueing_a_preset_without_a_pedal_stores_its_bytes_for_the_slot_the_user_picked()
    {
        var window = Open();
        window.AddImportedBytes(Preset("Mi preset"), "Mi preset.prst");
        window.SyncSlotAnswerForTest = 7;

        var action = Assert.Single(window.LocalActionsForTest(window.CurrentEntryForTest!).Where(a => a.Header == "Enviar a la GP-200 al conectar…"));
        action.Run();
        await window.SyncIdleForTest();

        var item = Assert.Single(window.SyncQueue.Items());
        Assert.Equal((SyncKind.Preset, SyncSource.App, 7, "Mi preset"), (item.Kind, item.Source, item.Slot, item.Name));
        Assert.Null(item.Fingerprint);   // no pedal was read: the content it targets is unknown
        Assert.Equal(window.CurrentEntryForTest!.Document.ToBytes(), window.SyncQueue.ReadPayload(item));
        Assert.Contains("02-D", Named<TextBlock>(window, "StatusText").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Queueing_while_connected_records_the_fingerprint_of_what_the_slot_holds()
    {
        var window = Open();
        window.AddImportedBytes(Preset("Nuevo"), "Nuevo.prst");
        window.SyncSlotAnswerForTest = 4;
        var held = Slot(4, "Lo que hay");
        window.SyncSlotReadForTest = slot => Task.FromResult<PedalSlot?>(slot == 4 ? held : null);

        await window.QueueCurrentForSyncAsync();

        var item = Assert.Single(window.SyncQueue.Items());
        Assert.Equal(held.Fingerprint, item.Fingerprint);
        Assert.Equal("Lo que hay", item.PedalName);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Cancelling_the_slot_question_queues_nothing()
    {
        var window = Open();
        window.AddImportedBytes(Preset("Nuevo"), "Nuevo.prst");
        window.SyncSlotAnswerForTest = -1;   // the test seam's "cancelled"

        await window.QueueCurrentForSyncAsync();

        Assert.Equal(0, window.SyncQueue.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_scene_file_is_queued_next_to_its_preset()
    {
        var window = Open();
        window.SyncSlotAnswerForTest = 2;

        await window.QueueForSyncAsync(Preset("Con escenas"), "Con escenas", scenes: [1, 2, 3, 4]);

        var item = Assert.Single(window.SyncQueue.Items());
        Assert.Equal([1, 2, 3, 4], window.SyncQueue.ReadScenes(item));
        window.Close();
    }

    // ---------- the production host ----------

    [Fact]
    public async Task The_production_host_writes_a_preset_through_the_bank_and_tells_the_library_which_slot_changed()
    {
        var bank = new FakeBank(Pedal([Slot(3, "Hay algo")]).Presets!);
        var written = new List<int>();
        var host = new PedalSyncHost(new PedalSyncPorts(() => true, () => false, () => bank, _ => Task.FromResult(true), () => Task.FromResult<string?>("b"), s => written.AddRange(s), () => Task.CompletedTask));
        var queue = new SyncQueue(TempRoot());
        var item = queue.Add(PresetDraft(3, "Nuevo"));

        await host.WriteAsync(new SyncWrite(item, queue.ReadPayload(item), null));

        var (first, presets) = Assert.Single(bank.Replaced);
        Assert.Equal(3, first);
        Assert.Equal(Preset("Nuevo"), Assert.Single(presets));
        Assert.Equal([3], written);
    }

    [Fact]
    public async Task The_production_host_refuses_scenes_it_cannot_write_and_lists_what_it_cannot_send()
    {
        var bank = new FakeBank(Pedal().Presets!);
        var host = new PedalSyncHost(new PedalSyncPorts(() => true, () => false, () => bank, _ => Task.FromResult(true), () => Task.FromResult<string?>("b"), _ => { }, () => Task.CompletedTask));
        var queue = new SyncQueue(TempRoot());
        var item = queue.Add(PresetDraft(3, "Nuevo", scenes: [1]));

        await Assert.ThrowsAsync<NotSupportedException>(() => host.WriteAsync(new SyncWrite(item, queue.ReadPayload(item), queue.ReadScenes(item))));
        Assert.Empty(bank.Replaced);

        var snapshot = await host.ReadSnapshotAsync([SyncKind.Preset, SyncKind.Drum, SyncKind.SnapTone]);
        Assert.Equal(256, snapshot.Presets!.Count);
        Assert.True(snapshot.Unsupported!.ContainsKey(SyncKind.Drum));
        Assert.True(snapshot.Unsupported.ContainsKey(SyncKind.SnapTone));
        Assert.False(snapshot.Unsupported.ContainsKey(SyncKind.Preset));
        Assert.NotNull(snapshot.ScenesUnsupported);
    }

    [Fact]
    public async Task The_production_host_without_a_connection_or_while_busy_says_so()
    {
        var offline = new PedalSyncHost(new PedalSyncPorts(() => false, () => false, () => null, _ => Task.FromResult(true), () => Task.FromResult<string?>(null), _ => { }, () => Task.CompletedTask));
        Assert.False(offline.Connected);
        var queue = new SyncQueue(TempRoot());
        var item = queue.Add(PresetDraft(3, "Nuevo"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => offline.WriteAsync(new SyncWrite(item, queue.ReadPayload(item), null)));

        var busy = new PedalSyncHost(new PedalSyncPorts(() => true, () => true, () => null, _ => Task.FromResult(true), () => Task.FromResult<string?>(null), _ => { }, () => Task.CompletedTask));
        Assert.True(busy.Busy);
    }
}
