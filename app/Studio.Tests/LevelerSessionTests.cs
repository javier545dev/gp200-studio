using System.Text.Json;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/live-studio-ideas.md T2, S1: the volume leveler over a bank and a concert, through fakes (no pedal, no MIDI, no dialogs).</summary>
[Collection("UiLanguage")]
public sealed class LevelerSessionTests
{
    const int Bank5 = 16; // 05-A .. 05-D
    const int Slot20A = 76, Slot20B = 77, Slot21A = 80;

    static FakeLevelHost BankHost()
    {
        var host = new FakeLevelHost();
        host.DeviceFake.Put(Bank5, "Chocolate", 70);
        host.DeviceFake.Put(Bank5 + 1, "Robbers", 55);
        host.DeviceFake.Put(Bank5 + 2, "Sex", 80);
        host.DeviceFake.Put(Bank5 + 3, "Somebody Else", 62);
        return host;
    }

    static FakeLevelHost ConcertHost()
    {
        var host = new FakeLevelHost();
        host.DeviceFake.Put(Slot20A, "Chocolate", 70);
        host.DeviceFake.Put(Slot20B, "Robbers", 55);
        host.DeviceFake.Put(Slot21A, "Sex", 80);
        return host;
    }

    static async Task<LevelSession> Opened(FakeLevelHost host, string title, params int[] slots)
    {
        MacText.SetLanguage("es", persist: false);
        var session = new LevelSession(host, title, slots);
        await session.LoadAsync();
        return session;
    }

    // ---------- rows ----------

    [Fact]
    public async Task A_bank_gives_one_row_per_slot_with_its_name_position_and_level()
    {
        var session = await Opened(BankHost(), "Banco 05", Bank5, Bank5 + 1, Bank5 + 2, Bank5 + 3);

        Assert.Equal(["05-A", "05-B", "05-C", "05-D"], session.Rows.Select(r => r.Position));
        Assert.Equal(["Chocolate", "Robbers", "Sex", "Somebody Else"], session.Rows.Select(r => r.Name));
        Assert.Equal([70, 55, 80, 62], session.Rows.Select(r => r.Original!.Value));
        Assert.Equal([70, 55, 80, 62], session.Rows.Select(r => r.Level!.Value));
        Assert.All(session.Rows, r => Assert.Null(r.Skip));
        Assert.Empty(session.Changes);
    }

    [Fact]
    public async Task A_concert_gives_its_slots_in_its_own_order_even_when_they_are_not_consecutive()
    {
        var session = await Opened(ConcertHost(), "Gira", Slot21A, Slot20A, Slot20B);

        Assert.Equal(["21-A", "20-A", "20-B"], session.Rows.Select(r => r.Position));
        Assert.Equal(["Sex", "Chocolate", "Robbers"], session.Rows.Select(r => r.Name));
    }

    [Fact]
    public async Task An_empty_slot_is_skipped_and_says_so_and_cannot_be_adjusted()
    {
        var host = BankHost();
        host.DeviceFake.Slots[Bank5 + 1] = SongFixtures.Cleared();
        var session = await Opened(host, "Banco 05", Bank5, Bank5 + 1);

        var empty = session.Rows[1];
        Assert.Null(empty.Original);
        Assert.Null(empty.Level);
        Assert.Equal("vacío: no hay preset que nivelar", empty.Skip);
        session.SetLevel(Bank5 + 1, 40);
        Assert.Null(empty.Level);
        Assert.Empty(session.Changes);
    }

