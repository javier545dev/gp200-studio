namespace Gp200.Replica;

internal static partial class MacText
{
    // Full backup: the IR and SnapTone inventory note (Studio/UI/Library/FullBackup.cs).
    static readonly Dictionary<string, string> CatalogBackupInventory = new()
    {
        [FullBackup.InventoryNote] = "The pedal cannot download the audio of the IRs or SnapTones; keep your original files. This inventory shows what was in each slot.",
    };
}
