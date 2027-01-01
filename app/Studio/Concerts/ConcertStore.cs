// Our own (odd/tasks/concert-mode.md T3, S4): the concert files of a repository (presets/concerts/*.json) for the "Conciertos" area: list them with
// their validity, read one into a draft, validate and save a draft, rename and delete. UI-free and pedal-free.
// Validation is ConcertFile's own (Ai/Concert, the C# mirror of tools/lib/concert.mjs: same rules, same error texts, same songs-file loader with its
// symlink check): a draft is validated by handing its JSON to ConcertFile.Load through a short-lived temporary file, so there is no second copy of the rules.
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Ai.Concert;

namespace Gp200.Replica.Concerts;

/// <summary>A refusal that is the store's own (a file name already taken, a path that is not a concert of this repository); the message is shown as written.</summary>
internal sealed class ConcertStoreException(string message) : Exception(message);

/// <summary>One concert file as the list shows it: its name, how many songs it lists and the validation error (null = valid).</summary>
internal sealed record ConcertSummary(string Path, string Name, int Songs, string? Error);

internal sealed class ConcertStore(string repoRoot)
{
    static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string RepoRoot { get; } = Path.GetFullPath(repoRoot);

    /// <summary>presets/concerts of the repository (it may not exist yet).</summary>
    public string Folder { get; } = Path.Combine(Path.GetFullPath(repoRoot), "presets", "concerts");

    /// <summary>The folder as the repository names it, for messages.</summary>
    public const string RelativeFolder = "presets/concerts";

