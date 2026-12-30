using System.Runtime.CompilerServices;

namespace Gp200.Replica.Gateway;

/// <summary>No test ever writes the user's real connection log or pedal lock, and none opens MIDI.</summary>
static class TestIsolation
{
    internal static readonly string Root = Path.Combine(Path.GetTempPath(), $"gp200-gateway-tests-{Environment.ProcessId}");

    [ModuleInitializer]
    internal static void Redirect()
    {
        ConnectionLog.Path = Path.Combine(Root, "conexion.log");
        PedalLock.DefaultPath = Path.Combine(Root, "pedal.lock");
        UiText.Language = Program.Language; // the gateway speaks Spanish, like its own messages
    }
}

/// <summary>A preset file: the bundled cleared preset, renamed (valid on the Stock and Custom catalogs).</summary>
static class Presets
{
    internal static byte[] Named(string name)
    {
        var document = new PresetDocument(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "clear-default-gp200-1.8.2.prst")));
        document.SetGeneral(name, document.Volume, document.Tempo);
        return document.ToBytes();
    }

    /// <summary>Recomputes the trailing big-endian byte sum after a raw edit.</summary>
    internal static byte[] Resum(byte[] bytes)
    {
        uint sum = 0;
        foreach (byte b in bytes.AsSpan(0, bytes.Length - 4)) sum = unchecked(sum + b);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(bytes.Length - 4), sum);
        return bytes;
    }

    /// <summary>The preset with the effect of <paramref name="module"/> set to a code no catalog knows.</summary>
    internal static byte[] WithUnknownModel(string name, int module)
    {
        byte[] bytes = Named(name);
        var document = new PresetDocument(bytes);
        var record = document.Records.Single(r => r.Type == 20 && r.Length >= 72 && bytes[r.Offset + 4] == module);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(record.Offset + 8), 0x7EADBEEF);
        return Resum(bytes);
    }

    internal static Catalog Stock() => Catalog.Configured(new AppPreferences { DeviceProfile = "Stock" });
    internal static Catalog Mx42() => Catalog.Configured(new AppPreferences { DeviceProfile = "MX42" });
}

sealed class FakeBank : IPedalBank
{
    public byte[][] Slots { get; } = Enumerable.Range(0, 256).Select(i => Presets.Named(i < 3 ? $"Preset {i}" : "EMPTY")).ToArray();
    public List<string> Calls { get; } = [];
    public Exception? FailWrite { get; set; }
    /// <summary>Thrown by every read after a write (the USB link dropped after the write).</summary>
    public Exception? FailReadback { get; set; }
    /// <summary>What a read returns after a write, when the pedal stored something else.</summary>
    public byte[]? ReadbackOverride { get; set; }

    public Task<IReadOnlyList<PedalSlot>> ReadAllAsync()
    {
        Calls.Add("read-all");
        return Task.FromResult<IReadOnlyList<PedalSlot>>(Slots.Select((b, i) => new PedalSlot(i, new PresetDocument(b).Name, i >= 3)).ToList());
    }
    public Task<byte[]> ReadAsync(int slot)
    {
        Calls.Add($"read {slot}");
        if (FailReadback is { } failure && Wrote) throw failure;
        return Task.FromResult(ReadbackOverride is { } other && Calls.Any(c => c.StartsWith("write", StringComparison.Ordinal)) ? other : (byte[])Slots[slot].Clone());
    }
    public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(slot >= 3);
    public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(new PedalSlot(slot, new PresetDocument(Slots[slot]).Name, slot >= 3));
    /// <summary>Runs when a write starts (before it reaches the slots).</summary>
    public Action? OnWrite { get; set; }
    public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets)
    {
        Calls.Add($"write {first}");
        OnWrite?.Invoke();
        if (FailWrite is { } error) throw error;
        for (int i = 0; i < presets.Count; i++)
        {
            Slots[first + i] = (byte[])presets[i].Clone();
            Stored?.Invoke(first + i);
        }
        return Task.CompletedTask;
    }
    public Task RenameAsync(int slot, string name) => throw new InvalidOperationException("not used by the gateway");
    public Task CopyAsync(int source, int destination, bool move) => throw new InvalidOperationException("not used by the gateway");
    public Task SwapAsync(int first, int second) => throw new InvalidOperationException("not used by the gateway");
    public Task ClearAsync(int slot) => throw new InvalidOperationException("not used by the gateway");
    public Task CopyBankAsync(int source, int destination, bool move) => throw new InvalidOperationException("not used by the gateway");
    public bool Wrote => Calls.Any(c => c.StartsWith("write", StringComparison.Ordinal));
    /// <summary>Runs after a slot was stored (the upstream plain write clears its Scene bank).</summary>
    public Action<int>? Stored { get; set; }
}

