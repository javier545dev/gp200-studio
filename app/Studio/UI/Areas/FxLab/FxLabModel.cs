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

    /// <summary>Throws the service's own message when the file is not a valid FX Lab package.</summary>
    internal static FxLabPackage Open(string path) => new(FxPackage.Open(path), Path.GetFileName(path));

    /// <summary>The effect ID this package gets at <paramref name="key"/>; equal to the installed one means already there.</summary>
    internal uint IdFor(uint key) => FxInventory.DirectId(key, Source.Revision);
}
