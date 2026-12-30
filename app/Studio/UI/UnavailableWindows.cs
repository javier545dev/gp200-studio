// Ported from Editor/Source/UI/EditorWindow.cs @ aac84f9
using Avalonia.Controls;

namespace Gp200.Replica;

internal sealed class UnavailableWindows : WrapPanel
{
    internal UnavailableWindows(EditorWindow owner)
    {
        foreach (var window in new[]
        {
            "DeviceWindow", "HelpWindow", "SettingsWindow", "PatchSettingsWindow", "SceneFootswitchSettings",
            "ChainFxWindow", "IrWindow", "IrImportWindow", "SnapToneImportWindow", "Mx42NamWindow", "Mx42Ui",
            "DrumGridWindow", "MidiPortsPanel", "DeviceProfilePanel", "PresetRenameWindow", "SavePresetAsWindow", "CtrlAssignmentView"
        })
        {
            var button = new Button { Content = window, Margin = new Avalonia.Thickness(0, 0, 6, 6) };
            button.Click += async (_, _) => await owner.ShowUnavailableWindowAsync(window);
            Children.Add(button);
        }
    }
}
