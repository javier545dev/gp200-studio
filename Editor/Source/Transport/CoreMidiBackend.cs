using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Gp200.Replica;

/// <summary>CoreMIDI transport used by <see cref="ReadOnlyMidi"/> on macOS.</summary>
internal static class CoreMidiBackend
{
    const string CoreMidi = "/System/Library/Frameworks/CoreMIDI.framework/CoreMIDI";
    const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const uint Utf8 = 0x08000100;
    // CoreMIDI declares MIDIPacketList/MIDIPacket under #pragma pack(4): the first packet follows the u32 count at offset 4.
    // (Offset 8 read the timestamp as the length and crashed on the first real reply from a GP-200.)
    const int PacketListHeaderSize = 4;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void MidiReadProc(IntPtr packetList, IntPtr readProcRefCon, IntPtr sourceConnRefCon);

    internal sealed record ExchangeResult(byte[][] Frames, IReadOnlyList<string> CleanupErrors, string? Error);

    [DllImport(CoreMidi)] static extern uint MIDIGetNumberOfSources();
    [DllImport(CoreMidi)] static extern uint MIDIGetNumberOfDestinations();
    [DllImport(CoreMidi)] static extern uint MIDIGetSource(uint index);
    [DllImport(CoreMidi)] static extern uint MIDIGetDestination(uint index);
    [DllImport(CoreMidi)] static extern int MIDIObjectGetStringProperty(uint midiObject, IntPtr propertyId, out IntPtr str);
    [DllImport(CoreMidi)] static extern int MIDIClientCreate(IntPtr name, IntPtr notifyProc, IntPtr notifyRefCon, out uint client);
    [DllImport(CoreMidi)] static extern int MIDIClientDispose(uint client);
    [DllImport(CoreMidi)] static extern int MIDIInputPortCreate(uint client, IntPtr name, MidiReadProc readProc, IntPtr refCon, out uint port);
    [DllImport(CoreMidi)] static extern int MIDIOutputPortCreate(uint client, IntPtr name, out uint port);
    [DllImport(CoreMidi)] static extern int MIDIPortConnectSource(uint port, uint source, IntPtr connRefCon);
    [DllImport(CoreMidi)] static extern int MIDIPortDispose(uint port);
    [DllImport(CoreMidi)] static extern int MIDISend(uint port, uint destination, IntPtr packetList);

    [DllImport(CoreFoundation)] static extern IntPtr CFStringCreateWithCString(IntPtr allocator, string value, uint encoding);
    [DllImport(CoreFoundation)] static extern nint CFStringGetLength(IntPtr handle);
    [DllImport(CoreFoundation)] static extern nint CFStringGetMaximumSizeForEncoding(nint length, uint encoding);
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CFStringGetCString(IntPtr handle, IntPtr buffer, nint bufferSize, uint encoding);
    [DllImport(CoreFoundation)] static extern void CFRelease(IntPtr handle);
    [DllImport(CoreFoundation)] static extern IntPtr CFRunLoopGetCurrent();
    [DllImport(CoreFoundation)] static extern void CFRunLoopRun();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void MidiNotifyProc(IntPtr message, IntPtr refCon);

    internal static IReadOnlyList<(uint Id,string Name)> InputPorts() => Ports(MIDIGetNumberOfSources, MIDIGetSource, "Enumerar entrada");
    internal static IReadOnlyList<(uint Id,string Name)> OutputPorts() => Ports(MIDIGetNumberOfDestinations, MIDIGetDestination, "Enumerar salida");

    static readonly object ClientGate = new();
    static uint sharedClient;
    static readonly MidiNotifyProc NotifyProc = OnSetupNotification; // kept alive: CoreMIDI holds the pointer forever
    static int setupChanges;

    /// <summary>The thread that created <see cref="SharedClient"/> and runs its CFRunLoop forever.</summary>
    internal static Thread? ClientThread { get; private set; }

    /// <summary>CoreMIDI setup notifications received by the shared client (devices plugged or unplugged).</summary>
    internal static int SetupChanges => Volatile.Read(ref setupChanges);

    static void OnSetupNotification(IntPtr message, IntPtr refCon) => Interlocked.Increment(ref setupChanges);

