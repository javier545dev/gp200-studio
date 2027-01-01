// Effect artwork (odd/tasks/studio-effect-artwork.md S1/S2/S6): the per-model pictures GP200 Studio shows in their own image area on
// signal-chain blocks, in the inspector and as thumbnails in the effect pickers. Path rules are upstream's (Editor/Source/UI/EffectArtwork.cs):
//   <root>/effects_bg/<MODULE>/<ResourceName>.png        and   <root>/effects_bg/NAM/NAM_<ResourceName>.png for NAM models
// where <root> is Data/OfficialImages next to the executable. The user's own images folder (same relative names) is looked at
// first. A missing or unreadable file is never an error: the caller gets null and keeps today's module colour.
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;

namespace Gp200.Replica;

/// <summary>How a picture is decoded: to a pixel width or to a pixel height (the other side keeps the aspect ratio).</summary>
internal readonly record struct ArtworkSize(bool ByHeight, int Pixels)
{
    internal static ArtworkSize ToWidth(int pixels) => new(false, pixels);
    internal static ArtworkSize ToHeight(int pixels) => new(true, pixels);
}

internal sealed class EffectArtwork
{
    /// <summary>Most decoded pictures kept at once (the least recently used one leaves first).</summary>
    internal const int DefaultCapacity = 160;
    /// <summary>Most decoded pixel bytes kept at once (4 bytes per pixel); the same eviction applies.</summary>
    internal const long DefaultMaxBytes = 64L * 1024 * 1024;

    static readonly object sharedGate = new();
    static EffectArtwork? shared;

    /// <summary>The instance the UI uses. Tests replace it (and put the old one back) to point at their own folders.</summary>
    internal static EffectArtwork Shared
    {
        get { lock (sharedGate) return shared ??= new EffectArtwork(); }
        set { lock (sharedGate) shared = value; }
    }

    /// <summary>The pictures the build ships (<c>Data/OfficialImages</c> in the output folder, copied from <c>Editor/Data</c>).</summary>
    internal static string DefaultRoot => Path.Combine(AppContext.BaseDirectory, "Data", "OfficialImages");

    readonly object gate = new();
    readonly Dictionary<Key, LinkedListNode<Entry>> map = [];
    readonly LinkedList<Entry> lru = new(); // first = most recently used
    readonly Dictionary<string, ArtworkContent> contents = [];
    readonly EffectArtworkPreferences? preferences;
    readonly int capacity;
    readonly long maxBytes;
    long bytes;
    string? ownFolder;

    internal EffectArtwork(string? root = null, EffectArtworkPreferences? preferences = null, int capacity = DefaultCapacity, long maxBytes = DefaultMaxBytes)
    {
        Root = root ?? DefaultRoot;
        this.preferences = preferences ?? new EffectArtworkPreferences();
        this.capacity = Math.Max(1, capacity);
        this.maxBytes = Math.Max(1, maxBytes);
        ownFolder = this.preferences.LoadOwnFolder();
    }

    /// <summary>Raised (on the thread that changed it) after the own folder changes: whoever shows pictures should redraw.</summary>
    internal event Action? Changed;

    internal string Root { get; }

    /// <summary>The folder the user chose (referenced by path only, never copied), or null.</summary>
    internal string? OwnFolder { get { lock (gate) return ownFolder; } }

    /// <summary>True when the chosen folder exists now (a vanished folder is ignored without an error).</summary>
    internal bool OwnFolderExists => OwnFolder is { } folder && Directory.Exists(folder);

    /// <summary>Chooses (or with null clears) the own images folder, saves it in the preferences and drops the cache. Returns false when the preference could not be written (the choice still applies in memory).</summary>
    internal bool SetOwnFolder(string? folder)
    {
        folder = string.IsNullOrWhiteSpace(folder) ? null : folder;
        lock (gate)
        {
            ownFolder = folder;
            map.Clear();
            lru.Clear();
            contents.Clear();
            bytes = 0;
        }
        bool saved = preferences?.SaveOwnFolder(folder) ?? true;
        Changed?.Invoke();
        return saved;
    }

