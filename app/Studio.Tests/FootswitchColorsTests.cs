using System.Buffers.Binary;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T3 (S4, S5): the footswitch ON/OFF colors the way upstream 0.8.5 reads them. The palette is upstream's
/// (UI/FootswitchColorSettings.cs:46-48), the byte layout and the "who supports colors" rule are upstream's (Model/FootswitchColors.cs).
/// Nothing here touches MIDI: replies are built by hand.
/// </summary>
public sealed class FootswitchColorsTests
{
    // ---------- palette ----------

    [Fact]
    public void The_palette_is_the_one_upstream_defines()
    {
        // UI/FootswitchColorSettings.cs:46 LedEn, :47 LedEs, :48 LedRgb (index = the firmware's color number; Auto is 9, OFF only).
        Assert.Equal(["Default", "Off", "Red", "Green", "Yellow", "Blue", "Magenta", "Cyan", "White"], FootswitchColorCatalog.Names);
        Assert.Equal(["Por defecto", "Apagado", "Rojo", "Verde", "Amarillo", "Azul", "Magenta", "Cian", "Blanco"], FootswitchColorCatalog.SpanishNames);
        Assert.Equal(8, FootswitchColorCatalog.Switches);
        Assert.Equal(9, FootswitchColorCatalog.Auto);
        uint[] rgb = [0, 0x080b10, 0xff8077, 0x57dbb6, 0xffd568, 0x75b9ff, 0xe79be9, 0x67dcec, 0xe4ebf5];
        for (int id = 0; id < rgb.Length; id++) Assert.Equal(rgb[id], FootswitchColorCatalog.Rgb(id));
        Assert.Equal("Auto", FootswitchColorCatalog.NameOf(9));
        Assert.Equal("Red", FootswitchColorCatalog.NameOf(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => FootswitchColorCatalog.NameOf(10));
    }

    [Theory]
    [InlineData("Red", 2)]
    [InlineData("  red ", 2)]
    [InlineData("ROJO", 2)]
    [InlineData("Default", 0)]
    [InlineData("por defecto", 0)]
    [InlineData("Off", 1)]
    [InlineData("apagado", 1)]
    [InlineData("White", 8)]
    [InlineData("Cian", 7)]
    public void A_color_name_in_either_language_parses_to_its_number(string text, int id)
    {
        Assert.True(FootswitchColorCatalog.TryParse(text, out int parsed));
        Assert.Equal(id, parsed);
    }

    [Theory]
    [InlineData("Auto")] // Auto only exists as an existing OFF value; it is never a choice
    [InlineData("Orange")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_outside_the_palette_does_not_parse(string? text) => Assert.False(FootswitchColorCatalog.TryParse(text, out _));

    // ---------- pairs ----------

    static PedalFootswitchColors Pairs(params byte[] pairs) => new(pairs.Length == 8 ? pairs : [.. pairs, .. new byte[8 - pairs.Length]], 0);

    [Fact]
    public void A_pair_byte_holds_ON_in_the_low_nibble_and_OFF_in_the_high_one()
    {
        // UI/FootswitchColorSettings.cs:92 Picker("ON",0); Picker("OFF",4)
        var colors = Pairs(0x12, 0x93);
        Assert.Equal(2, colors.On(0));
        Assert.Equal(1, colors.Off(0));
        Assert.Equal(3, colors.On(1));
        Assert.Equal(9, colors.Off(1));
        Assert.True(colors.Ready);
        Assert.False(new PedalFootswitchColors(new byte[8], 2).Ready);
    }

    [Fact]
    public void With_changes_one_nibble_and_leaves_the_rest()
    {
        var colors = Pairs(0x12, 0x34);
        Assert.Equal([0x15, 0x34, 0, 0, 0, 0, 0, 0], colors.With(0, 5, null));
        Assert.Equal([0x62, 0x34, 0, 0, 0, 0, 0, 0], colors.With(0, null, 6));
        Assert.Equal([0x12, 0x87, 0, 0, 0, 0, 0, 0], colors.With(1, 7, 8));
        Assert.Equal([0x12, 0x34, 0, 0, 0, 0, 0, 0], colors.Pairs); // the original is untouched
    }

    [Fact]
    public void With_refuses_what_upstream_Request_would_refuse()
    {
        // Model/FootswitchColors.cs:11 Valid and :27-28: ON 0-8, OFF 0-9, and Auto OFF only where it already is.
        var colors = Pairs(0x12, 0x93);
        Assert.Throws<ArgumentOutOfRangeException>(() => colors.With(0, 9, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => colors.With(0, null, 9));
        Assert.Throws<ArgumentOutOfRangeException>(() => colors.With(0, -1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => colors.With(0, null, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => colors.With(8, 1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => colors.With(-1, 1, null));
        Assert.Equal(0x93, colors.With(1, 3, 9)[1]); // Auto stays where it was
        Assert.Equal(0x13, colors.With(1, 3, 1)[1]); // and can be replaced
    }

    // ---------- detection: how upstream tells 0.8.5 from 0.8.4 ----------

    static void Seal(byte[] reply)
    {
        // Model/FootswitchColors.cs:48: the sum of the 0x09, 0x10, 48 and every byte must be 0 modulo 256.
        int sum = 0x09 + 0x10 + 48;
        for (int i = 0; i < 47; i++) sum += reply[i];
        reply[47] = (byte)(-sum & 255);
    }

    /// <summary>The standard CRC-32 (IEEE) upstream uses for the revision of a table; written again here so the test does not trust the code under test.</summary>
    static uint Crc(byte[] bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((0u - (crc & 1)) & 0xedb88320u);
        }
        return ~crc;
    }

    static (WireRecord Request, WireRecord Reply) ColorReply(byte status, params byte[] pairs)
    {
        var request = UsbFootswitchColorsDevice.ReadRequest(1234);
        var b = new byte[48];
        request.Value.AsSpan(0, 13).CopyTo(b);
        b[13] = status;
        b[14] = 8;
        b[15] = 8;
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), Crc(pairs));
        pairs.CopyTo(b, 20);
        Seal(b);
        return (request, new WireRecord(0x1009, b));
    }

    /// <summary>What a pedal without colors answers to the color read: the assignment table with an error status (22 actions).</summary>
    static (WireRecord Request, WireRecord Reply) LegacyReply(byte status)
    {
        var request = UsbFootswitchColorsDevice.ReadRequest(1234);
        var b = new byte[48];
        request.Value.AsSpan(0, 13).CopyTo(b);
        b[13] = status;
        b[14] = 22;
        b[15] = 63;
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), Crc(b[20..42])); // status 2 (not 1) carries a table whose CRC is checked
        Seal(b);
        return (request, new WireRecord(0x1009, b));
    }

    [Fact]
    public void A_color_reply_means_the_pedal_has_colors()
    {
        var (request, reply) = ColorReply(0, 0x12, 0x93, 0, 0, 0, 0, 0, 0x08);
        var colors = UsbFootswitchColorsDevice.Decode(reply, request);
        Assert.NotNull(colors);
        Assert.Equal(0, colors.Status);
        Assert.True(colors.Ready);
        Assert.Equal([0x12, 0x93, 0, 0, 0, 0, 0, 0x08], colors.Pairs);
        Assert.NotNull(colors.Source);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_legacy_assignment_error_means_the_pedal_has_no_colors(byte status)
    {
        // Model/FootswitchColors.cs:40-44: an SFU2 assignment-only firmware (Custom 0.8.4) answers with status 1 or 2 and 22 actions.
        var (request, reply) = LegacyReply(status);
        Assert.Null(UsbFootswitchColorsDevice.Decode(reply, request));
    }

    [Fact]
    public void A_busy_color_reply_is_supported_but_not_ready()
    {
        // UI/FootswitchColorSettings.cs:35-37: status other than 0 = "LED colors unavailable. Close LED Colors on the pedal".
        var (request, reply) = ColorReply(3, 0, 0, 0, 0, 0, 0, 0, 0);
        var colors = UsbFootswitchColorsDevice.Decode(reply, request);
        Assert.NotNull(colors);
        Assert.Equal(3, colors.Status);
        Assert.False(colors.Ready);
    }

    [Fact]
    public void A_color_reply_with_a_bad_CRC_is_an_error_not_a_yes_or_a_no()
    {
        var (request, reply) = ColorReply(0, 0x12, 0, 0, 0, 0, 0, 0, 0);
        reply.Value[16] ^= 0xff;
        Seal(reply.Value);
        Assert.Throws<InvalidDataException>(() => UsbFootswitchColorsDevice.Decode(reply, request));
    }
}
