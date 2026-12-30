// Our own (odd/tasks/agent-gateway.md S16, T4 verification D1, D6, D8): how the app's agent-mode grant reaches the
// gateway without any file acting as an authority.
//
// - The app creates a private directory next to pedal.lock (`agent/`, mode 0700, not a symlink) and, only while
//   "Modo agente" is on, listens on `agent/grant.sock` (mode 0600). Each connection receives the in-memory grant as
//   JSON and is closed. Turning the mode off, closing the app or the app dying closes the socket.
// - The gateway connects for every guarded write, checks the directory and the socket again (real directory 0700 and a
//   real socket, both owned by this user), takes the peer's audit token (getsockopt LOCAL_PEERTOKEN: uid, pid and pid
//   version, set by the kernel), reads the grant, takes the token again (must be identical), then resolves the
//   executable with proc_pidpath_audittoken, which fails when the pid now belongs to another process generation (T4
//   re-verification R3), and accepts the grant only when that executable is the GP200 app host (see AppHostIdentity).
//   Missing directory or socket, wrong owner or peer, timeout, bad JSON, any error: no grant, the dialog asks.
// - Starting the server takes an exclusive flock on `agent/grant.lock` first, held while serving, so two apps never
//   delete each other's socket (R5); startup cleanup honours the same lock.
//
// Threat model (user decision 2026-12-30, odd/tasks/agent-gateway.md L18): agent mode is a convenience guard against
// accidental agent writes, not a security boundary against a program running as the same user (such a program can
// impersonate the unsigned app or talk MIDI directly). Open item: require the Apple code signature (Hardened Runtime,
// team id via the audit token + SecCode) once the signed .app is packaged; unsigned builds then fall back to the dialog.
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Gp200.Replica;

/// <summary>The private directory and socket path, shared by the app (server) and the gateway (client).</summary>
internal static class AgentGrantChannel
{
    internal const string DirectoryName = "agent", SocketName = "grant.sock", LockName = "grant.lock";
    internal const string AlreadyServing = "otra app GP200 ya tiene el modo agente activo";
    internal const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    internal const UnixFileMode PrivateSocket = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    /// <summary>Largest grant accepted over the socket.</summary>
    internal const int MaxBytes = 64 * 1024;