    /// <summary>The path below a root, as upstream builds it: NAM models are <c>NAM_&lt;ResourceName&gt;</c>. Null when the model has no usable file name.</summary>
    internal static string? RelativePath(AlgorithmInfo? model)
    {
        if (model is null) return null;
        string name = model.ResourceName;
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\', '\0']) >= 0 || name is "." or ".." ||
            string.IsNullOrWhiteSpace(model.Module) || model.Module.IndexOfAny(['/', '\\', '\0']) >= 0) return null;
        return model.Module == "NAM"
            ? Path.Combine("effects_bg", "NAM", "NAM_" + name + ".png")
            : Path.Combine("effects_bg", model.Module, name + ".png");
    }

    /// <summary>The picture file of a model: the own folder first, then <see cref="Root"/>; null when neither has it.</summary>
    internal string? ResolvePath(AlgorithmInfo? model)
    {
        try
        {
            if (RelativePath(model) is not { } relative) return null;
            if (OwnFolder is { } own)
            {
                string candidate = Path.Combine(own, relative);
                if (File.Exists(candidate)) return candidate;
            }
            string standard = Path.Combine(Root, relative);
            return File.Exists(standard) ? standard : null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The model's picture decoded at <paramref name="size"/>, or null (no file, unreadable or corrupt file). Never throws; safe from any thread.</summary>
    internal Bitmap? Load(AlgorithmInfo? model, ArtworkSize size) => ResolvePath(model) is { } path ? Load(path, size) : null;

    /// <summary>Decodes (or fetches from the cache) one file. A file that cannot be decoded is remembered as such until the folder changes.</summary>
    internal Bitmap? Load(string path, ArtworkSize size)
    {
        if (size.Pixels <= 0) return null;
        var key = new Key(path, size);
        lock (gate)
        {
            if (map.TryGetValue(key, out var hit))
            {
                lru.Remove(hit);
                lru.AddFirst(hit);
                return hit.Value.Bitmap;
            }
        }

        Bitmap? bitmap = null;
        try
        {
            using var stream = File.OpenRead(path);
            bitmap = size.ByHeight ? Bitmap.DecodeToHeight(stream, size.Pixels) : Bitmap.DecodeToWidth(stream, size.Pixels);
        }
        catch (Exception)
        {
            // Missing, locked, truncated, not a PNG, or the decoder refused it: the caller falls back to the module colour.
            bitmap = null;
        }

        lock (gate)
        {
            if (map.TryGetValue(key, out var raced)) return raced.Value.Bitmap; // another thread decoded it first
            long cost = bitmap is null ? 0 : (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
            var node = new LinkedListNode<Entry>(new Entry(key, bitmap, cost));
            lru.AddFirst(node);
            map[key] = node;
            bytes += cost;
            // Evicted bitmaps are not disposed: a brush on screen may still hold one. The garbage collector frees them.
            while (lru.Count > 1 && (lru.Count > capacity || bytes > maxBytes))
            {
                var last = lru.Last!;
                lru.RemoveLast();
                map.Remove(last.Value.Key);
                bytes -= last.Value.Cost;
            }
        }
        return bitmap;
    }

    /// <summary>Most content boxes remembered (a few dozen bytes each; the whole catalog is about 320).</summary>
    const int MaxContents = 2048;

    /// <summary>How many times a picture was decoded and measured (answers from the cache do not count); tests.</summary>
    internal int ContentMeasured { get; private set; }

    /// <summary>The content box of the model's picture (<see cref="ArtworkContent.Full"/> without a readable file). Measured once per file, see <see cref="ContentOf(string)"/>.</summary>
    internal ArtworkContent ContentOf(AlgorithmInfo? model) => ResolvePath(model) is { } path ? ContentOf(path) : ArtworkContent.Full;

    /// <summary>
    /// The content box of one file: decoded once at <see cref="ArtworkContent.AnalysisWidth"/>, measured, and remembered by path until the own folder
    /// changes, so no later placement, resize or redraw measures it again. An unreadable file gets the whole area. Never throws; safe from any thread.
    /// </summary>
    internal ArtworkContent ContentOf(string path)
    {
        lock (gate)
        {
            if (contents.TryGetValue(path, out var known)) return known;
        }
        var bitmap = Load(path, ArtworkSize.ToWidth(ArtworkContent.AnalysisWidth));
        var content = bitmap is null ? ArtworkContent.Full : Measure(bitmap);
        lock (gate)
        {
            ContentMeasured++;
            if (contents.TryGetValue(path, out var raced)) return raced;
            if (contents.Count >= MaxContents) contents.Clear();
            contents[path] = content;
        }
        return content;
    }

    /// <summary>Reads the bitmap's 32-bit pixels and measures them; a bitmap that cannot be read (or is not 32-bit) is shown whole.</summary>
    static ArtworkContent Measure(Bitmap bitmap)
    {
        try
        {
            var size = bitmap.PixelSize;
            if (size.Width <= 0 || size.Height <= 0 || bitmap.Format is not { BitsPerPixel: 32 }) return ArtworkContent.Full;
            int stride = size.Width * 4;
            var buffer = new byte[stride * size.Height];
            var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try { bitmap.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), buffer.Length, stride); }
            finally { handle.Free(); }
            return ArtworkContent.Measure(buffer, size.Width, size.Height, stride);
        }
        catch (Exception)
        {
            return ArtworkContent.Full;
        }
    }

    /// <summary>Pictures (or remembered failures) in the cache now.</summary>
    internal int CachedCount { get { lock (gate) return lru.Count; } }

    /// <summary>Pixel bytes held by the cache now.</summary>
    internal long CachedBytes { get { lock (gate) return bytes; } }

    readonly record struct Key(string Path, ArtworkSize Size);
    readonly record struct Entry(Key Key, Bitmap? Bitmap, long Cost);
}
