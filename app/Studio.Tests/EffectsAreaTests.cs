using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/effects-area.md S1-S5: the "Efectos" rail area lists every effect of every type.</summary>
[Collection("UiLanguage")]
public sealed class EffectsAreaTests : IDisposable
{
    readonly string original = UiText.Language;
    public EffectsAreaTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose() => UiText.Language = original;

    sealed class FakeHost : IEffectsHost
    {
        internal Func<byte, IReadOnlyList<AlgorithmInfo>> ModelsOf = module => CatalogRuntime.Current.ForModule(module);
        internal Func<AlgorithmInfo, PickerMark> MarkOf = _ => PickerMark.Catalog;
        internal string? NoteText;
        internal Func<byte, uint?> Current = _ => 0xFFFFFFFF;
        internal readonly List<(byte Module, AlgorithmInfo Model)> Applied = [];

        public IReadOnlyList<AlgorithmInfo> Models(byte module) => ModelsOf(module);
        public PickerMark Mark(AlgorithmInfo model) => MarkOf(model);
        public string? Note => NoteText;
        public uint? CurrentCode(byte module) => Current(module);
        public Task ApplyAsync(byte module, AlgorithmInfo model) { Applied.Add((module, model)); return Task.CompletedTask; }
    }

    static T Named<T>(Control root, string name) where T : Control =>
        root.GetLogicalDescendants().OfType<T>().First(c => c.Name == name);

    static IEnumerable<Border> Rows(EffectsAreaWindow view) =>
        Named<Control>(view, "EffectsList").GetLogicalDescendants().OfType<Border>().Where(b => b.Tag is AlgorithmInfo);