    [Fact]
    public async Task A_preset_whose_level_cannot_be_rewritten_is_skipped_without_inventing_anything()
    {
        var host = BankHost();
        host.DeviceFake.Slots[Bank5] = LevelFixtures.UnnamablePreset();
        host.DeviceFake.Unreadable.Add(Bank5 + 1);
        var session = await Opened(host, "Banco 05", Bank5, Bank5 + 1, Bank5 + 2);

        Assert.StartsWith("no se puede cambiar su volumen", session.Rows[0].Skip);
        Assert.StartsWith("no se pudo leer: sin respuesta", session.Rows[1].Skip);
        Assert.Null(session.Rows[2].Skip);
        session.SetLevel(Bank5, 10);
        session.SetLevel(Bank5 + 1, 10);
        Assert.Empty(session.Changes);
        Assert.DoesNotContain(host.Log, entry => entry.StartsWith("write", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Levels_are_kept_between_0_and_100()
    {
        var session = await Opened(BankHost(), "Banco 05", Bank5);

        session.SetLevel(Bank5, 140);
        Assert.Equal(100, session.Rows[0].Level);
        session.SetLevel(Bank5, -3);
        Assert.Equal(0, session.Rows[0].Level);
        session.SetLevel(Bank5, 70);
        Assert.False(session.Rows[0].Changed);
    }

    // ---------- offline ----------

    [Fact]
    public async Task Offline_the_session_has_a_hint_no_levels_and_applies_nothing()
    {
        var host = BankHost();
        host.Connected = false;
        var session = await Opened(host, "Banco 05", Bank5, Bank5 + 1);

        Assert.Equal("Conecta la GP-200 para nivelar el volumen.", session.OfflineHint);
        Assert.All(session.Rows, r => { Assert.Null(r.Level); Assert.Equal("Conecta la GP-200 para nivelar el volumen.", r.Skip); });
        Assert.False(session.CanMeasure);
        var result = await session.ApplyAsync();
        Assert.Equal("Conecta la GP-200 para nivelar el volumen. No se escribió nada.", result.Refusal);
        Assert.DoesNotContain(host.Log, entry => entry.StartsWith("read", StringComparison.Ordinal) || entry.StartsWith("write", StringComparison.Ordinal));
    }

    // ---------- audition ----------

    [Fact]
    public async Task Listening_selects_the_slot_and_never_writes()
    {
        var host = BankHost();
        var session = await Opened(host, "Banco 05", Bank5, Bank5 + 1);
        host.Log.Clear();

        await session.ListenAsync(Bank5 + 1);

        Assert.Equal([$"select {Bank5 + 1}"], host.Log);
    }

    // ---------- the one guarded write ----------

    [Fact]
    public async Task Only_the_changed_presets_are_written_in_one_run_after_one_confirmation_and_one_backup()
    {
        var host = ConcertHost();
        var session = await Opened(host, "Gira", Slot20A, Slot20B, Slot21A);
        session.SetLevel(Slot20A, 64);
        session.SetLevel(Slot21A, 80); // the same as it holds: not a change
        session.SetLevel(Slot20B, 60);
        host.Log.Clear();

        var result = await session.ApplyAsync();

        Assert.Null(result.Refusal);
        Assert.Equal(2, result.Written);
        var writes = host.Log.Where(e => e.StartsWith("write", StringComparison.Ordinal)).ToList();
        Assert.Equal([$"write {Slot20A} 64", $"write {Slot20B} 60"], writes);
        Assert.Single(host.Confirmations);
        Assert.Single(host.Log, e => e == "backup");
        Assert.Equal(64, host.DeviceFake.LevelAt(Slot20A));
        Assert.Equal(60, host.DeviceFake.LevelAt(Slot20B));
        Assert.Equal(80, host.DeviceFake.LevelAt(Slot21A));
        Assert.Equal([Slot20A, Slot20B], host.WrittenSlots);
        Assert.Equal(1, host.AfterWrites);
        // Order: the pedal is owned, the confirmation comes first, then the backup, then the memory of those slots is dropped, then the writes.
        var order = host.Log.Where(e => e is "begin" or "confirm" or "backup" or "stale" or "after" or "end" || e.StartsWith("write", StringComparison.Ordinal)).ToList();
        Assert.Equal(["begin", "confirm", "backup", "stale", $"write {Slot20A} 64", $"write {Slot20B} 60", "after", "end"], order);
    }

    [Fact]
    public async Task The_confirmation_lists_every_change_as_position_name_from_to_and_nothing_else()
    {
        var host = ConcertHost();
        var session = await Opened(host, "Gira", Slot20A, Slot20B, Slot21A);
        session.SetLevel(Slot20A, 64);
        session.SetLevel(Slot20B, 60);

        await session.ApplyAsync();

        string text = Assert.Single(host.Confirmations);
        Assert.Contains("20-A «Chocolate»: 70 -> 64", text);
        Assert.Contains("20-B «Robbers»: 55 -> 60", text);
        Assert.DoesNotContain("Sex", text);
        Assert.Contains("Se cambiará el volumen de 2 presets de la GP-200", text);
        Assert.Contains("respaldo completo", text);
    }

    [Fact]
    public async Task Declining_the_confirmation_writes_nothing_and_takes_no_backup()
    {
        var host = ConcertHost();
        host.ConfirmAnswer = false;
        var session = await Opened(host, "Gira", Slot20A);
        session.SetLevel(Slot20A, 64);
        host.Log.Clear();

        var result = await session.ApplyAsync();

        Assert.True(result.Cancelled);
        Assert.Equal(70, host.DeviceFake.LevelAt(Slot20A));
        Assert.DoesNotContain(host.Log, e => e == "backup" || e.StartsWith("write", StringComparison.Ordinal));
        Assert.Equal(0, host.AfterWrites);
    }

    [Fact]
    public async Task Without_changes_nothing_is_asked_and_nothing_is_written()
    {
        var host = ConcertHost();
        var session = await Opened(host, "Gira", Slot20A);
        host.Log.Clear();

        var result = await session.ApplyAsync();

        Assert.Equal("No hay cambios de volumen que escribir. No se escribió nada.", result.Refusal);
        Assert.Empty(host.Confirmations);
        Assert.DoesNotContain(host.Log, e => e is "begin" or "backup");
    }

    [Fact]
    public async Task A_failed_backup_refuses_before_any_write()
    {
        var host = ConcertHost();
        host.BackupFolder = null;
        var session = await Opened(host, "Gira", Slot20A);
        session.SetLevel(Slot20A, 64);

        var result = await session.ApplyAsync();

        Assert.Equal("No se pudo hacer el respaldo completo. No se escribió nada.", result.Refusal);
        Assert.Equal(70, host.DeviceFake.LevelAt(Slot20A));
        Assert.DoesNotContain(host.Log, e => e.StartsWith("write", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_busy_pedal_or_a_write_refusal_stops_before_reading_anything()
    {
        var host = ConcertHost();
        var session = await Opened(host, "Gira", Slot20A);
        session.SetLevel(Slot20A, 64);
        host.Log.Clear();

        host.Busy = true;
        var busy = await session.ApplyAsync();
        Assert.StartsWith("La GP-200 está ocupada con otra operación.", busy.Refusal);

        host.Busy = false;
        host.DeviceFake.WriteRefusal = "Catálogo incorrecto. No se escribió nada.";
        var refused = await session.ApplyAsync();
        Assert.Equal("Catálogo incorrecto. No se escribió nada.", refused.Refusal);
        Assert.DoesNotContain(host.Log, e => e is "begin" or "confirm" || e.StartsWith("write", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_preset_that_changed_on_the_pedal_since_the_rows_were_read_is_left_out_and_says_so()
    {
        var host = ConcertHost();
        var session = await Opened(host, "Gira", Slot20A, Slot20B);
        session.SetLevel(Slot20A, 64);
        session.SetLevel(Slot20B, 60);
        host.DeviceFake.Put(Slot20A, "Chocolate", 72); // someone turned it on the pedal

        var result = await session.ApplyAsync();

        Assert.Equal(1, result.Written);
        Assert.Equal(72, host.DeviceFake.LevelAt(Slot20A));
        Assert.Equal(60, host.DeviceFake.LevelAt(Slot20B));
        Assert.Contains(result.Skipped, s => s.Contains("20-A «Chocolate»") && s.Contains("72"));
        string text = Assert.Single(host.Confirmations);
        Assert.DoesNotContain("20-A «Chocolate»: 70 -> 64", text);
        Assert.Contains("20-B «Robbers»: 55 -> 60", text);
    }

    [Fact]
    public async Task Every_write_is_read_back_and_a_pedal_that_stores_another_level_stops_the_run()
    {
        var host = ConcertHost();
        host.DeviceFake.StoreAs = 99;
        var session = await Opened(host, "Gira", Slot20A, Slot20B);
        session.SetLevel(Slot20A, 64);
        session.SetLevel(Slot20B, 60);

        var result = await session.ApplyAsync();

        Assert.Equal(0, result.Written);
        Assert.Equal(LevelState.Failed, result.Outcomes[0].State);
        Assert.Equal(LevelState.NotWritten, result.Outcomes[1].State);
        Assert.Contains("99", result.Outcomes[0].Detail);
        Assert.DoesNotContain($"write {Slot20B} 60", host.Log);
        string text = LevelSession.Describe(result);
        Assert.Contains("20-A «Chocolate»", text);
        Assert.Contains("20-B «Robbers»", text);
        Assert.Equal(1, host.AfterWrites);
    }

    [Fact]
    public async Task A_write_that_throws_stops_the_run_and_names_what_was_written_and_what_was_not()
    {
        var host = ConcertHost();
        host.DeviceFake.FailOn.Add(Slot20B);
        var session = await Opened(host, "Gira", Slot20A, Slot20B, Slot21A);
        session.SetLevel(Slot20A, 64);
        session.SetLevel(Slot20B, 60);
        session.SetLevel(Slot21A, 70);

        var result = await session.ApplyAsync();

        Assert.Equal(1, result.Written);
        Assert.Equal([LevelState.Written, LevelState.Unknown, LevelState.NotWritten], result.Outcomes.Select(o => o.State));
        Assert.Equal(80, host.DeviceFake.LevelAt(Slot21A));
        Assert.NotNull(result.Stopped);
        string text = LevelSession.Describe(result);
        Assert.Contains("20-A «Chocolate»: 70 -> 64", text);
        Assert.Contains("la GP-200 no respondió", text);
        Assert.Equal(1, host.AfterWrites);
    }

    // ---------- undo ----------

    [Fact]
    public async Task Undo_puts_the_previous_levels_back_in_one_guarded_write_with_its_own_confirmation()
    {
        var host = ConcertHost();
        var session = await Opened(host, "Gira", Slot20A, Slot20B);
        session.SetLevel(Slot20A, 64);
        session.SetLevel(Slot20B, 60);
        await session.ApplyAsync();
        Assert.True(session.CanUndo);
        host.Confirmations.Clear();
        host.Log.Clear();

        var undone = await session.UndoAsync();

        Assert.Null(undone.Refusal);
        Assert.True(undone.Undo);
        Assert.Equal(2, undone.Written);
        Assert.Equal(70, host.DeviceFake.LevelAt(Slot20A));
        Assert.Equal(55, host.DeviceFake.LevelAt(Slot20B));
        string text = Assert.Single(host.Confirmations);
        Assert.Contains("20-A «Chocolate»: 64 -> 70", text);
        Assert.Contains("20-B «Robbers»: 60 -> 55", text);
        Assert.Single(host.Log, e => e == "backup");
        Assert.False(session.CanUndo); // the run is marked undone
        Assert.Equal("No hay un nivelado que deshacer.", (await session.UndoAsync()).Refusal);
    }

    [Fact]
    public async Task Undo_leaves_alone_a_preset_that_no_longer_holds_the_level_the_run_wrote()
    {
        var host = ConcertHost();
        var session = await Opened(host, "Gira", Slot20A, Slot20B);
        session.SetLevel(Slot20A, 64);
        session.SetLevel(Slot20B, 60);
        await session.ApplyAsync();
        host.DeviceFake.Put(Slot20A, "Chocolate", 90); // changed afterwards on the pedal

        var undone = await session.UndoAsync();

        Assert.Equal(1, undone.Written);
        Assert.Equal(90, host.DeviceFake.LevelAt(Slot20A));
        Assert.Equal(55, host.DeviceFake.LevelAt(Slot20B));
        Assert.Contains(undone.Skipped, s => s.Contains("20-A «Chocolate»"));
    }

    [Fact]
    public async Task The_journal_records_what_each_run_changed_and_survives_a_new_session()
    {
        var host = ConcertHost();
        var first = await Opened(host, "Gira", Slot20A, Slot20B);
        first.SetLevel(Slot20A, 64);
        await first.ApplyAsync();

        string file = Assert.Single(Directory.GetFiles(host.JournalRoot, "*.json"));
        using var json = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal("level", json.RootElement.GetProperty("Kind").GetString());
        Assert.Equal("/tmp/backup-1", json.RootElement.GetProperty("Backup").GetString());
        var item = json.RootElement.GetProperty("Items")[0];
        Assert.Equal((Slot20A, 70, 64, "Written"), (item.GetProperty("Slot").GetInt32(), item.GetProperty("Before").GetInt32(), item.GetProperty("After").GetInt32(), item.GetProperty("State").GetString()));

        var second = await Opened(host, "Gira", Slot20A, Slot20B); // a later window: the undo is still there
        Assert.True(second.CanUndo);
        Assert.Equal(1, (await second.UndoAsync()).Written);
        Assert.Equal(70, host.DeviceFake.LevelAt(Slot20A));
    }

    // ---------- measuring ----------

    [Fact]
    public async Task Measuring_is_offered_only_with_a_meter_and_it_stores_the_peak_in_the_row()
    {
        var host = BankHost();
        var plain = await Opened(host, "Banco 05", Bank5);
        Assert.False(plain.CanMeasure);

        host.MeterFake = new FakeLevelMeter { Available = false };
        Assert.False((await Opened(host, "Banco 05", Bank5)).CanMeasure);

        host.MeterFake = new FakeLevelMeter();
        host.MeterFake.Answers.Enqueue(new LevelMeasure(-12.5, null));
        host.MeterFake.Answers.Enqueue(new LevelMeasure(null, "Sin señal."));
        var session = await Opened(host, "Banco 05", Bank5, Bank5 + 1);
        Assert.True(session.CanMeasure);

        var ok = await session.MeasureAsync(Bank5, CancellationToken.None);
        var none = await session.MeasureAsync(Bank5 + 1, CancellationToken.None);
        Assert.Equal(-12.5, ok.Db);
        Assert.Equal(-12.5, session.Rows[0].MeasuredDb);
        Assert.Equal("Sin señal.", none.Problem);
        Assert.Null(session.Rows[1].MeasuredDb);
        Assert.Empty(session.Changes); // a measurement alone changes no level
    }

    [Fact]
    public void The_suggestion_brings_the_measured_presets_down_to_the_quietest_and_never_raises_one()
    {
        var rows = new[]
        {
            new LevelRow(0, "A", 80, null) { MeasuredDb = -6 },
            new LevelRow(1, "B", 50, null) { MeasuredDb = -12 },
            new LevelRow(2, "C", 60, null) { MeasuredDb = -18 },
            new LevelRow(3, "D", 60, null),
        };

        var suggested = LevelSuggester.Suggest(rows, LevelReference.Quietest);

        Assert.Equal([0, 1, 2], suggested.Keys.Order());
        Assert.Equal(20, suggested[0]); // 12 dB above the quietest (-18): an amplitude-proportional level, 80 / 3.98
        Assert.Equal(25, suggested[1]); // 6 dB above it: 50 / 2
        Assert.Equal(60, suggested[2]); // the reference itself
        Assert.All(rows.Where(r => suggested.ContainsKey(r.Slot)), r => Assert.True(suggested[r.Slot] <= r.Original));
    }

    [Fact]
    public void The_suggestion_to_the_loudest_raises_the_others_up_to_100_and_needs_two_measurements()
    {
        var rows = new[]
        {
            new LevelRow(0, "A", 80, null) { MeasuredDb = -6 },
            new LevelRow(1, "B", 60, null) { MeasuredDb = -12 },
        };
        var loudest = LevelSuggester.Suggest(rows, LevelReference.Loudest);
        Assert.Equal(80, loudest[0]);
        Assert.Equal(100, loudest[1]); // 60 * 2 = 120, kept at 100

        rows[1].MeasuredDb = null;
        Assert.Empty(LevelSuggester.Suggest(rows, LevelReference.Loudest));
    }

    [Fact]
    public async Task Applying_a_suggestion_only_fills_the_sliders_and_writes_nothing()
    {
        var host = BankHost();
        host.MeterFake = new FakeLevelMeter();
        host.MeterFake.Answers.Enqueue(new LevelMeasure(-6, null));
        host.MeterFake.Answers.Enqueue(new LevelMeasure(-12, null));
        var session = await Opened(host, "Banco 05", Bank5, Bank5 + 1);
        await session.MeasureAsync(Bank5, CancellationToken.None);
        await session.MeasureAsync(Bank5 + 1, CancellationToken.None);
        host.Log.Clear();

        int count = session.Suggest(LevelReference.Quietest);

        Assert.Equal(1, count); // the quietest one (55) stays as it is
        Assert.Equal(35, session.Rows[0].Level); // 70 / 2 (-6 dB), rounded half up
        Assert.Equal(55, session.Rows[1].Level);
        Assert.Single(session.Changes);
        Assert.Empty(host.Log);
    }

    // ---------- ES / EN ----------

    [Fact]
    public async Task The_messages_follow_the_language()
    {
        var host = ConcertHost();
        var session = await Opened(host, "Gira", Slot20A);
        session.SetLevel(Slot20A, 64);
        MacText.SetLanguage("en", persist: false);
        try
        {
            var result = await session.ApplyAsync();

            string text = Assert.Single(host.Confirmations);
            Assert.Contains("The volume of 1 preset on the GP-200 will change:", text);
            Assert.Contains("20-A «Chocolate»: 70 -> 64", text);
            string done = LevelSession.Describe(result);
            Assert.Contains("1 of 1 presets written and read back", done);

            var offline = new FakeLevelHost { Connected = false };
            var cold = new LevelSession(offline, "Gira", [Slot20A]);
            await cold.LoadAsync();
            Assert.Equal("Connect the GP-200 to level the volume.", cold.OfflineHint);
            var blank = new LevelSession(new FakeLevelHost(), "Gira", [Slot20A]);
            await blank.LoadAsync();
            Assert.Equal("empty: no preset to level", blank.Rows[0].Skip);
        }
        finally { MacText.SetLanguage("es", persist: false); }
    }
}
