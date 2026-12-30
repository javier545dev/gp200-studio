using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/usb-fixes.md S1-S6: fixes from the USB audit with an old-firmware pedal, through fakes (no MIDI).</summary>
[Collection("UiLanguage")]
public sealed class UsbFixesTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Path.Combine(Path.GetTempPath(), "gp200-usbfix-" + Guid.NewGuid().ToString("N"));
    public UsbFixesTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? (root as ILogical)?.GetLogicalDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"{name} not found");
    static bool Has<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Any(c => c.Name == name && c.IsVisible);
    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static readonly DetectedFirmware NotDetected = DetectedFirmware.NotDetected("La pedalera no respondió a HELLO.", [1, 0, 2, 0]);
    static DetectedFirmware Custom(bool fxLab) =>
        DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission, 1024, true, fxLab, 7, [1, 2, 3, 4]);

    (FirmwareSession Session, FirmwareSessionTests.FakeEnvironment Env, DeviceProfileStore Store) Session(bool catalogMx42, DeviceProfileMode mode = DeviceProfileMode.Auto)
    {
        var store = new DeviceProfileStore(Path.Combine(folder, "device-profile.json"));
        if (mode != DeviceProfileMode.Auto) store.Save(mode);
        var env = new FirmwareSessionTests.FakeEnvironment { CatalogIsMx42 = catalogMx42 };
        return (new FirmwareSession(env, store), env, store);
    }

    (EditorWindow Window, FirmwareSessionTests.FakeEnvironment Env) Window(bool catalogMx42)
    {
        var env = new FirmwareSessionTests.FakeEnvironment { CatalogIsMx42 = catalogMx42 };
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Firmware = new FirmwareSession(env, new DeviceProfileStore(Path.Combine(folder, "device-profile.json")));
        window.Show();
        return (window, env);
    }

    // ---------- fakes ----------

    sealed class Pedal : IPedalBank
    {
        public List<string> Calls { get; } = [];
        public string[] Names { get; } = Enumerable.Range(0, 256).Select(i => i < 6 ? $"Preset {i}" : "").ToArray();
        public int FullReads { get; private set; }
        public Exception? FailWith { get; set; }
        public Task<IReadOnlyList<PedalSlot>> ReadAllAsync()
        {
            FullReads++;
            Calls.Add("readall");
            return Task.FromResult<IReadOnlyList<PedalSlot>>(Names.Select((n, i) => new PedalSlot(i, n, n.Length == 0)).ToList());
        }
        public Task<PedalSlot> ReadSlotAsync(int slot)
        {
            Calls.Add($"readslot {slot}");
            return Task.FromResult(new PedalSlot(slot, Names[slot], Names[slot].Length == 0));
        }
        public Task<byte[]> ReadAsync(int slot) => Task.FromResult(new byte[] { (byte)slot, 1, 2 });
        public Task<bool> IsEmptyAsync(int slot) => Task.FromResult(Names[slot].Length == 0);
        Task Write(string call) { if (FailWith is not null) throw FailWith; Calls.Add(call); return Task.CompletedTask; }
        public Task RenameAsync(int slot, string name) => Write($"rename {slot} {name}");
        public Task CopyAsync(int source, int destination, bool move) => Write($"copy {source}->{destination}");
        public Task SwapAsync(int first, int second) => Write($"swap {first}<->{second}");
        public Task ClearAsync(int slot) => Write($"clear {slot}");
        public Task CopyBankAsync(int source, int destination, bool move) => Write($"copybank {source}->{destination}");
        public Task ReplaceManyAsync(int first, IReadOnlyList<byte[]> presets) => Write($"replace {first} x{presets.Count} first={presets[0][0]}");
    }

    sealed class Host(IPedalBank? pedal, string root) : ILibraryHost
    {
        public List<string> Confirmations { get; } = [];
        public List<IReadOnlyList<BackupChoice>> Offered { get; } = [];
        public Func<IReadOnlyList<BackupChoice>, string?> Choose { get; set; } = choices => choices.Count > 0 ? choices[0].Folder : null;
        public string? Announced { get; private set; }
        public bool ConfirmAnswer { get; set; } = true;
        public bool SuggestStock { get; set; }
        public int StockSwitches { get; private set; }
        public DeviceBackupParts Parts { get; set; } = new([1, 0, 2, 0], [new(0x1007, [1, 2, 3]), new(0x1004, [4, 5]), new(0x100e, [9, 9]), new(0x100e, [8, 8])], null);
        public string BackupRoot { get; } = root;
        public IPedalBank? Pedal { get; set; } = pedal;
        public bool Busy => false;
        public bool SupportsBankMove => true;
        public string AutomaticBackupFolder => "/tmp/auto-backups";
        public Task AfterPedalWriteAsync() => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string message) { Confirmations.Add(message); return Task.FromResult(ConfirmAnswer); }
        public Task<int?> AskSlotAsync(string title) => Task.FromResult<int?>(10);
        public void Announce(string message) => Announced = message;
        public Task SwitchToStockAsync() { StockSwitches++; return Task.CompletedTask; }
        public Task<DeviceBackupParts> ReadDevicePartsAsync() => Task.FromResult(Parts);
        public Task<string?> ChooseBackupAsync(IReadOnlyList<BackupChoice> choices) { Offered.Add(choices); return Task.FromResult(Choose(choices)); }
    }

    (LibraryPanel Panel, Host Host, Pedal Pedal, Window Shell) Library(bool suggestStock = false)
    {
        var pedal = new Pedal();
        var host = new Host(pedal, Path.Combine(folder, "Respaldos")) { SuggestStock = suggestStock };
        var panel = new LibraryPanel(host);
        var shell = new Window { Content = panel, Width = 400, Height = 800 };
        shell.Show();
        return (panel, host, pedal, shell);
    }

    // ---------- S1: Custom not detected with the Custom (MX42) catalog loaded ----------

    [Fact]
    public void S1_stock_is_suggested_only_when_custom_is_not_detected_on_the_mx42_catalog()
    {
        var (mx42, _, _) = Session(catalogMx42: true);
        Assert.False(mx42.SuggestStock); // no detection yet
        mx42.Apply(NotDetected);
        Assert.True(mx42.SuggestStock);
        mx42.Disconnected();
        Assert.False(mx42.SuggestStock);
        mx42.Apply(Custom(fxLab: true));
        Assert.False(mx42.SuggestStock);

        var (stock, _, _) = Session(catalogMx42: false);
        stock.Apply(NotDetected);
        Assert.False(stock.SuggestStock);
    }

    [Fact]
    public void S1_switching_to_stock_writes_the_stock_catalog_and_a_manual_custom_choice_becomes_stock()
    {
        var (auto, env, store) = Session(catalogMx42: true);
        auto.Apply(NotDetected);
        auto.SwitchToStock();
        Assert.Equal([false], env.Written);
        Assert.Equal(DeviceProfileMode.Auto, store.Load());
        Assert.True(auto.RestartPending);
        Assert.False(auto.SuggestStock);

        var (manual, env2, store2) = Session(catalogMx42: true, DeviceProfileMode.Custom);
        manual.Apply(NotDetected);
        manual.SwitchToStock();
        Assert.Equal([false], env2.Written);
        Assert.Equal(DeviceProfileMode.Stock, store2.Load());
    }

    [AvaloniaFact]
    public async Task S1_pasar_a_stock_confirms_then_writes_stock_and_restarts_through_the_guarded_path()
    {
        var (window, env) = Window(catalogMx42: true);
        window.ApplyFirmwareForTest(NotDetected);
        Assert.True(Has<Border>(window, "StockBanner"));
        var questions = new List<string>();
        window.ConfirmRestartForTest = q => { questions.Add(q); return Task.FromResult(false); };
        await window.SwitchToStockAsync();
        Assert.Empty(env.Written); // declined: nothing written, no restart
        Assert.Empty(env.Log);

        window.SetBusyForTest(liveBusy: true);
        await window.SwitchToStockAsync();
        Assert.Equal("No se puede reiniciar mientras hay una operación con la pedalera en curso.", window.StatusText);
        Assert.Empty(env.Written);
        window.SetBusyForTest();

        window.ConfirmRestartForTest = q => { questions.Add(q); return Task.FromResult(true); };
        window.LiveReleased += () => env.Log.Add("release");
        await window.SwitchToStockAsync();
        Assert.Equal(EditorWindow.StockConfirmText, questions[^1]);
        Assert.Equal([false], env.Written);
        Assert.Equal(["release", "relaunch", "shutdown"], env.Log);
        window.Close();
    }

    [AvaloniaFact]
    public void S1_the_library_banner_shows_the_action_and_calls_the_host()
    {
        var (panel, host, _, shell) = Library(suggestStock: true);
        panel.UpdateStockBanner();
        Assert.True(Has<Border>(shell, "StockBanner"));
        Assert.Equal(FirmwareSession.StockBannerText, Named<TextBlock>(shell, "StockBannerText").Text);
        Click(Named<Button>(shell, "SwitchToStock"));
        Assert.Equal(1, host.StockSwitches);

        host.SuggestStock = false;
        panel.UpdateStockBanner();
        Assert.False(Has<Border>(shell, "StockBanner"));
        shell.Close();
    }

    [AvaloniaFact]
    public async Task S1_a_bank_refusal_from_the_custom_path_is_explained_in_spanish_with_the_action()
    {
        var (panel, host, pedal, shell) = Library(suggestStock: true);
        await panel.RefreshPedalAsync();
        pedal.FailWith = new NotSupportedException("MX42 status 5 cannot distinguish BASE with A–D from an empty bank.");
        await panel.ClearPedalAsync(4);
        Assert.Equal(MacText.T(FirmwareSession.StockRefusalText), host.Announced);
        Assert.DoesNotContain("MX42 status", host.Announced);
        Assert.True(Has<Border>(shell, "StockBanner"));

        // Without the mismatch the original message is kept.
        host.SuggestStock = false;
        await panel.ClearPedalAsync(4);
        Assert.Contains("MX42 status 5", host.Announced);
        shell.Close();
    }

    [AvaloniaFact]
    public void S1_the_profile_area_shows_the_banner_and_the_action()
    {
        var host = new ProfileHost { Suggest = true, Detected = NotDetected };
        var window = new ProfileAreaWindow(host);
        window.Show();
        Assert.True(Has<Border>(window, "StockBanner"));
        Click(Named<Button>(window, "SwitchToStock"));
        Assert.Equal(1, host.Switches);
        window.Close();

        var plain = new ProfileAreaWindow(new ProfileHost { Detected = NotDetected });
        plain.Show();
        Assert.False(Has<Border>(plain, "StockBanner"));
        plain.Close();
    }

    sealed class ProfileHost : IProfileHost
    {
        public bool Suggest { get; set; }
        public int Switches { get; private set; }
        public AppPreferences Load() => new() { Language = "es", DeviceProfile = "MX42" };
        public void Save(AppPreferences preferences) { }
        public DeviceProfileMode LoadMode() => DeviceProfileMode.Auto;
        public void SaveMode(DeviceProfileMode mode) { }
        public bool Connected => true;
        public string? Warning => null;
        public DetectedFirmware? Detected { get; set; }
        public bool SuggestStock => Suggest;
        public Task SwitchToStockAsync() { Switches++; return Task.CompletedTask; }
    }

    // ---------- S2: FX Lab writes need a detected FX Lab profile ----------

    [Fact]
    public void S2_fx_lab_writes_need_a_valid_fx_lab_profile_whatever_the_rail_shows()
    {
        var (session, _, _) = Session(catalogMx42: true);
        // Before any detection the rail gate opens the area, but writes stay refused.
        Assert.True(session.FxLab.Enabled);
        Assert.False(session.FxLabWrite.Enabled);
        session.Apply(NotDetected);
        Assert.False(session.FxLabWrite.Enabled);
        session.Apply(Custom(fxLab: false));
        Assert.Equal(new FirmwareGate(false, FirmwareSession.ReasonNoFxLab), session.FxLabWrite);
        session.Apply(Custom(fxLab: true));
        Assert.True(session.FxLabWrite.Enabled);
    }

    [AvaloniaFact]
    public async Task S2_the_mac_host_refuses_an_install_before_sending_without_the_fx_lab_profile()
    {
        var (window, _) = Window(catalogMx42: true);
        var host = window.FxLabHostForTest();
        var slot = new FxLabSlot(1, "FX 1", null, null, 4096, false, false);
        var refused = await Assert.ThrowsAsync<NotSupportedException>(() => host.InstallAsync(null!, slot, _ => { }));
        Assert.Contains(MacText.T(FirmwareSession.ReasonOffline), refused.Message);
        window.ApplyFirmwareForTest(NotDetected);
        refused = await Assert.ThrowsAsync<NotSupportedException>(() => host.InstallAsync(null!, slot, _ => { }));
        Assert.Contains(MacText.T(FirmwareSession.ReasonNotDetected), refused.Message);
        window.Close();
    }

    // ---------- S3: a live edit refused because the pedal changed reloads and keeps the session ----------

    [Fact]
    public void S3_only_the_pedal_changed_refusal_is_a_reloadable_conflict()
    {
        var changed = new IOException(UiText.T("El preset de la pedalera ha cambiado. Vuelve a conectar para leer su estado actual; no se ha enviado la edición."));
        Assert.True(EditorWindow.IsPedalChangedConflict(changed));
        Assert.False(EditorWindow.IsPedalChangedConflict(new IOException(UiText.T("La lectura posterior no coincide con la edición solicitada. Se ha desconectado la edición en vivo. Vuelve a conectar para cargar el estado real."))));
        Assert.False(EditorWindow.IsPedalChangedConflict(new TimeoutException("x")));
    }

    [AvaloniaFact]
    public async Task S3_the_reload_shows_the_pedal_state_and_the_message()
    {
        var (window, _) = Window(catalogMx42: false);
        var actual = new PresetDocument(window.ExportCurrentBytes());
        await window.ReloadAfterConflictForTestAsync(actual);
        Assert.Equal("El preset cambió en la pedalera; se recargó. Vuelve a aplicar tu cambio.", window.StatusText);
        Assert.Equal(actual.ToBytes(), window.ExportCurrentBytes());
        window.Close();
    }

    // ---------- S4: the 256 list follows changes made on the pedal ----------

    [Fact]
    public void S4_a_slot_or_name_change_seen_by_polling_requests_one_debounced_refresh()
    {
        var watch = new PedalListWatch(TimeSpan.FromSeconds(1));
        var t = new DateTime(2026, 12, 29, 20, 0, 0);
        watch.ObserveActive(247, "MCK Vox SOLO", editedOnPedal: false, t);
        Assert.False(watch.Stale); // first observation is the baseline
        watch.ObserveActive(247, "MCK Vox SOLO", editedOnPedal: false, t.AddSeconds(1));
        Assert.False(watch.Stale);
        watch.ObserveActive(247, "MCK Vox LEAD", editedOnPedal: false, t.AddSeconds(2)); // renamed on the pedal
        Assert.True(watch.Stale);
        Assert.False(watch.TakeDue(t.AddSeconds(2.5)));
        watch.ObserveActive(12, "Clean", editedOnPedal: false, t.AddSeconds(2.8)); // moved on: the debounce restarts
        Assert.False(watch.TakeDue(t.AddSeconds(3.5)));
        Assert.True(watch.TakeDue(t.AddSeconds(3.9)));
        Assert.False(watch.TakeDue(t.AddSeconds(10))); // once
        Assert.False(watch.Stale);
    }

    [Fact]
    public void S4_a_save_on_the_pedal_after_an_edit_there_requests_a_refresh()
    {
        var watch = new PedalListWatch(TimeSpan.FromSeconds(1));
        var t = new DateTime(2026, 12, 29, 20, 0, 0);
        watch.ObserveActive(5, "Lead", editedOnPedal: false, t);
        Assert.False(watch.SavedCheckDue(t.AddSeconds(5)));
        watch.ObserveActive(5, "Lead", editedOnPedal: true, t.AddSeconds(1)); // a knob moved on the pedal
        Assert.True(watch.SavedCheckDue(t.AddSeconds(1)));
        watch.ObserveSaved(matchesStored: false, t.AddSeconds(1));
        Assert.False(watch.Stale);
        Assert.False(watch.SavedCheckDue(t.AddSeconds(2))); // spaced checks
        Assert.True(watch.SavedCheckDue(t.AddSeconds(5)));
        watch.ObserveSaved(matchesStored: true, t.AddSeconds(5)); // stored copy now equals the active one: saved
        Assert.True(watch.Stale);
        Assert.False(watch.SavedCheckDue(t.AddSeconds(20)));
        Assert.True(watch.TakeDue(t.AddSeconds(6)));
    }

    [AvaloniaFact]
    public async Task S4_a_confirmation_naming_slots_rereads_them_and_a_stale_list_is_read_whole()
    {
        var (panel, host, pedal, shell) = Library();
        await panel.RefreshPedalAsync();
        pedal.Names[4] = "Renamed on pedal";
        await panel.ClearPedalAsync(4);
        Assert.Contains("«Renamed on pedal»", host.Confirmations[^1]);
        Assert.Contains("readslot 4", pedal.Calls);
        int before = pedal.FullReads;

        panel.MarkPedalStale();
        pedal.Names[1] = "Saved on pedal";
        await panel.SwapPedalAsync(0, 1);
        int readAllBeforeConfirm = pedal.Calls.IndexOf("readall", pedal.Calls.IndexOf("clear 4") + 1);
        Assert.True(readAllBeforeConfirm >= 0 && readAllBeforeConfirm < pedal.Calls.IndexOf("swap 0<->1"));
        Assert.Contains("«Saved on pedal»", host.Confirmations[^1]);
        Assert.False(panel.PedalStale);
        Assert.True(pedal.FullReads > before);
        shell.Close();
    }

    // ---------- S5: full backup with device parts ----------

    [AvaloniaFact]
    public async Task S5_the_backup_saves_settings_identity_and_footswitches_with_a_manifest()
    {
        var (panel, host, _, shell) = Library();
        string? made = await panel.BackupAsync(beforeFirmware: true);
        Assert.NotNull(made);
        Assert.Equal(Path.Combine(host.BackupRoot, LibraryPanel.BeforeFirmwareFolder), Path.GetDirectoryName(made));
        Assert.Equal(256, Directory.GetFiles(made!, "*.prst").Length);
        Assert.Contains("01000200", File.ReadAllText(Path.Combine(made!, "identidad.json")));
        string settings = File.ReadAllText(Path.Combine(made!, "ajustes-globales.json"));
        Assert.Contains("010203", settings);
        Assert.Contains("0405", settings);
        Assert.DoesNotContain("0909", settings);
        string footswitch = File.ReadAllText(Path.Combine(made!, "footswitch.json"));
        Assert.Contains("0909", footswitch);
        Assert.Contains("0808", footswitch);
        string manifest = File.ReadAllText(Path.Combine(made!, "manifest.json"));
        Assert.Contains("\"presets\": 256", manifest);
        Assert.Contains("identidad.json", manifest);
        Assert.Contains("ajustes-globales.json", manifest);
        Assert.Contains("footswitch.json", manifest);
        Assert.Contains("antes de actualizar", manifest);

        // A regular backup stays at the root; an unreadable part is recorded in the manifest, not invented.
        host.Parts = new(null, null, "No llegó la respuesta esperada");
        string? plain = await panel.BackupAsync();
        Assert.Equal(host.BackupRoot, Path.GetDirectoryName(plain));
        Assert.False(File.Exists(Path.Combine(plain!, "ajustes-globales.json")));
        Assert.Contains("No llegó la respuesta esperada", File.ReadAllText(Path.Combine(plain!, "manifest.json")));
        shell.Close();
    }

    // ---------- S6: choose which backup to restore ----------

    void FakeBackup(string root, string name, byte marker)
    {
        string dir = Path.Combine(root, name);
        Directory.CreateDirectory(dir);
        for (int i = 0; i < 256; i++) File.WriteAllBytes(Path.Combine(dir, $"{i:000} {BankService.Position(i)}.prst"), [marker]);
    }

    [AvaloniaFact]
    public async Task S6_restore_offers_every_full_backup_newest_first_and_restores_the_chosen_one()
    {
        var (panel, host, pedal, shell) = Library();
        FakeBackup(host.BackupRoot, "2026-12-01 10-00-00", 1);
        FakeBackup(host.BackupRoot, "2026-12-29 21-00-00", 3);
        FakeBackup(Path.Combine(host.BackupRoot, LibraryPanel.BeforeFirmwareFolder), "2026-12-15 09-30-00", 2);
        Directory.CreateDirectory(Path.Combine(host.BackupRoot, "2026-12-20 00-00-00")); // incomplete: not offered

        host.Choose = choices => choices.Single(c => c.BeforeFirmware).Folder;
        await panel.RestoreAsync();
        var offered = host.Offered.Single();
        Assert.Equal(["2026-12-29 21-00-00", "2026-12-15 09-30-00", "2026-12-01 10-00-00"], offered.Select(c => Path.GetFileName(c.Folder)));
        Assert.Contains(LibraryPanel.BeforeFirmwareFolder, offered[1].Label);
        Assert.Contains("2026-12-15 09-30-00", host.Confirmations.Single());
        Assert.Equal("replace 0 x256 first=2", pedal.Calls.Last(c => c.StartsWith("replace", StringComparison.Ordinal)));

        // Cancelling the choice or the confirmation writes nothing.
        host.Choose = _ => null;
        await panel.RestoreAsync();
        host.Choose = choices => choices[0].Folder;
        host.ConfirmAnswer = false;
        await panel.RestoreAsync();
        Assert.Single(pedal.Calls, c => c.StartsWith("replace", StringComparison.Ordinal));
        shell.Close();
    }
}
