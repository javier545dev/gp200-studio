using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/studio-custom-dropdowns.md S2/S4: GP200 Studio has no native menu. Every dropdown is a <see cref="HeaderMenu"/>
/// (or a ComboBox with the shared style), so no <c>MenuFlyout</c>, <c>ContextMenu</c> or <c>MenuItem</c> may appear in the
/// app's source: not constructed, not declared, not named as a type. Comments and string literals do not count.
/// </summary>
public sealed class NoNativeMenusTests
{
    static readonly Regex Native = new(@"\b(MenuFlyout|MenuFlyoutPresenter|MenuFlyoutItem|MenuFlyoutSeparator|ContextMenu|MenuItem|NativeMenu|NativeMenuItem)\b", RegexOptions.Compiled);

    static string StudioFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Studio", "Gp200.Studio.csproj"))) return Path.Combine(dir.FullName, "Studio");
        throw new DirectoryNotFoundException("app/Studio not found above " + AppContext.BaseDirectory);
    }

    static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(StudioFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin"));

    /// <summary>The code of a C# file without comments and without the text inside string and char literals (line breaks stay, so line numbers hold).</summary>
    internal static string Code(string source)
    {
        var code = new StringBuilder(source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i], next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (c == '/' && next == '/') { while (i < source.Length && source[i] != '\n') i++; code.Append('\n'); continue; }
            if (c == '/' && next == '*')
            {
                for (i += 2; i < source.Length && !(source[i] == '*' && i + 1 < source.Length && source[i + 1] == '/'); i++) if (source[i] == '\n') code.Append('\n');
                i++;
                continue;
            }
            if (c == '"' && next == '"' && i + 2 < source.Length && source[i + 2] == '"') // raw string literal """..."""
            {
                int quotes = 3;
                while (i + quotes < source.Length && source[i + quotes] == '"') quotes++;
                var end = source.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
                var stop = end < 0 ? source.Length : end + quotes;
                for (; i < stop; i++) if (source[i] == '\n') code.Append('\n');
                i--;
                continue;
            }
            if (c == '"' || c == '\'')
            {
                bool verbatim = c == '"' && i > 0 && (source[i - 1] == '@' || (i > 1 && source[i - 1] == '$' && source[i - 2] == '@') || (i > 1 && source[i - 1] == '@' && source[i - 2] == '$'));
                for (i++; i < source.Length; i++)
                {
                    if (source[i] == '\n') code.Append('\n');
                    if (verbatim && source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"') { i++; continue; }
                    if (!verbatim && source[i] == '\\') { i++; continue; }
                    if (source[i] == c) break;
                }
                continue;
            }
            code.Append(c);
        }
        return code.ToString();
    }

    [Fact]
    public void The_source_of_Studio_has_no_MenuFlyout_ContextMenu_or_MenuItem()
    {
        var files = SourceFiles().ToList();
        Assert.True(files.Count > 100, $"expected the Studio sources, found {files.Count} files");
        var found = new List<string>();
        foreach (var file in files)
        {
            var lines = Code(File.ReadAllText(file)).Split('\n');
            for (int n = 0; n < lines.Length; n++)
                foreach (Match match in Native.Matches(lines[n]))
                    found.Add($"{Path.GetRelativePath(StudioFolder(), file)}:{n + 1}: {match.Value}");
        }
        Assert.True(found.Count == 0, "native menus are not allowed in GP200 Studio, use HeaderMenu:\n" + string.Join("\n", found));
    }

    [Theory]
    [InlineData("var m = new MenuFlyout();", true)]
    [InlineData("MenuFlyout Bank() => new();", true)]
    [InlineData("var i = new Avalonia.Controls.MenuItem { Header = \"x\" };", true)]
    [InlineData("row.ContextMenu = new ContextMenu();", true)]
    [InlineData("// new MenuFlyout()", false)]
    [InlineData("/* ContextMenu\n MenuItem */ var a = 1;", false)]
    [InlineData("var s = \"MenuItem\"; var v = @\"a\"\"MenuFlyout\"; var r = $\"{1}ContextMenu\";", false)]
    [InlineData("var item = new HeaderMenuItem(\"x\", null, null);", false)]
    [InlineData("var c = '\"'; var m = new MenuItem();", true)]
    public void The_scanner_sees_code_and_ignores_comments_and_text(string source, bool violation) =>
        Assert.Equal(violation, Native.IsMatch(Code(source)));
}
