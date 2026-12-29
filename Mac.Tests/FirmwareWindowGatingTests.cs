using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;
using static Gp200.Replica.SettingsAreaTests;

namespace Gp200.Replica;

/// <summary>odd/tasks/firmware-detection.md S2, S3: the editor window applies a detection to the rail, status and restart prompt.</summary>
[Collection("UiLanguage")]
public sealed class FirmwareWindowGatingTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Path.Combine(Path.GetTempPath(), "gp200-fwwin-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    (EditorWindow Window, FirmwareSessionTests.FakeEnvironment Env) Open(bool catalogMx42)
    {
        MacText.SetLanguage("es", persist: false);
        var env = new FirmwareSessionTests.FakeEnvironment { CatalogIsMx42 = catalogMx42 };
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Firmware = new FirmwareSession(env, new DeviceProfileStore(Path.Combine(folder, "device-profile.json")));
        window.Show();
        return (window, env);
    }

    [AvaloniaFact]
    public void Rail_entries_are_disabled_with_the_reason_when_custom_is_not_detected()
    {
        var (window, _) = Open(catalogMx42: false);
        foreach (var key in new[] { "Mx42NamWindow", "FxLabWindow", "DrumGridWindow" })
            Assert.True(window.RailButtonForTest(key).IsEnabled);
        window.ApplyFirmwareForTest(DetectedFirmware.NotDetected("La pedalera no respondió a HELLO.", []));
        foreach (var key in new[] { "Mx42NamWindow", "FxLabWindow", "DrumGridWindow" })
        {
            var button = window.RailButtonForTest(key);
            Assert.False(button.IsEnabled);
            Assert.Equal("Custom no detectado: no disponible con este firmware.", ToolTip.GetTip(button));
        }
        // Native areas stay available on any firmware.
        foreach (var key in new[] { "IrWindow", "SnapToneImportWindow", "SceneFootswitchSettings", "SettingsWindow", "DeviceProfilePanel" })
            Assert.True(window.RailButtonForTest(key).IsEnabled);
        Assert.Contains("Firmware: Custom no detectado", Named<TextBlock>(window, "StatusRight").Text);
        Assert.False(Named<Button>(window, "RestartNow").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void A_custom_pedal_enables_its_areas_by_capability()
    {
        var (window, _) = Open(catalogMx42: true);
        window.ApplyFirmwareForTest(DetectedFirmware.Custom(FirmwareFlags.PresetAdmission | FirmwareFlags.NamNames, 1024, false, fxLab: true, 7, []));
        Assert.True(window.RailButtonForTest("FxLabWindow").IsEnabled);
        Assert.True(window.RailButtonForTest("Mx42NamWindow").IsEnabled);
        var drums = window.RailButtonForTest("DrumGridWindow");
        Assert.False(drums.IsEnabled);
        Assert.Equal("El firmware Custom detectado no anuncia esta función.", ToolTip.GetTip(drums));
        Assert.False(window.SupportsBankMoveForTest);
        Assert.Contains("Firmware Custom", Named<TextBlock>(window, "StatusRight").Text);
        window.Close();
    }

    [AvaloniaFact]
    public void A_mismatch_shows_reiniciar_ahora_and_it_restarts_the_app()
    {
        var (window, env) = Open(catalogMx42: false);
        window.ApplyFirmwareForTest(DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission, 1024, true, true, 7, []));
        Assert.Equal([true], env.Written);
        var restart = Named<Button>(window, "RestartNow");
        Assert.True(restart.IsVisible);
        Assert.False(window.SupportsBankMoveForTest);
        Assert.False(window.RailButtonForTest("FxLabWindow").IsEnabled);
        Assert.Equal("Reinicia la app para activar las funciones Custom.", ToolTip.GetTip(window.RailButtonForTest("FxLabWindow")));
        Click(window, "RestartNow");
        Assert.Equal(1, env.Restarts);
        window.Close();
    }
}
