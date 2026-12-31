// Our own (odd/tasks/eq-view.md S2-S3): the EQ response curve and the graph's scales, kept free of UI so it can be tested.
using System.Globalization;
using System.Text.RegularExpressions;

namespace Gp200.Replica;

/// <summary>One bell of the curve: centre frequency in Hz, gain in the model's gain unit, quality factor.</summary>
internal readonly record struct EqPoint(double Hz, double Gain, double Q);

internal static partial class EqCurve
{
    internal const double MinHz = 20, MaxHz = 20000;
    /// <summary>Q drawn for the fixed bands of the graphic models (about one octave wide).</summary>
    internal const double GraphicQ = 1.41;

    /// <summary>
    /// Gain in dB of one analog peaking (bell) filter at <paramref name="hz"/>:
    /// H(s) = (s² + s·A/Q + 1) / (s² + s/(A·Q) + 1), s = j·f/f0, A = 10^(gain/40); |H(f0)| is exactly the band gain.
    /// </summary>
    internal static double BellDb(double hz, double centre, double gain, double q)
    {
        if (gain == 0 || centre <= 0 || q <= 0) return 0;
        double a = Math.Pow(10, gain / 40), w = hz / centre, real = 1 - w * w;
        double top = w * a / q, bottom = w / (a * q);
        return 10 * Math.Log10((real * real + top * top) / (real * real + bottom * bottom));
    }

    /// <summary>The curve at one frequency: the bells add up in dB.</summary>
    internal static double ResponseDb(double hz, IEnumerable<EqPoint> bands) => bands.Sum(b => BellDb(hz, b.Hz, b.Gain, b.Q));

    /// <summary>Global EQ cut "off" edges: Low Cut 19 and High Cut 20001 (the ends of their ranges) mean the cut is off.</summary>
    internal const double LowCutOff = 19, HighCutOff = 20001;

    internal static bool LowCutOn(double hz) => hz > LowCutOff;
    internal static bool HighCutOn(double hz) => hz < HighCutOff;

    /// <summary>
    /// Indicative slope of a cut at <paramref name="hz"/>: a 2nd-order Butterworth high-pass (<paramref name="high"/> false)
    /// or low-pass (true) at <paramref name="cutHz"/>, -3 dB at the cut and 12 dB per octave beyond it. The pedal's real
    /// slope is not documented, so this is a drawing aid, not a measurement.
    /// </summary>
    internal static double CutDb(double hz, double cutHz, bool high)
    {
        if (hz <= 0 || cutHz <= 0) return 0;
        double ratio = high ? hz / cutHz : cutHz / hz;
        return -10 * Math.Log10(1 + Math.Pow(ratio, 4));
    }

    /// <summary>The curve on <paramref name="count"/> frequencies spaced evenly on a log axis from 20 Hz to 20 kHz.</summary>
    internal static double[] Response(IReadOnlyList<EqPoint> bands, int count) => LogGrid(count).Select(hz => ResponseDb(hz, bands)).ToArray();

    internal static double[] LogGrid(int count) =>
        Enumerable.Range(0, count).Select(i => MinHz * Math.Pow(MaxHz / MinHz, count == 1 ? 0 : (double)i / (count - 1))).ToArray();

    /// <summary>Frequency of a graphic band from its parameter name ("125Hz", "1.6kHz"); null for other parameters.</summary>
    internal static double? FrequencyOf(string name)
    {
        var match = BandName().Match(name);
        if (!match.Success) return null;
        double value = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return match.Groups[2].Value.Length > 0 ? value * 1000 : value;
    }

    [GeneratedRegex(@"^\s*(\d+(?:\.\d+)?)\s*(k?)Hz\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex BandName();

    // Graph scales: x is log frequency over the plot width, y is gain over ±range around the middle.
    internal static double X(double hz, double width) => width * Math.Log(Math.Clamp(hz, MinHz, MaxHz) / MinHz) / Math.Log(MaxHz / MinHz);
    internal static double Hz(double x, double width) => width <= 0 ? MinHz : MinHz * Math.Pow(MaxHz / MinHz, x / width);
    internal static double Y(double gain, double range, double height) => height / 2 - gain / range * height / 2;
    internal static double Gain(double y, double range, double height) => height <= 0 ? 0 : (height / 2 - y) / (height / 2) * range;

    /// <summary>Clamps to [minimum, maximum] and rounds to the step counted from the minimum (as the knobs do).</summary>
    internal static float Snap(double value, double minimum, double maximum, double step)
    {
        if (double.IsNaN(value)) value = minimum;
        value = Math.Clamp(value, minimum, maximum);
        if (step > 0) value = Math.Clamp(minimum + Math.Round((value - minimum) / step) * step, minimum, maximum);
        return (float)Math.Round(value, 4) + 0f;
    }

    /// <summary>A gain as shown on the band points and nodes: "+3", "-4.5 dB", "0".</summary>
    internal static string Signed(double value, string unit = "")
    {
        string number = value.ToString("0.##", CultureInfo.InvariantCulture);
        if (value > 0) number = "+" + number;
        return unit.Length == 0 ? number : $"{number} {unit}";
    }
}
