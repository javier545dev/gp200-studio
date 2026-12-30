// Ported from Editor/Source/Services/CompactDialogs.cs @ b7c6615
using Avalonia.Controls;

namespace Gp200.Replica;

internal static class CompactDialogs
{
    internal static Task InfoAsync(Window owner, string text, string title) => UiDialogs.ShowAsync(owner, text, title);
    internal static Task WarningAsync(Window owner, string text, string title) => UiDialogs.ShowAsync(owner, text, title);
}
