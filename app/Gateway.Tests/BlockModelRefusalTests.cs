using System.Reflection;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/gateway-presets-resources.md S3, review R3-002: what set_block_model never assigns (FX Lab and Drop Tune effects, models whose
/// parameters the catalog does not know) and the ambiguous name. The codes come from the app's catalog (Mx42Model: Drop Tune is 0x0400f084 in
/// PRE and 0xe9000020 as the universal code in every other block; FX Lab is the 0xeb prefix); the catalog never lists some of them for an
/// ordinary pedal, so the choice is also exercised over hand-made entries.
/// </summary>
public sealed class BlockModelRefusalTests : IDisposable
{
    const int Pre = 0, Amp = 3;
    const uint DropPre = 0x0400f084, DropUniversal = 0xe9000020;
    readonly Harness h = new();
    public void Dispose() => h.Dispose();

    /// <summary>The catalog with Drop Tune on, as the app has it after a pedal with the Drop Tune FX Lab package answers.</summary>
    static Catalog WithDrop()
    {
        var catalog = Presets.Mx42();
        typeof(Catalog).GetMethod("SetDrop", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(catalog, [true]);
        return catalog;
    }

    static AlgorithmInfo Model(string name, uint code, bool known = true) =>
        new("AMP", code, name, [], null) { ParametersKnown = known };

    static string Refusal(Func<AlgorithmInfo> choose)
    {
        var refusal = Assert.Throws<GatewayRefusal>(choose);
        Assert.Contains("No se escribió nada", refusal.Message);
        return refusal.Message;
    }

    // ---------- the codes are the catalog's ----------

    [Fact]
    public void The_drop_tune_codes_the_gateway_never_assigns_are_the_ones_in_the_catalog()
    {
        var catalog = WithDrop();
        Assert.Contains(catalog.ForModule(Pre), a => a.Code == DropPre && a.Name == "Drop Tune");
        Assert.Contains(catalog.ForFamily(Amp, 0), a => a.Code == DropUniversal && a.Name == "Drop Tune");
        Assert.DoesNotContain(Presets.Mx42().ForModule(Pre), a => a.Code == DropPre); // only a pedal with Drop Tune offers it
    }

    // ---------- through the tool ----------

    [Fact]
    public async Task Set_block_model_refuses_drop_tune_in_pre_with_nothing_asked_or_written()
    {
        h.Link.Catalog = WithDrop();
        byte[] original = (byte[])h.Link.Bank.Slots[2].Clone();

        foreach (string model in new[] { "Drop Tune", "drop tune", $"0x{DropPre:x8}" })
        {
            var result = await h.Call("set_block_model", new { slot = 2, module = "PRE", model });
            Assert.True(result.IsError, result.Text);
            Assert.Contains("FX Lab / Drop Tune", result.Text);
            Assert.Contains("No se escribió nada", result.Text);
        }
        Assert.Empty(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
        Assert.Equal(original, h.Link.Bank.Slots[2]);
        Assert.False(Directory.Exists(h.Paths.Journal) && Directory.GetDirectories(h.Paths.Journal).Length > 0);
    }

    [Fact]
    public async Task Set_block_model_refuses_the_universal_drop_tune_code_in_another_block()
    {
        h.Link.Catalog = WithDrop();
        var result = await h.Call("set_block_model", new { slot = 2, module = "AMP", model = $"0x{DropUniversal:x8}" });
        Assert.True(result.IsError, result.Text);
        Assert.Contains("AMP no tiene el modelo", result.Text); // AMP never offers it, so the name check stops it first
        Assert.DoesNotContain("Drop Tune", result.Text.Split("modelos de AMP")[^1]); // and the list of choices does not suggest it
        Assert.Empty(h.Approver.Requests);
        Assert.False(h.Link.Bank.Wrote);
    }

    // ---------- the choice over any catalog entry ----------

    [Theory]
    [InlineData(DropPre)]
    [InlineData(DropUniversal)]
    [InlineData(0xeb123456u)]
    public void Choosing_an_fx_lab_or_drop_tune_effect_is_refused_by_name_and_by_code(uint code)
    {
        var offered = new[] { Model("Plexi", 0x01000000), Model("Efecto FX", code) };

        string byName = Refusal(() => GatewayTools.ChooseModel(offered, Amp, 0x01000000, "Efecto FX"));
        string byCode = Refusal(() => GatewayTools.ChooseModel(offered, Amp, 0x01000000, $"0x{code:x8}"));

        Assert.Contains("FX Lab / Drop Tune", byName);
        Assert.Contains("FX Lab / Drop Tune", byCode);
    }

    [Fact]
    public void The_list_of_choices_in_a_refusal_leaves_out_fx_lab_drop_tune_and_models_without_known_parameters()
    {
        var offered = new[] { Model("Plexi", 0x01000000), Model("Efecto FX", 0xeb123456u), Model("Drop Tune", DropUniversal), Model("Sin datos", 0x01000002, known: false) };

        string message = Refusal(() => GatewayTools.ChooseModel(offered, Amp, 0x01000000, "Marshall Imaginario"));

        Assert.Contains("Plexi", message);
        Assert.DoesNotContain("Efecto FX", message);
        Assert.DoesNotContain("Drop Tune", message);
        Assert.DoesNotContain("Sin datos", message);
    }

    [Fact]
    public void Choosing_a_model_whose_parameters_the_catalog_does_not_know_is_refused()
    {
        var offered = new[] { Model("Plexi", 0x01000000), Model("Sin datos", 0x01000002, known: false) };

        Assert.Contains("No se conocen los parámetros de «Sin datos»", Refusal(() => GatewayTools.ChooseModel(offered, Amp, 0x01000000, "sin datos")));
        Assert.Contains("No se conocen los parámetros de «Sin datos»", Refusal(() => GatewayTools.ChooseModel(offered, Amp, 0x01000000, "0x01000002")));
    }

    [Fact]
    public void Choosing_a_name_two_models_share_is_refused_listing_both_codes_and_a_code_resolves_it()
    {
        var offered = new[] { Model("Plexi", 0x01000000), Model("Twin", 0x01000001), Model("Twin", 0x01000003) };

        string message = Refusal(() => GatewayTools.ChooseModel(offered, Amp, 0x01000000, "TWIN"));

        Assert.Contains("es ambiguo en AMP", message);
        Assert.Contains("0x01000001", message);
        Assert.Contains("0x01000003", message);
        Assert.Equal(0x01000003u, GatewayTools.ChooseModel(offered, Amp, 0x01000000, "0x01000003").Code);
    }

    [Fact]
    public void Choosing_an_ordinary_model_returns_it()
    {
        var offered = new[] { Model("Plexi", 0x01000000), Model("Twin", 0x01000001) };
        Assert.Equal(0x01000001u, GatewayTools.ChooseModel(offered, Amp, 0x01000000, " twin ").Code);
    }
}
