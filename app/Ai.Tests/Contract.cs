using System.Text.Json;

namespace Gp200.Ai.Tests;

/// <summary>Locates ../fixtures/ai (gp-200-presets/fixtures/ai), the golden vectors shared with the JS tools.</summary>
internal static class Contract
{
    internal static string Dir
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("GP200_CONTRACT_DIR");
            if (!string.IsNullOrEmpty(env)) return env;
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "fixtures", "ai");
                if (File.Exists(Path.Combine(candidate, "songs.json"))) return candidate;
            }
            throw new DirectoryNotFoundException("fixtures/ai not found; set GP200_CONTRACT_DIR");
        }
    }

    internal static JsonElement Load(string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, name))).RootElement;
}
