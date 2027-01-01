using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/live-studio-ideas.md T5 / S6, the logic: the EXP assignments of a preset (EXP 1 Mode A, Mode B, EXP 2: three targets each) are read,
/// edited and validated against the parameter bounds, and a change is ONE call of the edit path it is handed (the editor's own <c>Edit</c>, which is
/// also the live path: it queues the diff for the pedal). Fakes only, no window, no MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class ExpressionAssignmentsTests
{
    // The language is process-wide and other classes leave it in English: every test here starts in Spanish.
    public ExpressionAssignmentsTests() => MacText.SetLanguage("es", persist: false);

    static byte[] Chocolate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "presets", "the-1975", "01-Chocolate.prst");
            if (File.Exists(file)) return File.ReadAllBytes(file);
        }
        throw new FileNotFoundException("presets/the-1975/01-Chocolate.prst");
    }

    static Catalog Catalog => CatalogRuntime.Current;

    /// <summary>
    /// The editor's <c>Edit</c> in miniature: the mutation runs on a candidate copy and the copy replaces the document only when nothing threw
    /// (the live path additionally validates the candidate before queueing it, <paramref name="refuse"/> stands for that refusal).
    /// </summary>
    sealed class FakeEdit(PresetDocument document, string? refuse = null)
    {
        public int Calls;
        public PresetDocument Document = document;
        public void Run(Action<PresetDocument> mutate)
        {
            Calls++;
            var candidate = new PresetDocument(Document.ToBytes());
            mutate(candidate);
            if (refuse is not null) throw new InvalidOperationException(refuse);
            Document = candidate;
        }
    }

    /// <summary>The n-th (module, parameter) of the preset with a free numeric range (not a switch, not a menu).</summary>
    static (byte Module, ushort Parameter, ExpressionRange Range) Numeric(PresetDocument document, int skip = 0)
    {
        foreach (var module in ExpressionAssignments.Modules(document, Catalog).Where(m => m.Module != ExpressionAssignments.None))
            foreach (var parameter in ExpressionAssignments.Parameters(document, Catalog, module.Module))
            {
                var range = ExpressionAssignments.RangeOf(document, Catalog, module.Module, parameter.Parameter);
                if (range.HasBounds && !range.IsChoice && range.Low < range.High && skip-- == 0) return (module.Module, parameter.Parameter, range);
            }
        throw new InvalidOperationException("no numeric target");
    }

    static (byte Module, ushort Parameter, ExpressionRange Range)? WithChoices(PresetDocument document, Func<ExpressionRange, bool> match)
    {
        foreach (var module in ExpressionAssignments.Modules(document, Catalog).Where(m => m.Module != ExpressionAssignments.None))
            foreach (var parameter in ExpressionAssignments.Parameters(document, Catalog, module.Module))
            {
                var range = ExpressionAssignments.RangeOf(document, Catalog, module.Module, parameter.Parameter);
                if (range.IsChoice && match(range)) return (module.Module, parameter.Parameter, range);
            }
        return null;
    }

    static ExpressionDraft Draft(ExpressionRow row, byte? module = null, ushort? parameter = null, string? min = null, string? max = null) =>
        new(row.Slot, module ?? row.Module, parameter ?? row.Parameter, min ?? ExpressionAssignments.Format(row.Min), max ?? ExpressionAssignments.Format(row.Max));

    static IReadOnlyList<ExpressionDraft> Unchanged(PresetDocument document) => ExpressionAssignments.Read(document, Catalog).Select(r => Draft(r)).ToList();

    static IReadOnlyList<ExpressionDraft> With(PresetDocument document, byte slot, Func<ExpressionRow, ExpressionDraft> change) =>
        ExpressionAssignments.Read(document, Catalog).Select(r => r.Slot == slot ? change(r) : Draft(r)).ToList();

    [Fact]
    public void Read_lists_the_nine_assignments_three_per_bank_with_the_stored_target_and_end_points()
    {
        var document = new PresetDocument(Chocolate());

        var rows = ExpressionAssignments.Read(document, Catalog);

        Assert.Equal(9, rows.Count);
        Assert.Equal([ExpressionBank.Exp1ModeA, ExpressionBank.Exp1ModeB, ExpressionBank.Exp2], rows.Select(r => r.Bank).Distinct());
        Assert.All(new[] { ExpressionBank.Exp1ModeA, ExpressionBank.Exp1ModeB, ExpressionBank.Exp2 }, bank => Assert.Equal([0, 1, 2], rows.Where(r => r.Bank == bank).Select(r => r.Index)));
        foreach (var stored in document.Expression)
        {
            var row = rows.Single(r => r.Slot == stored.Slot);
            Assert.Equal(stored.Module, row.Module);
            Assert.Equal(stored.Parameter, row.Parameter);
            Assert.Equal(stored.End0, row.Min); // End0 = the "Min" column upstream
            Assert.Equal(stored.End1, row.Max); // End1 = the "Max" column
        }
    }

    [Fact]
    public void Read_tells_a_numeric_target_its_bounds_a_switch_its_off_on_and_an_empty_slot_nothing()
    {
        var document = new PresetDocument(Chocolate());
        var (module, parameter, range) = Numeric(document);
        var slot = ExpressionAssignments.Read(document, Catalog)[0].Slot;
        document.SetDestination(false, slot, module, parameter, Catalog);

        var row = ExpressionAssignments.Read(document, Catalog).Single(r => r.Slot == slot);

        Assert.Equal(module, row.Module);
        Assert.Equal(range.Low, row.Range.Low);
        Assert.Equal(range.High, row.Range.High);
        Assert.Equal(range.High, row.Max); // SetDestination starts at the parameter's own maximum and minimum
        Assert.Equal(range.Low, row.Min);
        Assert.Contains(PresetDocument.Modules[module], row.TargetLabel);

        document.SetDestination(false, slot, ExpressionAssignments.None, 0, Catalog);
        var none = ExpressionAssignments.Read(document, Catalog).Single(r => r.Slot == slot);
        Assert.True(none.IsNone);
        Assert.False(none.Range.HasBounds);
        Assert.Empty(none.Range.Choices);
        Assert.Equal(0, none.Min);
        Assert.Equal(0, none.Max);

        if (WithChoices(document, r => r.Choices.Count == 2 && r.Choices[0].Name == "OFF") is { } toggle)
        {
            document.SetDestination(false, slot, toggle.Module, toggle.Parameter, Catalog);
            var choices = ExpressionAssignments.Read(document, Catalog).Single(r => r.Slot == slot).Range.Choices;
            Assert.Equal([0f, 1f], choices.Select(c => c.Value));
        }
    }

    [Fact]
    public void Modules_offer_none_first_then_the_modules_with_a_known_model_and_Parameters_the_declared_ones()
    {
        var document = new PresetDocument(Chocolate());

        var modules = ExpressionAssignments.Modules(document, Catalog);

        Assert.Equal(ExpressionAssignments.None, modules[0].Module);
        Assert.All(modules.Skip(1), m => Assert.True(m.Module < 11));
        Assert.Equal(modules.Skip(1).Select(m => m.Module).Distinct().Count(), modules.Count - 1);
        var (module, _, _) = Numeric(document);
        var parameters = ExpressionAssignments.Parameters(document, Catalog, module);
        Assert.NotEmpty(parameters);
        Assert.Equal(parameters.Count, parameters.Select(p => p.Parameter).Distinct().Count());
        Assert.Empty(ExpressionAssignments.Parameters(document, Catalog, ExpressionAssignments.None));
    }

    [Fact]
    public void Apply_a_new_target_and_range_is_ONE_call_of_the_edit_path_and_writes_destination_and_end_points()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var (module, parameter, range) = Numeric(fake.Document);
        var row = ExpressionAssignments.Read(fake.Document, Catalog).First();
        float min = range.Low!.Value, max = range.High!.Value;
        float newMin = min + (max - min) / 4, newMax = min + (max - min) / 2;
        var drafts = With(fake.Document, row.Slot, r => Draft(r, module, parameter, ExpressionAssignments.Format(newMin), ExpressionAssignments.Format(newMax)));
        var untouched = fake.Document.Expression.Where(a => a.Slot != row.Slot).ToList();

        var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, drafts, fake.Run);

        Assert.True(outcome.Done, outcome.Message);
        Assert.Equal(ExpressionStatus.Applied, outcome.Status);
        Assert.Equal(1, outcome.Changed);
        Assert.Equal(1, fake.Calls); // one history step / one queued live update, however many rows changed
        var written = fake.Document.Expression.Single(a => a.Slot == row.Slot);
        Assert.Equal(module, written.Module);
        Assert.Equal(parameter, written.Parameter);
        Assert.Equal(newMin, written.End0);
        Assert.Equal(newMax, written.End1);
        Assert.Equal(untouched, fake.Document.Expression.Where(a => a.Slot != row.Slot).ToList()); // the other eight are not touched
    }

    [Fact]
    public void Apply_changes_in_several_banks_are_still_a_single_edit_call()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var rows = ExpressionAssignments.Read(fake.Document, Catalog);
        var (m0, p0, r0) = Numeric(fake.Document);
        var (m1, p1, r1) = Numeric(fake.Document, 1);
        var a = rows.First(r => r.Bank == ExpressionBank.Exp1ModeA);
        var b = rows.First(r => r.Bank == ExpressionBank.Exp2);
        var drafts = rows.Select(r => r.Slot == a.Slot ? Draft(r, m0, p0, ExpressionAssignments.Format(r0.Low!.Value), ExpressionAssignments.Format(r0.High!.Value))
            : r.Slot == b.Slot ? Draft(r, m1, p1, ExpressionAssignments.Format(r1.High!.Value), ExpressionAssignments.Format(r1.Low!.Value)) : Draft(r)).ToList();

        var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, drafts, fake.Run);

        Assert.True(outcome.Done, outcome.Message);
        Assert.Equal(2, outcome.Changed);
        Assert.Equal(1, fake.Calls);
        Assert.Equal(m0, fake.Document.Expression.Single(x => x.Slot == a.Slot).Module);
        var second = fake.Document.Expression.Single(x => x.Slot == b.Slot);
        Assert.Equal((m1, p1), (second.Module, second.Parameter));
        Assert.Equal(r1.Low, second.End1); // a reversed EXP (min above max) is a valid assignment, as upstream allows it
        Assert.Equal(r1.High, second.End0);
    }

    [Fact]
    public void Apply_only_the_end_points_keeps_the_target()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var (module, parameter, range) = Numeric(fake.Document);
        var slot = ExpressionAssignments.Read(fake.Document, Catalog).First().Slot;
        fake.Document.SetDestination(false, slot, module, parameter, Catalog);
        float newMax = range.Low!.Value + (range.High!.Value - range.Low.Value) / 3;

        var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, max: ExpressionAssignments.Format(newMax))), fake.Run);

        Assert.True(outcome.Done, outcome.Message);
        var written = fake.Document.Expression.Single(a => a.Slot == slot);
        Assert.Equal((module, parameter), (written.Module, written.Parameter));
        Assert.Equal(range.Low, written.End0);
        Assert.Equal(newMax, written.End1);
    }

    [Fact]
    public void A_decimal_comma_is_accepted_like_upstream_and_the_bounds_are_inclusive()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var (module, parameter, range) = Numeric(fake.Document);
        var slot = ExpressionAssignments.Read(fake.Document, Catalog).First().Slot;
        fake.Document.SetDestination(false, slot, module, parameter, Catalog);
        string low = ExpressionAssignments.Format(range.Low!.Value), high = ExpressionAssignments.Format(range.High!.Value);

        // Exactly at both limits is valid.
        Assert.Empty(ExpressionAssignments.Validate(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, min: high, max: low))));
        // 0,5 inside the bounds with a comma.
        float half = (range.Low.Value + range.High.Value) / 2;
        var withComma = ExpressionAssignments.Format(half).Replace('.', ',');
        Assert.Empty(ExpressionAssignments.Validate(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, max: withComma))));
        Assert.True(ExpressionAssignments.TryParse("12,5", out var parsed));
        Assert.Equal(12.5f, parsed);
    }

    [Fact]
    public void Min_or_max_outside_the_parameter_bounds_are_refused_with_the_range_and_nothing_reaches_the_edit_path()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var (module, parameter, range) = Numeric(fake.Document);
        var slot = ExpressionAssignments.Read(fake.Document, Catalog).First().Slot;
        fake.Document.SetDestination(false, slot, module, parameter, Catalog);
        var before = fake.Document.ToBytes();
        string below = ExpressionAssignments.Format(range.Low!.Value - 1), above = ExpressionAssignments.Format(range.High!.Value + 1);

        var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, min: below, max: above)), fake.Run);

        Assert.Equal(ExpressionStatus.Invalid, outcome.Status);
        Assert.False(outcome.Done);
        Assert.Equal(0, fake.Calls);
        Assert.True(fake.Document.ToBytes().SequenceEqual(before));
        Assert.Equal(2, outcome.Issues.Count);
        var minIssue = outcome.Issues.Single(i => !i.IsMax);
        var maxIssue = outcome.Issues.Single(i => i.IsMax);
        Assert.Equal(slot, minIssue.Slot);
        Assert.Contains("Mín", minIssue.Message);
        Assert.Contains("Máx", maxIssue.Message);
        Assert.Contains(ExpressionAssignments.Format(range.Low.Value) + "…" + ExpressionAssignments.Format(range.High.Value), minIssue.Message);
        Assert.Contains("fuera del rango", maxIssue.Message);
        Assert.Contains("No se cambió nada", outcome.Message);
    }

    [Fact]
    public void Text_that_is_not_a_finite_number_is_refused()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var (module, parameter, _) = Numeric(fake.Document);
        var slot = ExpressionAssignments.Read(fake.Document, Catalog).First().Slot;
        fake.Document.SetDestination(false, slot, module, parameter, Catalog);

        foreach (var text in new[] { "", "abc", "NaN", "Infinity", "-Infinity", "1..2" })
        {
            var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, min: text)), fake.Run);
            Assert.Equal(ExpressionStatus.Invalid, outcome.Status);
            Assert.Contains("no es un número", outcome.Issues.Single().Message);
        }
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void A_switch_or_menu_target_only_takes_one_of_its_choices()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var choice = WithChoices(fake.Document, r => r.Choices.Count >= 2);
        Assert.NotNull(choice); // the models of the preset declare at least one switch or menu parameter
        var slot = ExpressionAssignments.Read(fake.Document, Catalog).First().Slot;
        fake.Document.SetDestination(false, slot, choice.Value.Module, choice.Value.Parameter, Catalog);
        float stored = fake.Document.Expression.Single(a => a.Slot == slot).End1;
        float valid = choice.Value.Range.Choices.First(c => c.Value != stored).Value; // another choice than the one SetDestination started on
        float invalid = choice.Value.Range.Choices.Max(c => c.Value) + 7;

        var refused = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, max: ExpressionAssignments.Format(invalid))), fake.Run);
        Assert.Equal(ExpressionStatus.Invalid, refused.Status);
        Assert.Contains("lista", refused.Issues.Single().Message);
        Assert.Equal(0, fake.Calls);

        var applied = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, max: ExpressionAssignments.Format(valid))), fake.Run);
        Assert.True(applied.Done, applied.Message);
        Assert.Equal(valid, fake.Document.Expression.Single(a => a.Slot == slot).End1);
    }

    [Fact]
    public void Choosing_no_target_clears_the_assignment_and_zeroes_its_end_points_whatever_the_boxes_hold()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var (module, parameter, _) = Numeric(fake.Document);
        var slot = ExpressionAssignments.Read(fake.Document, Catalog).First().Slot;
        fake.Document.SetDestination(false, slot, module, parameter, Catalog);

        var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, ExpressionAssignments.None, 0, "garbage", "999999")), fake.Run);

        Assert.True(outcome.Done, outcome.Message);
        Assert.Equal(1, fake.Calls);
        var cleared = fake.Document.Expression.Single(a => a.Slot == slot);
        Assert.Equal(ExpressionAssignments.None, cleared.Module);
        Assert.Equal(0, cleared.End0);
        Assert.Equal(0, cleared.End1);
        Assert.True(ExpressionAssignments.Read(fake.Document, Catalog).Single(r => r.Slot == slot).IsNone);
    }

    [Fact]
    public void Clearing_a_slot_that_is_already_empty_is_not_a_change()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var slot = ExpressionAssignments.Read(fake.Document, Catalog)[0].Slot;
        fake.Document.SetDestination(false, slot, ExpressionAssignments.None, 0, Catalog);

        var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, ExpressionAssignments.None, 5, "x", "y")), fake.Run);

        Assert.Equal(ExpressionStatus.Unchanged, outcome.Status);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void Nothing_changed_does_not_call_the_edit_path()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));

        var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, Unchanged(fake.Document), fake.Run);

        Assert.Equal(ExpressionStatus.Unchanged, outcome.Status);
        Assert.False(outcome.Done);
        Assert.Equal(0, fake.Calls);
        Assert.Contains("No hay cambios", outcome.Message);
    }

    [Fact]
    public void A_row_left_as_it_is_is_never_checked_so_a_stored_out_of_range_value_does_not_block_another_row()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var (module, parameter, range) = Numeric(fake.Document);
        var rows = ExpressionAssignments.Read(fake.Document, Catalog);
        var stale = rows[0].Slot;
        var other = rows[3].Slot;
        fake.Document.SetDestination(false, stale, module, parameter, Catalog);
        fake.Document.SetExpression(stale, range.High!.Value + 500, range.Low!.Value - 500); // what an old or foreign preset may hold
        var (m2, p2, _) = Numeric(fake.Document, 1);
        var (lo, hi) = ExpressionAssignments.DefaultEnds(fake.Document, Catalog, m2, p2);

        var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, other, r => Draft(r, m2, p2, ExpressionAssignments.Format(lo), ExpressionAssignments.Format(hi))), fake.Run);

        Assert.True(outcome.Done, outcome.Message);
        Assert.Empty(outcome.Issues);
        var kept = fake.Document.Expression.Single(a => a.Slot == stale);
        Assert.Equal(range.High.Value + 500, kept.End1); // the stale one is left as it was
        Assert.Equal(range.Low.Value - 500, kept.End0);
    }

    [Fact]
    public void DefaultEnds_are_what_SetDestination_writes_for_a_new_target()
    {
        var document = new PresetDocument(Chocolate());
        var (module, parameter, range) = Numeric(document);

        var (min, max) = ExpressionAssignments.DefaultEnds(document, Catalog, module, parameter);
        document.SetDestination(false, ExpressionAssignments.Read(document, Catalog)[0].Slot, module, parameter, Catalog);
        var stored = document.Expression.Single(a => a.Slot == ExpressionAssignments.Read(document, Catalog)[0].Slot);

        Assert.Equal(range.Low, min);
        Assert.Equal(range.High, max);
        Assert.Equal(min, stored.End0);
        Assert.Equal(max, stored.End1);
    }

    [Fact]
    public void A_target_the_model_does_not_declare_is_refused_and_an_unknown_slot_too()
    {
        var fake = new FakeEdit(new PresetDocument(Chocolate()));
        var (module, _, _) = Numeric(fake.Document);
        var row = ExpressionAssignments.Read(fake.Document, Catalog).First();

        var badParameter = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, row.Slot, r => Draft(r, module, 14 + 30, "0", "1")), fake.Run);
        var badSlot = ExpressionAssignments.Apply(fake.Document, Catalog, [new ExpressionDraft(0x7F, module, 0, "0", "1")], fake.Run);

        Assert.Equal(ExpressionStatus.Invalid, badParameter.Status);
        Assert.Contains("destino no existe", badParameter.Message);
        Assert.Equal(ExpressionStatus.Invalid, badSlot.Status);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void When_the_edit_path_refuses_the_change_is_reported_and_the_preset_is_left_as_it_was()
    {
        // The live path validates the candidate before queueing it (LiveEditing.Validate): a refusal throws out of the edit path.
        var fake = new FakeEdit(new PresetDocument(Chocolate()), refuse: "La GP-200 no acepta este cambio.");
        var (module, parameter, range) = Numeric(fake.Document);
        var slot = ExpressionAssignments.Read(fake.Document, Catalog).First().Slot;
        var before = fake.Document.ToBytes();

        var outcome = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, module, parameter, ExpressionAssignments.Format(range.Low!.Value), ExpressionAssignments.Format(range.High!.Value))), fake.Run);

        Assert.Equal(ExpressionStatus.Failed, outcome.Status);
        Assert.Equal(1, fake.Calls);
        Assert.Contains("La GP-200 no acepta este cambio", outcome.Message);
        Assert.Contains("No se cambió nada", outcome.Message);
        Assert.True(fake.Document.ToBytes().SequenceEqual(before));
    }

    [Fact]
    public void The_same_mutation_is_what_the_live_diff_sees()
    {
        // Live and local presets take the same mutation: what the edit path gets is a function of the preset, whatever runs it.
        var local = new FakeEdit(new PresetDocument(Chocolate()));
        var live = new FakeEdit(new PresetDocument(Chocolate()));
        var (module, parameter, range) = Numeric(local.Document);
        var slot = ExpressionAssignments.Read(local.Document, Catalog).First().Slot;
        var drafts = With(local.Document, slot, r => Draft(r, module, parameter, ExpressionAssignments.Format(range.Low!.Value), ExpressionAssignments.Format((range.Low.Value + range.High!.Value) / 2)));

        ExpressionAssignments.Apply(local.Document, Catalog, drafts, local.Run);
        ExpressionAssignments.Apply(live.Document, Catalog, drafts, live.Run);

        Assert.True(local.Document.ToBytes().SequenceEqual(live.Document.ToBytes()));
    }

    [Fact]
    public void Labels_and_messages_follow_the_language_ES_and_EN()
    {
        try
        {
            MacText.SetLanguage("es", persist: false);
            Assert.Equal("EXP 1 · Modo A", ExpressionAssignments.BankLabel(ExpressionBank.Exp1ModeA));
            Assert.Equal("EXP 1 · Modo B", ExpressionAssignments.BankLabel(ExpressionBank.Exp1ModeB));
            Assert.Equal("EXP 2", ExpressionAssignments.BankLabel(ExpressionBank.Exp2));
            Assert.Equal("Ninguno", ExpressionAssignments.Modules(new PresetDocument(Chocolate()), Catalog)[0].Label);

            MacText.SetLanguage("en", persist: false);
            Assert.Equal("EXP 1 · Mode A", ExpressionAssignments.BankLabel(ExpressionBank.Exp1ModeA));
            Assert.Equal("EXP 1 · Mode B", ExpressionAssignments.BankLabel(ExpressionBank.Exp1ModeB));
            Assert.Equal("None", ExpressionAssignments.Modules(new PresetDocument(Chocolate()), Catalog)[0].Label);
            var fake = new FakeEdit(new PresetDocument(Chocolate()));
            var (module, parameter, range) = Numeric(fake.Document);
            var slot = ExpressionAssignments.Read(fake.Document, Catalog).First().Slot;
            fake.Document.SetDestination(false, slot, module, parameter, Catalog);
            var refused = ExpressionAssignments.Apply(fake.Document, Catalog, With(fake.Document, slot, r => Draft(r, max: ExpressionAssignments.Format(range.High!.Value + 1))), fake.Run);
            Assert.Contains("outside the range", refused.Message);
            Assert.Contains("Nothing was changed", refused.Message);
            Assert.Contains("Max", refused.Issues.Single().Message);
            Assert.Equal("No changes in the EXP assignments. Nothing was changed.", ExpressionAssignments.Apply(fake.Document, Catalog, Unchanged(fake.Document), fake.Run).Message);
        }
        finally { MacText.SetLanguage("es", persist: false); }
    }
}
