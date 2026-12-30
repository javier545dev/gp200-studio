// The one place that decides how a drag source looks under the pointer (odd/tasks/studio-lists-keyboard-drag.md S3).
using Avalonia.Input;

namespace Gp200.Replica;

/// <summary>
/// Cursor of everything the user can pick up and drop (pedal preset rows, signal-chain tiles, SEND/RETURN pills).
/// On macOS Avalonia draws <see cref="StandardCursorType.DragMove"/> as the system open hand (NSCursor openHandCursor, the
/// "grab" hand); <see cref="StandardCursorType.Hand"/> would be the pointing finger of a link. Elsewhere there is no grab
/// hand in the standard set, so the plain hand stays.
/// </summary>
internal static class DragCursor
{
    /// <summary>The standard cursor used by every drag source of this platform.</summary>
    internal static StandardCursorType Kind => OperatingSystem.IsMacOS() ? StandardCursorType.DragMove : StandardCursorType.Hand;

    static Cursor? shared;

    /// <summary>The cursor instance every drag source shares (one platform cursor, not one per row).</summary>
    internal static Cursor Shared => shared ??= new Cursor(Kind);

    /// <summary>Shows the grab cursor while the pointer is over <paramref name="source"/> (and its children, which inherit it).</summary>
    internal static void Apply(InputElement source) => source.Cursor = Shared;

    /// <summary>Whether <paramref name="source"/> shows the shared grab cursor.</summary>
    internal static bool IsApplied(InputElement source) => ReferenceEquals(source.Cursor, Shared);
}
