using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/firmware-detection.md S2, S3, S6: profile mismatch, restart prompt, gates and status texts from the detection.</summary>
[Collection("UiLanguage")]
public sealed class FirmwareSessionTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Path.Combine(Path.GetTempPath(), "gp200-fw-" + Guid.NewGuid().ToString("N"));
    public FirmwareSessionTests() => MacText.SetLanguage("es", persist: false);
    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    internal sealed class FakeEnvironment : IFirmwareEnvironment
    {
        public bool CatalogIsMx42 { get; set; }
        public List<bool> Written { get; } = [];
        /// <summary>Every restart step in order: "release" (from the caller), "relaunch", "shutdown".</summary>
        public List<string> Log { get; } = [];
        public int Restarts => Log.Count(step => step == "relaunch");
        public void WriteCatalogProfile(bool mx42) => Written.Add(mx42);
        public void Relaunch() => Log.Add("relaunch");
        public void Shutdown() => Log.Add("shutdown");
    }

    const uint AllCustom = FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission
        | FirmwareFlags.DrumLive | FirmwareFlags.NamNames | FirmwareFlags.NamUpload;

    static DetectedFirmware Custom(uint flags = AllCustom, bool fxLab = true, bool eight = true, int eq = 7) =>
        DetectedFirmware.Custom(flags, 1024, eight, fxLab, eq, [1, 2, 3, 4]);
    static DetectedFirmware NotDetected() => DetectedFirmware.NotDetected("La pedalera no respondió a HELLO.", [1, 2, 3, 4]);

    (FirmwareSession Session, FakeEnvironment Env, DeviceProfileStore Store) Make(bool catalogMx42, DeviceProfileMode mode = DeviceProfileMode.Auto)
    {
        var store = new DeviceProfileStore(Path.Combine(folder, "device-profile.json"));
        if (mode != DeviceProfileMode.Auto) store.Save(mode);
        var env = new FakeEnvironment { CatalogIsMx42 = catalogMx42 };
        return (new FirmwareSession(env, store), env, store);
    }

    [Fact]
    public void The_profile_store_defaults_to_automatic_and_round_trips()
    {
        var store = new DeviceProfileStore(Path.Combine(folder, "device-profile.json"));
        Assert.Equal(DeviceProfileMode.Auto, store.Load());
        store.Save(DeviceProfileMode.Custom);
        Assert.Equal(DeviceProfileMode.Custom, store.Load());
        File.WriteAllText(Path.Combine(folder, "device-profile.json"), "{ broken");
        Assert.Equal(DeviceProfileMode.Auto, store.Load());
        Assert.EndsWith(Path.Combine("GP200 Replica", "device-profile-mode.json"), DeviceProfileStore.DefaultPath);
    }

    [Fact]
    public void Custom_detected_on_a_stock_catalog_writes_mx42_and_offers_a_restart_with_custom_features_off()
    {
        var (session, env, _) = Make(catalogMx42: false);
        session.Apply(Custom());
        Assert.Equal([true], env.Written);
        Assert.True(session.RestartPending);
        Assert.False(session.CustomActive);
        Assert.False(session.Scenes.Enabled);
        Assert.Equal("Reinicia la app para activar las funciones Custom.", session.Scenes.Reason);
        Assert.Equal("La pedalera responde como Custom. Reinicia para activar sus funciones.", session.ConnectStatus);
        Assert.Equal(0, env.Restarts);
        session.RestartNow(() => env.Log.Add("release"));
        Assert.Equal(["release", "relaunch", "shutdown"], env.Log);
    }

    [Fact]
    public void Not_detected_on_an_mx42_catalog_in_automatic_writes_nothing_and_only_turns_custom_off_for_the_session()
    {
        var (session, env, store) = Make(catalogMx42: true);
        session.Apply(NotDetected());
        Assert.Empty(env.Written);
        Assert.False(session.RestartPending);
        Assert.Equal(DeviceProfileMode.Auto, store.Load());
        Assert.False(session.CustomActive);
        Assert.False(session.Scenes.Enabled);
        Assert.Equal("Custom no detectado: no disponible con este firmware.", session.Scenes.Reason);
        Assert.False(EditorWindow.ShouldPollScenes(session, hasSession: true, slot: 3));
        Assert.Equal("EN VIVO · Custom no detectado: funciones nativas (edición, IR, SnapTone, ajustes).", session.ConnectStatus);
        Assert.Equal("Firmware: Custom no detectado", session.StatusChip);
        Assert.Null(session.RestartMessage);

        // A later valid HELLO on the same MX42 process turns Custom back on without a restart.
        session.Apply(Custom());
        Assert.Empty(env.Written);
        Assert.True(session.CustomActive);
    }

    [Theory]
    [InlineData("Auto", false)]
    [InlineData("Auto", true)]
    [InlineData("Stock", false)]
    [InlineData("Stock", true)]
    [InlineData("Custom", false)]
    [InlineData("Custom", true)]
    public void Not_detected_never_writes_the_catalog_profile_nor_the_mode(string modeName, bool catalogMx42)
    {
        var mode = Enum.Parse<DeviceProfileMode>(modeName);
        var (session, env, store) = Make(catalogMx42, mode);
        session.Apply(NotDetected());
        Assert.Empty(env.Written);
        Assert.False(session.RestartPending);
        Assert.Equal(mode, store.Load());
        Assert.False(session.CustomActive);
        Assert.Equal("Custom no detectado: no disponible con este firmware.", session.FxLab.Reason);
    }

    [Fact]
    public void A_manual_stock_profile_on_an_mx42_catalog_is_not_rewritten_and_keeps_custom_off()
    {
        var (session, env, store) = Make(catalogMx42: true, DeviceProfileMode.Stock);
        session.Apply(Custom());
        Assert.Empty(env.Written);
        Assert.False(session.RestartPending);
        Assert.False(session.CustomActive);
        Assert.Equal(DeviceProfileMode.Stock, store.Load());
        Assert.Equal("El perfil Stock está elegido: funciones Custom desactivadas.", session.Scenes.Reason);
        Assert.Equal("La pedalera responde como Custom; el perfil Stock mantiene solo funciones nativas.", session.ConnectStatus);
    }

    [Fact]
    public void A_matching_profile_writes_nothing_and_polls_scenes_only_with_scene_snapshot()
    {
        var (session, env, _) = Make(catalogMx42: true);
        session.Apply(Custom());
        Assert.Empty(env.Written);
        Assert.False(session.RestartPending);
        Assert.True(session.CustomActive);
        Assert.True(EditorWindow.ShouldPollScenes(session, hasSession: true, slot: 3));
        Assert.False(EditorWindow.ShouldPollScenes(session, hasSession: true, slot: null));
        Assert.False(EditorWindow.ShouldPollScenes(session, hasSession: false, slot: 3));
        Assert.Equal("Custom conectado · 8 escenas · FX Lab · EQ 7 modelos", session.ConnectStatus);

        session.Apply(Custom(flags: FirmwareFlags.NamNames));
        Assert.False(EditorWindow.ShouldPollScenes(session, hasSession: true, slot: 3));
        Assert.Equal("El firmware Custom detectado no anuncia esta función.", session.Scenes.Reason);
    }

    [Fact]
    public void Not_detected_on_a_stock_catalog_keeps_native_features_only()
    {
        var (session, env, _) = Make(catalogMx42: false);
        session.Apply(NotDetected());
        Assert.Empty(env.Written);
        Assert.False(session.RestartPending);
        Assert.Equal("EN VIVO · Custom no detectado: funciones nativas (edición, IR, SnapTone, ajustes).", session.ConnectStatus);
        Assert.Equal("Conectada · Custom no detectado", session.PedalState);
        Assert.Equal("Firmware: Custom no detectado", session.StatusChip);
        foreach (var gate in new[] { session.Scenes, session.MoveBank, session.FxLab, session.DrumLive, session.Nam, session.FootswitchScenes })
        {
            Assert.False(gate.Enabled);
            Assert.Equal("Custom no detectado: no disponible con este firmware.", gate.Reason);
        }
    }

    [Fact]
    public void A_manual_stock_profile_keeps_stock_on_a_custom_pedal_and_warns()
    {
        var (session, env, _) = Make(catalogMx42: false, DeviceProfileMode.Stock);
        session.Apply(Custom());
        Assert.Empty(env.Written);
        Assert.False(session.RestartPending);
        Assert.False(session.CustomActive);
        Assert.Equal("La pedalera responde como Custom; el perfil Stock mantiene solo funciones nativas.", session.ConnectStatus);
        Assert.Equal("El perfil Stock está elegido: funciones Custom desactivadas.", session.FxLab.Reason);
        // The chip comes from the detection, not from the manual profile.
        Assert.Equal("Firmware Custom", session.StatusChip);
    }

    [Fact]
    public void A_manual_custom_profile_on_a_silent_pedal_turns_custom_features_off_without_a_restart()
    {
        var (session, env, _) = Make(catalogMx42: true, DeviceProfileMode.Custom);
        session.Apply(NotDetected());
        Assert.Empty(env.Written);
        Assert.False(session.RestartPending);
        Assert.False(session.Scenes.Enabled);
        Assert.Equal("Perfil Custom elegido, pero la pedalera no responde a HELLO. Solo funciones nativas.", session.ConnectStatus);
    }

    [Fact]
    public void A_manual_custom_profile_on_a_stock_catalog_asks_for_a_restart_only_after_a_valid_hello_and_writes_nothing()
    {
        var (session, env, store) = Make(catalogMx42: false, DeviceProfileMode.Custom);
        session.Apply(NotDetected());
        Assert.False(session.RestartPending);
        session.Apply(Custom());
        Assert.Empty(env.Written);
        Assert.True(session.RestartPending);
        Assert.Equal(DeviceProfileMode.Custom, store.Load());
    }

    [Fact]
    public void Each_gate_follows_its_capability()
    {
        var (session, _, _) = Make(catalogMx42: true);
        session.Apply(Custom(flags: AllCustom, fxLab: true));
        foreach (var gate in new[] { session.Scenes, session.MoveBank, session.FxLab, session.DrumLive, session.Nam, session.FootswitchScenes })
        {
            Assert.True(gate.Enabled);
            Assert.Null(gate.Reason);
        }

        session.Apply(Custom(flags: FirmwareFlags.SceneSnapshot, fxLab: false));
        Assert.True(session.Scenes.Enabled);
        Assert.False(session.MoveBank.Enabled);
        Assert.False(session.DrumLive.Enabled);
        Assert.False(session.Nam.Enabled);
        Assert.True(session.FootswitchScenes.Enabled);
        Assert.False(session.FxLab.Enabled);
        Assert.Equal("El firmware Custom detectado no tiene FX Lab.", session.FxLab.Reason);

        // FX Lab also needs preset admission (FxLabService).
        session.Apply(Custom(flags: FirmwareFlags.SceneSnapshot, fxLab: true));
        Assert.False(session.FxLab.Enabled);
        session.Apply(Custom(flags: FirmwareFlags.PresetAdmission, fxLab: true));
        Assert.True(session.FxLab.Enabled);
        Assert.False(session.Scenes.Enabled);
        session.Apply(Custom(flags: FirmwareFlags.NamRecovery));
        Assert.True(session.Nam.Enabled);
    }

    [Fact]
    public void Before_a_detection_areas_stay_open_and_capabilities_stay_off()
    {
        var (session, _, _) = Make(catalogMx42: true);
        Assert.True(session.FxLab.Enabled);
        Assert.True(session.DrumLive.Enabled);
        Assert.True(session.Nam.Enabled);
        Assert.False(session.Scenes.Enabled);
        Assert.False(session.MoveBank.Enabled);
        Assert.Equal("No conectada", session.PedalState);
        Assert.Equal("Firmware sin detectar", session.StatusChip);
        session.Apply(Custom());
        session.Disconnected();
        Assert.Null(session.Detected);
        Assert.Equal("Firmware sin detectar", session.StatusChip);
    }

    [Fact]
    public void Status_texts_describe_the_detection_in_english_too()
    {
        var (session, _, _) = Make(catalogMx42: true);
        session.Apply(Custom(fxLab: false, eight: false, eq: 0));
        Assert.Equal("Custom conectado · 4 escenas · EQ sin verificar", session.ConnectStatus);
        MacText.SetLanguage("en", persist: false);
        Assert.Equal("Custom connected · 4 Scenes · EQ unverified", session.ConnectStatus);
        Assert.Equal("Connected · the Custom firmware answers", session.PedalState);
    }
}
