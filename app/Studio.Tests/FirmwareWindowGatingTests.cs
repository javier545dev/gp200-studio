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
        var questions = new List<string>();
        window.ConfirmRestartForTest = question => { questions.Add(question); return Task.FromResult(true); };
        window.LiveReleased += () => env.Log.Add("release");
        Click(window, "RestartNow");
        Assert.Equal(["¿Reiniciar el editor para aplicar el firmware detectado?"], questions);
        // The live session is released before the new process starts, then this one shuts down.
        Assert.Equal(["release", "relaunch", "shutdown"], env.Log);
        window.Close();
    }

    static readonly DetectedFirmware Hello = DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot, 1024, true, true, 7, []);
    const string Busy = "No se puede reiniciar mientras hay una operación con la pedalera en curso.";

    (EditorWindow Window, FirmwareSessionTests.FakeEnvironment Env, List<string> Asked) OpenPending()
    {
        var (window, env) = Open(catalogMx42: false);
        window.ApplyFirmwareForTest(Hello);
        var asked = new List<string>();
        window.ConfirmRestartForTest = question => { asked.Add("confirm"); return Task.FromResult(true); };
        window.AskUnsavedForTest = () => { asked.Add("unsaved"); return Task.FromResult(EditorWindow.UnsavedChoice.Cancel); };
        window.LiveReleased += () => env.Log.Add("release");
        return (window, env, asked);
    }

    [AvaloniaTheory]
    [InlineData("bank")]
    [InlineData("edit")]
    [InlineData("polling")]
    [InlineData("scenes")]
    public void A_restart_is_refused_while_the_pedal_is_busy(string source)
    {
        var (window, env, asked) = OpenPending();
        window.SetBusyForTest(
            liveBusy: source == "bank",
            polling: source == "polling",
            sceneStatusPolling: source == "scenes",
            pendingEdit: source == "edit" ? new PresetDocument(window.CurrentDocument!.ToBytes()) : null);
        Click(window, "RestartNow");
        Assert.Empty(asked);
        Assert.Empty(env.Log);
        Assert.Equal(Busy, Named<TextBlock>(window, "StatusText").Text);
        window.SetBusyForTest();
        window.Close();
    }

    sealed class BusyArea(string key) : AreaView(key, "", 600, 400)
    {
        internal override bool IsBusy => true;
    }

    [AvaloniaFact]
    public async Task A_restart_is_refused_while_an_area_writes_to_the_pedal()
    {
        var (window, env, asked) = OpenPending();
        window.AreaFactoryForTest = key => new BusyArea(key);
        Assert.True(await window.NavigateAsync("SettingsWindow"));
        await window.RestartAsync();
        Assert.Empty(asked);
        Assert.Empty(env.Log);
        Assert.Equal(Busy, Named<TextBlock>(window, "StatusText").Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Declining_the_confirmation_does_nothing()
    {
        var (window, env, asked) = OpenPending();
        window.ConfirmRestartForTest = _ => { asked.Add("confirm"); return Task.FromResult(false); };
        Click(window, "RestartNow");
        Assert.Equal(["confirm"], asked);
        Assert.Empty(env.Log);
        Assert.True(Named<Button>(window, "RestartNow").IsVisible);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Cancel")]
    [InlineData("Discard")]
    [InlineData("Save")]
    public async Task Unsaved_changes_offer_save_discard_or_cancel_before_the_confirmation(string choiceName)
    {
        var choice = Enum.Parse<EditorWindow.UnsavedChoice>(choiceName);
        var (window, env, asked) = OpenPending();
        window.SavePathForTest = Path.Combine(folder, "saved.prst");
        Directory.CreateDirectory(folder);
        window.AskUnsavedForTest = () => { asked.Add("unsaved"); return Task.FromResult(choice); };
        var knob = window.FirstKnob!;
        knob.Value = knob.Value + 1 <= knob.Maximum ? knob.Value + 1 : knob.Value - 1;
        window.UpdateLayout();
        Assert.Equal("Sin guardar", Named<TextBlock>(window, "SaveChip").Text);
        await window.RestartAsync();
        if (choice == EditorWindow.UnsavedChoice.Cancel)
        {
            Assert.Equal(["unsaved"], asked);
            Assert.Empty(env.Log);
        }
        else
        {
            Assert.Equal(["unsaved", "confirm"], asked);
            Assert.Equal(["release", "relaunch", "shutdown"], env.Log);
        }
        Assert.Equal(choice == EditorWindow.UnsavedChoice.Save, File.Exists(Path.Combine(folder, "saved.prst")));
        window.Close();
    }

    [AvaloniaFact]
    public void A_saved_document_skips_the_unsaved_prompt()
    {
        var (window, env, asked) = OpenPending();
        Click(window, "RestartNow");
        Assert.Equal(["confirm"], asked);
        Assert.Equal(["release", "relaunch", "shutdown"], env.Log);
        window.Close();
    }

    [AvaloniaFact]
    public void Not_detected_on_an_mx42_catalog_shows_custom_no_detectado_without_a_restart()
    {
        var (window, env) = Open(catalogMx42: true);
        window.ApplyFirmwareForTest(DetectedFirmware.NotDetected("La pedalera no respondió a HELLO.", []));
        Assert.Empty(env.Written);
        Assert.False(Named<Button>(window, "RestartNow").IsVisible);
        Assert.Contains("Custom no detectado", Named<TextBlock>(window, "StatusRight").Text);
        window.Close();
    }
}
