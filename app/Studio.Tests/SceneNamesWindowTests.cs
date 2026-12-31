using Avalonia.Headless.XUnit;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T2 (S3, S5): the window refuses a scene rename before sending anything unless the detection says the pedal
/// stores scene names (Custom 0.8.5) and a live session drives the bar. A fake names device records every call; nothing opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class SceneNamesWindowTests : IDisposable
{
    readonly string original = UiText.Language;
    readonly string folder = Path.Combine(Path.GetTempPath(), "gp200-namesw-" + Guid.NewGuid().ToString("N"));
    public void Dispose()
    {
        UiText.Language = original;
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    const uint Flags = FirmwareFlags.SceneSnapshot | FirmwareFlags.SceneRestore | FirmwareFlags.PresetAdmission;

    (EditorWindow Window, SceneNamesTests.FakeNamesDevice Device) Open(bool? sceneNames)
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Firmware = new FirmwareSession(new FirmwareSessionTests.FakeEnvironment { CatalogIsMx42 = true }, new DeviceProfileStore(Path.Combine(folder, "device-profile.json")));
        window.Show();
        window.ApplyFirmwareForTest(DetectedFirmware.Custom(Flags, 1024, true, true, 7, [], sceneNames));
        var device = new SceneNamesTests.FakeNamesDevice();
        window.SceneNamesFactory = () => device;
        window.ConfirmSceneNameForTest = _ => Task.FromResult(true);
        return (window, device);
    }

    [AvaloniaFact]
    public async Task On_0_8_4_a_rename_is_refused_with_the_reason_and_nothing_is_sent()
    {
        var (window, device) = Open(sceneNames: false);
        var error = await Assert.ThrowsAsync<NotSupportedException>(() => window.RenameSceneForTestAsync(1, 3));
        Assert.Equal("Los nombres de escena necesitan el firmware Custom 0.8.5.", error.Message);
        Assert.Empty(device.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task On_0_8_5_without_a_live_session_the_rename_waits_and_sends_nothing()
    {
        var (window, device) = Open(sceneNames: true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => window.RenameSceneForTestAsync(1, 3));
        Assert.Contains("Espera", error.Message);
        Assert.Empty(device.Calls);
        window.Close();
    }
}
