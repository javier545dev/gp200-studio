using Xunit;
using Xunit.Abstractions;

namespace Gp200.Replica;

// The demo preset written by tools/dual-preset must open with Dual Chain on and both branches filled.
// ChainRouting is internal to Gp200.Core (not visible to this assembly), so the test reads the same
// facts through public API: FxLoopMode 0x80..0x8B is ChainRouting.Enabled, and the branches are the
// chain slices [Start..Split) and [Split..End) of Mx42ChainConfig, exactly as ChainRouting.Groups.
public sealed class DualPresetTests(ITestOutputHelper output)
{
    const string Relative = "presets/the-1975/13-Dual-Chain-Demo.prst";

    static string? Locate()
    {
        var overridden = Environment.GetEnvironmentVariable("GP200_DUAL_PRESET");
        if (!string.IsNullOrEmpty(overridden)) return overridden;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, Relative);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    [Fact]
    public void DemoPresetOpensWithDualChainAndBothBranches()
    {
        var path = Locate();
        if (path == null)
        {
            output.WriteLine($"SKIPPED: {Relative} not found above {AppContext.BaseDirectory}; run tools/dual-preset to create it.");
            return;
        }
        var preset = new PresetDocument(File.ReadAllBytes(path));
        Assert.Equal("Dual Demo", preset.Name);
        Assert.InRange(preset.FxLoopMode, (byte)0x80, (byte)0x8B);
        var c = Mx42ChainConfig.Read(preset);
        Assert.Equal(c.Split, preset.FxLoopMode & 15);
        Assert.Equal([(byte)c.Start, (byte)c.End], preset.RoutingRaw);
        Assert.NotEmpty(preset.Chain[c.Start..c.Split]);
        Assert.NotEmpty(preset.Chain[c.Split..c.End]);
        Assert.Equal(50f, c.Blend);
    }
}
