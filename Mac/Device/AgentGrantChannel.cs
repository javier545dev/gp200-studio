// Our own (odd/tasks/agent-gateway.md S16, T4 verification D1, D6, D8): how the app's agent-mode grant reaches the
// gateway without any file acting as an authority.
//
// - The app creates a private directory next to pedal.lock (`agent/`, mode 0700, not a symlink) and, only while
//   "Modo agente" is on, listens on `agent/grant.sock` (mode 0600). Each connection receives the in-memory grant as
//   JSON and is closed. Turning the mode off, closing the app or the app dying closes the socket.
// - The gateway connects for every guarded write, checks the directory again, reads the peer's uid
//   (getsockopt LOCAL_PEERCRED, must be this user) and pid (getsockopt LOCAL_PEERPID, set by the kernel, cannot be
//   forged by the peer), resolves the pid's executable with proc_pidpath and accepts the grant only when that
//   executable is the GP200 app host (see AppHostIdentity). Missing directory or socket, wrong peer, timeout,
//   bad JSON, any error: no grant, the dialog asks.
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Gp200.Replica;

/// <summary>The private directory and socket path, shared by the app (server) and the gateway (client).</summary>
internal static class AgentGrantChannel
{
    internal const string DirectoryName = "agent", SocketName = "grant.sock";
    internal const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    internal const UnixFileMode PrivateSocket = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    /// <summary>Largest grant accepted over the socket.</summary>
    internal const int MaxBytes = 64 * 1024;

    /// <summary>The private directory next to the given pedal.lock.</summary>
    internal static string DirectoryNextTo(string lockPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(lockPath))!, DirectoryName);

    internal static string SocketIn(string directory) => Path.Combine(directory, SocketName);

    /// <summary>Why <paramref name="directory"/> is not a private real directory (null when it is 0700 and not a link).</summary>
    internal static string? DirectoryProblem(string directory)
    {
        if (OperatingSystem.IsWindows()) return "el modo agente solo existe en macOS";
        var info = new DirectoryInfo(directory);
        if (!info.Exists) return "no hay modo agente activo";
        if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return "la carpeta del modo agente es un enlace";
        if (File.GetUnixFileMode(directory) != PrivateDirectory) return "la carpeta del modo agente no es privada (0700)";
        return null;
    }

    /// <summary>App side: creates the directory 0700 or repairs its mode; throws when it is a link or cannot be made private.</summary>
    internal static void PrepareDirectory(string directory)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("el modo agente solo existe en macOS");
        if (!Directory.Exists(directory)) Directory.CreateDirectory(directory, PrivateDirectory);
        if (new DirectoryInfo(directory).LinkTarget is not null) throw new IOException("la carpeta del modo agente es un enlace: " + directory);
        File.SetUnixFileMode(directory, PrivateDirectory);
        if (DirectoryProblem(directory) is { } problem) throw new IOException(problem + ": " + directory);
    }

    /// <summary>True when something accepts connections on <paramref name="socketPath"/> (another app serving its grant).</summary>
    internal static bool Serving(string socketPath)
    {
        if (!Path.Exists(socketPath)) return false;
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(socketPath));
            return true;
        }
        catch (SocketException) { return false; }
    }

    internal static byte[] Serialize(AgentGrant grant) => JsonSerializer.SerializeToUtf8Bytes(grant);
}

/// <summary>The app's side: serves the in-memory grant while agent mode is on.</summary>
internal sealed class AgentGrantServer : IDisposable
{
    readonly Socket listener;
    readonly string socketPath;
    readonly Func<AgentGrant?> current;
    readonly CancellationTokenSource stop = new();

    AgentGrantServer(Socket listener, string socketPath, Func<AgentGrant?> current)
    {
        this.listener = listener;
        this.socketPath = socketPath;
        this.current = current;
        _ = Task.Run(AcceptLoopAsync);
    }

    internal string SocketPath => socketPath;

