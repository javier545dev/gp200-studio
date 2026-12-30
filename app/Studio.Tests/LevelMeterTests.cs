using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Redesign T7 (odd/tasks/ui-redesign.md S10): input/output level from the GP-200 USB audio.</summary>
[Collection("UiLanguage")]
public sealed class LevelMeterTests
{
    const string Listing = """
        [AVFoundation indev @ 0x1] AVFoundation video devices:
        [AVFoundation indev @ 0x1] [0] Cámara de MacBook Pro  [uid:6C70]
        [AVFoundation indev @ 0x1] AVFoundation audio devices:
        [AVFoundation indev @ 0x1] [0] Micrófono del MacBook Pro  [uid:BuiltInMicrophoneDevice]
        [AVFoundation indev @ 0x1] [1] GP-200  [uid:AppleUSBAudioEngine:Valeton:GP-200]
        """;

    [Fact]
    public void The_gp200_audio_input_is_found_in_the_avfoundation_list()
    {
        Assert.Equal(1, UsbAudioMeter.FindDevice(Listing));
        Assert.Null(UsbAudioMeter.FindDevice(Listing.Replace("GP-200  [uid:Apple", "Other  [uid:Apple")));
        // Video devices with the same name never count; only the audio section is searched.
        Assert.Null(UsbAudioMeter.FindDevice("[x] AVFoundation video devices:\n[x] [3] GP-200 [uid:v]\n[x] AVFoundation audio devices:\n[x] [0] Mic [uid:m]"));
        // Older ffmpeg builds print no [uid:...] suffix.
        Assert.Equal(1, UsbAudioMeter.FindDevice("[x] AVFoundation audio devices:\n[x] [0] Mic\n[x] [1] GP-200\n"));
    }

    [Fact]
    public void Levels_are_the_peak_of_each_channel_in_dbfs()
    {
        // Interleaved stereo f32: left peaks at 0.5 (-6 dBFS), right at 0.1 (-20 dBFS).
        float[] samples = [0.1f, 0.05f, -0.5f, -0.1f, 0.25f, 0.02f];
        var (left, right) = UsbAudioMeter.PeakDb(samples);
        Assert.Equal(-6.02, left, 1);
        Assert.Equal(-20.0, right, 1);
        var (silentL, silentR) = UsbAudioMeter.PeakDb([0f, 0f]);
        Assert.Equal(UsbAudioMeter.FloorDb, silentL);
        Assert.Equal(UsbAudioMeter.FloorDb, silentR);
    }

    [AvaloniaFact]
    public void Without_usb_audio_the_meters_say_so()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        var meters = window.GetVisualDescendants().OfType<LevelMeter>().ToList();
        // Artboard: a meter over each jack. The GP-200 gives one stereo pair over USB, shown at SALIDA; ENTRADA stays empty.
        Assert.Equal(2, meters.Count);
        Assert.All(meters, m => Assert.False(m.HasSignal));
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Niveles E/S: sin audio USB", texts);
        window.Close();
    }

    [AvaloniaFact]
    public void A_level_update_moves_the_bars()
    {
        var meter = new LevelMeter();
        meter.SetLevels(-6, -20);
        Assert.True(meter.HasSignal);
        Assert.True(meter.LeftFill > meter.RightFill);
        Assert.InRange(meter.LeftFill, 0, 1);
    }

    [Fact]
    public void A_disconnect_during_device_listing_never_starts_the_capture()
    {
        int launched = 0;
        UsbAudioMeter? meter = null;
        meter = new UsbAudioMeter(
            listDevices: () => { meter!.Dispose(); return "[x] AVFoundation audio devices:\n[x] [1] GP-200\n"; },
            launch: _ => { launched++; return null; });
        Assert.False(meter.Start((_, _) => { }));
        Assert.Equal(0, launched);
    }
}
