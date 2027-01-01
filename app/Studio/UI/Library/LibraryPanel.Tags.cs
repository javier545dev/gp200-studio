// Our own (odd/tasks/live-studio-ideas.md T6, S7): tags in the library panel. The chips on a row, "Etiquetas…" in the row menu
// (a HeaderMenu to toggle tags, one to make a custom tag, and for a stale slot the two ways out) and the tag filter next to the search.
// The index itself is Studio/Tags/TagStore.cs (host.Tags): tags never touch a .prst.
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Gp200.Replica;

internal sealed partial class LibraryPanel
{
    /// <summary>One row being tagged: a pedal slot (with the name it holds now) or a library file (its key).</summary>
    sealed record TagTarget(int? Slot, string SlotName, string? FileKey, string Where);

    readonly HashSet<string> tagFilter = new(StringComparer.Ordinal);
    Button tagFilterButton = null!;

    /// <summary>The tags the lists are filtered by: a row must have every one of them.</summary>
    internal IReadOnlyCollection<string> TagFilter => tagFilter;

    /// <summary>A search text or a tag filter is narrowing the lists: banks open up and empty ones disappear.</summary>
    bool Filtering => Query.Length > 0 || tagFilter.Count > 0;

    /// <summary>
    /// The key a preset of the list on this Mac is tagged by: the full path of its file. A preset without a file of its own (a read from the
    /// pedal, a draft that was never saved, a row whose id is not a library entry) has none and cannot be tagged. The window may replace it.
    /// </summary>
    internal Func<object, string?> LocalTagKey { get; set; } = static id =>
        id is LibraryEntry { DeviceSlot: null } entry && Path.IsPathRooted(entry.Path) ? Path.GetFullPath(entry.Path) : null;

    /// <summary>Asks for the name of a new custom tag; null when cancelled. Tests replace it (a headless dialog has no window to run in).</summary>
    internal Func<Task<string?>>? AskTagName { get; set; }

    async Task<string?> DefaultAskTagNameAsync() =>
        TopLevel.GetTopLevel(this) is Window owner ? await LibraryDialogs.AskTagNameAsync(owner) : null;

    // ---------- chips ----------

    TagTarget SlotTarget(PedalSlot slot) => new(slot.Slot, slot.Empty ? "" : slot.Name, null, slot.Position);

    TagTarget? FileTarget(LocalPreset preset) => LocalTagKey(preset.Id) is { } key ? new(null, "", key, preset.Name) : null;

    Control? SlotChips(PedalSlot slot)
    {
        var ids = host.Tags.SlotTags(slot.Slot);
        if (ids.Count == 0) return null;
        return TagChips.Strip(host.Tags, ids, host.Tags.IsStale(slot.Slot, slot.Empty ? "" : slot.Name) ? host.Tags.TaggedName(slot.Slot) : null);
    }

    Control? FileChips(LocalPreset preset) =>
        LocalTagKey(preset.Id) is { } key && host.Tags.FileTags(key) is { Count: > 0 } ids ? TagChips.Strip(host.Tags, ids) : null;

    // ---------- "Etiquetas…" ----------

    HeaderMenuItem TagsMenuItem(TagTarget target)
    {
        // An empty slot has nothing to tag, unless tags of the preset that was there are still waiting for an answer.
        bool enabled = target.Slot is not { } slot || target.SlotName.Length > 0 || host.Tags.SlotTags(slot).Count > 0;
        return new(MacText.T("Etiquetas…"), null, () => OpenTagMenu(target), Enabled: enabled);
    }

    /// <summary>The row's menu just closed on "Etiquetas…": the tags menu takes its place over the same anchor.</summary>
    void OpenTagMenu(TagTarget target)
    {
        if (lastMenu is not { } previous) return;
        ShowMenu(previous.Anchor, lastMenuHost, TagMenu(target), $"{MacText.T("Etiquetas de")} {target.Where}", previous.Popup.Placement, previous.Popup.VerticalOffset);
    }

    IReadOnlyList<HeaderMenuItem> TagMenu(TagTarget target)
    {
        var store = host.Tags;
        var applied = target.Slot is { } slot ? store.SlotTags(slot) : store.FileTags(target.FileKey!);
        bool stale = target.Slot is { } tagged && store.IsStale(tagged, target.SlotName);
        var items = new List<HeaderMenuItem>();
        if (stale)
        {
            // The slot now holds another name than the one its tags were made on: never silently moved, the user answers.
            int at = target.Slot!.Value;
            items.Add(new(MacText.T("Sí, sigue siendo este preset"), null, () => { store.ConfirmSlot(at, target.SlotName); RefreshTagViews(); }));
            items.Add(new(MacText.T("Quitar las etiquetas de este slot"), null, () => { store.ClearSlot(at); RefreshTagViews(); }));
            items.Add(HeaderMenuItem.Separator);
        }
        string? why = stale ? MacText.T("Confirma primero si este slot sigue siendo el mismo preset.") : null;
        foreach (var tag in store.AllTags())
            items.Add(new(tag.Label, null, () => ToggleTag(target, tag), Selected: applied.Contains(tag.Id), Enabled: !stale, Tooltip: why));
        items.Add(HeaderMenuItem.Separator);
        items.Add(new(MacText.T("Nueva etiqueta…"), null, () => Fire(() => NewTagAsync(target)), Enabled: !stale, Tooltip: why));
        return items;
    }