/// <summary>
/// Scene banks in memory. A plain bank write clears the slot's bank (as upstream WritePlain does); an import stores the
/// bank and its BASE preset. Files are opaque ids, so Parse returns the bank a file was made for.
/// </summary>
sealed class FakeScenes(FakeLink link) : IPedalScenes
{
    public Dictionary<int, SceneBank> Banks { get; } = [];
    public List<string> Calls { get; } = [];
    public Exception? FailWrite { get; set; }
    /// <summary>Thrown by every bank read (the export transaction failed, possibly away from the active preset).</summary>
    public Exception? FailRead { get; set; }
    /// <summary>What the pedal persists instead of the bank it was sent (a readback that differs).</summary>
    public Func<SceneBankView, SceneBankView>? StoreDifferent { get; set; }
    /// <summary>Registers a bank for <paramref name="slot"/> with this view (the human edited the Scenes on the pedal).</summary>
    public SceneBank Replace(int slot, SceneBankView view) => Banks[slot] = Register(link.Bank.Slots[slot], view);
    /// <summary>Runs on every bank read with the read count.</summary>
    public Action<int>? OnRead { get; set; }
    readonly Dictionary<string, SceneBank> files = [];
    int reads;

    internal static SceneBlockState[] State(byte[] preset)
    {
        var document = new PresetDocument(preset);
        return [.. Enumerable.Range(0, 11).Select(m => document.GetEffect(m)).Select(e => new SceneBlockState(e.Enabled, (float[])e.Parameters.Clone()))];
    }

    SceneBank Register(byte[] stored, SceneBankView view)
    {
        var bank = new SceneBank(System.Text.Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N")), (byte[])stored.Clone(), view);
        files[System.Text.Encoding.UTF8.GetString(bank.File)] = bank;
        return bank;
    }

    /// <summary>A bank with <paramref name="count"/> Scenes owning <paramref name="owned"/> words, each Scene a copy of the preset.</summary>
    public SceneBank Bank(int slot, int count, ushort[] owned)
    {
        byte[] stored = link.Bank.Slots[slot];
        var bank = Register(stored, new SceneBankView(count > 0, true, 255, owned, State(stored), [.. Enumerable.Range(0, count).Select(_ => State(stored))]));
        Banks[slot] = bank;
        return bank;
    }

    public Task<SceneBank> ReadAsync(int slot)
    {
        Calls.Add($"read {slot}");
        OnRead?.Invoke(++reads);
        if (FailRead is { } failure) throw failure;
        return Task.FromResult(Banks.TryGetValue(slot, out var bank) ? bank : Register(link.Bank.Slots[slot], new SceneBankView(false, false, 255, new ushort[11], null, [])));
    }

    public SceneBank Parse(byte[] file) => files[System.Text.Encoding.UTF8.GetString(file)];

    public SceneBank Rebase(SceneBank bank, byte[] stored)
    {
        Calls.Add("rebase");
        return Register(stored, bank.View with { Active = 255, Base = State(stored) });
    }

    public SceneBank WithScene(SceneBank bank, int scene, IReadOnlyList<(int Module, int Slot, float Value)> values, IReadOnlyList<(int Module, bool Enabled)> switches)
    {
        var scenes = bank.View.Scenes.Select(s => s.Select(b => new SceneBlockState(b.Enabled, (float[])b.Values.Clone())).ToArray()).ToArray();
        foreach (var (module, slot, value) in values) scenes[scene][module].Values[slot] = value;
        foreach (var (module, enabled) in switches) scenes[scene][module] = scenes[scene][module] with { Enabled = enabled };
        return Register(bank.Stored, bank.View with { Scenes = scenes });
    }

    public bool Same(SceneBank a, SceneBank b) => a.File.AsSpan().SequenceEqual(b.File);

    public Task WriteAsync(int slot, SceneBank bank)
    {
        Calls.Add($"write {slot}");
        if (FailWrite is { } error) throw error;
        Banks[slot] = StoreDifferent is { } change ? Register(bank.Stored, change(bank.View)) : bank;
        link.Bank.Slots[slot] = (byte[])bank.Stored.Clone();
        return Task.CompletedTask;
    }
}

/// <summary>The active preset in the pedal's memory; live edits change it, nothing is stored.</summary>
sealed class FakeLive(FakeLink link) : IPedalLive
{
    byte[]? active;
    public List<byte[]> Applied { get; } = [];
    public Exception? Fail { get; set; }
    /// <summary>What the pedal plays after an apply, when it differs from what was sent (a partial apply).</summary>
    public Func<byte[], byte[]>? Readback { get; set; }
    public byte[] Current => (byte[])(active ??= (byte[])link.Bank.Slots[link.ActiveSlot].Clone()).Clone();
    /// <summary>The pedal loaded another preset: its memory holds the stored one again.</summary>
    public void Reset() => active = null;
    public Task<byte[]> ApplyAsync(byte[] candidate)
    {
        if (Fail is { } error) throw error;
        Applied.Add((byte[])candidate.Clone());
        active = Readback is { } partial ? partial((byte[])candidate.Clone()) : (byte[])candidate.Clone();
        return Task.FromResult((byte[])active.Clone());
    }
}

sealed class FakeSession(FakeLink link) : IPedalSession
{
    public DetectedFirmware Detected => link.Detected;
    public Catalog Catalog => link.Catalog;
    public int ActiveSlot => link.ActiveSlot;
    public string ActiveName => new PresetDocument(link.Bank.Slots[link.ActiveSlot]).Name;
    public IPedalBank Bank => link.Bank;
    public IPedalScenes? Scenes => link.Scenes;
    public IPedalLive Live => link.Live;
    public Task<DeviceBackupParts> ReadPartsAsync() => Task.FromResult(link.Parts);
    public ValueTask DisposeAsync() { link.Closed++; return ValueTask.CompletedTask; }
}

sealed class FakeLink : IPedalLink
{
    public bool Available { get; set; } = true;
    public FakeBank Bank { get; } = new();
    public FakeScenes? Scenes { get; set; }
    public FakeLive Live { get; }
    public int ActiveSlot { get; set; } = 1;

