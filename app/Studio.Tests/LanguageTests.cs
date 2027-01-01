using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>ES/EN: every literal shown by the Mac editor has a translation, and the switch changes the UI live.</summary>
[Collection("UiLanguage")]
public sealed class LanguageTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    static string MacSources()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Studio", "UI", "EditorWindow.cs"))) return Path.Combine(dir.FullName, "Studio");
        throw new DirectoryNotFoundException("Studio sources not found");
    }

    // Literals that are the same in both languages (names, units, symbols).
    static readonly HashSet<string> SameInBoth = ["GP-200", "BASE", "IA", "AI", "MIDI", "USB", "NAM", "IR", "FX Lab", "", "OK", "GP200 Replica", "GP200 Studio", "PRESETS", "Presets", "Editor", "SnapTone", "Footswitch", "Footswitches", "normal", "LOCAL", "App", "{0} preset", "{0} presets", "Play View"];

    static string In(string language, Func<string> text)
    {
        string before = UiText.Language;
        UiText.Language = language;
        try { return text(); } finally { UiText.Language = before; }
    }

    [Fact]
    public void Every_shown_literal_has_spanish_and_english_text()
    {
        var call = new Regex(@"\b(UiText|MacText)\.T\(""((?:[^""\\]|\\.)*)""\)");
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(MacSources(), "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match m in call.Matches(File.ReadAllText(file)))
            {
                string literal = Regex.Unescape(m.Groups[2].Value);
                if (SameInBoth.Contains(literal)) continue;
                Func<string> translate = m.Groups[1].Value == "MacText" ? () => MacText.T(literal) : () => UiText.T(literal);
                string en = In("en", translate), es = In("es", translate);
                // A Spanish source must change in English; an English source must change in Spanish.
                if (en == literal && es == literal) missing.Add($"{Path.GetFileName(file)}: {m.Groups[1].Value}.T(\"{literal}\")");
            }
        }
        Assert.True(missing.Count == 0, "Missing translations:\n" + string.Join("\n", missing.Distinct()));
    }

    [AvaloniaFact]
    public void The_switch_changes_the_editor_and_the_ai_panel_live()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false);
        window.Show();
        Assert.DoesNotContain(Buttons(window), b => b == "Preset con IA");
        Assert.Equal("IA", RailLabel(window));
        Assert.Equal("Guardar", SceneBarTests.TextOf(HeaderButton(window, "SaveButton")));

        window.SwitchLanguageForTest();

        Assert.Equal("en", UiText.Language);
        window.UpdateLayout();
        Assert.DoesNotContain(Buttons(window), b => b == "AI preset");
        Assert.Equal("AI", RailLabel(window));
        Assert.Equal("Save", SceneBarTests.TextOf(HeaderButton(window, "SaveButton")));
        var panel = new AiDraftWindow();
        Assert.Equal("Generate", panel.GenerateButton.Content);
        Assert.Equal("Copy prompt", panel.PromptButton.Content);
        window.Close();
    }

    [AvaloniaFact]
    public void The_switch_translates_the_En_vivo_rail_item()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false);
        window.Show();
        Assert.Equal("En vivo", LiveRailLabel(window));

        window.SwitchLanguageForTest();

        window.UpdateLayout();
        Assert.Equal("Live", LiveRailLabel(window));
        window.Close();
    }

    [AvaloniaFact]
    public void The_switch_translates_the_Historial_rail_item()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false);
        window.Show();
        Assert.Equal("Historial", RailLabelOf(window, "Historial"));

        window.SwitchLanguageForTest();

        window.UpdateLayout();
        Assert.Equal("History", RailLabelOf(window, "Historial"));
        window.Close();
    }

    [AvaloniaFact]
    public void The_switch_translates_the_Sincronizar_rail_item()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Height = 1000 };   // 15 areas: tall enough that Sincronizar is not in the "…" menu
        window.Show();
        Assert.Equal("Sincronizar", RailLabelOf(window, "Sincronizar"));

        window.SwitchLanguageForTest();

        window.UpdateLayout();
        Assert.Equal("Sync", RailLabelOf(window, "Sincronizar"));
        window.Close();
    }

    // The rail button keeps its Spanish automation name in both languages; its visible label is the translated one.
    static string? RailLabelOf(Window window, string automationName)
    {
        var rail = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "AreaRail");
        var item = rail.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == automationName);
        return item.GetVisualDescendants().OfType<TextBlock>().Single().Text;
    }

    static string? LiveRailLabel(Window window)
    {
        var rail = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "AreaRail");
        var item = rail.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "En vivo");
        return item.GetVisualDescendants().OfType<TextBlock>().Single().Text;
    }

    static Button HeaderButton(Window window, string name) =>
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);

    static string? RailLabel(Window window)
    {
        var rail = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "AreaRail");
        var item = rail.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) is "IA" or "AI");
        return item.GetVisualDescendants().OfType<TextBlock>().Single().Text;
    }

    static List<string> Buttons(Window window) =>
        window.GetVisualDescendants().OfType<Button>().Select(SceneBarTests.TextOf).OfType<string>().ToList();
}
