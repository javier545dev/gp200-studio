// Our own (odd/tasks/firmware-detection.md S2-S4): the Mac-side device profile (Automático / Stock / Custom), the
// detection of the current connection, and every gate and text derived from it. The upstream catalog is built once
// per process from AppPreferences.DeviceProfile. Only a valid HELLO in Automático on a Stock catalog writes MX42 there and
// offers "Reiniciar ahora"; a NotDetected reply never writes it and a manual override is never rewritten (L3).
using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace Gp200.Replica;

internal enum DeviceProfileMode { Auto, Stock, Custom }

/// <summary>The Mac profile choice, in its own small file (AppPreferences.DeviceProfile only knows Stock and MX42).</summary>
internal sealed class DeviceProfileStore(string path)
{
    internal static string DefaultPath => Path.Combine(AppPaths.Root, "device-profile-mode.json");
    internal DeviceProfileStore() : this(DefaultPath) { }

    sealed record Stored(string Mode);

    internal DeviceProfileMode Load()
    {
        try
        {
            if (!File.Exists(path)) return DeviceProfileMode.Auto;
            var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(path));
            return Enum.TryParse<DeviceProfileMode>(stored?.Mode, out var mode) && Enum.IsDefined(mode) ? mode : DeviceProfileMode.Auto;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return DeviceProfileMode.Auto; }
    }

    internal void Save(DeviceProfileMode mode)
    {
        string folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, $"device-profile-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Stored(mode.ToString())));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

/// <summary>What the session needs from the app (tests replace it: no preferences written, no relaunch).</summary>
internal interface IFirmwareEnvironment
{
    /// <summary>The catalog profile this process was built with (fixed until a restart).</summary>
    bool CatalogIsMx42 { get; }
    /// <summary>Saves the catalog profile for the next launch (AppPreferences.DeviceProfile: MX42 or Stock).</summary>
    void WriteCatalogProfile(bool mx42);
    /// <summary>Starts the new process (the live session is already released).</summary>
    void Relaunch();
    /// <summary>Shuts this process down after the relaunch.</summary>
    void Shutdown();
}

internal readonly record struct FirmwareGate(bool Enabled, string? Reason)
{
    internal static readonly FirmwareGate On = new(true, null);
}

internal enum PickerMark { Catalog, Device, Unverified }

internal sealed class FirmwareSession(IFirmwareEnvironment environment, DeviceProfileStore store)
{
    internal const string ReasonRestart = "Reinicia la app para activar las funciones Custom.";
    internal const string ReasonNotDetected = "Custom no detectado: no disponible con este firmware.";
    internal const string ReasonStockChosen = "El perfil Stock está elegido: funciones Custom desactivadas.";
    internal const string ReasonMissingFlag = "El firmware Custom detectado no anuncia esta función.";
    internal const string ReasonNoFxLab = "El firmware Custom detectado no tiene FX Lab.";
    internal const string ReasonNoSceneNames = "Los nombres de escena necesitan el firmware Custom 0.8.5.";
    internal const string ReasonOffline = "Conecta la GP-200 para detectar el firmware.";

    internal DeviceProfileStore Store => store;
    internal DeviceProfileMode Mode => store.Load();
    internal DetectedFirmware? Detected { get; private set; }
    /// <summary>A different catalog profile was saved; it applies after the restart. Sticky for the process.</summary>
    internal bool RestartPending { get; private set; }
    /// <summary>Custom features run only on a detected Custom pedal with the MX42 catalog in use and Stock not chosen.</summary>
    internal bool CustomActive => CustomBlocked() is null;

    /// <summary>
    /// Applies a detection (L3). NotDetected (timeout, invalid reply, exception) only turns Custom features off for this
    /// session and never writes the catalog profile. Only a valid HELLO on a Stock catalog asks for a restart, and only in
    /// Automático is MX42 written for it: a manual Stock or Custom choice is never rewritten.
    /// </summary>
    internal void Apply(DetectedFirmware detected)
    {
        Detected = detected;
        if (!detected.IsCustom || environment.CatalogIsMx42) return;
        var mode = Mode;
        if (mode == DeviceProfileMode.Stock) return;
        if (mode == DeviceProfileMode.Auto) environment.WriteCatalogProfile(true);
        RestartPending = true;
    }

    internal void Disconnected() => Detected = null;

    // ---------- Custom not detected on the Custom catalog (odd/tasks/usb-fixes.md S1) ----------

    internal const string StockBannerText = "Custom no detectado: la app usa el catálogo Custom (MX42), así que renombrar, mover, vaciar, enviar o restaurar presets no funciona con este firmware.";
    internal const string StockRefusalText = "La pedalera no responde como Custom y la app usa el catálogo Custom (MX42): esta operación no está disponible y no se envió nada. Usa «Pasar a Stock y reiniciar».";
    internal const string StockActionText = "Pasar a Stock y reiniciar";

    /// <summary>The connected pedal did not answer as Custom while this process runs the Custom (MX42) catalog.</summary>
    internal bool SuggestStock => Detected is { IsCustom: false } && environment.CatalogIsMx42 && !RestartPending;

    /// <summary>
    /// Saves the Stock catalog for the next launch (the restart is the caller's guarded path). A manual Custom choice
    /// becomes Stock; Automático stays, so a later valid HELLO can still switch back to MX42.
    /// </summary>
    internal void SwitchToStock()
    {
        if (Mode == DeviceProfileMode.Custom) store.Save(DeviceProfileMode.Stock);
        environment.WriteCatalogProfile(false);
        RestartPending = true;
    }

    /// <summary>Releases the live session first, then starts the new process, then shuts this one down.</summary>
    internal void RestartNow(Action releaseLiveSession)
    {
        releaseLiveSession();
        environment.Relaunch();
        environment.Shutdown();
    }

    // ---------- Gates (S3) ----------

    /// <summary>Why Custom features are off for this detection, or null when they run.</summary>
    string? CustomBlocked() => Detected switch
    {
        null => ReasonOffline,
        _ when RestartPending => ReasonRestart,
        { IsCustom: false } => ReasonNotDetected,
        _ when !environment.CatalogIsMx42 || Mode == DeviceProfileMode.Stock => ReasonStockChosen,
        _ => null,
    };

    FirmwareGate Capability(uint flags, string missing = ReasonMissingFlag)
    {
        if (CustomBlocked() is { } reason) return new(false, reason);
        return Detected!.Has(flags) ? FirmwareGate.On : new(false, missing);
    }

    /// <summary>An area opens before a detection (it reports the disconnection itself); after one it follows the capability.</summary>
    FirmwareGate Area(Func<FirmwareGate> gate) => Detected is null && !RestartPending ? FirmwareGate.On : gate();

    internal FirmwareGate Scenes => Capability(FirmwareFlags.SceneSnapshot);
    /// <summary>Scene names stored on the pedal (Custom 0.8.5, S5): the Scenes gate plus a detected 7/8 names service.</summary>
    internal FirmwareGate SceneNames
    {
        get
        {
            var scenes = Scenes;
            if (!scenes.Enabled) return scenes;
            return Detected!.SupportsSceneNames ? FirmwareGate.On : new(false, ReasonNoSceneNames);
        }
    }
    internal FirmwareGate MoveBank => Capability(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission);
    internal FirmwareGate FootswitchScenes => CustomBlocked() is { } reason ? new(false, reason) : FirmwareGate.On;
    internal FirmwareGate DrumLive => Area(() => Capability(FirmwareFlags.DrumLive));
    internal FirmwareGate FxLab => Area(() =>
    {
        if (CustomBlocked() is { } reason) return new(false, reason);
        if (!Detected!.FxLab) return new(false, ReasonNoFxLab);
        return Capability(FirmwareFlags.PresetAdmission);
    });
    /// <summary>
    /// FX Lab writes (service 6, operations 1-6) carry no capability bit in the transport: they need a detected Custom
    /// pedal with a valid FX Lab profile (6/9), whatever the rail shows before a detection (usb-fixes S2).
    /// </summary>
    internal FirmwareGate FxLabWrite =>
        CustomBlocked() is { } reason ? new(false, reason) : Detected!.FxLab ? FirmwareGate.On : new(false, ReasonNoFxLab);
    internal FirmwareGate Nam => Area(() =>
    {
        if (CustomBlocked() is { } reason) return new(false, reason);
        return Detected!.Has(FirmwareFlags.NamNames) || Detected.Has(FirmwareFlags.NamUpload) || Detected.Has(FirmwareFlags.NamRecovery)
            ? FirmwareGate.On : new(false, ReasonMissingFlag);
    });

    // ---------- Texts (S3): from the detection, never from the manual profile alone ----------

    internal string ConnectStatus => Detected switch
    {
        null => MacText.T("Sin dispositivo conectado. Conecta una GP-200 para edición en vivo."),
        { IsCustom: true } when RestartPending => MacText.T("La pedalera responde como Custom. Reinicia para activar sus funciones."),
        { IsCustom: true } when !environment.CatalogIsMx42 || Mode == DeviceProfileMode.Stock => MacText.T("La pedalera responde como Custom; el perfil Stock mantiene solo funciones nativas."),
        { IsCustom: true } => MacText.T("Custom conectado") + " · " + Summary(Detected),
        _ when Mode == DeviceProfileMode.Custom => MacText.T("Perfil Custom elegido, pero la pedalera no responde a HELLO. Solo funciones nativas."),
        _ => MacText.T("EN VIVO · Custom no detectado: funciones nativas (edición, IR, SnapTone, ajustes)."),
    };

    internal static string Summary(DetectedFirmware detected)
    {
        var parts = new List<string>();
        parts.Add(detected.Scenes == 0 ? MacText.T("sin escenas") : string.Format(MacText.T("{0} escenas"), detected.Scenes));
        if (detected.SupportsSceneNames) parts.Add(MacText.T("nombres de escena"));
        if (detected.FxLab) parts.Add("FX Lab");
        parts.Add(EqText(detected.EqModels, prefix: true));
        return string.Join(" · ", parts);
    }

    internal static string EqText(int models, bool prefix) => models switch
    {
        6 or 7 => (prefix ? "EQ " : "") + string.Format(MacText.T("{0} modelos"), models),
        _ => prefix ? MacText.T("EQ sin verificar") : MacText.T("Sin verificar"),
    };

    internal string PedalState => Detected switch
    {
        null => MacText.T("No conectada"),
        { IsCustom: true } => MacText.T("Conectada · responde el firmware Custom"),
        _ => MacText.T("Conectada · Custom no detectado"),
    };

    internal string StatusChip => Detected switch
    {
        null => MacText.T("Firmware sin detectar"),
        { IsCustom: true } => MacText.T("Firmware Custom"),
        _ => MacText.T("Firmware: Custom no detectado"),
    };

    internal string? RestartMessage => RestartPending ? ConnectStatus : null;

    // ---------- Effect picker (S4) ----------

    /// <summary>
    /// Source of a picker entry. Device: an installed FX Lab effect or a NAM slot name read from the pedal. Unverified:
    /// EQ ordinals 6 and 7 while the EQ model count is unknown (DOC/README.md line 11). Everything else, and anything on a
    /// pedal where Custom is not active, comes from the static catalog.
    /// </summary>
    internal static PickerMark Mark(AlgorithmInfo model, bool customActive, int eqModels)
    {
        if (!customActive) return PickerMark.Catalog;
        if (model.ResourceName == "FX Lab") return PickerMark.Device;
        if (model.FamilyId == 11 && !model.IsNone && !model.Name.Contains("installed name unknown", StringComparison.Ordinal)) return PickerMark.Device;
        if (model.FamilyId == 6 && model.Ordinal is 6 or 7 && !model.IsNone && eqModels is not (6 or 7)) return PickerMark.Unverified;
        return PickerMark.Catalog;
    }

    internal PickerMark Mark(AlgorithmInfo model) => Mark(model, CustomActive, Detected?.EqModels is 6 or 7 ? Detected.EqModels : CurrentEqModels());

    static int CurrentEqModels() => CatalogRuntime.Current.IsMx42 ? CatalogRuntime.Current.EqModels : 0;

    internal string? PickerNote => CustomActive ? null : PickerNoteFor(Detected);

    internal static string? PickerNoteFor(DetectedFirmware? detected) => detected switch
    {
        null => MacText.T("Solo catálogo · firmware sin detectar"),
        { IsCustom: false } => MacText.T("Solo catálogo · Custom no detectado"),
        _ => MacText.T("Solo catálogo · funciones Custom desactivadas"),
    };
}

/// <summary>Production environment: the upstream preferences file and a relaunch of this app.</summary>
internal sealed class AppFirmwareEnvironment : IFirmwareEnvironment
{
    public bool CatalogIsMx42 => CatalogRuntime.Current.IsMx42;

    public void WriteCatalogProfile(bool mx42) =>
        (AppPreferences.Load() with { DeviceProfile = mx42 ? "MX42" : "Stock", NeedsProfileSelection = false }).Save();

    public void Relaunch()
    {
        // Inside a .app bundle relaunch the bundle (open -n); otherwise the executable itself.
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException(MacText.T("No se pudo reiniciar la app."));
        int bundle = executable.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal);
        var start = bundle > 0 ? new ProcessStartInfo("open", ["-n", executable[..(bundle + 4)]])
            // Under `dotnet "GP200 Studio.dll"` the process is the host: relaunch it with the same assembly.
            : Path.GetFileNameWithoutExtension(executable) == "dotnet" ? new ProcessStartInfo(executable, [Environment.GetCommandLineArgs()[0]])
            : new ProcessStartInfo(executable);
        start.UseShellExecute = false;
        _ = Process.Start(start) ?? throw new InvalidOperationException(MacText.T("No se pudo reiniciar la app."));
    }

    public void Shutdown() =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
}
