// odd/tasks/studio-ai-area.md S1: the AI draft ("IA") is a rail area shown in the main window's content area.
using Gp200.Ai.Providers;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void CreateAiArea(ref AreaView? view) => view = CreateAiDraftView();

    /// <summary>
    /// The AI draft view wired to the editor: "Abrir en el editor" adds the built preset under "Borradores de IA" (with its
    /// scenes when the song has them), goes back to the editor and renders it. Tests pass a fake service and a temp folder.
    /// </summary>
    internal AiDraftWindow CreateAiDraftView(AiDraftService? service = null, string? songsDirectory = null) =>
        new(service, songsDirectory, (bytes, name) => OpenAiDraft(bytes, name))
        {
            OpenSongInEditor = (bytes, name, song) => OpenAiDraft(bytes, name, song),
        };

    void OpenAiDraft(byte[] bytes, string name, System.Text.Json.Nodes.JsonObject? song = null)
    {
        AddAiDraft(bytes, name, song);
        // The draft was built in a view that covers the editor: return to the editor to show it.
        _ = ShowAiDraftAsync();
    }

    async Task ShowAiDraftAsync()
    {
        await NavigateAsync(null);
        RenderDocument();
    }
}