    bool ToggleTag(TagTarget target, TagInfo tag)
    {
        var store = host.Tags;
        bool had = (target.Slot is { } slot ? store.SlotTags(slot) : store.FileTags(target.FileKey!)).Contains(tag.Id);
        if (!(target.Slot is { } at ? store.ToggleSlot(at, target.SlotName, tag.Id) : store.ToggleFile(target.FileKey!, tag.Id))) return false;
        host.Announce($"{MacText.T(had ? "Etiqueta quitada:" : "Etiqueta añadida:")} {tag.Label} · {target.Where}");
        RefreshTagViews();
        return true;
    }

    async Task NewTagAsync(TagTarget target)
    {
        if (await (AskTagName ?? DefaultAskTagNameAsync)() is not { } typed) return;
        if (host.Tags.AddCustom(typed) is not { } id)
        {
            host.Announce(MacText.T("Nombre de etiqueta no válido: de 1 a 20 caracteres, sin caracteres de control."));
            return;
        }
        var applied = target.Slot is { } slot ? host.Tags.SlotTags(slot) : host.Tags.FileTags(target.FileKey!);
        if (applied.Contains(id)) return; // typing a tag the row already has changes nothing
        if (host.Tags.AllTags().FirstOrDefault(t => t.Id == id) is { } tag) ToggleTag(target, tag);
    }

    /// <summary>The index changed: both lists are drawn again (chips, and the rows a filter lets through), and a filter on a forgotten tag is dropped.</summary>
    void RefreshTagViews()
    {
        var known = host.Tags.AllTags().Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        tagFilter.RemoveWhere(id => !known.Contains(id));
        UpdateTagFilterButton();
        RebuildPedalRows();
        RebuildLocal();
    }

    // ---------- the filter next to the search ----------

    Button BuildTagFilterButton()
    {
        var button = UiButtons.Shape(new Button { Name = "LibraryTagFilter", Margin = new Avalonia.Thickness(6, 0, 0, 0) }, ButtonKind.SmallSearch);
        button.Click += (_, _) => ToggleKebabMenu(button, FilterMenu, MacText.T("Etiquetas"));
        tagFilterButton = button;
        UpdateTagFilterButton();
        return button;
    }

    /// <summary>The button is the tag icon; with a filter on it turns amber and counts the tags (its name and tooltip too).</summary>
    void UpdateTagFilterButton()
    {
        if (tagFilterButton is null) return;
        int count = tagFilter.Count;
        string name = count == 0 ? MacText.T("Etiquetas") : $"{MacText.T("Etiquetas")} · {count}";
        tagFilterButton.Content = count == 0
            ? Icons.Make(TagChips.TagIcon, 14)
            : new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Children = { Icons.Make(TagChips.TagIcon, 14), UiButtons.Label(count.ToString(), 11.5, Avalonia.Media.FontWeight.SemiBold) },
            };
        tagFilterButton.Classes.Set("primary", count > 0);
        Avalonia.Automation.AutomationProperties.SetName(tagFilterButton, name);
        ToolTip.SetTip(tagFilterButton, count == 0 ? MacText.T("Filtrar por etiquetas: solo se muestra lo que tiene todas las marcadas.") : name);
    }

    IReadOnlyList<HeaderMenuItem> FilterMenu()
    {
        var items = new List<HeaderMenuItem>();
        foreach (var tag in host.Tags.AllTags())
            items.Add(new(tag.Label, null, () => { ToggleTagFilter(tag.Id); ReopenFilterMenu(); }, Selected: tagFilter.Contains(tag.Id)));
        if (tagFilter.Count > 0)
        {
            items.Add(HeaderMenuItem.Separator);
            items.Add(new(MacText.T("Quitar el filtro"), null, ClearTagFilter));
        }
        return items;
    }

    /// <summary>A pick in the filter menu closes it; it opens again at once so several tags can be ticked in a row.</summary>
    void ReopenFilterMenu() =>
        ShowMenu(tagFilterButton, tagFilterButton.Parent as Panel, FilterMenu(), MacText.T("Etiquetas"), PlacementMode.BottomEdgeAlignedRight, 4);

    /// <summary>Adds the tag to the filter or takes it out; the lists are drawn again.</summary>
    internal void ToggleTagFilter(string id)
    {
        if (!tagFilter.Remove(id)) tagFilter.Add(id);
        RefreshTagViews();
    }

    internal void ClearTagFilter()
    {
        if (tagFilter.Count == 0) return;
        tagFilter.Clear();
        RefreshTagViews();
    }
}