    /// <summary>
    /// Prepares the private directory and listens on its socket. Throws InvalidOperationException when another app is
    /// already serving a grant there (D8), IOException/SocketException when it cannot listen.
    /// </summary>
    internal static AgentGrantServer Start(string directory, Func<AgentGrant?> current)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("el modo agente solo existe en macOS");
        AgentGrantChannel.PrepareDirectory(directory);
        string path = AgentGrantChannel.SocketIn(directory);
        if (AgentGrantChannel.Serving(path)) throw new InvalidOperationException("otra app GP200 ya tiene el modo agente activo");
        if (Path.Exists(path)) File.Delete(path); // left by an app that ended without closing it
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint(path));
            File.SetUnixFileMode(path, AgentGrantChannel.PrivateSocket);
            socket.Listen(8);
            return new AgentGrantServer(socket, path, current);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    async Task AcceptLoopAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            Socket client;
            try { client = await listener.AcceptAsync(stop.Token); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            using (client)
            {
                try
                {
                    if (current() is { } grant) await client.SendAsync(AgentGrantChannel.Serialize(grant), SocketFlags.None, stop.Token);
                    client.Shutdown(SocketShutdown.Both);
                }
                catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { }
            }
        }
    }

    /// <summary>Stops serving and removes the socket file.</summary>
    public void Dispose()
    {
        if (stop.IsCancellationRequested) return;
        stop.Cancel();
        listener.Dispose();
        try { if (Path.Exists(socketPath)) File.Delete(socketPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>A grant fetched from the app, or why there is none.</summary>
internal sealed record GrantFetch(AgentGrant? Grant, string? Refusal);

/// <summary>The gateway's side: fetches the grant from a verified app peer; fails closed.</summary>
internal sealed class AgentGrantClient(string directory)
{
    internal string Directory => directory;
    /// <summary>Null when the peer pid is the GP200 app host, otherwise why not (tests inject another verifier).</summary>
    internal Func<int, string?> PeerProblem { get; init; } = AppHostIdentity.Problem;
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The grant the verified app serves right now; never throws.</summary>
    internal async Task<GrantFetch> FetchAsync(CancellationToken cancel = default)
    {
        try
        {
            if (AgentGrantChannel.DirectoryProblem(directory) is { } problem) return new(null, problem);
            string path = AgentGrantChannel.SocketIn(directory);
            if (!Path.Exists(path)) return new(null, "no hay modo agente activo");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(Timeout);
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), limit.Token);
            if (PeerCredentials.Uid(socket) is not { } uid || uid != PeerCredentials.EffectiveUid()) return new(null, "el modo agente no pertenece a este usuario");
            if (PeerCredentials.Pid(socket) is not { } pid) return new(null, "no se pudo identificar la app del modo agente");
            if (PeerProblem(pid) is { } wrong) return new(null, wrong);
            var buffer = new byte[AgentGrantChannel.MaxBytes + 1];
            int total = 0;
            while (total < buffer.Length)
            {
                int read = await socket.ReceiveAsync(buffer.AsMemory(total), SocketFlags.None, limit.Token);
                if (read == 0) break;
                total += read;
            }
            if (total == 0) return new(null, "no hay modo agente activo");
            if (total > AgentGrantChannel.MaxBytes) return new(null, "el permiso no es válido");
            var grant = JsonSerializer.Deserialize<AgentGrant>(Encoding.UTF8.GetString(buffer, 0, total));
            return AgentGrants.Invalid(grant) is { } invalid ? new(null, invalid) : new(grant, null);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new(null, e is SocketException or OperationCanceledException ? "no hay modo agente activo" : "no se pudo comprobar el permiso: " + e.Message);
        }
    }

    /// <summary>Null when the verified app's grant covers <paramref name="tool"/> on every slot; otherwise why not.</summary>
    internal async Task<string?> RefusalAsync(string tool, IReadOnlyCollection<int> slots, CancellationToken cancel = default)
    {
        if (AgentActions.GroupOf(tool) is null) return $"{tool} siempre pide confirmación";
        var fetch = await FetchAsync(cancel);
        return fetch.Refusal ?? AgentGrants.Refusal(fetch.Grant, tool, slots);
    }
}

/// <summary>Kernel facts about the other end of a Unix domain socket (macOS getsockopt SOL_LOCAL).</summary>
internal static class PeerCredentials
{
    const int SolLocal = 0, LocalPeerCred = 0x001, LocalPeerPid = 0x002, XucredVersion = 0;
    const string System = "/usr/lib/libSystem.B.dylib";

    [DllImport(System, EntryPoint = "getsockopt", SetLastError = true)]
    static extern int GetSockOptInt(int socket, int level, int name, out int value, ref uint length);

    [DllImport(System, EntryPoint = "getsockopt", SetLastError = true)]
    static extern int GetSockOptBytes(int socket, int level, int name, byte[] value, ref uint length);

    [DllImport(System, EntryPoint = "geteuid")]
    static extern uint GetEuid();

    internal static uint EffectiveUid() => GetEuid();

    /// <summary>LOCAL_PEERPID: the pid of the process that owns the other end; null on any error.</summary>
    internal static int? Pid(Socket socket)
    {
        uint length = sizeof(int);
        return GetSockOptInt((int)socket.Handle, SolLocal, LocalPeerPid, out int pid, ref length) == 0 && length == sizeof(int) && pid > 0 ? pid : null;
    }

    /// <summary>LOCAL_PEERCRED (struct xucred: version, uid, ...): the peer's effective uid; null on any error.</summary>
    internal static uint? Uid(Socket socket)
    {
        var xucred = new byte[76];
        uint length = (uint)xucred.Length;
        if (GetSockOptBytes((int)socket.Handle, SolLocal, LocalPeerCred, xucred, ref length) != 0 || length < 8) return null;
        if (BitConverter.ToUInt32(xucred, 0) != XucredVersion) return null;
        return BitConverter.ToUInt32(xucred, 4);
    }
}

/// <summary>
/// Identifies the GP200 app host behind a pid. The app is accepted only when it runs as its own native apphost:
/// the executable (proc_pidpath, the kernel's resolved path) is named "GP200 Mac", sits next to "GP200 Mac.dll", and lives
/// in one of the known app locations: the build output of this repository's Mac project (`&lt;repo&gt;/Mac/bin/…`, where
/// &lt;repo&gt; is found by walking up from the gateway's own directory to the folder holding `Mac/Gp200.Mac.csproj`) or
/// an installed bundle `/Applications/GP200 Mac.app/Contents/MacOS/` or `~/Applications/GP200 Mac.app/Contents/MacOS/`.
/// The app started as `dotnet "GP200 Mac.dll"` is not accepted (its executable is the shared dotnet host): the dialog asks.
/// </summary>
internal static class AppHostIdentity
{
    internal const string HostName = "GP200 Mac";
    const string ProjectFile = "Gp200.Mac.csproj";

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "proc_pidpath", SetLastError = true)]
    static extern int ProcPidPath(int pid, byte[] buffer, uint size);

    /// <summary>The executable path of <paramref name="pid"/>; null when it cannot be read.</summary>
    internal static string? PathOf(int pid)
    {
        var buffer = new byte[4096]; // PROC_PIDPATHINFO_MAXSIZE
        int length = ProcPidPath(pid, buffer, (uint)buffer.Length);
        return length > 0 ? Encoding.UTF8.GetString(buffer, 0, length) : null;
    }

    /// <summary>The folders an app host may run from (each ends with a separator).</summary>
    internal static IReadOnlyList<string> AllowedRoots(string? start = null)
    {
        var roots = new List<string>
        {
            "/Applications/GP200 Mac.app/Contents/MacOS/",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", "GP200 Mac.app", "Contents", "MacOS") + "/",
        };
        for (var folder = new DirectoryInfo(start ?? AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "Mac", ProjectFile)))
            {
                roots.Add(Path.Combine(folder.FullName, "Mac", "bin") + "/");
                break;
            }
        return roots;
    }

    /// <summary>Null when <paramref name="pid"/> runs the GP200 app host; otherwise why not.</summary>
    internal static string? Problem(int pid) => Problem(pid == Environment.ProcessId ? null : PathOf(pid), AllowedRoots());

    internal static string? Problem(string? executable, IReadOnlyList<string> roots)
    {
        if (executable is null) return "el modo agente no lo sirve la app GP200";
        string full = Path.GetFullPath(executable);
        if (!string.Equals(Path.GetFileName(full), HostName, StringComparison.Ordinal)) return "el modo agente no lo sirve la app GP200";
        if (!File.Exists(Path.Combine(Path.GetDirectoryName(full)!, HostName + ".dll"))) return "el modo agente no lo sirve la app GP200";
        if (!roots.Any(root => full.StartsWith(root, StringComparison.Ordinal))) return "la app GP200 que sirve el modo agente no está en una ubicación conocida";
        return null;
    }
}
