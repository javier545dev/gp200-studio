using Gp200.Replica;
using Xunit;
using Xunit.Sdk;

namespace Gp200.Replica.Tests;

public class NativeResamplerTests
{
    [Fact]
    public void ResamplesSyntheticIrWithMacosNativeLibrary()
    {
        string? artifact = FindMacosArtifact();
        if (artifact is null)
            throw SkipException.ForSkip("macOS native resampler artifact is unavailable at artifacts/native-macos/libr8brain-gp200.dylib.");
        if (!OperatingSystem.IsMacOS())
            throw SkipException.ForSkip("macOS native resampler test requires macOS.");

        string dataDirectory = Path.Combine(AppContext.BaseDirectory, "Data");
        Directory.CreateDirectory(dataDirectory);
        File.Copy(artifact, Path.Combine(dataDirectory, "libr8brain-gp200.dylib"), true);

        const int sourceRate = 48_000;
        const int targetRate = 44_100;
        float[] source = Enumerable.Range(0, 480)
            .Select(i => i == 0 ? 1f : 0.25f * MathF.Sin(2f * MathF.PI * 1_000f * i / sourceRate))
            .ToArray();
        int expectedSamples = source.Length * targetRate / sourceRate;

        float[] result = LegacyIrResampler.Convert(source, sourceRate, expectedSamples);

        Assert.Equal(expectedSamples, result.Length);
        Assert.All(result, sample => Assert.True(float.IsFinite(sample)));
        Assert.Contains(result, sample => MathF.Abs(sample) > 0.001f);
    }

    static string? FindMacosArtifact()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string artifact = Path.Combine(directory.FullName, "artifacts", "native-macos", "libr8brain-gp200.dylib");
            if (File.Exists(artifact))
                return artifact;
        }
        return null;
    }
}
