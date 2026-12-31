// odd/tasks/roadmap-songs-live.md S9 / T12: the full backup the sync run makes before it sends anything. It is the same backup the
// library panel's "Respaldar los 256 presets" makes (FullBackup.WriteAllAsync into a dated folder under the host's backup root), but
// it needs only the window as ILibraryHost: not the panel (which may not exist) and not the host's Busy flag (the Sync area itself
// is "busy" while it runs; the runner already refused to start when the pedal was busy with something else).
namespace Gp200.Replica;

internal static class SyncBackup
{
    /// <summary>Folder name of a full backup; the panel's backup list parses the same format (LibraryPanel.ListBackups).</summary>
    internal const string DateFormat = "yyyy-MM-dd HH-mm-ss";

    /// <summary>The new backup folder, or null when no pedal is connected. Throws when the backup cannot be written.</summary>
    internal static async Task<string?> RunAsync(ILibraryHost host, DateTime? now = null)
    {
        if (host.Pedal is not { } pedal) return null;
        var made = now ?? DateTime.Now;
        string folder = Path.Combine(host.BackupRoot, made.ToString(DateFormat));
        Directory.CreateDirectory(folder);
        await FullBackup.WriteAllAsync(folder, pedal, host.ReadDevicePartsAsync, made, beforeFirmware: false);
        host.Announce($"{MacText.T("Respaldo guardado en")} {folder}");
        return folder;
    }
}
