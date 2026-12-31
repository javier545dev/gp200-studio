// Our own (odd/tasks/firmware-detection.md S1-S3): the connection's firmware detection applied to the editor window.
using Avalonia.Controls;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    Button? restartButton;

    /// <summary>Profile choice, detection of the current connection and the gates derived from them.</summary>
    internal FirmwareSession Firmware { get; set; } = new(new AppFirmwareEnvironment(), new DeviceProfileStore());

    /// <summary>The detector run right after LiveEditing.ConnectAsync (tests never reach it: they never open MIDI).</summary>
    internal Func<FirmwareDetector> FirmwareDetectorFactory { get; set; } = () => new FirmwareDetector(new UsbFirmwareProbe());

    /// <summary>
    /// Upstream refuses to connect while a profile must be chosen. With "Automático" the detection chooses it, so the
    /// refusal only holds for a manual profile.
    /// </summary>
    bool ProfileBlocksConnect => AppPreferences.ProfileSelectionRequired && Firmware.Mode != DeviceProfileMode.Auto;

    /// <summary>Rail areas that need a Custom capability, and the gate each one follows.</summary>
    FirmwareGate? RailGate(string? key) => key switch
    {
        "Mx42NamWindow" => Firmware.Nam,
        "FxLabWindow" => Firmware.FxLab,
        "DrumGridWindow" => Firmware.DrumLive,
        _ => null,
    };

    /// <summary>Repaints everything that depends on the detection: rail entries, restart prompt, status chip, picker marks.</summary>
    void ApplyFirmwareUi()
    {
        foreach (var (key, button, _) in railEntries)
        {
            if (RailGate(key) is not { } gate) continue;
            button.IsEnabled = gate.Enabled;
            ToolTip.SetTip(button, gate.Reason is { } reason ? MacText.T(reason) : MacText.T(Areas.First(area => area.Window == key).Label));
            ToolTip.SetShowOnDisabled(button, true);
        }
        ApplyRailLayout(force: true); // areas hidden in "…" are rows of its menu: they follow the same gates
        if (restartButton is not null)
        {
            restartButton.IsVisible = Firmware.RestartPending;
            ToolTip.SetTip(restartButton, Firmware.RestartMessage);
        }
        if (workspace is not null) workspace.Firmware = Firmware;
        libraryPanel?.UpdateStockBanner();
        libraryPanel?.UpdateSceneScanButton();
        UpdateStatusRight();
    }

    internal void ApplyFirmwareForTest(DetectedFirmware detected)
    {
        Firmware.Apply(detected);
        ApplyFirmwareUi();
    }

    internal Button RailButtonForTest(string key) => railEntries.Single(entry => entry.Key == key).Button;
}
