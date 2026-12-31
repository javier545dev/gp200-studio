// Our own (odd/tasks/firmware-0.8.5.md T3, S4/S5): the footswitch ON/OFF LED colors Custom 0.8.5 stores on the pedal. Upstream owns the
// wire (FootswitchColors: SFU2 op 2 read, op 3 write, revision CRC, backup and readback) and the palette lives in the WPF settings
// window we do not compile; this file is the UI-free layer the Footswitch area and the gateway share. Nothing here opens MIDI except
// UsbFootswitchColorsDevice.

namespace Gp200.Replica;

/// <summary>The firmware's footswitch LED palette, as upstream defines it (UI/FootswitchColorSettings.cs:46-48).</summary>
internal static class FootswitchColorCatalog
{
    /// <summary>FS1-FS8: one ON and one OFF color each, shared by every footswitch mode (Model/FootswitchColors.cs:8 Count).</summary>
    internal const int Switches = 8;

    /// <summary>OFF only: the pedal's automatic OFF color. It can be kept where it is, never chosen (Model/FootswitchColors.cs:27-28).</summary>
    internal const int Auto = 9;

    /// <summary>The 9 choosable colors by firmware number (0 = the pedal's default); English names are what the gateway reports.</summary>
    internal static IReadOnlyList<string> Names { get; } = ["Default", "Off", "Red", "Green", "Yellow", "Blue", "Magenta", "Cyan", "White"];

    /// <summary>Upstream's Spanish names, the source strings the Footswitch area translates through MacText.</summary>
    internal static IReadOnlyList<string> SpanishNames { get; } = ["Por defecto", "Apagado", "Rojo", "Verde", "Amarillo", "Azul", "Magenta", "Cian", "Blanco"];

    static readonly uint[] Swatches = [0, 0x080b10, 0xff8077, 0x57dbb6, 0xffd568, 0x75b9ff, 0xe79be9, 0x67dcec, 0xe4ebf5];

    /// <summary>The swatch (0xRRGGBB) of a color; 0 = no fill (Default and Auto draw an empty ring).</summary>
    internal static uint Rgb(int id) => id is >= 0 and < 9 ? Swatches[id] : 0;

    internal static string NameOf(int id) =>
        id == Auto ? "Auto" : id is >= 0 and < 9 ? Names[id] : throw new ArgumentOutOfRangeException(nameof(id));

    /// <summary>One of the 9 colors in English or Spanish, case-insensitive, outer spaces ignored. "Auto" is not a choice.</summary>
    internal static bool TryParse(string? text, out int id)
    {
        id = -1;
        string trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0) return false;
        for (int i = 0; i < Names.Count; i++)
        {
            if (!Names[i].Equals(trimmed, StringComparison.OrdinalIgnoreCase) && !SpanishNames[i].Equals(trimmed, StringComparison.OrdinalIgnoreCase)) continue;
            id = i;
            return true;
        }
        return false;
    }
}

/// <summary>
/// The 8 color pairs as the pedal reports them: one byte per footswitch, ON in the low nibble and OFF in the high one (UI/FootswitchColorSettings.cs:92).
/// <paramref name="Status"/> 0 = ready; anything else means LED Colors is open on the pedal. <paramref name="Source"/> is upstream's own record
/// (its revision guards the write); tests leave it null.
/// </summary>
internal sealed record PedalFootswitchColors(byte[] Pairs, int Status, FootswitchColors? Source = null)
{
    internal bool Ready => Status == 0 && Pairs.Length == FootswitchColorCatalog.Switches;
    internal int On(int footswitch) => Pairs[footswitch] & 15;
    internal int Off(int footswitch) => Pairs[footswitch] >> 4;

    /// <summary>
    /// A copy of the pairs with one footswitch's ON and/or OFF changed. Refuses what upstream's write refuses: ON above White, OFF above Auto,
    /// and Auto OFF anywhere it is not already (Model/FootswitchColors.cs:11, :27-28).
    /// </summary>
    internal byte[] With(int footswitch, int? on, int? off)
    {
        if (footswitch < 0 || footswitch >= FootswitchColorCatalog.Switches || footswitch >= Pairs.Length) throw new ArgumentOutOfRangeException(nameof(footswitch));
        var pairs = (byte[])Pairs.Clone();
        int newOn = on ?? On(footswitch), newOff = off ?? Off(footswitch);
        if (newOn is < 0 or > 8) throw new ArgumentOutOfRangeException(nameof(on));
        if (newOff is < 0 or > FootswitchColorCatalog.Auto || newOff == FootswitchColorCatalog.Auto && Off(footswitch) != FootswitchColorCatalog.Auto)
            throw new ArgumentOutOfRangeException(nameof(off));
        pairs[footswitch] = (byte)(newOff << 4 | newOn);
        return pairs;
    }
}

/// <summary>The pedal's footswitch colors. <c>ReadAsync</c> is null when the firmware has none (Custom 0.8.4); a write is never retried.</summary>
internal interface IFootswitchColorsDevice
{
    Task<PedalFootswitchColors?> ReadAsync();
    Task<PedalFootswitchColors> ApplyAsync(PedalFootswitchColors before, byte[] pairs);
}

/// <summary>
/// Production: upstream FootswitchColors over the live session, under the app's operation gate. Upstream decides who has colors
/// (Model/FootswitchColors.cs:40-44): a color reply = yes; the legacy assignment error (22 actions, status 1 or 2) = no; anything malformed throws.
/// Callers ask only after a valid 22-action Scene FS table on a universal pedal, as UI/FootswitchColorSettings.cs:28 does.
/// </summary>
internal sealed class UsbFootswitchColorsDevice : IFootswitchColorsDevice
{
    public async Task<PedalFootswitchColors?> ReadAsync() => await FootswitchColors.ReadAsync() is { } colors ? Wrap(colors) : null;

    /// <summary>
    /// The whole upstream rule for callers that have not read the Scene FS table (the gateway): nothing is sent unless the pedal has universal scenes
    /// and answers a ready 22-assignment Scene FS table (UI/FootswitchColorSettings.cs:28); then the color read decides.
    /// </summary>
    public async Task<PedalFootswitchColors?> ReadWhenSupportedAsync()
    {
        if (!Mx42SceneUsb.Universal) return null;
        try
        {
            var table = await SceneFootswitchProtocol.ReadAsync();
            if (table is not { Status: 0, Actions.Length: 22 }) return null;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException or NotSupportedException) { return null; }
        return await ReadAsync();
    }

    public async Task<PedalFootswitchColors> ApplyAsync(PedalFootswitchColors before, byte[] pairs)
    {
        var source = before.Source ?? throw new InvalidOperationException(MacText.T("Los colores de footswitch no se leyeron de la GP-200."));
        return Wrap(await FootswitchColors.ApplyAsync(source, pairs));
    }

    /// <summary>The read request for <paramref name="nonce"/> (upstream's own), for tests that answer it by hand.</summary>
    internal static WireRecord ReadRequest(uint nonce) => FootswitchColors.Request(nonce);

    /// <summary>Upstream's reading of one reply: null = the pedal answered like a firmware without colors.</summary>
    internal static PedalFootswitchColors? Decode(WireRecord reply, WireRecord request) =>
        FootswitchColors.Decode(reply, request) is { } colors ? Wrap(colors) : null;

    static PedalFootswitchColors Wrap(FootswitchColors colors) => new(colors.Pairs, colors.Status, colors);
}
