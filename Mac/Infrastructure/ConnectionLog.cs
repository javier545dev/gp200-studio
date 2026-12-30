namespace Gp200.Replica;

/// <summary>Diagnostic log of connection events (~/Library/Logs/GP200 Editor/conexion.log), for hardware tests.</summary>
internal static class ConnectionLog
{
    static readonly object Gate = new();
    internal static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "GP200 Editor", "conexion.log");

    internal static void Write(string what, Exception? error)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [thread {Environment.CurrentManagedThreadId}] {what}{(error is null ? "" : Environment.NewLine + error)}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* diagnostics never break the app */ }
    }
}
