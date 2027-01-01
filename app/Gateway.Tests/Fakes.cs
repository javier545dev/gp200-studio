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
    internal static byte[] WithUnknownModel(string name, int module) => WithModel(name, module, 0x7EADBEEF);

    /// <summary>The preset with the effect of <paramref name="module"/> set to <paramref name="code"/> (raw edit, checksum fixed).</summary>
    internal static byte[] WithModel(string name, int module, uint code)
    {
        byte[] bytes = Named(name);
        var document = new PresetDocument(bytes);
        var record = document.Records.Single(r => r.Type == 20 && r.Length >= 72 && bytes[r.Offset + 4] == module);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(record.Offset + 8), code);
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
    public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(new PresetDocument(Slots[slot]).Name == "EMPTY");
    public Task<PedalSlot> ReadSlotAsync(int slot) => Task.FromResult(new PedalSlot(slot, new PresetDocument(Slots[slot]).Name, slot >= 3));
    /// <summary>Runs when a write starts (before it reaches the slots).</summary>
    public Action? OnWrite { get; set; }
    /// <summary>Thrown by the plain write of one slot only, before the pedal stored anything (load_setlist phase 1 failing half way).</summary>
    public Func<int, Exception?>? FailWriteAt { get; set; }
    /// <summary>Like <see cref="FailWriteAt"/> but the pedal stored the preset before the link dropped.</summary>
    public Func<int, Exception?>? FailAfterWriteAt { get; set; }
    public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets)
    {
        Calls.Add($"write {first}");
        OnWrite?.Invoke();
        if (FailWrite is { } error) throw error;
        for (int i = 0; i < presets.Count; i++)
        {
            if (FailWriteAt?.Invoke(first + i) is { } slotError) throw slotError;
            Slots[first + i] = (byte[])presets[i].Clone();
            Stored?.Invoke(first + i);
            if (FailAfterWriteAt?.Invoke(first + i) is { } lateError) throw lateError;
        }
        return Task.CompletedTask;
    }
    /// <summary>Bank operations (S13) as the MX42 transactions do them: Scene banks travel with their presets.</summary>
    public Dictionary<int, SceneBank>? ScenesOf { get; set; }
    public Task RenameAsync(int slot, string name)
    {
        Calls.Add($"rename {slot}");
        OnWrite?.Invoke();
        if (FailWrite is { } error) throw error;
        var document = new PresetDocument(Slots[slot]);
        document.SetGeneral(name.Trim(), document.Volume, document.Tempo);
        Slots[slot] = document.ToBytes();
        return Task.CompletedTask;
    }
    public Task CopyAsync(int source, int destination, bool move)
    {
        Calls.Add($"{(move ? "move" : "copy")} {source} {destination}");
        OnWrite?.Invoke();
        if (FailWrite is { } error) throw error;
        Slots[destination] = (byte[])Slots[source].Clone();
        Moved?.Invoke(source, destination, move);
        if (move) Slots[source] = Presets.Named("EMPTY");
        return Task.CompletedTask;
    }
    public Task SwapAsync(int first, int second)
    {
        Calls.Add($"swap {first} {second}");
        OnWrite?.Invoke();
        if (FailWrite is { } error) throw error;
        (Slots[first], Slots[second]) = (Slots[second], Slots[first]);
        Swapped?.Invoke(first, second);
        return Task.CompletedTask;
    }
    public Action<int, int, bool>? Moved { get; set; }
    public Action<int, int>? Swapped { get; set; }
    public Task ClearAsync(int slot) => throw new InvalidOperationException("not used by the gateway");
    public Task CopyBankAsync(int source, int destination, bool move) => throw new InvalidOperationException("not used by the gateway");
    public bool Wrote => Calls.Any(c => c.StartsWith("write", StringComparison.Ordinal) || c.StartsWith("rename", StringComparison.Ordinal) ||
        c.StartsWith("swap", StringComparison.Ordinal) || c.StartsWith("move", StringComparison.Ordinal));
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
    /// <summary>Runs when a bank import starts (the slot still holds what it held before it).</summary>
    public Action<int>? OnWrite { get; set; }
    /// <summary>Bank imports the firmware refused because their identity keys were not the stored preset's models.</summary>
    public int Rejected { get; private set; }
    /// <summary>Thrown by the bank write of one slot only (roadmap-songs-live T2: a setlist that fails half way).</summary>
    public Func<int, Exception?>? FailWriteAt { get; set; }
    /// <summary>Like <see cref="FailWriteAt"/> but the pedal stored the bank before the link dropped (the slot changed although the write threw).</summary>
    public Func<int, Exception?>? FailAfterWriteAt { get; set; }
    /// <summary>Thrown by every bank read (the export transaction failed, possibly away from the active preset).</summary>
    public Exception? FailRead { get; set; }
    /// <summary>What the pedal persists instead of the bank it was sent (a readback that differs).</summary>
    public Func<SceneBankView, SceneBankView>? StoreDifferent { get; set; }
    /// <summary>
    /// Custom 0.8.5 rule (odd/tasks/firmware-0.8.5.md L11/L12): the Scene names a bank import sets (7/9) are volatile, kept in RAM until the preset is
    /// stored again. A bank read (the transactional export: it loads the slot and returns to the active preset) drops the names no persisting step
    /// followed, exactly as the real pedal did. False = a firmware that keeps whatever an import sent.
    /// </summary>
    public bool VolatileNames { get; set; } = true;
    /// <summary>Thrown by the persisting step (the STORE that follows a name).</summary>
    public Exception? FailPersist { get; set; }
    /// <summary>The names the pedal has in its memory (NOR) for each slot; null = none.</summary>
    readonly Dictionary<int, byte[]?> persistedNames = [];
    /// <summary>The names a bank import left in RAM: not persisted until <see cref="PersistNamesAsync"/>.</summary>
    readonly Dictionary<int, byte[]?> pendingNames = [];
    /// <summary>What the pedal would return for <paramref name="slot"/> after a reload: the persisted names only.</summary>
    public byte[]? PersistedNames(int slot) => persistedNames.GetValueOrDefault(slot);
    /// <summary>The slot holds a new preset (the name state is gone with it).</summary>
    internal void ForgetNames(int slot)
    {
        persistedNames.Remove(slot);
        pendingNames.Remove(slot);
    }
    /// <summary>Registers a bank for <paramref name="slot"/> with this view (the human edited the Scenes on the pedal).</summary>
    public SceneBank Replace(int slot, SceneBankView view)
    {
        persistedNames[slot] = view.NameIds;
        pendingNames.Remove(slot);
        return Banks[slot] = Register(link.Bank.Slots[slot], view, snapshotSlot: slot);
    }
    /// <summary>The words each block's Scenes own, as the pedal reports them for a preset without Scenes.</summary>
    public ushort[] EmptyOwned { get; set; } = new ushort[11];
    /// <summary>Runs on every bank read with the read count.</summary>
    public Action<int>? OnRead { get; set; }
    readonly Dictionary<string, SceneBank> files = [];
    /// <summary>
    /// The identity keys of each bank (upstream SceneLayout.Identity/Keys): the model code of each block of the preset the bank was SEEDED from. The
    /// firmware's import (Mx42PresetBundle.Validate) refuses a bank whose keys are not the models of the preset it stores: "Scene identity/order does
    /// not match the native preset." A bank the pedal reports has the keys of the preset it holds; a first bank seeded from an older bank keeps the OLD keys.
    /// </summary>
    readonly Dictionary<string, uint[]> identities = [];
    /// <summary>
    /// The slot word of each bank's snapshot (upstream SceneLayout.Slot): the slot of the preset the bank was SEEDED from. The firmware's import
    /// (Mx42PresetBundle.Validate) refuses a bank whose snapshot slot is not the stored preset's index: "Scene identity/order does not match the
    /// native preset." A bank the pedal reports for a slot carries that slot; Rebase keeps the source's, like the real one.
    /// </summary>
    readonly Dictionary<string, int> snapshotSlots = [];
    int reads;

    internal static uint[] Models(byte[] preset)
    {
        var document = new PresetDocument(preset);
        return [.. Enumerable.Range(0, 11).Select(m => document.GetEffect(m).Code)];
    }

    static string Id(SceneBank bank) => System.Text.Encoding.UTF8.GetString(bank.File);

    internal uint[] IdentityOf(SceneBank bank) => identities.TryGetValue(Id(bank), out var identity) ? identity : Models(bank.Stored);

    internal static SceneBlockState[] State(byte[] preset)
    {
        var document = new PresetDocument(preset);
        return [.. Enumerable.Range(0, 11).Select(m => document.GetEffect(m)).Select(e => new SceneBlockState(e.Enabled, (float[])e.Parameters.Clone()))];
    }

    /// <summary>The slot the bank's snapshot names (null = a bank not seeded from any slot: never checked).</summary>
    internal int? SnapshotSlotOf(SceneBank bank) => snapshotSlots.TryGetValue(Id(bank), out var slot) ? slot : null;

    SceneBank Register(byte[] stored, SceneBankView view, uint[]? identity = null, int? snapshotSlot = null)
    {
        var bank = new SceneBank(System.Text.Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N")), (byte[])stored.Clone(), view);
        files[Id(bank)] = bank;
        identities[Id(bank)] = identity ?? Models(stored);
        if (snapshotSlot is { } snapshot) snapshotSlots[Id(bank)] = snapshot;
        return bank;
    }

    /// <summary>A bank with <paramref name="count"/> Scenes owning <paramref name="owned"/> words, each Scene a copy of the preset.</summary>
    public SceneBank Bank(int slot, int count, ushort[] owned, byte[]? nameIds = null)
    {
        byte[] stored = link.Bank.Slots[slot];
        var bank = Register(stored, new SceneBankView(count > 0, true, 255, owned, State(stored), [.. Enumerable.Range(0, count).Select(_ => State(stored))], nameIds), snapshotSlot: slot);
        Banks[slot] = bank;
        persistedNames[slot] = nameIds;
        pendingNames.Remove(slot);
        return bank;
    }

    public Task<SceneBank> ReadAsync(int slot)
    {
        Calls.Add($"read {slot}");
        OnRead?.Invoke(++reads);
        if (FailRead is { } failure) throw failure;
        // The export loads the slot from the pedal's memory: names that were only in RAM are gone.
        if (VolatileNames && pendingNames.Remove(slot) && Banks.TryGetValue(slot, out var held) && !SceneBanks.SameNames(held.View.NameIds, persistedNames.GetValueOrDefault(slot)))
            Banks[slot] = Register(held.Stored, held.View with { NameIds = persistedNames.GetValueOrDefault(slot) }, IdentityOf(held), SnapshotSlotOf(held));
        return Task.FromResult(Banks.TryGetValue(slot, out var bank) ? bank : Register(link.Bank.Slots[slot], new SceneBankView(false, true, 255, EmptyOwned, State(link.Bank.Slots[slot]), []), snapshotSlot: slot));
    }

    public SceneBank Parse(byte[] file) => files[System.Text.Encoding.UTF8.GetString(file)];

    public SceneBank Rebase(SceneBank bank, byte[] stored)
    {
        Calls.Add("rebase");
        return Register(stored, bank.View with { Active = 255, Base = State(stored) }, IdentityOf(bank), SnapshotSlotOf(bank));
    }

    public SceneBank WithScene(SceneBank bank, int scene, IReadOnlyList<(int Module, int Slot, float Value)> values, IReadOnlyList<(int Module, bool Enabled)> switches)
    {
        var scenes = bank.View.Scenes.Select(s => s.Select(b => new SceneBlockState(b.Enabled, (float[])b.Values.Clone())).ToArray()).ToArray();
        foreach (var (module, slot, value) in values) scenes[scene][module].Values[slot] = value;
        foreach (var (module, enabled) in switches) scenes[scene][module] = scenes[scene][module] with { Enabled = enabled };
        return Register(bank.Stored, bank.View with { Scenes = scenes }, IdentityOf(bank), SnapshotSlotOf(bank));
    }

    /// <summary>One Scene's name (Custom 0.8.5): the bank with its name IDs changed, everything else as it was.</summary>
    public SceneBank WithName(SceneBank bank, int scene, byte id)
    {
        var ids = (byte[])(bank.View.NameIds ?? new byte[8]).Clone();
        ids[scene] = id;
        Calls.Add($"name {scene}={id}");
        return Register(bank.Stored, bank.View with { NameIds = ids }, IdentityOf(bank), SnapshotSlotOf(bank));
    }

    public bool Same(SceneBank a, SceneBank b) => a.File.AsSpan().SequenceEqual(b.File);

    /// <summary>The scene-memory bytes the first bank of a preset needs (the app's SC10 estimate; the pedal's limit is 380).</summary>
    public int FirstBankBytes { get; set; } = 120;

    public FirstScenes CreateFirst(SceneBank bank, byte[] stored, int count)
    {
        Calls.Add($"create {count}");
        var view = new SceneBankView(true, true, 255, bank.View.Owned, State(stored), [.. Enumerable.Range(0, count).Select(_ => State(stored))]);
        // Upstream Seed + Capture keep the seed bank's identity keys: only the BASE/LIVE words follow `stored`.
        return new(Register(stored, view, IdentityOf(bank), SnapshotSlotOf(bank)), FirstBankBytes, 380);
    }

    /// <summary>The scene-memory bytes a bank with filled Scenes needs (load_song); the pedal's limit is 380.</summary>
    public int FilledBankBytes { get; set; } = 150;

    public FirstScenes CreateFresh(SceneBank bank, byte[] stored, int count)
    {
        Calls.Add($"fresh {count}");
        // Like the pedal: the old Scenes are dropped, but the words each block's Scenes own stay what the pedal reported.
        var view = new SceneBankView(true, true, 255, bank.View.Owned, State(stored), [.. Enumerable.Range(0, count).Select(_ => State(stored))]);
        return new(Register(stored, view, IdentityOf(bank), SnapshotSlotOf(bank)), FirstBankBytes, 380);
    }

    public (int Bytes, int Limit) Size(SceneBank bank)
    {
        Calls.Add("size");
        return (FilledBankBytes, 380);
    }

    public Task WriteAsync(int slot, SceneBank bank)
    {
        Calls.Add($"write {slot}");
        OnWrite?.Invoke(slot);
        if (FailWrite is { } error) throw error;
        if (FailWriteAt?.Invoke(slot) is { } slotError) throw slotError;
        // The firmware's import validates the bundle before it sends anything (Mx42PresetBundle.Validate): the keys must be the stored preset's models.
        // It also refuses a snapshot that names another slot than the stored preset's (upstream: live.Index != s.Slot), e.g. a copy rebased from its source bank.
        if (!IdentityOf(bank).SequenceEqual(Models(bank.Stored)) || SnapshotSlotOf(bank) is { } snapshot && snapshot != slot)
        {
            Rejected++;
            throw new InvalidDataException("Scene identity/order does not match the native preset.");
        }
        Banks[slot] = StoreDifferent is { } change ? Register(bank.Stored, change(bank.View), IdentityOf(bank), SnapshotSlotOf(bank)) : bank;
        link.Bank.Slots[slot] = (byte[])bank.Stored.Clone();
        // The import sets the names in RAM (7/9, volatile); only the persisting step after it makes them permanent.
        if (VolatileNames) pendingNames[slot] = Banks[slot].View.NameIds;
        else persistedNames[slot] = Banks[slot].View.NameIds;
        if (FailAfterWriteAt?.Invoke(slot) is { } lateError) throw lateError;
        return Task.CompletedTask;
    }

    /// <summary>The active preset has unsaved edits: the persisting step (and its pre-check) refuses before anything is sent.</summary>
    public bool ActiveHasUnsavedEdits { get; set; }

    public Task RequireNamesPersistableAsync(int slot)
    {
        Calls.Add($"check-persist {slot}");
        if (ActiveHasUnsavedEdits) throw new SceneNamePersistence.UnsavedEditsException("El preset activo (06-B) tiene cambios sin guardar y se perderían al ir a otra posición. No se guardó el nombre.");
        return Task.CompletedTask;
    }

    /// <summary>Runs after a persisting step succeeded, with its slot (the human edits the active preset between two slots of one operation).</summary>
    public Action<int>? OnPersist { get; set; }

    /// <summary>
    /// The step after an import that stores the preset with the names in RAM: what the import sent becomes what a reload returns. Like the
    /// production step it refuses, before storing anything, when the active preset has unsaved edits (they would be stored or dropped).
    /// </summary>
    public Task PersistNamesAsync(int slot, SceneBank bank)
    {
        Calls.Add($"persist {slot}");
        if (FailPersist is { } error) throw error;
        if (ActiveHasUnsavedEdits) throw new SceneNamePersistence.UnsavedEditsException("El preset activo (06-B) tiene cambios sin guardar y se perderían al ir a otra posición. No se guardó el nombre.");
        if (pendingNames.Remove(slot, out var names)) persistedNames[slot] = names;
        OnPersist?.Invoke(slot);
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
    /// <summary>The live pan of each slot (A, B); a slot never set reads (0, 0), like a Dual Chain preset just loaded.</summary>
    public Dictionary<int, (int A, int B)> Pans { get; } = [];
    /// <summary>The pedal answers "no branch pan" (status 4): the active preset is not a Dual Chain.</summary>
    public bool PanUnavailable { get; set; }
    public Exception? ReadPanFail { get; set; }
    public Exception? SetPanFail { get; set; }
    /// <summary>What the pedal stores for a set (branch, value), when it differs from the value sent: the readback then does not confirm.</summary>
    public Func<int, int, int>? PanReadback { get; set; }
    /// <summary>Every (slot, branch, value) sent, in order.</summary>
    public List<(int Slot, int Branch, int Value)> PanSets { get; } = [];
    public Task<BranchPanState?> ReadBranchPanAsync()
    {
        if (ReadPanFail is { } error) throw error;
        if (PanUnavailable) return Task.FromResult<BranchPanState?>(null);
        var (a, b) = Pans.GetValueOrDefault(link.ActiveSlot);
        return Task.FromResult<BranchPanState?>(new(link.ActiveSlot, a, b));
    }
    public Task<BranchPanState> SetBranchPanAsync(int slot, int branch, int value)
    {
        if (SetPanFail is { } error) throw error;
        PanSets.Add((slot, branch, value));
        int stored = PanReadback?.Invoke(branch, value) ?? value;
        var (a, b) = Pans.GetValueOrDefault(slot);
        Pans[slot] = branch == 0 ? (stored, b) : (a, stored);
        if (stored != value) throw new IOException("Pan A/B could not be confirmed.");
        return Task.FromResult(new BranchPanState(slot, Pans[slot].A, Pans[slot].B));
    }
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
    public IPedalDrums Drums => link.Drums;
    public IPedalResources Resources => link.Resources;
    public IPedalSettings Settings => link.Settings;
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
        Bank.Stored = slot =>
        {
            Scenes?.Banks.Remove(slot);
            Scenes?.ForgetNames(slot);
        };
        // MX42 bank transactions carry each preset's Scene bank with it.
        Bank.Swapped = (a, b) =>
        {
            if (Scenes is null) return;
            bool hasA = Scenes.Banks.Remove(a, out var bankA), hasB = Scenes.Banks.Remove(b, out var bankB);
            if (hasA) Scenes.Banks[b] = bankA!;
            if (hasB) Scenes.Banks[a] = bankB!;
        };
        Bank.Moved = (source, destination, move) =>
        {
            if (Scenes is null) return;
            Scenes.Banks.Remove(destination);
            if (Scenes.Banks.TryGetValue(source, out var bank)) Scenes.Banks[destination] = bank;
            if (move) Scenes.Banks.Remove(source);
        };
        Drums = new FakeDrums(this);
    }
    public FakeDrums Drums { get; }
    public FakeResources Resources { get; } = new();
    public FakeSettings Settings { get; } = new();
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

/// <summary>Drum Live / Drum Bank in memory (S12): the RAM pattern, the stored bank, the drum state in the settings.</summary>
sealed class FakeDrums(FakeLink link) : IPedalDrums
{
    public bool Supported { get; set; } = true;
    public bool BankSupported { get; set; } = true;
    public bool LengthSupported { get; set; } = true;
    public byte[][] Bank { get; set; } = [.. Enumerable.Range(0, DrumPatterns.Count).Select(DrumPatterns.FactoryPattern)];
    public DrumLiveState Active { get; set; } = new(0, 1, false, DrumPatterns.FactoryPattern(0));
    public List<string> Calls { get; } = [];
    public Exception? FailWrite { get; set; }
    public Exception? FailRead { get; set; }
    /// <summary>Runs when a bank upload starts (before the confirmation).</summary>
    public Action? OnWrite { get; set; }
    /// <summary>What the pedal stores instead of what it was sent (a readback that differs).</summary>
    public Func<byte[][], byte[][]>? StoreDifferent { get; set; }
    public bool StoredBank => Calls.Contains("write-bank");

    public Task<DrumLiveState> ConnectAsync()
    {
        Calls.Add("connect");
        if (!Supported) throw new NotSupportedException("Selecciona Custom e instala el firmware Drum Live.");
        return Task.FromResult(Active);
    }
    public bool SupportsBank => BankSupported;
    public void RequireLengthSupport(bool retimed)
    {
        if (retimed && !LengthSupported) throw new NotSupportedException("La duración variable requiere el firmware Drum Length.");
    }
    public Task<byte[][]> ReadBankAsync(int[] lengths)
    {
        Calls.Add("read-bank");
        if (FailRead is { } error) throw error;
        return Task.FromResult<byte[][]>([.. Bank.Select(p => (byte[])p.Clone())]);
    }
    public async Task<(DrumLiveState Pattern, int Bpm)> SelectAsync(int slot)
    {
        Calls.Add($"select {slot}");
        var records = await link.Settings.ApplyAsync(DeviceSettings.SetDrum(0, slot));
        Active = new(slot, Active.Revision + 1, false, (byte[])Bank[slot].Clone());
        return (Active, new DeviceSettings(records).Drum(2));
    }
    public Task<DrumLiveState> WriteAsync(DrumLiveState before, byte[] pattern)
    {
        Calls.Add($"ram {before.Slot}");
        if (before.Revision != Active.Revision) throw new IOException("Ha cambiado el patrón activo.");
        RequireLengthSupport(DrumPatterns.Retimed(pattern));
        Active = Active with { Revision = Active.Revision + 1, Bytes = (byte[])pattern.Clone() };
        return Task.FromResult(Active);
    }
    public Task<bool> PlayAsync(DrumLiveState before, bool on)
    {
        Calls.Add(on ? "play" : "stop");
        Active = Active with { Playing = on };
        return Task.FromResult(on);
    }
    public Task<bool> WriteBankAsync(byte[][] patterns, int[] lengths, Func<int, bool> confirm)
    {
        OnWrite?.Invoke();
        int changed = Enumerable.Range(0, DrumPatterns.Count).Count(i => !patterns[i].AsSpan().SequenceEqual(Bank[i]));
        if (!confirm(changed)) return Task.FromResult(false);
        Calls.Add("write-bank");
        if (FailWrite is { } error) throw error;
        byte[][] stored = [.. patterns.Select(p => (byte[])p.Clone())];
        Bank = StoreDifferent is { } change ? change(stored) : stored;
        return Task.FromResult(true);
    }
}

/// <summary>IR (20 slots) and SnapTone (10 slots) catalogs; uploads change them as the pedal reports.</summary>
sealed class FakeResources : IPedalResources
{
    public List<IrSlot> Ir { get; } = [.. Enumerable.Range(0, 20).Select(i => i < 2 ? new IrSlot(i, 0, 0x1234u + (uint)i, $"Mesa {i + 1}") : new IrSlot(i, 1, 0, ""))];
    public List<SnapToneSlot> SnapTone { get; } = [.. Enumerable.Range(0, 10).Select(i => i == 0 ? new SnapToneSlot(0, 0, "Fender") : new SnapToneSlot(i, 1, ""))];
    public List<string> Calls { get; } = [];
    public List<WireRecord> Sent { get; } = [];
    public Exception? FailSend { get; set; }
    /// <summary>The catalog keeps the old name after an upload (the pedal did not take it).</summary>
    public bool Ignore { get; set; }
    public Action? OnSend { get; set; }

    public Task<IReadOnlyList<IrSlot>> ReadIrAsync()
    {
        Calls.Add("read-ir");
        return Task.FromResult<IReadOnlyList<IrSlot>>([.. Ir]);
    }
    public Task SendIrAsync(WireRecord record)
    {
        Calls.Add($"send-ir {record.Type:x4}");
        OnSend?.Invoke();
        if (FailSend is { } error) throw error;
        Sent.Add(record);
        if (Ignore) return Task.CompletedTask;
        var value = record.Value;
        if (record.Type == 0x100a)
        {
            int slot = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(value);
            string name = System.Text.Encoding.ASCII.GetString(value, 8, 16).TrimEnd('\0', ' ');
            Ir[slot] = new IrSlot(slot, 0, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(value.AsSpan(4)), name);
        }
        else if (record.Type == 0x1008 && System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(value) == 23)
        {
            int slot = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(value.AsSpan(2));
            Ir[slot] = new IrSlot(slot, 1, 0, "");
        }
        return Task.CompletedTask;
    }
    public Task<IReadOnlyList<SnapToneSlot>> ReadSnapToneAsync()
    {
        Calls.Add("read-snaptone");
        return Task.FromResult<IReadOnlyList<SnapToneSlot>>([.. SnapTone]);
    }
    /// <summary>The 32 NAM slots (1-32): NAM 01 and NAM 05 occupied.</summary>
    public List<NamSlotName> Nam { get; } = [.. Enumerable.Range(1, 32).Select(i => i is 1 or 5 ? new NamSlotName(i, true, i == 1 ? "Plexi Crunch" : "Fender Clean") : new NamSlotName(i, false, ""))];
    public Exception? FailNam { get; set; }
    public Task<IReadOnlyList<NamSlotName>> ReadNamAsync()
    {
        Calls.Add("read-nam");
        if (FailNam is { } error) throw error;
        return Task.FromResult<IReadOnlyList<NamSlotName>>([.. Nam]);
    }
    /// <summary>The NAM file the upload read, its bytes at that moment, and what the upload was asked to do (S5).</summary>
    public string? UploadedNamPath { get; private set; }
    public byte[]? UploadedNam { get; private set; }
    public Exception? FailNamUpload { get; set; }
    /// <summary>The catalog keeps the old NAM name after an upload (the pedal did not take it).</summary>
    public bool IgnoreNam { get; set; }
    public Task<string> UploadNamAsync(string nam, int slot, string name)
    {
        Calls.Add($"upload-nam {slot} {name}");
        UploadedNamPath = nam;
        UploadedNam = File.ReadAllBytes(nam);
        OnSend?.Invoke();
        if (FailNamUpload is { } error) throw error;
        if (!IgnoreNam) Nam[slot] = new NamSlotName(slot + 1, true, name);
        return Task.FromResult("/tmp/gp200-fake-nam-recovery");
    }
    /// <summary>The CLO file the upload read, and its bytes at that moment.</summary>
    public string? LoadedPath { get; private set; }
    public byte[]? LoadedClo { get; private set; }
    public Task LoadSnapToneAsync(string clo, string work, int slot, string name)
    {
        Calls.Add($"load-snaptone {slot} {name}");
        LoadedPath = clo;
        LoadedClo = File.ReadAllBytes(clo);
        OnSend?.Invoke();
        if (FailSend is { } error) throw error;
        if (!Ignore) SnapTone[slot] = new SnapToneSlot(slot, 0, name);
        return Task.CompletedTask;
    }
}

/// <summary>The state records DeviceSettings reads (globals, EQ, drum, footswitch templates); a change writes its bytes.</summary>
sealed class FakeSettings : IPedalSettings
{
    public List<WireRecord> Records { get; } = Initial();
    public List<string> Applied { get; } = [];
    public Exception? Fail { get; set; }
    /// <summary>The pedal answers but keeps the old value (the readback does not confirm the change).</summary>
    public bool Ignore { get; set; }
    public Action? OnApply { get; set; }

    // Footswitch colors (firmware-0.8.5 T3). Leds null = a firmware without colors (Custom 0.8.4, the default); otherwise the 8 pair bytes.
    public byte[]? Leds { get; set; }
    public int LedStatus { get; set; }
    public int LedReads { get; private set; }
    public List<byte[]> AppliedLeds { get; } = [];
    /// <summary>The pedal answers the write but keeps the old colors (upstream's readback throws).</summary>
    public bool IgnoreLeds { get; set; }
    public Exception? FailLeds { get; set; }
    /// <summary>Thrown by the color read itself (the extra round trip of read_footswitch): the assignments must survive it.</summary>
    public Exception? FailLedRead { get; set; }
    public Action? OnApplyLeds { get; set; }
    /// <summary>Thrown by every read of the state records (roadmap-songs-live S8a: the drum state cannot be read).</summary>
    public Exception? FailRead { get; set; }

    static List<WireRecord> Initial()
    {
        var drum = new byte[6];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(drum.AsSpan(2), 120);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(drum.AsSpan(4), 50);
        var eq = new byte[124];
        System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(eq.AsSpan(8 * 4), 100);
        var records = new List<WireRecord> { new(0x1000, new byte[2]), new(0x1002, drum), new(0x1004, eq), new(0x1007, new byte[72]) };
        for (int template = 0; template < 3; template++)
        {
            var fs = new byte[40];
            fs[20] = 1; // FS1 TAP = CTRL 1
            records.Add(new(0x100e, fs));
        }
        return records;
    }

    public Task<PedalFootswitchColors?> ReadColorsAsync()
    {
        LedReads++;
        if (FailLedRead is { } error) throw error;
        return Task.FromResult(Leds is null ? null : new PedalFootswitchColors((byte[])Leds.Clone(), LedStatus));
    }

    public Task<PedalFootswitchColors> ApplyColorsAsync(PedalFootswitchColors before, byte[] pairs)
    {
        OnApplyLeds?.Invoke();
        if (FailLeds is { } error) throw error;
        if (Leds is null || !Leds.SequenceEqual(before.Pairs)) throw new IOException("Los colores LED cambiaron o están en uso. Vuelve a leer la pedalera.");
        if (!Leds.SequenceEqual(pairs))
        {
            AppliedLeds.Add((byte[])pairs.Clone());
            if (!IgnoreLeds) Leds = (byte[])pairs.Clone();
        }
        if (!Leds.SequenceEqual(pairs)) throw new IOException("La lectura de colores LED no coincide. Vuelve a leer antes de reintentar.");
        return Task.FromResult(new PedalFootswitchColors((byte[])Leds.Clone(), 0));
    }

    public Task<IReadOnlyList<WireRecord>> ReadAsync() => FailRead is { } error ? throw error : Task.FromResult(Copy());
    IReadOnlyList<WireRecord> Copy() => [.. Records.Select(r => new WireRecord(r.Type, (byte[])r.Value.Clone()))];

    public Task<IReadOnlyList<WireRecord>> ApplyAsync(DeviceSettingChange change)
    {
        OnApply?.Invoke();
        if (Fail is { } error) throw error;
        if (change.Matches(Records)) return Task.FromResult(Copy());
        Applied.Add(change.Description);
        if (!Ignore)
        {
            var candidates = Records.Where(r => r.Type == change.SnapshotType);
            if (change.Record.Type == 0x100f) candidates = candidates.Skip(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(change.Record.Value)).Take(1);
            change.Expected.CopyTo(candidates.First().Value.AsSpan(change.Offset));
        }
        if (!change.Matches(Records)) throw new IOException("El estado leído no confirma el ajuste. Se ha detenido la operación; recarga antes de reintentar.");
        return Task.FromResult(Copy());
    }
}
