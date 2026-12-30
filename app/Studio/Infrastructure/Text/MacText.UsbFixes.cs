namespace Gp200.Replica;

internal static partial class MacText
{
    // Fixes from the USB audit (odd/tasks/usb-fixes.md S1-S6).
    static readonly Dictionary<string, string> CatalogUsbFixes = new()
    {
        [FirmwareSession.StockBannerText] = "Custom not detected: the app uses the Custom (MX42) catalog, so renaming, moving, clearing, sending or restoring presets does not work with this firmware.",
        [FirmwareSession.StockRefusalText] = "The pedal does not answer as Custom and the app uses the Custom (MX42) catalog: this operation is not available and nothing was sent. Use “Switch to Stock and restart”.",
        [FirmwareSession.StockActionText] = "Switch to Stock and restart",
        [EditorWindow.StockConfirmText] = "Switch to the Stock profile and restart the editor? The pedal does not answer as Custom: with Stock the native bank operations work. You can go back to Automatic or Custom in Profile.",
        [EditorWindow.PedalChangedReloadedText] = "The preset changed on the pedal; it was reloaded. Apply your change again.",
        ["No se envió nada a la pedalera."] = "Nothing was sent to the pedal.",
        ["Respaldo para restaurar"] = "Backup to restore",
        ["Elige el respaldo completo que quieres restaurar (el más reciente arriba)."] = "Choose the full backup to restore (newest at the top).",
    };
}