    /// <summary>The private directory next to the given pedal.lock.</summary>
    internal static string DirectoryNextTo(string lockPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(lockPath))!, DirectoryName);

    internal static string SocketIn(string directory) => Path.Combine(directory, SocketName);

    internal static string LockIn(string directory) => Path.Combine(directory, LockName);

    /// <summary>Why <paramref name="directory"/> is not a private real directory of this user (null when it is).</summary>
    internal static string? DirectoryProblem(string directory) =>
        OperatingSystem.IsWindows() ? "el modo agente solo existe en macOS" : DirectoryProblem(directory, PeerCredentials.EffectiveUid());

    /// <summary>Null when <paramref name="directory"/> is a real directory (not a link), mode 0700, owned by <paramref name="owner"/>.</summary>
    internal static string? DirectoryProblem(string directory, uint owner)
    {
        if (FileStatus.Of(directory) is not { } status) return "no hay modo agente activo";
        if (status.Type == FileStatus.Link) return "la carpeta del modo agente es un enlace";
        if (status.Type != FileStatus.Directory) return "la carpeta del modo agente no es una carpeta";
        if (status.Uid != owner) return "la carpeta del modo agente no pertenece a este usuario";
        if ((status.Mode & 0x1FF) != (uint)PrivateDirectory) return "la carpeta del modo agente no es privada (0700)";
        return null;
    }

    /// <summary>Null when <paramref name="socketPath"/> is a real socket (not a link) owned by <paramref name="owner"/>.</summary>
    internal static string? SocketProblem(string socketPath, uint owner)
    {
        if (FileStatus.Of(socketPath) is not { } status) return "no hay modo agente activo";
        if (status.Type != FileStatus.Socket) return "el socket del modo agente no es válido";
        if (status.Uid != owner) return "el socket del modo agente no pertenece a este usuario";
        return null;
    }

    /// <summary>App side: creates the directory 0700 or repairs its mode; throws when it is a link, foreign or cannot be made private.</summary>
    internal static void PrepareDirectory(string directory)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("el modo agente solo existe en macOS");
        if (!Directory.Exists(directory)) Directory.CreateDirectory(directory, PrivateDirectory);
        if (FileStatus.Of(directory) is { Type: FileStatus.Link }) throw new IOException("la carpeta del modo agente es un enlace");
        File.SetUnixFileMode(directory, PrivateDirectory);
        if (DirectoryProblem(directory) is { } problem) throw new IOException(problem);
    }

    /// <summary>
    /// The exclusive channel lock (flock through FileShare.None, released by the kernel when the holder dies); null when
    /// another app holds it.
    /// </summary>
    internal static FileStream? TryLock(string directory)
    {
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            return new FileStream(LockIn(directory), options);
        }
        catch (IOException) { return null; }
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
    readonly FileStream channelLock;
    readonly CancellationTokenSource stop = new();

    AgentGrantServer(Socket listener, string socketPath, Func<AgentGrant?> current, FileStream channelLock)
    {
        this.listener = listener;
        this.socketPath = socketPath;
        this.current = current;
        this.channelLock = channelLock;
        _ = Task.Run(AcceptLoopAsync);
    }

    internal string SocketPath => socketPath;

    /// <summary>
    /// Prepares the private directory, takes the channel lock and listens on its socket. Throws InvalidOperationException
    /// when another app holds the lock or serves a grant there (D8, R5), IOException/SocketException when it cannot listen.
    /// </summary>
    internal static AgentGrantServer Start(string directory, Func<AgentGrant?> current)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("el modo agente solo existe en macOS");
        AgentGrantChannel.PrepareDirectory(directory);
        var channelLock = AgentGrantChannel.TryLock(directory) ?? throw new InvalidOperationException(AgentGrantChannel.AlreadyServing);
        string path = AgentGrantChannel.SocketIn(directory);
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            // Under the lock: a socket here belongs to an older app without the lock (still serving: refuse) or to a dead one.
            if (AgentGrantChannel.Serving(path)) throw new InvalidOperationException(AgentGrantChannel.AlreadyServing);
            if (Path.Exists(path)) File.Delete(path);
            socket.Bind(new UnixDomainSocketEndPoint(path));
            File.SetUnixFileMode(path, AgentGrantChannel.PrivateSocket);
            socket.Listen(8);
            return new AgentGrantServer(socket, path, current, channelLock);
        }
        catch
        {
            socket.Dispose();
            channelLock.Dispose();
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
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    /// <summary>How long a client may keep the connection after the grant was sent (it verifies the peer meanwhile).</summary>
    internal static readonly TimeSpan Linger = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Sends the grant and half-closes; the connection stays open until the client closes it, because the kernel answers
    /// LOCAL_PEERTOKEN only while connected and the client verifies the peer after reading (R3).
    /// </summary>
    async Task ServeAsync(Socket client)
    {
        using (client)
        {
            try
            {
                if (current() is { } grant) await client.SendAsync(AgentGrantChannel.Serialize(grant), SocketFlags.None, stop.Token);
                client.Shutdown(SocketShutdown.Send);
                using var linger = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                linger.CancelAfter(Linger);
                var sink = new byte[64];
                while (await client.ReceiveAsync(sink, SocketFlags.None, linger.Token) > 0) { }
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { }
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
        channelLock.Dispose(); // released only after the socket is gone
    }
}

/// <summary>A grant fetched from the app, or why there is none.</summary>
internal sealed record GrantFetch(AgentGrant? Grant, string? Refusal);

/// <summary>The gateway's side: fetches the grant from a verified app peer; fails closed.</summary>
internal sealed class AgentGrantClient(string directory)
{
    internal string Directory => directory;
    /// <summary>Null when the peer's audit token is the live GP200 app host, otherwise why not (tests inject another verifier).</summary>
    internal Func<AuditToken, string?> PeerProblem { get; init; } = AppHostIdentity.Problem;
    /// <summary>The peer's audit token (LOCAL_PEERTOKEN); tests inject a changing one.</summary>
    internal Func<Socket, AuditToken?> TokenOf { get; init; } = PeerCredentials.Token;
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The grant the verified app serves right now; never throws.</summary>
    internal async Task<GrantFetch> FetchAsync(CancellationToken cancel = default)
    {
        try
        {
            uint me = PeerCredentials.EffectiveUid();
            if (AgentGrantChannel.DirectoryProblem(directory, me) is { } problem) return new(null, problem);
            string path = AgentGrantChannel.SocketIn(directory);
            if (AgentGrantChannel.SocketProblem(path, me) is { } bad) return new(null, bad);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(Timeout);
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), limit.Token);
            if (TokenOf(socket) is not { } first) return new(null, "no se pudo identificar la app del modo agente");
            if (first.Euid != me) return new(null, "el modo agente no pertenece a este usuario");
            var buffer = new byte[AgentGrantChannel.MaxBytes + 1];
            int total = 0;
            while (total < buffer.Length)
            {
                int read = await socket.ReceiveAsync(buffer.AsMemory(total), SocketFlags.None, limit.Token);
                if (read == 0) break;
                total += read;
            }
            // R3: verify the peer only now, with a token taken after the bytes were read; the kernel refuses a token whose
            // pid version is no longer the live process (proc_pidpath_audittoken), so a reused pid never passes.
            if (TokenOf(socket) is not { } after || after != first) return new(null, "la app del modo agente cambió durante la lectura");
            if (PeerProblem(after) is { } wrong) return new(null, wrong);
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
    const int SolLocal = 0, LocalPeerCred = 0x001, LocalPeerPid = 0x002, LocalPeerToken = 0x006, XucredVersion = 0;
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

    /// <summary>LOCAL_PEERTOKEN: the peer's audit token (uid, pid, pid version) recorded by the kernel; null on any error.</summary>
    internal static AuditToken? Token(Socket socket)
    {
        var raw = new byte[AuditToken.Size];
        uint length = (uint)raw.Length;
        if (GetSockOptBytes((int)socket.Handle, SolLocal, LocalPeerToken, raw, ref length) != 0 || length != AuditToken.Size) return null;
        var token = AuditToken.FromBytes(raw);
        return token.Pid > 0 ? token : null;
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
/// A macOS audit_token_t (8 x uint32): val[1] euid, val[5] pid, val[7] pid version. The pid version changes when the pid
/// is reused by another process, so the token names one process generation.
/// </summary>
internal readonly record struct AuditToken(uint Auid, uint Euid, uint Egid, uint Ruid, uint Rgid, int Pid, uint Asid, int PidVersion)
{
    internal const int Size = 32;

    internal static AuditToken FromBytes(byte[] raw)
    {
        uint U(int i) => BitConverter.ToUInt32(raw, i * 4);
        return new(U(0), U(1), U(2), U(3), U(4), (int)U(5), U(6), (int)U(7));
    }

    internal uint[] ToValues() => [Auid, Euid, Egid, Ruid, Rgid, (uint)Pid, Asid, (uint)PidVersion];
}

/// <summary>lstat(2) facts: file type, permission bits and owner, without following a final symlink.</summary>
internal readonly record struct FileStatus(uint Type, uint Mode, uint Uid)
{
    internal const uint TypeMask = 0xF000, Directory = 0x4000, Link = 0xA000, Socket = 0xC000;

    // struct stat with 64-bit inodes (arm64 `lstat`, x86_64 `lstat$INODE64`): st_dev int32 @0, st_mode uint16 @4,
    // st_nlink uint16 @6, st_ino uint64 @8, st_uid uint32 @16; sizeof 144.
    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "lstat", SetLastError = true)]
    static extern int LStatArm(string path, byte[] buffer);

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "lstat$INODE64", SetLastError = true)]
    static extern int LStatX64(string path, byte[] buffer);

    /// <summary>The status of <paramref name="path"/> itself; null when it does not exist or cannot be read.</summary>
    internal static FileStatus? Of(string path)
    {
        if (!OperatingSystem.IsMacOS()) return null;
        var buffer = new byte[256];
        int result = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? LStatX64(path, buffer) : LStatArm(path, buffer);
        if (result != 0) return null;
        uint mode = BitConverter.ToUInt16(buffer, 4);
        return new(mode & TypeMask, mode & 0xFFF, BitConverter.ToUInt32(buffer, 16));
    }
}

