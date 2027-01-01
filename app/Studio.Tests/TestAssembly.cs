using System.Runtime.CompilerServices;
using Gp200.Replica;
using Xunit;

// UiText.Language is process-wide: tests that read or switch it must not run in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

static class TestLogIsolation
{
    /// <summary>A per-run temp file, so no test ever writes the user's real ~/Library/Logs/GP200 Editor/conexion.log.</summary>
    internal static readonly string LogPath = Path.Combine(Path.GetTempPath(), $"gp200-mac-tests-{Environment.ProcessId}", "conexion.log");

    [ModuleInitializer]
    internal static void RedirectConnectionLog()
    {
        ConnectionLog.Path = LogPath;
        // agent-gateway S5: never read or delete the user's real pedal lock.
        PedalLock.DefaultPath = Path.Combine(Path.GetDirectoryName(LogPath)!, "pedal.lock");
        // agent-gateway S16: never list the user's real agent journal.
        AgentMode.DefaultJournal = Path.Combine(Path.GetDirectoryName(LogPath)!, "diario");
        // studio-rail-overflow S2: never read or write the user's real rail order and pins.
        RailLayoutStore.DefaultPath = Path.Combine(Path.GetDirectoryName(LogPath)!, RailLayoutStore.FileName);
        // studio-effect-artwork S2: never read or write the user's real own-images-folder preference.
        EffectArtworkPreferences.DefaultPath = Path.Combine(Path.GetDirectoryName(LogPath)!, EffectArtworkPreferences.FileName);
    }
}