    static List<string> GroupHeaders(EffectsAreaWindow view) =>
        Named<Control>(view, "EffectsList").GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Name == "EffectsGroupHeader").Select(t => t.Text ?? "").ToList();

    static string MarkText(Border row) => row.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Name == "EffectsMark").Text ?? "";

    static string Pretty(int count) => string.Format(MacText.T(count == 1 ? "{0} · {1} modelo" : "{0} · {1} modelos"), "", count);

    [AvaloniaFact]
    public void The_rail_shows_efectos_then_IA_with_perfil_and_ajustes_at_the_bottom_and_no_firmware()
    {
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 1000 };   // tall enough for all 15 areas
        window.Show();
        window.UpdateLayout();
        var rail = window.GetVisualDescendants().OfType<Control>().First(c => c.Name == "AreaRail");
        var labels = rail.GetVisualDescendants().OfType<Button>().Select(b => Avalonia.Automation.AutomationProperties.GetName(b)).ToList();
        Assert.Equal(["Editor", "NAM", "IR", "SnapTone", "FX Lab", "Footswitch", "Batería", "Efectos", "IA", "En vivo", "Historial", "Sincronizar", "Conciertos", "Perfil", "Ajustes"], labels);
        Assert.DoesNotContain("Firmware", labels); // studio-settings-firmware.md S1: it is a page of Ajustes now
        window.Close();
    }

    [AvaloniaFact]
    public void Models_are_grouped_by_type_with_the_catalog_counts()
    {
        var host = new FakeHost();
        var view = new EffectsAreaWindow(host);
        var window = view.Show();
        var catalog = CatalogRuntime.Current;
        var types = view.Types;
        Assert.Equal("Todos", types[0].Label);
        Assert.Null(types[0].Module);
        int total = Enumerable.Range(0, 11).Sum(m => catalog.ForModule(m).Length);
        Assert.Equal(total, types[0].Count);
        for (byte m = 0; m < 11; m++)
        {
            Assert.Equal(PresetDocument.Modules[m], types[m + 1].Label);
            Assert.Equal(catalog.ForModule(m).Length, types[m + 1].Count);
        }
        // The list shows every model once, grouped in the chain's type order.
        Assert.Equal(total, Rows(view).Count());
        var expectedHeaders = Enumerable.Range(0, 11).Where(m => catalog.ForModule(m).Length > 0)
            .Select(m => $"{PresetDocument.Modules[m]}{Pretty(catalog.ForModule(m).Length)}").ToList();
        Assert.Equal(expectedHeaders, GroupHeaders(view));
        var counts = Named<ListBox>(view, "EffectsTypes").GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Name == "EffectsTypeCount").Select(t => t.Text).ToList();
        Assert.Equal(types.Select(t => t.Count.ToString()), counts);

        // The type filter shows one group only.
        view.SelectType(3);
        Assert.Equal(catalog.ForModule(3).Select(a => a.Code), Rows(view).Select(r => ((AlgorithmInfo)r.Tag!).Code));
        Assert.Single(GroupHeaders(view));
        window.Close();
    }

    [AvaloniaFact]
    public void Search_filters_across_every_type()
    {
        var host = new FakeHost();
        var view = new EffectsAreaWindow(host);
        var window = view.Show();
        var catalog = CatalogRuntime.Current;
        var expected = Enumerable.Range(0, 11).SelectMany(m => catalog.ForModule(m).Where(a => a.Name.Contains("ch", StringComparison.OrdinalIgnoreCase)).Select(a => (m, a.Code))).ToList();
        Assert.True(expected.Select(e => e.m).Distinct().Count() > 1, "the term should hit several types");
        Named<TextBox>(view, "EffectsSearch").Text = "CH";
        Assert.Equal(expected.Select(e => e.Code), Rows(view).Select(r => ((AlgorithmInfo)r.Tag!).Code));
        Assert.Equal(expected.Select(e => e.m).Distinct().Count(), GroupHeaders(view).Count);
        // Nothing matches: the empty text shows.
        Named<TextBox>(view, "EffectsSearch").Text = "zzzz-nothing";
        Assert.Empty(Rows(view));
        Assert.True(Named<TextBlock>(view, "EffectsEmpty").IsVisible);
        window.Close();
    }

    static AlgorithmInfo Eq(string name, uint code, int family, int ordinal, string? resource = null) =>
        new("EQ", code, name, [], null) { FamilyId = family, Ordinal = ordinal, ResourceName = resource ?? name };

    [AvaloniaFact]
    public void Marks_match_the_picker_for_the_same_detection()
    {
        AlgorithmInfo[] eqs = [Eq("Guitar EQ 1", 0xE9060001, 6, 1), Eq("Parametric EQ", 0xE9060006, 6, 6), Eq("Guitar EQ 7", 0xE9060007, 6, 7), Eq("Lab Chorus", 0xEB050001, 5, 1, "FX Lab")];
        foreach (var (custom, eqModels) in new[] { (true, 0), (true, 7), (false, 0) })
        {
            Func<AlgorithmInfo, PickerMark> mark = m => FirmwareSession.Mark(m, custom, eqModels);
            var host = new FakeHost { ModelsOf = m => m == 6 ? eqs : [], MarkOf = mark, NoteText = custom ? null : FirmwareSession.PickerNoteFor(null) };
            var view = new EffectsAreaWindow(host);
            var window = view.Show();
            var anchor = new Border();
            var picker = new EffectPicker(anchor, 6, eqs, 0, _ => { }, mark, host.NoteText);
            var pickerMarks = picker.Popup.Child!.GetLogicalDescendants().OfType<Border>().Where(b => b.Tag is AlgorithmInfo)
                .ToDictionary(b => ((AlgorithmInfo)b.Tag!).Code, b => b.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Name == "PickerMark").Text);
            foreach (var row in Rows(view))
                Assert.Equal(pickerMarks[((AlgorithmInfo)row.Tag!).Code], MarkText(row));
            var note = view.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "EffectsSourceNote");
            if (custom) Assert.True(note is null || !note.IsVisible);
            else Assert.Equal("Solo catálogo · firmware sin detectar", note!.Text);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void The_card_shows_type_name_and_every_parameter_with_range_step_and_default()
    {
        var host = new FakeHost();
        var view = new EffectsAreaWindow(host);
        var window = view.Show();
        Assert.True(Named<Control>(view, "EffectsCardEmpty").IsVisible);
        byte module = 3;
        var model = CatalogRuntime.Current.ForModule(module).First(a => a.Parameters.Count > 1);
        view.Select(module, model);
        Assert.Equal("AMP", Named<TextBlock>(view, "EffectsCardType").Text);
        Assert.Equal(model.Name, Named<TextBlock>(view, "EffectsCardName").Text);
        var rows = Named<Control>(view, "EffectsCard").GetLogicalDescendants().OfType<Grid>().Where(g => g.Name == "EffectsParam").ToList();
        Assert.Equal(model.Parameters.Count, rows.Count);
        var first = model.Parameters.OrderBy(p => p.Slot).First();
        var texts = rows[0].Children.OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Equal(first.Name, texts[0]);
        Assert.Equal(EffectsAreaWindow.RangeText(first), texts[1]);
        Assert.Equal(EffectsAreaWindow.StepText(first), texts[2]);
        Assert.Equal(EffectsAreaWindow.DefaultText(first), texts[3]);
        Assert.Contains("…", EffectsAreaWindow.RangeText(first));
        window.Close();
    }

    [Fact]
    public void Range_step_and_default_come_from_the_parameter_info()
    {
        var p = new ParameterInfo(0, "Gain", "Knob", "dB", "-12 … 12", "3")
        { Attributes = new Dictionary<string, string> { ["Dmin"] = "-12", ["Dmax"] = "12", ["step"] = "0.5" } };
        Assert.Equal("-12 … 12 dB", EffectsAreaWindow.RangeText(p));
        Assert.Equal("0.5", EffectsAreaWindow.StepText(p));
        Assert.Equal("3", EffectsAreaWindow.DefaultText(p));
        var mx = new ParameterInfo(1, "Type", "Knob", "", "", "") { Attributes = new Dictionary<string, string> { ["Dmin"] = "0", ["Dmax"] = "4", ["Step"] = "1" } };
        Assert.Equal("0 … 4", EffectsAreaWindow.RangeText(mx));
        Assert.Equal("1", EffectsAreaWindow.StepText(mx));
        Assert.Equal("—", EffectsAreaWindow.DefaultText(mx));
        var menu = new ParameterInfo(2, "Mode", "Combox", "", "", "0") { Menus = [new("Soft", 0), new("Hard", 1)] };
        Assert.Equal("Soft … Hard", EffectsAreaWindow.RangeText(menu));
        Assert.Equal("Soft", EffectsAreaWindow.DefaultText(menu));
    }

    [AvaloniaFact]
    public void Use_is_disabled_with_a_reason_without_a_preset_or_for_an_unverified_model()
    {
        var eq6 = Eq("Parametric EQ", 0xE9060006, 6, 6);
        var eq1 = Eq("Guitar EQ 1", 0xE9060001, 6, 1);
        var host = new FakeHost { ModelsOf = m => m == 6 ? [eq1, eq6] : [], MarkOf = m => FirmwareSession.Mark(m, true, 0), Current = _ => null };
        var view = new EffectsAreaWindow(host);
        var window = view.Show();
        var use = Named<Button>(view, "EffectsUse");
        var reason = Named<TextBlock>(view, "EffectsUseReason");
        view.Select(6, eq1);
        Assert.False(use.IsEnabled);
        Assert.Equal("Abre un preset para usar este modelo.", reason.Text);
        window.Close();

        host.Current = _ => eq1.Code;
        view = new EffectsAreaWindow(host);
        window = view.Show();
        use = Named<Button>(view, "EffectsUse");
        reason = Named<TextBlock>(view, "EffectsUseReason");
        view.Select(6, eq6);
        Assert.False(use.IsEnabled);
        Assert.Equal("No verificado: solo lectura hasta conocer cuántos modelos de EQ tiene la pedalera.", reason.Text);
        view.Select(6, eq1);
        Assert.False(use.IsEnabled);
        Assert.Equal("El bloque ya usa este modelo.", reason.Text);
        use.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Empty(host.Applied);

        // The block already holds the unverified model: it stays usable in the picker, so not "read-only" here either.
        host.Current = _ => 0xE9060002;
        view = new EffectsAreaWindow(host);
        window.Content = view;
        view.Select(6, eq1);
        Assert.True(Named<Button>(view, "EffectsUse").IsEnabled);
        Assert.False(Named<TextBlock>(view, "EffectsUseReason").IsVisible);
        window.Close();
    }

    static string Chocolate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "presets", "the-1975", "01-Chocolate.prst");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("presets/the-1975/01-Chocolate.prst");
    }

    static EditorWindow OpenPreset()
    {
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([Chocolate()], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    [AvaloniaFact]
    public async Task Use_applies_through_the_picker_path_and_returns_to_the_editor_with_the_block_selected()
    {
        var window = OpenPreset();
        var document = window.CurrentDocument!;
        byte module = (byte)Enumerable.Range(0, 11).First(m => m != window.SelectedModuleForTest
            && CatalogRuntime.Current.ForModule(m).Count(a => a.Parameters.Count > 0 && a.Code != document.GetEffect((byte)m).Code) > 1);
        var model = CatalogRuntime.Current.ForModule(module).First(a => a.Parameters.Count > 0 && a.Code != document.GetEffect(module).Code);

        // Reference: the same pick through the effect picker on another window.
        var reference = OpenPreset();
        var workspace = reference.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        workspace.OpenPicker(module, workspace);
        workspace.Picker!.Choose(model);
        var expected = reference.CurrentDocument!.ToBytes();
        reference.Close();

        Assert.True(await window.NavigateAsync("EffectsWindow"));
        var view = Assert.IsType<EffectsAreaWindow>(window.ActiveArea);
        view.Select(module, model);
        var use = Named<Button>(view, "EffectsUse");
        Assert.True(use.IsEnabled);
        await view.UseSelectedAsync();
        window.UpdateLayout();

        Assert.Null(window.ActiveArea);
        Assert.Equal(module, window.SelectedModuleForTest);
        Assert.Equal(module, window.GetVisualDescendants().OfType<EditorWorkspace>().Single().SelectedModule);
        Assert.Equal(model.Code, window.CurrentDocument!.GetEffect(module).Code);
        Assert.Equal(expected, window.CurrentDocument!.ToBytes());
        Assert.Equal("Sin guardar", window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SaveChip").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_window_view_reads_the_open_preset_and_the_firmware_marks()
    {
        var window = OpenPreset();
        Assert.True(await window.NavigateAsync("EffectsWindow"));
        var view = Assert.IsType<EffectsAreaWindow>(window.ActiveArea);
        byte module = 3;
        var held = CatalogRuntime.Current.Find(module, window.CurrentDocument!.GetEffect(module).Code)!;
        view.Select(module, held);
        Assert.False(Named<Button>(view, "EffectsUse").IsEnabled);
        Assert.Equal("El bloque ya usa este modelo.", Named<TextBlock>(view, "EffectsUseReason").Text);
        // Same marks and note as the picker: the window's firmware session.
        foreach (var row in Rows(view).Take(20))
            Assert.Equal(window.Firmware.Mark((AlgorithmInfo)row.Tag!) switch { PickerMark.Device => "dispositivo", PickerMark.Unverified => "no verificado", _ => "catálogo" }, MarkText(row));
        Assert.Equal(window.Firmware.PickerNote, view.GetLogicalDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "EffectsSourceNote")?.Text);
        window.Close();
    }
}