    /// <summary>
    /// The process's single CoreMIDI client, created on first use and never disposed. macOS stops MIDIServer when no
    /// client is open; opening and closing a client per query left the app talking to a stopped server (errors -2/-304
    /// a few seconds after connecting, and a lost first reply while the server respawned).
    /// The client is created on a dedicated thread that runs its CFRunLoop forever: CoreMIDI refreshes this process's
    /// endpoint cache through notifications delivered on the creating thread's run loop, so a client made on a thread
    /// without one never saw a GP-200 plugged in after the app started.
    /// </summary>
    internal static uint SharedClient()
    {
        lock (ClientGate)
        {
            if (sharedClient != 0) return sharedClient;
            uint created = 0;
            Exception? failure = null;
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                try
                {
                    CFRunLoopGetCurrent(); // ensures this thread's run loop exists before the client registers on it
                    IntPtr clientName = CreateString("GP-200 Custom Editor");
                    try { Check(MIDIClientCreate(clientName, Marshal.GetFunctionPointerForDelegate(NotifyProc), IntPtr.Zero, out created), "Open CoreMIDI client"); }
                    finally { CFRelease(clientName); }
                }
                catch (Exception ex) { failure = ex; }
                finally { ready.Set(); }
                // CFRunLoopRun returns only if the loop runs out of sources; keep the thread serving without spinning.
                if (failure is null) while (true) { CFRunLoopRun(); Thread.Sleep(100); }
            }) { IsBackground = true, Name = "CoreMIDI client run loop" };
            thread.Start();
            ready.Wait();
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            ClientThread = thread;
            sharedClient = created;
            return sharedClient;
        }
    }

    static IReadOnlyList<(uint Id,string Name)> Ports(Func<uint> count, Func<uint,uint> endpoint, string operation)
    {
        SharedClient(); // keeps MIDIServer running and this process registered before reading endpoints
        IntPtr displayName = CreateString("displayName");
        try
        {
            var ports = new List<(uint Id,string Name)>();
            for (uint index = 0; index < count(); index++)
            {
                uint value = endpoint(index);
                if (value == 0) throw new IOException($"{operation}: CoreMIDI returned an invalid endpoint.");
                Check(MIDIObjectGetStringProperty(value, displayName, out IntPtr name), operation);
                try { ports.Add((index, ToString(name))); }
                finally { if (name != IntPtr.Zero) CFRelease(name); }
            }
            return ports;
        }
        finally { CFRelease(displayName); }
    }

    internal static ExchangeResult Exchange(uint inputId, uint outputId, IReadOnlyList<byte[]> frames, Func<IReadOnlyList<byte[]>,bool> complete, bool edit, int timeoutMs, bool integrationPacing)
    {
        var received = new ConcurrentQueue<byte[]>();
        var errors = new ConcurrentQueue<string>();
        var reassembler = new SysExReassembler();
        MidiReadProc callback = (packetList, _, _) =>
        {
            try
            {
                foreach (byte[] bytes in ReadPackets(packetList))
                    lock (reassembler)
                        foreach (byte[] message in reassembler.Push(bytes)) received.Enqueue(message);
            }
            catch (Exception error) { errors.Enqueue(error.Message); }
        };
        var cleanup = new List<string>();
        uint client = 0, inputPort = 0, outputPort = 0;
        try
        {
            uint source = MIDIGetSource(inputId), destination = MIDIGetDestination(outputId);
            if (source == 0 || destination == 0) throw new IOException("The configured CoreMIDI port is unavailable.");
            client = SharedClient();
            IntPtr inputName = CreateString("GP-200 input");
            try { Check(MIDIInputPortCreate(client, inputName, callback, IntPtr.Zero, out inputPort), "Open CoreMIDI input"); }
            finally { CFRelease(inputName); }
            Check(MIDIPortConnectSource(inputPort, source, IntPtr.Zero), "Connect CoreMIDI input");
            IntPtr outputName = CreateString("GP-200 output");
            try { Check(MIDIOutputPortCreate(client, outputName, out outputPort), "Open CoreMIDI output"); }
            finally { CFRelease(outputName); }
            foreach (byte[] frame in frames)
            {
                Send(outputPort, destination, frame);
                if (frames.Count > 1) Thread.Sleep(5);
            }
            if (!integrationPacing && frames.Count > 1) Thread.Sleep(1000);
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (deadline.ElapsedMilliseconds < timeoutMs)
            {
                Thread.Sleep(5);
                if (edit) { Thread.Sleep(5); break; }
                if (complete(received.ToArray())) break;
            }
        }
        finally
        {
            if (outputPort != 0) Note("close CoreMIDI output", MIDIPortDispose(outputPort), cleanup);
            if (inputPort != 0) Note("close CoreMIDI input", MIDIPortDispose(inputPort), cleanup);
            GC.KeepAlive(callback);
        }
        return new(received.ToArray(), cleanup, errors.TryPeek(out string? error) ? error : null);
    }

    // One-shot channel message (for example Scene CC80) without opening an input port.
    internal static void SendMessage(uint outputId, byte[] message)
    {
        var cleanup = new List<string>();
        uint client = 0, outputPort = 0;
        try
        {
            uint destination = MIDIGetDestination(outputId);
            if (destination == 0) throw new IOException("The configured CoreMIDI port is unavailable.");
            client = SharedClient();
            IntPtr outputName = CreateString("GP-200 output");
            try { Check(MIDIOutputPortCreate(client, outputName, out outputPort), "Open CoreMIDI output"); }
            finally { CFRelease(outputName); }
            Send(outputPort, destination, message);
        }
        finally
        {
            if (outputPort != 0) Note("close CoreMIDI output", MIDIPortDispose(outputPort), cleanup);
        }
    }

    /// <summary>The data of every packet of a CoreMIDI MIDIPacketList (pack(4): count at 0, first packet at 4; each packet is
    /// timestamp u64, length u16, data, and the next one starts at the following 4-byte boundary).</summary>
    internal static List<byte[]> ReadPackets(IntPtr packetList)
    {
        var result = new List<byte[]>();
        uint packetCount = unchecked((uint)Marshal.ReadInt32(packetList));
        IntPtr packet = IntPtr.Add(packetList, PacketListHeaderSize);
        for (uint packetIndex = 0; packetIndex < packetCount; packetIndex++)
        {
            ushort length = unchecked((ushort)Marshal.ReadInt16(packet, sizeof(ulong)));
            var bytes = new byte[length];
            Marshal.Copy(IntPtr.Add(packet, sizeof(ulong) + sizeof(ushort)), bytes, 0, bytes.Length);
            result.Add(bytes);
            long end = packet.ToInt64() + sizeof(ulong) + sizeof(ushort) + length;
            packet = new IntPtr((end + 3) & ~3L);
        }
        return result;
    }

    /// <summary>Allocates a one-packet MIDIPacketList for <paramref name="frame"/> (free it with Marshal.FreeHGlobal).</summary>
    internal static IntPtr BuildPacketList(byte[] frame)
    {
        int length = checked(PacketListHeaderSize + sizeof(ulong) + sizeof(ushort) + frame.Length);
        IntPtr packetList = Marshal.AllocHGlobal(length);
        Marshal.WriteInt32(packetList, 1);
        Marshal.WriteInt64(packetList, PacketListHeaderSize, 0);
        Marshal.WriteInt16(packetList, PacketListHeaderSize + sizeof(ulong), checked((short)frame.Length));
        Marshal.Copy(frame, 0, IntPtr.Add(packetList, PacketListHeaderSize + sizeof(ulong) + sizeof(ushort)), frame.Length);
        return packetList;
    }

    static void Send(uint port, uint destination, byte[] frame)
    {
        IntPtr packetList = BuildPacketList(frame);
        try { Check(MIDISend(port, destination, packetList), "Send CoreMIDI SysEx"); }
        finally { Marshal.FreeHGlobal(packetList); }
    }

    static IntPtr CreateString(string value)
    {
        IntPtr result = CFStringCreateWithCString(IntPtr.Zero, value, Utf8);
        if (result == IntPtr.Zero) throw new IOException("CoreFoundation could not allocate a string.");
        return result;
    }

    static string ToString(IntPtr value)
    {
        if (value == IntPtr.Zero) return string.Empty;
        nint maximum = CFStringGetMaximumSizeForEncoding(CFStringGetLength(value), Utf8);
        if (maximum <= 0) return string.Empty;
        IntPtr buffer = Marshal.AllocHGlobal(checked((int)maximum + 1));
        try
        {
            if (!CFStringGetCString(value, buffer, maximum + 1, Utf8)) throw new IOException("CoreFoundation could not decode a MIDI port name.");
            return Marshal.PtrToStringUTF8(buffer) ?? string.Empty;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    static void Check(int status, string operation)
    {
        if (status != 0) throw new IOException($"{operation}: CoreMIDI error {status}.");
    }

    static void Note(string operation, int status, List<string> cleanup)
    {
        if (status != 0) cleanup.Add($"{operation}: {status}");
    }
}
