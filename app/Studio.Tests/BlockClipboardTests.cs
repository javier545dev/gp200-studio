using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/live-studio-ideas.md T4 / S5, the logic: "Copiar bloque" keeps module, effect code, on/off and the 15 parameters in memory;
/// "Pegar bloque" puts them on the same module through the edit path it is handed (the editor's own <c>Edit</c>), or refuses
/// without calling it. No window, no MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class BlockClipboardTests
{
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

    /// <summary>The fake edit path: counts the calls and applies each mutation to the document the test owns.</summary>
    sealed class FakeEdit(PresetDocument document)
    {
        public int Calls;
        public void Run(Action<PresetDocument> mutate) { Calls++; mutate(document); }
    }

    /// <summary>A module of the preset with another model the picker offers (known parameters, not NONE, not FX Lab / Drop Tune / NAM).</summary>
    static (int Module, AlgorithmInfo Other) ModuleWithAnotherModel(PresetDocument document)
    {
        for (int module = 0; module < PresetDocument.Modules.Length; module++)
        {
            uint code = document.GetEffect(module).Code;
            var other = Catalog.ForModule(module).FirstOrDefault(a => a.Code != code && a.ParametersKnown && !a.IsNone && BlockClipboard.Unsupported(module, a.Code, Catalog) is null);
            if (other is not null && Catalog.Find(module, code) is { IsNone: false }) return (module, other);
        }
        throw new InvalidOperationException("no module with another model");
    }

    static bool SameBits(float[] a, float[] b) => a.Length == b.Length && a.Zip(b).All(p => BitConverter.SingleToInt32Bits(p.First) == BitConverter.SingleToInt32Bits(p.Second));

    [Fact]
    public void Copy_keeps_module_code_on_off_and_the_15_parameters_and_leaves_the_source_alone()
    {
        var document = new PresetDocument(Chocolate());
        var (module, _) = ModuleWithAnotherModel(document);
        var effect = document.GetEffect(module);
        var clipboard = new BlockClipboard();

        var result = clipboard.Copy(effect, Catalog);

        Assert.True(result.Done, result.Message);
        var clip = Assert.IsType<BlockClip>(clipboard.Clip);
        Assert.Equal(module, clip.Module);
        Assert.Equal(effect.Code, clip.Code);
        Assert.Equal(effect.Enabled, clip.Enabled);
        Assert.Equal(15, clip.Parameters.Length);
        Assert.True(SameBits(effect.Parameters, clip.Parameters));
        Assert.Contains(Catalog.Find(module, effect.Code)!.Name, result.Message);
        // The clip is a copy: changing the preset afterwards does not change it.
        document.SetEffect(module, !effect.Enabled, effect.Parameters.Select(v => v + 1).ToArray());
        Assert.Equal(effect.Enabled, clip.Enabled);
        Assert.True(SameBits(effect.Parameters, clip.Parameters));
    }

    [Fact]
    public void Paste_on_the_same_module_and_model_sets_parameters_and_on_off_in_one_edit()
    {
        var source = new PresetDocument(Chocolate());
        var (module, _) = ModuleWithAnotherModel(source);
        var clipboard = new BlockClipboard();
        Assert.True(clipboard.Copy(source.GetEffect(module), Catalog).Done);

        var target = new PresetDocument(Chocolate());
        var original = target.GetEffect(module);
        target.SetEffect(module, !original.Enabled, original.Parameters.Select(v => float.IsFinite(v) ? v + 1 : v).ToArray());
        var edit = new FakeEdit(target);

        var result = clipboard.Paste(target.GetEffect(module), Catalog, locked: null, edit.Run);

        Assert.True(result.Done, result.Message);
        Assert.False(result.ModelChanged);
        Assert.Equal(1, edit.Calls);
        var after = target.GetEffect(module);
        Assert.Equal(original.Code, after.Code);
        Assert.Equal(original.Enabled, after.Enabled);
        Assert.True(SameBits(original.Parameters, after.Parameters));
    }

    [Fact]
    public void Paste_on_another_model_of_the_same_module_applies_model_parameters_and_on_off_through_the_edit_path()
    {
        var source = new PresetDocument(Chocolate());
        var (module, other) = ModuleWithAnotherModel(source);
        var clipboard = new BlockClipboard();
        var copied = source.GetEffect(module);
        Assert.True(clipboard.Copy(copied, Catalog).Done);

        var target = new PresetDocument(Chocolate());
        target.SetAlgorithm(module, other);
        target.SetEffect(module, !copied.Enabled, target.GetEffect(module).Parameters);
        Assert.NotEqual(copied.Code, target.GetEffect(module).Code);
        var edit = new FakeEdit(target);

        var result = clipboard.Paste(target.GetEffect(module), Catalog, locked: null, edit.Run);

        Assert.True(result.Done, result.Message);
        Assert.True(result.ModelChanged);
        Assert.Equal(1, edit.Calls); // one edit: model, parameters and on/off together
        var after = target.GetEffect(module);
        Assert.Equal(copied.Code, after.Code);
        Assert.Equal(copied.Enabled, after.Enabled);
        Assert.True(SameBits(copied.Parameters, after.Parameters));
        // Nothing but that block changed.
        foreach (var m in Enumerable.Range(0, PresetDocument.Modules.Length).Where(m => m != module))
            Assert.Equal(source.GetEffect(m).Code, target.GetEffect(m).Code);
    }

    [Fact]
    public void Paste_of_a_block_that_already_has_those_values_changes_nothing_and_says_so()
    {
        var document = new PresetDocument(Chocolate());
        var (module, _) = ModuleWithAnotherModel(document);
        var clipboard = new BlockClipboard();
        Assert.True(clipboard.Copy(document.GetEffect(module), Catalog).Done);
        var edit = new FakeEdit(document);

        var result = clipboard.Paste(document.GetEffect(module), Catalog, locked: null, edit.Run);

        Assert.False(result.Done);
        Assert.Equal(0, edit.Calls);
        Assert.Contains("ya tiene esos valores", result.Message);
    }

    [Fact]
    public void Paste_with_nothing_copied_refuses_and_never_touches_the_edit_path()
    {
        var target = new PresetDocument(Chocolate());
        var edit = new FakeEdit(target);

        var result = new BlockClipboard().Paste(target.GetEffect(0), Catalog, locked: null, edit.Run);

        Assert.False(result.Done);
        Assert.Equal(0, edit.Calls);
        Assert.Contains("No hay ningún bloque copiado", result.Message);
    }

    [Fact]
    public void Paste_on_a_different_module_refuses_naming_both_and_keeps_the_clip()
    {
        var document = new PresetDocument(Chocolate());
        var (module, _) = ModuleWithAnotherModel(document);
        var clipboard = new BlockClipboard();
        Assert.True(clipboard.Copy(document.GetEffect(module), Catalog).Done);
        int wrong = (module + 1) % PresetDocument.Modules.Length;
        var edit = new FakeEdit(document);

        var result = clipboard.Paste(document.GetEffect(wrong), Catalog, locked: null, edit.Run);

        Assert.False(result.Done);
        Assert.Equal(0, edit.Calls);
        Assert.Contains(PresetDocument.Modules[module], result.Message);
        Assert.Contains(PresetDocument.Modules[wrong], result.Message);
        Assert.NotNull(clipboard.Clip); // a refused paste keeps what was copied
    }

    public static TheoryData<int, uint> UnsupportedCodes => new()
    {
        { 3, 0xeb000001u },   // FX Lab
        { 0, 0x0400f084u },   // Drop Tune (native)
        { 3, 0xe9000020u },   // Drop Tune (universal wire code)
        { 3, 0xea0b0000u },   // custom NAM 1
        { 3, 0xea0b001fu },   // custom NAM 32
    };

    [Theory]
    [MemberData(nameof(UnsupportedCodes))]
    public void Copy_refuses_FX_Lab_Drop_Tune_and_custom_NAM_and_copies_nothing(int module, uint code)
    {
        var clipboard = new BlockClipboard();
        var held = new PresetDocument(Chocolate());
        int keepModule = ModuleWithAnotherModel(held).Module;
        Assert.True(clipboard.Copy(held.GetEffect(keepModule), Catalog).Done);
        var kept = clipboard.Clip;

        var result = clipboard.Copy(new Effect(module, true, code, new float[15]), Catalog);

        Assert.False(result.Done);
        Assert.Contains("FX Lab", result.Message);
        Assert.Same(kept, clipboard.Clip); // the earlier clip survives a refused copy
    }

    [Theory]
    [MemberData(nameof(UnsupportedCodes))]
    public void Paste_refuses_an_FX_Lab_Drop_Tune_or_custom_NAM_target_without_editing(int module, uint code)
    {
        var document = new PresetDocument(Chocolate());
        var clipboard = new BlockClipboard();
        // A clip for that module, built directly (a real copy of the same module).
        var clip = new BlockClip(module, Catalog.ForModule(module).First(a => a.ParametersKnown && !a.IsNone).Code, "X", true, new float[15]);
        clipboard.Set(clip);
        var edit = new FakeEdit(document);

        var result = clipboard.Paste(new Effect(module, true, code, new float[15]), Catalog, locked: null, edit.Run);

        Assert.False(result.Done);
        Assert.Equal(0, edit.Calls);
        Assert.Contains("FX Lab", result.Message);
    }

    [Fact]
    public void Paste_refuses_a_copied_model_the_catalog_lacks_and_one_the_firmware_locks()
    {
        var document = new PresetDocument(Chocolate());
        var (module, other) = ModuleWithAnotherModel(document);
        var clipboard = new BlockClipboard();
        var edit = new FakeEdit(document);

        clipboard.Set(new BlockClip(module, 0x0badc0deu, "Ghost", true, new float[15]));
        var missing = clipboard.Paste(document.GetEffect(module), Catalog, locked: null, edit.Run);
        Assert.False(missing.Done);
        Assert.Contains("Ghost", missing.Message);

        clipboard.Set(new BlockClip(module, other.Code, other.Name, true, new float[15]));
        var locked = clipboard.Paste(document.GetEffect(module), Catalog, model => model.Code == other.Code, edit.Run);
        Assert.False(locked.Done);
        Assert.Contains(other.Name, locked.Message);
        Assert.Equal(0, edit.Calls);
    }

    [Fact]
    public void Every_message_of_the_block_clipboard_has_an_english_pair_with_the_same_placeholders()
    {
        var field = typeof(MacText).GetField("CatalogBlockClipboard", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var catalog = (Dictionary<string, string>)field.GetValue(null)!;
        Assert.NotEmpty(catalog);
        foreach (var (spanish, english) in catalog)
        {
            Assert.False(string.IsNullOrWhiteSpace(english), spanish);
            Assert.Equal(System.Text.RegularExpressions.Regex.Matches(spanish, @"\{\d\}").Select(m => m.Value).Order(), System.Text.RegularExpressions.Regex.Matches(english, @"\{\d\}").Select(m => m.Value).Order());
        }
        MacText.SetLanguage("en", persist: false);
        try
        {
            foreach (var (spanish, english) in catalog) Assert.Equal(english, MacText.T(spanish)); // no key shadowed by another area
            Assert.Equal("Copy block", MacText.T("Copiar bloque"));
            Assert.Equal("Paste block", MacText.T("Pegar bloque"));
        }
        finally { MacText.SetLanguage("es", persist: false); }
    }
}
