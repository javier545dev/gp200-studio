using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;

namespace Gp200.Replica;

/// <summary>What the FX Lab window needs from the app and the pedal (tests replace it).</summary>
internal interface IFxLabHost
{
    /// <summary>A GP-200 is connected (live session open).</summary>
    bool Connected { get; }
    /// <summary>A live edit is being sent: pedal writes must wait.</summary>
    bool Busy { get; }
    /// <summary>Goaltoday's FxLabService.Read: every FX Lab destination with its installed effect.</summary>
    Task<IReadOnlyList<FxLabSlot>> ReadAsync();
    /// <summary>Goaltoday's FxLabService.Install: rechecks the destination, transfers, saves and verifies.</summary>
    Task InstallAsync(FxLabPackage package, FxLabSlot slot, Action<int> progress);
    /// <summary>Asks for a .fxlab file; returns its local path or null when cancelled.</summary>
    Task<string?> PickPackageAsync(Window owner);
    Task<bool> ConfirmAsync(Window owner, string message);
    /// <summary>Called after every install attempt (also when it failed) so the editor rereads the active preset.</summary>
    Task AfterPedalWriteAsync();
}

/// <summary>One FX Lab destination as read from the pedal (Goaltoday's <c>FxDestination</c>).</summary>
internal sealed record FxLabSlot(uint Key, string Label, string? CurrentName, uint? CurrentId, int Capacity, bool InUse, bool Disabled)
{
    /// <summary>The service object this row came from; the production host passes it back to the service.</summary>
    internal FxDestination? Destination { get; init; }

    internal static FxLabSlot From(FxDestination d) =>
        new(d.Key, d.Label, d.CurrentName, d.CurrentId, d.Capacity, d.InUse, d.Disabled) { Destination = d };

    internal bool Fits(FxLabPackage package) => package.Stored <= Capacity;
}

/// <summary>A .fxlab file opened and validated by Goaltoday's <c>FxPackage</c>.</summary>
internal sealed class FxLabPackage
{
    internal FxPackage Source { get; }
    internal string FileName { get; }
    internal string Name => Source.Name;
    internal int Stored => Source.Stored;
    internal int Length => Source.Length;

    FxLabPackage(FxPackage source, string fileName)
    {
        Source = source;
        FileName = fileName;
    }

    /// <summary>
    /// The peak DSP load the FX Lab SDK estimated for this build, in percent, or null when no report vouches for it. The .fxlab envelope itself carries
    /// none (upstream reads only its name, size and format); the SDK writes it in a <c>report.json</c> next to the package (<see cref="FxLabReport"/>).
    /// </summary>
    internal double? PeakDspPercent { get; private init; }

    /// <summary>Throws the service's own message when the file is not a valid FX Lab package.</summary>
    internal static FxLabPackage Open(string path) => new(FxPackage.Open(path), Path.GetFileName(path)) { PeakDspPercent = FxLabReport.PeakPercent(path) };

    /// <summary>The effect ID this package gets at <paramref name="key"/>; equal to the installed one means already there.</summary>
    internal uint IdFor(uint key) => FxInventory.DirectId(key, Source.Revision);
}

/// <summary>
/// odd/tasks/firmware-0.8.5.md S7d: the SDK's report of a local package. Looked up as <c>&lt;package&gt;.report.json</c> or <c>report.json</c> in the
/// package's folder; used only when its <c>sha256</c> is the package file's own SHA-256 (a report of another build would mislead) and
/// <c>peakPct</c> is a finite number of at least 0. Anything else (missing, too large, not JSON, other fields) simply gives no estimate.
/// </summary>
internal static class FxLabReport
{
    const long MaxBytes = 1 << 20;

    internal static double? PeakPercent(string packagePath)
    {
        try
        {
            string? folder = Path.GetDirectoryName(Path.GetFullPath(packagePath));
            if (folder is null) return null;
            string stem = Path.GetFileNameWithoutExtension(packagePath);
            string? sha = null;
            foreach (string name in new[] { stem + ".report.json", "report.json" })
            {
                string report = Path.Combine(folder, name);
                var info = new FileInfo(report);
                if (!info.Exists || info.Length > MaxBytes) continue;
                sha ??= Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(packagePath)));
                if (Peak(File.ReadAllBytes(report), sha) is { } peak) return peak;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { }
        return null;
    }

    /// <summary>The peak of one report's JSON when it belongs to the package with SHA-256 <paramref name="sha"/> (lower-case hex).</summary>
    internal static double? Peak(byte[] json, string sha)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("sha256", out var stored) || stored.ValueKind != JsonValueKind.String
                || !string.Equals(stored.GetString(), sha, StringComparison.OrdinalIgnoreCase)) return null;
            if (!root.TryGetProperty("peakPct", out var peak) || peak.ValueKind != JsonValueKind.Number || !peak.TryGetDouble(out double value)) return null;
            return double.IsFinite(value) && value >= 0 ? value : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>"DSP estimado: pico 2.8 %" or "DSP estimado: no indicado".</summary>
    internal static string Text(double? peak) => peak is { } value
        ? string.Format(CultureInfo.InvariantCulture, MacText.T("DSP estimado: pico {0} %"), value.ToString("0.0", CultureInfo.InvariantCulture))
        : MacText.T("DSP estimado: no indicado");
}
