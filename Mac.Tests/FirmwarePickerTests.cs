using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/firmware-detection.md S4: the effect picker marks device, catalog and unverified entries.</summary>
[Collection("UiLanguage")]
public sealed class FirmwarePickerTests : IDisposable
{
    readonly string original = UiText.Language;
    public FirmwarePickerTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose() => UiText.Language = original;

    static AlgorithmInfo Model(string name, uint code, int family, int ordinal, string? resource = null) =>
        new("EQ", code, name, [], null) { FamilyId = family, Ordinal = ordinal, ResourceName = resource ?? name };

    static readonly AlgorithmInfo FxLab = Model("Lab Chorus", 0xEB050001, 5, 1, "FX Lab");
    static readonly AlgorithmInfo Nam = Model("My Amp", 0xEA0B0002, 11, 2);
    static readonly AlgorithmInfo NamUnknown = Model("NAM 03 · installed name unknown", 0xEA0B0003, 11, 3);
    static readonly AlgorithmInfo Eq6 = Model("Parametric EQ", 0xE9060006, 6, 6);
    static readonly AlgorithmInfo Eq7 = Model("Guitar EQ 7", 0xE9060007, 6, 7);
    static readonly AlgorithmInfo Eq1 = Model("Guitar EQ 1", 0xE9060001, 6, 1);

    [Fact]
    public void Marks_come_from_the_detection()
    {
        Assert.Equal(PickerMark.Device, FirmwareSession.Mark(FxLab, customActive: true, eqModels: 7));
        Assert.Equal(PickerMark.Device, FirmwareSession.Mark(Nam, customActive: true, eqModels: 7));
        Assert.Equal(PickerMark.Catalog, FirmwareSession.Mark(NamUnknown, customActive: true, eqModels: 7));
        Assert.Equal(PickerMark.Catalog, FirmwareSession.Mark(Eq1, customActive: true, eqModels: 0));
        Assert.Equal(PickerMark.Unverified, FirmwareSession.Mark(Eq6, customActive: true, eqModels: 0));
        Assert.Equal(PickerMark.Unverified, FirmwareSession.Mark(Eq7, customActive: true, eqModels: 0));
        Assert.Equal(PickerMark.Catalog, FirmwareSession.Mark(Eq7, customActive: true, eqModels: 7));
        // Custom not detected: everything is catalog-only.
        foreach (var model in new[] { FxLab, Nam, Eq6, Eq7 })
            Assert.Equal(PickerMark.Catalog, FirmwareSession.Mark(model, customActive: false, eqModels: 0));
    }

    static (Window Window, EffectPicker Picker, List<AlgorithmInfo> Applied) Open(uint current, bool customActive, int eq, string? note)
    {
        var anchor = new Border { Width = 40, Height = 20 };
        var window = new Window { Content = anchor, Width = 400, Height = 600 };
        window.Show();
        var applied = new List<AlgorithmInfo>();
        var picker = new EffectPicker(anchor, 6, [Eq1, Eq6, Eq7, FxLab], current, applied.Add,
            model => FirmwareSession.Mark(model, customActive, eq), note);
        return (window, picker, applied);
    }

    static IEnumerable<Control> Rows(EffectPicker picker) =>
        ((ScrollViewer)picker.Popup.Child!.GetLogicalDescendants().OfType<ScrollViewer>().Single()).GetLogicalDescendants().OfType<Border>().Where(b => b.Tag is AlgorithmInfo);

    static string MarkOf(EffectPicker picker, AlgorithmInfo model) =>
        Rows(picker).Single(r => Equals(r.Tag, model)).GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Name == "PickerMark").Text ?? "";

    [AvaloniaFact]
    public void Rows_show_their_source_and_unverified_rows_are_read_only()
    {
        var (window, picker, applied) = Open(Eq1.Code, customActive: true, eq: 0, note: null);
        Assert.Equal("catálogo", MarkOf(picker, Eq1));
        Assert.Equal("no verificado", MarkOf(picker, Eq6));
        Assert.Equal("dispositivo", MarkOf(picker, FxLab));
        Assert.Equal("PickerRowLocked", Rows(picker).Single(r => Equals(r.Tag, Eq7)).Name);
        picker.Choose(Eq7);
        Assert.Empty(applied);
        picker.Choose(FxLab);
        Assert.Equal([FxLab], applied);
        window.Close();
    }

    [AvaloniaFact]
    public void An_unverified_model_the_block_already_holds_stays_selectable()
    {
        var (window, picker, applied) = Open(Eq6.Code, customActive: true, eq: 0, note: null);
        Assert.Equal("PickerRowCurrent", Rows(picker).Single(r => Equals(r.Tag, Eq6)).Name);
        picker.Choose(Eq6);
        Assert.Equal([Eq6], applied);
        window.Close();
    }

    [AvaloniaFact]
    public void Without_custom_the_picker_says_it_is_catalog_only()
    {
        var (window, picker, applied) = Open(Eq1.Code, customActive: false, eq: 0, note: FirmwareSession.PickerNoteFor(null));
        Assert.All(new[] { Eq1, Eq6, Eq7, FxLab }, m => Assert.Equal("catálogo", MarkOf(picker, m)));
        Assert.Equal("Solo catálogo · firmware sin detectar",
            picker.Popup.Child!.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Name == "PickerSourceNote").Text);
        picker.Choose(Eq7);
        Assert.Equal([Eq7], applied);
        Assert.Equal("Solo catálogo · Custom no detectado", FirmwareSession.PickerNoteFor(DetectedFirmware.NotDetected("x", [])));
        window.Close();
    }
}
