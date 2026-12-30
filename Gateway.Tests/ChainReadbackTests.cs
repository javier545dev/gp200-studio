namespace Gp200.Replica.Gateway;

/// <summary>
/// Readback of a stock-format preset on Custom (MX42): the native STORE upgrades legacy Stock CHAIN metadata to the MX42
/// words 13/14 of VOL (module 10), as Mx42PresetTransactions.WritePlain predicts. Fixtures: presets/the-1975/01-Chocolate.prst
/// (no saved CHAIN config) and the pedal's own readback of that write on Custom 0.8.4.
/// </summary>
public sealed class ChainReadbackTests
{
    const int Vol = 10;

    static PresetDocument Fixture(string name) =>
        new(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    static PresetDocument Stock() => Fixture("stock-01-chocolate.prst");
    static PresetDocument Pedal() => Fixture("pedal-01a-chocolate.prst");

    /// <summary>Same rule as Mx42ChainUsb.HasSavedConfig (internal to the editor): VOL words 13/14 decode as a config.</summary>
    static bool Saved(PresetDocument document)
    {
        try { _ = Mx42ChainConfig.Read(document); return true; }
        catch (InvalidDataException) { return false; }
    }

    [Fact]
    public void The_fixtures_are_the_observed_case()
    {
        Assert.False(Saved(Stock()));
        Assert.True(Saved(Pedal()));
    }

    [Fact]
    public void A_stock_format_preset_accepts_the_documented_chain_normalization()
    {
        var expected = Stock();
        byte[] before = expected.ToBytes();
        Assert.True(PresetValidator.SameContent(expected, Pedal(), Presets.Mx42()));
        Assert.Equal(before, expected.ToBytes()); // the caller's document is not modified
    }

    [Fact]
    public void A_saved_chain_config_is_still_compared_strictly()
    {
        var expected = Pedal();
        var saved = Mx42ChainConfig.Read(expected);
        (saved with { Blend = saved.Blend == 30 ? 40 : 30 }).Write(expected);
        Assert.True(Saved(expected));
        Assert.True(PresetValidator.SameContent(Pedal(), Pedal(), Presets.Mx42()));
        Assert.False(PresetValidator.SameContent(expected, Pedal(), Presets.Mx42()));
    }

    [Fact]
    public void Any_other_vol_difference_is_still_rejected()
    {
        var expected = Stock();
        var vol = expected.GetEffect(Vol);
        var values = vol.Parameters.ToArray();
        values[0] = values[0] == 85 ? 80 : 85;
        expected.SetEffect(Vol, vol.Enabled, values);
        Assert.False(PresetValidator.SameContent(expected, Pedal(), Presets.Mx42()));
    }
}
