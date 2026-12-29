// Our own (odd/tasks/visual-close.md T5): opens the device profile area from the rail.
namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    ProfileAreaWindow? profileArea;

    partial void OpenProfileArea(ref bool opened)
    {
        opened = true;
        if (profileArea is { } open) { open.Activate(); return; }
        var window = new ProfileAreaWindow(new ProfileAreaHost(this));
        window.Closed += (_, _) => profileArea = null;
        profileArea = window;
        window.Show(this);
    }

    /// <summary>Production host: the upstream preferences file (atomic save) and the live session state.</summary>
    sealed class ProfileAreaHost(EditorWindow editor) : IProfileHost
    {
        public AppPreferences Load() => AppPreferences.Load();
        public void Save(AppPreferences preferences) => preferences.Save();
        public bool Connected => editor.live is not null;
        public string? Warning => AppPreferences.ProfileSelectionRequired ? AppPreferences.LoadWarning : null;
    }
}
