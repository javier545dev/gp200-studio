namespace Gp200.Replica.Gateway;

/// <summary>
/// Bank operation readback on the real incident (Custom 0.8.4): rename_preset("04-B", "Twiggy Test") stored the new
/// name, the documented VOL CHAIN words 13/14 normalization and VOL Volume at the physical EXP position. Fixtures are
/// the journal's antes/despues files (000018-20261230-085239-write-04-B).
/// </summary>
public sealed class BankReadbackTests
{
    const int Vol = 10;

    static PresetDocument Fixture(string name) =>
        new(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    /// <summary>What the gateway expects: the stored preset with only the new name.</summary>
    static PresetDocument Expected()
    {
        var renamed = Fixture("rename-04b-before.prst");
        renamed.SetGeneral("Twiggy Test", renamed.Volume, renamed.Tempo);
        return renamed;
    }

    static PresetDocument WithVolume(PresetDocument document, float volume)
    {
        var effect = document.GetEffect(Vol);
        var values = effect.Parameters.ToArray();
        values[0] = volume;
        document.SetEffect(Vol, effect.Enabled, values);
        return document;
    }

    [Fact]
    public void The_incident_names_the_differing_parameter_not_only_the_names()
    {
        var expected = Expected();
        var actual = Fixture("rename-04b-after.prst");
        Assert.NotEqual(expected.GetEffect(Vol).Parameters[0], actual.GetEffect(Vol).Parameters[0]);

        string? mismatch = GatewayTools.BankMismatch(expected, actual, Presets.Mx42());

        Assert.NotNull(mismatch);
        Assert.Contains("VOL", mismatch);
        Assert.Contains("Volume", mismatch);
        Assert.DoesNotContain("se esperaba «Twiggy Test»", mismatch);
        Assert.DoesNotContain("Nombre", mismatch);
        Assert.DoesNotContain("CHAIN", mismatch); // the documented normalization is not reported
    }

    [Fact]
    public void The_documented_chain_normalization_alone_is_accepted()
    {
        var expected = Expected();
        var actual = WithVolume(Fixture("rename-04b-after.prst"), expected.GetEffect(Vol).Parameters[0]);
        byte[] before = expected.ToBytes();

        Assert.Null(GatewayTools.BankMismatch(expected, actual, Presets.Mx42()));
        Assert.Equal(before, expected.ToBytes()); // the expected document is not modified
    }

    [Fact]
    public void A_wrong_name_is_still_reported()
    {
        var expected = Expected();
        var actual = WithVolume(Fixture("rename-04b-after.prst"), expected.GetEffect(Vol).Parameters[0]);
        actual.SetGeneral("Twiggy Blues", actual.Volume, actual.Tempo);

        string? mismatch = GatewayTools.BankMismatch(expected, actual, Presets.Mx42());

        Assert.NotNull(mismatch);
        Assert.Contains("Nombre", mismatch);
        Assert.Contains("Twiggy Blues", mismatch);
    }
}
