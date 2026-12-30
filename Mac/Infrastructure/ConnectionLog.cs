namespace Gp200.Replica;

/// <summary>
/// Diagnostic log of connection events (~/Library/Logs/GP200 Editor/conexion.log), for hardware tests.
/// The GP200_CONNECTION_LOG environment variable, or <see cref="Path"/> from tests, points it elsewhere.
/// </summary>
internal static class ConnectionLog
{
    internal const string PathVariable = "GP200_CONNECTION_LOG";
    static readonly object Gate = new();
    static string? overridePath;

    internal static string DefaultPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "GP200 Editor", "conexion.log");

    /// <summary>Where entries go: the value set here, else GP200_CONNECTION_LOG, else <see cref="DefaultPath"/>.</summary>
    internal static string Path
    {
        get
        {
            lock (Gate) return Resolve(overridePath, Environment.GetEnvironmentVariable(PathVariable));
        }
        set
        {
            lock (Gate) overridePath = value;
        }
    }

    internal static string Resolve(string? overridden, string? environment) =>
        !string.IsNullOrWhiteSpace(overridden) ? overridden
        : !string.IsNullOrWhiteSpace(environment) ? environment
        : DefaultPath;

    internal static void Write(string what, Exception? error)
    {
        try
        {
            lock (Gate)
            {
                string path = Resolve(overridePath, Environment.GetEnvironmentVariable(PathVariable));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [thread {Environment.CurrentManagedThreadId}] {what}{(error is null ? "" : Environment.NewLine + error)}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* diagnostics never break the app */ }
    }
}