    static StringComparison PathComparison => OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    static bool SamePath(string? a, string? b) => a is not null && b is not null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), PathComparison);

    // ---------- file names ----------

    /// <summary>A plain lowercase file name for a concert name: accents dropped, everything that is not a letter or digit becomes one dash; "concierto" when nothing is left.</summary>
    public static string Slug(string name)
    {
        var decomposed = name.Normalize(NormalizationForm.FormD);
        var text = new StringBuilder();
        foreach (char c in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsAsciiLetterOrDigit(c)) text.Append(char.ToLowerInvariant(c));
            else if (text.Length > 0 && text[^1] != '-') text.Append('-');
        }
        string slug = text.ToString().Trim('-');
        if (slug.Length > ConcertFile.NameMax) slug = slug[..ConcertFile.NameMax].Trim('-');
        return slug.Length == 0 ? "concierto" : slug;
    }

    /// <summary>presets/concerts/&lt;slug of the name&gt;.json</summary>
    public string PathFor(string name) => Path.Combine(Folder, Slug(name) + ".json");

    string Relative(string path) => $"{RelativeFolder}/{Path.GetFileName(path)}";

    /// <summary>A concert file is a .json file directly inside the concerts folder: nothing else is ever renamed or deleted.</summary>
    void EnsureInFolder(string path)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!SamePath(dir, Folder) || !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new ConcertStoreException(string.Format(MacText.T("{0} no es un concierto de {1}."), Path.GetFileName(path), RelativeFolder));
    }

    static void CheckName(string name)
    {
        string trimmed = name.Trim();
        if (trimmed.Length < 1 || trimmed.Length > ConcertFile.NameMax) throw new ConcertException($"name must be 1-{ConcertFile.NameMax} characters");
    }

    ConcertStoreException Taken(string path) => new(string.Format(MacText.T("Ya existe un concierto en {0}: elige otro nombre."), Relative(path)));

    // ---------- list and read ----------

    /// <summary>Every .json file of the folder (not its subfolders), by name: name, song count and the validation error. Unreadable files are listed with their error.</summary>
    public IReadOnlyList<ConcertSummary> List()
    {
        if (!Directory.Exists(Folder)) return [];
        var summaries = new List<ConcertSummary>();
        foreach (string file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            string stem = Path.GetFileNameWithoutExtension(file);
            string name = stem;
            int songs = 0;
            string? error = null;
            try
            {
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(file)) is JsonObject root)
                    {
                        if (Gp200.Ai.Song.Js.IsString(root["name"]) && root["name"]!.GetValue<string>().Trim() is { Length: > 0 } named) name = named;
                        songs = (root["songs"] as JsonArray)?.Count ?? 0;
                    }
                }
                catch (JsonException) { }   // ConcertFile reports it below, with its own text
                ConcertFile.Load(file, RepoRoot);
            }
            catch (ConcertException invalid) { error = invalid.Message; }
            catch (Exception io) when (io is IOException or UnauthorizedAccessException) { error = io.Message; }
            summaries.Add(new ConcertSummary(file, name, songs, error));
        }
        return [.. summaries.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Path, StringComparer.Ordinal)];
    }

    /// <summary>The concert at <paramref name="path"/> as an editable draft. Throws <see cref="ConcertException"/> when it is not JSON or has a shape the editor cannot show.</summary>
    public ConcertDraft Read(string path)
    {
        EnsureInFolder(path);
        JsonNode? node;
        try { node = JsonNode.Parse(File.ReadAllText(path)); }
        catch (JsonException bad) { throw new ConcertException($"the file is not valid JSON ({bad.Message})"); }
        return ConcertDraft.FromJson(node, Path.GetFullPath(path));
    }

    // ---------- validate and save ----------

    /// <summary>Validates the draft with ConcertFile (same rules and texts as the tools and the gateway). Throws <see cref="ConcertException"/>.</summary>
    public ConcertPlan Validate(ConcertDraft draft) => Check(draft.ToJson().ToJsonString());

    ConcertPlan Check(string json)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"gp200-concert-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(temp, json);
            return ConcertFile.Load(temp, RepoRoot);
        }
        finally { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>The file a draft is saved to: its own while its name is the one it had, else the slug of the new name.</summary>
    string TargetOf(ConcertDraft draft, string name) => draft.Path is { } own && name == draft.SavedName ? own : PathFor(name);

    /// <summary>
    /// Validates and writes the draft. A new concert, or one whose name changed, goes to presets/concerts/&lt;slug&gt;.json and is refused when that file
    /// already exists (another concert is never overwritten); the old file of a renamed concert is removed once the new one is written.
    /// Throws <see cref="ConcertException"/> (invalid) or <see cref="ConcertStoreException"/> (file name taken) and writes nothing in either case.
    /// </summary>
    public string Save(ConcertDraft draft)
    {
        var plan = Validate(draft);
        var json = draft.ToJson();
        json["name"] = plan.Name;
        string target = TargetOf(draft, plan.Name);
        bool same = SamePath(target, draft.Path);
        if (!same && File.Exists(target)) throw Taken(target);
        Write(target, json, overwrite: same);
        if (draft.Path is { } old && !same) DeleteQuietly(old);
        draft.Name = plan.Name;
        draft.MarkSaved(target);
        return target;
    }

    void Write(string target, JsonNode json, bool overwrite)
    {
        Directory.CreateDirectory(Folder);
        string temp = Path.Combine(Folder, $".{Path.GetFileName(target)}.tmp-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(temp, json.ToJsonString(Pretty) + "\n");
            try { File.Move(temp, target, overwrite); }
            catch (IOException) when (!overwrite && File.Exists(target)) { throw Taken(target); }   // created by someone else since the check
        }
        finally { DeleteQuietly(temp); }
    }

    static void DeleteQuietly(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---------- rename and delete ----------

    /// <summary>
    /// Sets the concert's name and moves its file to the slug of the new name. Only the name changes: the rest of the file is kept, so a concert that does
    /// not validate can be renamed too. Throws <see cref="ConcertException"/> (name length) or <see cref="ConcertStoreException"/> (that file exists).
    /// </summary>
    public string Rename(string path, string newName)
    {
        EnsureInFolder(path);
        CheckName(newName);
        string name = newName.Trim();
        JsonObject json;
        try { json = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new ConcertException("expected a JSON object"); }
        catch (JsonException bad) { throw new ConcertException($"the file is not valid JSON ({bad.Message})"); }
        string target = PathFor(name);
        bool same = SamePath(target, path);
        if (!same && File.Exists(target)) throw Taken(target);
        json["name"] = name;
        Write(target, json, overwrite: same);
        if (!same) DeleteQuietly(path);
        return target;
    }

    /// <summary>Deletes one concert file (and nothing that is not a concert file of the folder).</summary>
    public void Delete(string path)
    {
        EnsureInFolder(path);
        File.Delete(path);
    }

    /// <summary>The message a name gets in the name dialog: the length rule, or a file that already exists (except <paramref name="current"/>, the concert being renamed).</summary>
    public string? NameProblem(string name, string? current = null)
    {
        string trimmed = name.Trim();
        if (trimmed.Length < 1 || trimmed.Length > ConcertFile.NameMax) return $"name must be 1-{ConcertFile.NameMax} characters";
        string target = PathFor(trimmed);
        return File.Exists(target) && !SamePath(target, current) ? Taken(target).Message : null;
    }
}