    public FakeLink()
    {
        Scenes = new FakeScenes(this);
        Live = new FakeLive(this);
        Bank.Stored = slot => Scenes?.Banks.Remove(slot);
    }
    public DetectedFirmware Detected { get; set; } =
        DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.PresetAdmission, 1024, true, true, 7, [1, 2, 3, 4]);
    public Catalog Catalog { get; set; } = Presets.Mx42();
    public DeviceBackupParts Parts { get; set; } = new([1, 2, 3, 4], [new WireRecord(0x1007, [0, 2])], null, [], null, [], null);
    public int Opened { get; private set; }
    public int Closed { get; set; }
    /// <summary>The lock owner seen while the session was open (S5: held during pedal work).</summary>
    public string? LockDuringSession { get; private set; }
    public PedalLock? Lock { get; set; }

    public bool DeviceAvailable() => Available;
    /// <summary>Runs on every open with the open count (1 = first session).</summary>
    public Action<int>? OnOpen { get; set; }
    public Task<IPedalSession> OpenAsync()
    {
        Opened++;
        OnOpen?.Invoke(Opened);
        if (Lock is { IsHeld: true } held) LockDuringSession = File.ReadAllText(held.OwnerPath);
        return Task.FromResult<IPedalSession>(new FakeSession(this));
    }
}

sealed class FakeApprover(bool answer) : IApprover
{
    public List<ApprovalRequest> Requests { get; } = [];
    public bool Answer { get; set; } = answer;
    /// <summary>Runs while the dialog is "open" (the human looking at it).</summary>
    public Func<CancellationToken, Task>? During { get; set; }
    public async Task<bool> ApproveAsync(ApprovalRequest request, CancellationToken cancel = default)
    {
        Requests.Add(request);
        if (During is { } during) await during(cancel);
        return Answer;
    }
}

/// <summary>A gateway over fakes in its own temp folders.</summary>
sealed class Harness : IDisposable
{
    public string Folder { get; } = Path.Combine(TestIsolation.Root, Guid.NewGuid().ToString("N"));
    public FakeLink Link { get; } = new();
    public FakeApprover Approver { get; } = new(true);
    public PedalLock Lock { get; }
    public GatewayPaths Paths { get; }
    public GatewayTools Tools { get; }
    public DateTime Now { get; set; } = new(2026, 12, 29, 10, 30, 0);

    public Harness(IApprover? approver = null)
    {
        Directory.CreateDirectory(Folder);
        Lock = new PedalLock(Path.Combine(Folder, "pedal.lock"));
        Link.Lock = Lock;
        Paths = new GatewayPaths(Path.Combine(Folder, "Respaldos"), Folder);
        Tools = new GatewayTools(Link, Lock, approver ?? Approver, Paths, () => Now += TimeSpan.FromSeconds(1));
    }

    public string File(string name, byte[] bytes)
    {
        string path = Path.Combine(Folder, name);
        System.IO.File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>Another program (the app) holding the pedal; released on dispose.</summary>
    public PedalLock? App { get; private set; }

    /// <summary>Another live process (the app) holds the pedal.</summary>
    public void AppHoldsThePedal()
    {
        App = new PedalLock(Lock.Path) { Pid = 99999 };
        Assert.True(App.TryAcquire(PedalLock.App, out _));
    }

    public async Task WaitUntil(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    public Task<ToolResult> Call(string tool, object? args = null) =>
        Tools.CallAsync(tool, System.Text.Json.JsonSerializer.SerializeToElement(args ?? new { }));

    public void Dispose()
    {
        App?.Dispose();
        Lock.Dispose();
        if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
    }
}
