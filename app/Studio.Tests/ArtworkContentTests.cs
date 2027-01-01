using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Xunit;
using Xunit.Abstractions;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-effect-artwork.md S6: the content box of a picture (transparent and near-white margins ignored), computed once
/// per decoded image and cached, and the Uniform ("contain") placement that never crops.
/// </summary>
public sealed class ArtworkContentTests(ITestOutputHelper output) : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), $"gp200-artwork-content-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
    }

    // ── synthetic pixels: BGRA, 4 bytes per pixel ────────────────────────────────────────────────────────────────────

    sealed class Pixels(int width, int height, (byte R, byte G, byte B, byte A) fill)
    {
        internal int Width => width;
        internal int Height => height;
        internal byte[] Data { get; } = Make(width, height, fill);

        static byte[] Make(int w, int h, (byte R, byte G, byte B, byte A) c)
        {
            var data = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++) { data[i * 4] = c.B; data[i * 4 + 1] = c.G; data[i * 4 + 2] = c.R; data[i * 4 + 3] = c.A; }
            return data;
        }

        internal Pixels Rect(int x, int y, int w, int h, (byte R, byte G, byte B, byte A) c)
        {
            for (int yy = y; yy < y + h; yy++)
                for (int xx = x; xx < x + w; xx++)
                {
                    int i = (yy * width + xx) * 4;
                    Data[i] = c.B; Data[i + 1] = c.G; Data[i + 2] = c.R; Data[i + 3] = c.A;
                }
            return this;
        }

        internal ArtworkContent Measure() => ArtworkContent.Measure(Data, width, height, width * 4);
    }

    static readonly (byte R, byte G, byte B, byte A) Clear = (0, 0, 0, 0), White = (255, 255, 255, 255), Almost = (250, 250, 248, 255),
        Dark = (40, 44, 52, 255), Red = (200, 40, 30, 255);

    static void AssertBoxAround(ArtworkContent box, double x, double y, double w, double h, double slack = 0.05)
    {
        // the box holds the whole device ...
        Assert.True(box.X <= x + 1e-9 && box.Y <= y + 1e-9 && box.X + box.Width >= x + w - 1e-9 && box.Y + box.Height >= y + h - 1e-9,
            $"box {box} does not hold the device ({x}, {y}, {w}, {h})");
        // ... and hugs it (a few percent of breathing room at most)
        Assert.True(box.X >= x - slack && box.Y >= y - slack && box.X + box.Width <= x + w + slack && box.Y + box.Height <= y + h + slack,
            $"box {box} is looser than {slack} around ({x}, {y}, {w}, {h})");
    }

    [Fact]
    public void Transparent_margins_are_ignored_and_the_picture_is_not_a_white_one()
    {
        var image = new Pixels(200, 100, Clear).Rect(40, 20, 100, 50, Dark); // 0.2..0.7 x 0.2..0.7
        var box = image.Measure();
        AssertBoxAround(box, 0.2, 0.2, 0.5, 0.5);
        Assert.False(box.WhiteBackground);
    }

    [Fact]
    public void White_and_near_white_margins_are_ignored_and_the_picture_is_flagged_as_white_background()
    {
        var image = new Pixels(200, 100, White).Rect(20, 10, 160, 80, Almost).Rect(60, 30, 100, 40, Dark); // off-white frame, then the device
        var box = image.Measure();
        AssertBoxAround(box, 0.3, 0.3, 0.5, 0.4);
        Assert.True(box.WhiteBackground);
    }

    [Fact]
    public void A_white_face_inside_the_device_is_kept_when_the_outline_is_dark()
    {
        var image = new Pixels(200, 100, White).Rect(50, 20, 100, 60, Dark).Rect(54, 24, 92, 52, White); // outline 4 px, white face inside
        var box = image.Measure();
        AssertBoxAround(box, 0.25, 0.2, 0.5, 0.6);
        Assert.True(box.WhiteBackground);
    }

    [Fact]
    public void A_picture_without_margins_keeps_its_whole_area()
    {
        var box = new Pixels(120, 60, Dark).Measure();
        Assert.Equal(ArtworkContent.Full, box);
        Assert.Equal((0, 0, 1, 1), (box.X, box.Y, box.Width, box.Height));
        // a device that reaches the edges on two sides only crops the other two
        var half = new Pixels(200, 100, Clear).Rect(0, 0, 100, 100, Red).Measure();
        Assert.Equal(0, half.X, 3);
        Assert.Equal(0, half.Y, 3);
        Assert.InRange(half.Width, 0.5, 0.56);
        Assert.Equal(1, half.Height, 3);
    }

    [Fact]
    public void A_white_device_on_a_transparent_background_counts_as_content()
    {
        var image = new Pixels(200, 100, Clear).Rect(60, 20, 80, 60, White);
        var box = image.Measure();
        AssertBoxAround(box, 0.3, 0.2, 0.4, 0.6);
        Assert.False(box.WhiteBackground);
    }

    [Fact]
    public void An_empty_all_transparent_or_all_white_picture_falls_back_to_the_whole_area()
    {
        Assert.Equal(ArtworkContent.Full, new Pixels(64, 32, Clear).Measure());
        Assert.Equal(ArtworkContent.Full with { WhiteBackground = true }, new Pixels(64, 32, White).Measure());
        Assert.Equal(ArtworkContent.Full, ArtworkContent.Measure([], 0, 0, 0));
        Assert.Equal(ArtworkContent.Full, ArtworkContent.Measure(new byte[8], 16, 16, 64)); // a buffer that is too short is not read
    }

    // ── Uniform placement ──────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(76, 58, 500, 400)]   // chain card area, wide device
    [InlineData(76, 58, 200, 400)]   // tall device
    [InlineData(40, 24, 1148, 580)]  // picker thumbnail, whole upstream picture
    [InlineData(240, 150, 300, 300)] // inspector tile
    [InlineData(10, 10, 1, 1)]
    public void Uniform_placement_keeps_the_whole_crop_inside_the_area_centred_and_undistorted(double areaW, double areaH, double cropW, double cropH)
    {
        var area = new Size(areaW, areaH);
        var placed = ArtworkImage.Place(area, new Size(cropW, cropH));
        Assert.True(new Rect(area).Contains(placed) || placed.Right <= areaW + 1e-9 && placed.Bottom <= areaH + 1e-9 && placed.X >= -1e-9 && placed.Y >= -1e-9, $"{placed} leaves {area}");
        Assert.Equal(cropW / cropH, placed.Width / placed.Height, 6); // not distorted
        Assert.Equal(areaW / 2, placed.X + placed.Width / 2, 6);      // centred
        Assert.Equal(areaH / 2, placed.Y + placed.Height / 2, 6);
        bool touchesSides = Math.Abs(placed.Width - areaW) < 1e-6, touchesTopBottom = Math.Abs(placed.Height - areaH) < 1e-6;
        Assert.True(touchesSides || touchesTopBottom, "a contain fit uses the whole width or the whole height");
        Assert.True(placed.Width <= areaW + 1e-9 && placed.Height <= areaH + 1e-9);
    }

    [Fact]
    public void Placing_in_an_empty_area_or_an_empty_crop_gives_an_empty_rectangle()
    {
        Assert.Equal(default, ArtworkImage.Place(new Size(0, 50), new Size(10, 10)));
        Assert.Equal(default, ArtworkImage.Place(new Size(50, 50), new Size(0, 10)));
    }

    [Theory]
    [InlineData(0, 0, 1.0, 1, 384)]      // not laid out yet: a middle step
    [InlineData(40, 24, 0.86, 2, 192)]   // thumbnail on a retina screen
    [InlineData(76, 58, 0.9, 2, 192)]    // chain card
    [InlineData(76, 58, 0.3, 2, 576)]    // a small device in a big picture needs more pixels of the file
    [InlineData(240, 120, 0.5, 1, 576)]
    [InlineData(1000, 500, 0.5, 2, 1148)] // never past the upstream width
    public void The_picture_is_decoded_at_the_smallest_step_that_keeps_the_crop_sharp(double width, double height, double cropWidth, double scaling, int expected)
    {
        Assert.Equal(expected, ArtworkImage.WantedWidth(new Size(width, height), cropWidth, scaling));
    }

    [Fact]
    public void A_neighbouring_step_never_triggers_another_decode_but_a_large_change_does()
    {
        Assert.True(ArtworkImage.NeedsDecode(0, 384));
        Assert.True(ArtworkImage.NeedsDecode(288, 384)); // would be upscaled
        Assert.False(ArtworkImage.NeedsDecode(576, 384));
        Assert.False(ArtworkImage.NeedsDecode(384, 384));
        Assert.True(ArtworkImage.NeedsDecode(1148, 384));
    }

    // ── real decoding: the box is measured once per file and cached ─────────────────────────────────────────────────────

    static async Task OnSkia(Action action)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(SkiaApp));
        await session.Dispatch(() => { action(); return 0; }, CancellationToken.None);
    }

    static AlgorithmInfo Model(string module, string name) => new(module, 1, name, [], null);

    string Picture(EffectArtwork service, AlgorithmInfo model, Func<int, int, (byte R, byte G, byte B, byte A)> pixel, int width = 400, int height = 200)
    {
        var path = Path.Combine(service.Root, EffectArtwork.RelativePath(model)!);
        return TestPng.WriteRgba(path, width, height, pixel);
    }

    [Fact]
    public async Task The_content_box_of_a_decoded_file_is_measured_once_and_cached_until_the_folder_changes()
    {
        var service = new EffectArtwork(Path.Combine(temp, "root"), new EffectArtworkPreferences(Path.Combine(temp, "p.json")));
        var model = Model("AMP", "Boxed");
        // transparent frame, a red device over x 100..299 (0.25..0.75), y 50..149 (0.25..0.75)
        var path = Picture(service, model, (x, y) => x is >= 100 and < 300 && y is >= 50 and < 150 ? Red : Clear);
        await OnSkia(() =>
        {
            var box = service.ContentOf(path);
            output.WriteLine(box.ToString());
            AssertBoxAround(box, 0.25, 0.25, 0.5, 0.5, 0.04);
            Assert.False(box.WhiteBackground);
            Assert.Equal(1, service.ContentMeasured);
            Assert.Equal(box, service.ContentOf(model));
            Assert.Equal(box, service.ContentOf(path));
            Assert.Equal(1, service.ContentMeasured); // not decoded or measured again
            service.SetOwnFolder(null);
            Assert.Equal(box, service.ContentOf(path));
            Assert.Equal(2, service.ContentMeasured); // the folder setting dropped the cache
        });
    }

    [Fact]
    public async Task A_white_background_file_is_cropped_to_the_device_and_flagged_and_an_unreadable_one_gets_the_whole_area()
    {
        var service = new EffectArtwork(Path.Combine(temp, "root"), new EffectArtworkPreferences(Path.Combine(temp, "p.json")));
        var white = Picture(service, Model("DST", "WhiteBg"), (x, y) => x is >= 120 and < 280 && y is >= 40 and < 160 ? Dark : White);
        var junk = Path.Combine(temp, "junk.png");
        File.WriteAllText(junk, "not a png");
        await OnSkia(() =>
        {
            var box = service.ContentOf(white);
            AssertBoxAround(box, 0.3, 0.2, 0.4, 0.6, 0.04);
            Assert.True(box.WhiteBackground);
            Assert.Equal(ArtworkContent.Full, service.ContentOf(junk));
            Assert.Equal(ArtworkContent.Full, service.ContentOf(Path.Combine(temp, "missing.png")));
            Assert.Equal(ArtworkContent.Full, service.ContentOf((AlgorithmInfo?)null));
        });
    }

    [Fact]
    public async Task The_image_control_draws_the_whole_crop_inside_its_area_and_never_crops_it()
    {
        var service = new EffectArtwork(Path.Combine(temp, "root"), new EffectArtworkPreferences(Path.Combine(temp, "p.json")));
        var model = Model("CAB", "Device");
        // a wide device (0.1..0.9 x 0.4..0.6 of the picture) on transparent margins
        Picture(service, model, (x, y) => x is >= 40 and < 360 && y is >= 80 and < 120 ? Red : Clear);
        await OnSkia(() =>
        {
            foreach (var (w, h) in new[] { (76.0, 58.0), (40.0, 24.0), (240.0, 150.0), (60.0, 200.0) })
            {
                var image = ArtworkImage.Create(service, model, new Size(w, h), 2)!;
                Assert.NotNull(image);
                image.Measure(new Size(w, h));
                image.Arrange(new Rect(0, 0, w, h));
                var bitmap = image.Picture;
                // the source rectangle is the whole content box in pixels of the decoded bitmap, so no part of the device is left out
                var box = image.Content;
                Assert.Equal(box.X * bitmap.PixelSize.Width, image.SourceRect.X, 3);
                Assert.Equal(box.Width * bitmap.PixelSize.Width, image.SourceRect.Width, 3);
                Assert.Equal(box.Height * bitmap.PixelSize.Height, image.SourceRect.Height, 3);
                // and it is drawn inside the area, with the box's own aspect ratio
                var placed = image.Placement;
                Assert.True(placed.X >= -1e-6 && placed.Y >= -1e-6 && placed.Right <= w + 1e-6 && placed.Bottom <= h + 1e-6, $"{placed} leaves {w}x{h}");
                Assert.Equal(image.SourceRect.Width / image.SourceRect.Height, placed.Width / placed.Height, 3);
                Assert.True(placed.Width > 0 && placed.Height > 0);
            }
        });
    }

    [Fact]
    public async Task A_model_without_a_file_has_no_image_and_the_image_keeps_its_picture_when_a_later_decode_fails()
    {
        var service = new EffectArtwork(Path.Combine(temp, "root"), new EffectArtworkPreferences(Path.Combine(temp, "p.json")));
        var model = Model("AMP", "Fragile");
        var path = Picture(service, model, (x, y) => Red);
        await OnSkia(() =>
        {
            Assert.Null(ArtworkImage.Create(service, Model("AMP", "Missing"), new Size(76, 58)));
            Assert.Null(ArtworkImage.Create(service, null, new Size(76, 58)));
            var image = ArtworkImage.Create(service, model, new Size(76, 58), 1)!;
            var before = image.Picture;
            int decoded = image.DecodedWidth;
            File.Delete(path);
            service.SetOwnFolder(null); // forget the cached bitmaps so the next decode really reads the (now missing) file
            image.Fit(new Size(900, 500), 2);
            Assert.Same(before, image.Picture);
            Assert.Equal(decoded, image.DecodedWidth);
        });
    }
}
