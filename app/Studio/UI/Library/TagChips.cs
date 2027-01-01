// Our own (odd/tasks/live-studio-ideas.md T6, S7): the small tag chips on a library row and the row's tooltip text.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal static class TagChips
{
    /// <summary>A row shows this many chips and then "+N" (the tooltip lists them all): the name keeps the room.</summary>
    internal const int MaxShown = 2;
    /// <summary>A tag drawn as an outline (16 box, stroke 1.5): the filter button's icon.</summary>
    internal const string TagIcon = "M2.5 2.5H7.6L13.5 8.4a1 1 0 0 1 0 1.4L9.8 13.5a1 1 0 0 1-1.4 0L2.5 7.6Z M5.4 5.4h.01";
    /// <summary>A stale chip (tagged on another preset) is dimmed.</summary>
    internal const double StaleOpacity = 0.45;

    /// <summary>
    /// The chips of a row, or null without tags. <paramref name="staleFor"/> is the preset name the tags were made on when the slot now holds
    /// something else (every chip dimmed, asking "¿sigue siendo este preset?"), otherwise null.
    /// </summary>
    internal static Control? Strip(TagStore store, IReadOnlyList<string> ids, string? staleFor = null)
    {
        if (ids.Count == 0) return null;
        bool stale = staleFor is not null;
        string question = stale ? $"{MacText.T("¿sigue siendo este preset?")} {MacText.T("Etiquetado como")} «{staleFor}»" : "";
        var strip = new StackPanel
        {
            Name = "TagChips", Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
        };
        foreach (var id in ids.Take(MaxShown)) strip.Children.Add(Chip(id, store.Label(id), stale, question));
        if (ids.Count > MaxShown)
        {
            var more = Chip("", $"+{ids.Count - MaxShown}", stale, question);
            more.Name = "TagChipMore";
            ToolTip.SetTip(more, (stale ? question + "\n" : "") + string.Join(", ", ids.Select(store.Label)));
            strip.Children.Add(more);
        }
        return strip;
    }

    static Border Chip(string id, string label, bool stale, string question)
    {
        var chip = new Border
        {
            Name = "TagChip", Tag = id, Height = 15, Padding = new Thickness(5, 0), CornerRadius = new CornerRadius(7.5), VerticalAlignment = VerticalAlignment.Center,
            Background = UiTheme.Surface3, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = label, FontSize = 9.5, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 64, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        ToolTip.SetTip(chip, stale ? $"{label} · {question}" : label);
        if (stale)
        {
            chip.Classes.Add("stale");
            chip.Opacity = StaleOpacity;
        }
        return chip;
    }
}