/// <summary>
/// Identifies the GP200 app host behind a pid. The app is accepted only when it runs as its own native apphost:
/// the executable (proc_pidpath, the kernel's resolved path) is named "GP200 Studio", sits next to "GP200 Studio.dll", and lives
/// in one of the known app locations: the build output of this repository's Studio project (`&lt;repo&gt;/Studio/bin/…`, where
/// &lt;repo&gt; is found by walking up from the gateway's own directory to the folder holding `Studio/Gp200.Studio.csproj`) or
/// an installed bundle `/Applications/GP200 Studio.app/Contents/MacOS/` or `~/Applications/GP200 Studio.app/Contents/MacOS/`.
/// The app started as `dotnet "GP200 Studio.dll"` is not accepted (its executable is the shared dotnet host): the dialog asks.
/// </summary>
internal static class AppHostIdentity
{
    internal const string HostName = "GP200 Studio";
    const string ProjectFile = "Gp200.Studio.csproj";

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
            "/Applications/GP200 Studio.app/Contents/MacOS/",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", "GP200 Studio.app", "Contents", "MacOS") + "/",
        };
        for (var folder = new DirectoryInfo(start ?? AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "Studio", ProjectFile)))
            {
                roots.Add(Path.Combine(folder.FullName, "Studio", "bin") + "/");
                break;
            }
        return roots;
    }

    [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "proc_pidpath_audittoken", SetLastError = true)]
    static extern int ProcPidPathAuditToken(uint[] token, byte[] buffer, uint size);

    /// <summary>
    /// The executable of the process generation named by <paramref name="token"/>; null when it cannot be read or the pid
    /// now belongs to another process (the kernel checks the pid version).
    /// </summary>
    internal static string? PathOf(AuditToken token)
    {
        var buffer = new byte[4096];
        int length = ProcPidPathAuditToken(token.ToValues(), buffer, (uint)buffer.Length);
        return length > 0 ? Encoding.UTF8.GetString(buffer, 0, length) : null;
    }

    /// <summary>Null when <paramref name="peer"/> is the live GP200 app host; otherwise why not.</summary>
    internal static string? Problem(AuditToken peer) => Problem(peer.Pid == Environment.ProcessId ? null : PathOf(peer), AllowedRoots());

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
