using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Hanami.Core.Pets;

/// <summary>Library/pets/&lt;id&gt;/manifest.json (see docs/CONTRACTS.md).</summary>
public sealed class PetPackManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public int FrameWidth { get; set; }
    public int FrameHeight { get; set; }
    /// <summary>Which shime numbers exist.</summary>
    public List<int> Frames { get; set; } = new();
    /// <summary>The pack's own frame map (from its actions.xml or hanami-pet.json); null = Shimeji-ee's default numbering.</summary>
    public PetMapping? Mapping { get; set; }

    /// <summary>"shimeji" (also when missing) or "petdex".</summary>
    public string Kind { get; set; } = KindShimeji;
    /// <summary>Where a downloaded pack came from, so it can be credited; null for a hand import.</summary>
    public PetSource? Source { get; set; }
    /// <summary>What the pet can do, stated by the pack's layout; null = work it out from which frames exist (Shimeji).</summary>
    public PetCapabilities? Abilities { get; set; }
    /// <summary>The visible height in image pixels of the stand frame(s), which sizes the pet on screen (<see cref="PetSize"/>); 0 = not measured yet.</summary>
    public int StandHeight { get; set; }
    /// <summary>For a Petdex pack: which version of <see cref="PetdexLayout"/>'s mapping its animations and abilities come from (0 = before versions existed).</summary>
    public int MappingVersion { get; set; }

    public const string KindShimeji = "shimeji", KindPetdex = "petdex", KindBundle = "bundle";
    [JsonIgnore]
    public bool IsPetdex => Kind == KindPetdex;
    /// <summary>Packs that state their abilities and animations themselves (Petdex and Shimeji bundles), not through Shimeji's frame numbering.</summary>
    [JsonIgnore]
    public bool IsExplicit => Kind is KindPetdex or KindBundle;
    /// <summary>The highest frame number this pack may hold.</summary>
    [JsonIgnore]
    public int MaxFrame => IsExplicit ? ShimejiFrames.MaxFrameNumber : ShimejiFrames.NumFrames;

    public PetCapabilities CapabilitiesFor(IReadOnlyCollection<int> frames) => Abilities ?? Animations().CapabilitiesFor(frames);

    public PetAnimations Animations() => PetAnimations.FromMapping(Mapping, FrameWidth, FrameHeight);
}

/// <summary>Where a downloaded pet came from: the site, the pet's page name there, and who submitted it.</summary>
public sealed class PetSource
{
    public string Site { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? SubmittedBy { get; set; }
    /// <summary>The downloaded version (Hanami Shimeji only); null when unknown, as in packs added before it was recorded.</summary>
    public string? Version { get; set; }
}

public sealed record PetCapabilities(bool Climb, bool Ceiling, bool Sit, bool Sleep)
{
    public static PetCapabilities Of(IReadOnlyCollection<int> frames)
    {
        bool Has(int[] need) => need.All(frames.Contains);
        return new(Has(ShimejiFrames.ClimbFrames), Has(ShimejiFrames.CeilingFrames), Has(ShimejiFrames.SitFrames), Has(ShimejiFrames.SleepFrames));
    }
}

/// <summary>What the settings UI lists (PetPackInfo in docs/CONTRACTS.md).</summary>
public sealed record PetPackInfo(string Id, string Name, string Preview, int Frames, long SizeBytes,
    int FrameWidth, int FrameHeight, PetCapabilities Capabilities, string Kind = PetPackManifest.KindShimeji, string? Credit = null);

/// <summary>Pets that were found in a source, and the ones that were not usable (with a readable reason each).</summary>
public sealed record PetImportResult(List<PetPackManifest> Imported, List<string> Rejected);

/// <summary>
/// Reads Shimeji image sets (shime1.png … shime46.png) from folders and zips, validates them and stores
/// them in the pet library. Paths inside a zip are never used to write files: frames are read into memory by
/// file name and written to paths this class builds itself.
/// </summary>
public static class PetPackReader
{
    public const int MaxPngBytes = 2 * 1024 * 1024;
    public const long MaxPackBytes = 40L * 1024 * 1024;
    /// <summary>Entries looked at per zip (a zip may hold several characters) and per folder.</summary>
    public const int MaxZipEntries = 2000, MaxFilesPerFolder = 200;
    public const int MaxFrameSize = 1024;

    private static readonly Regex FrameName = new(@"^shime(\d{1,3})\.png$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>N for a file called shime&lt;N&gt;.png with N in 1–46, else null.</summary>
    public static int? FrameNumber(string fileName, int max = ShimejiFrames.NumFrames)
    {
        var m = FrameName.Match(fileName);
        return m.Success && int.TryParse(m.Groups[1].Value, out var n) && n >= 1 && n <= max ? n : null;
    }

    private sealed record Candidate(string Name, Dictionary<int, byte[]> Frames, PetMapping? Mapping);

    public const string MappingFile = "hanami-pet.json";
    private const int MaxMappingBytes = 2 * 1024 * 1024;

    /// <summary>A pack's frame map: its hanami-pet.json, else the animations in its own conf/actions.xml, else null (default).</summary>
    private static PetMapping? ReadMapping(string? json, string? actionsXml)
    {
        if (json is not null)
        {
            try
            {
                var m = JsonSerializer.Deserialize<PetMapping>(json, Json.Options);
                if (m is not null) return m;
            }
            catch (JsonException) { }
        }
        return actionsXml is null ? null : PetAnimations.MappingFromActionsXml(actionsXml);
    }

    private static string? ReadSmallText(string path) =>
        File.Exists(path) && new FileInfo(path).Length <= MaxMappingBytes ? File.ReadAllText(path) : null;

    // ---- folders ---------------------------------------------------------------------------------

    /// <summary>Whether a folder holds something the pet import takes: a Petdex pet or Shimeji images, in the places it looks.</summary>
    public static bool HasPetFiles(string folder)
    {
        if (PetdexReader.HasPet(folder) || ShimejiBundle.HasBundle(folder)) return true;
        foreach (var dir in ImageFolders(folder))
            if (Directory.EnumerateFiles(dir).Take(MaxFilesPerFolder).Any(f => FrameNumber(Path.GetFileName(f)) is not null)) return true;
        return false;
    }

    public static PetImportResult ImportFolder(PetLibrary library, string folder)
    {
        if (PetdexReader.ImportFolder(library, folder) is { } petdex) return petdex;   // a Petdex pet (pet.json), not a Shimeji set
        if (ShimejiBundle.ImportFolder(library, folder) is { } bundle) return bundle;   // a shimeji.org bundle (animation.json)
        var result = new PetImportResult(new(), new());
        var found = new List<Candidate>();
        foreach (var dir in ImageFolders(folder))
        {
            var frames = new Dictionary<int, byte[]>();
            foreach (var file in Directory.EnumerateFiles(dir).Take(MaxFilesPerFolder))
            {
                if (FrameNumber(Path.GetFileName(file)) is not { } n) continue;
                if (new FileInfo(file).Length > MaxPngBytes) { frames[n] = []; continue; }   // empty = oversize, rejected by Validate
                frames[n] = File.ReadAllBytes(file);
            }
            if (frames.Count > 0)
                found.Add(new Candidate(NameOfFolder(dir, folder), frames,
                    ReadMapping(ReadSmallText(Path.Combine(dir, MappingFile)), ReadSmallText(Path.Combine(dir, "conf", "actions.xml")))));
        }
        if (found.Count == 0) result.Rejected.Add($"No Shimeji images (shime1.png … shime{ShimejiFrames.NumFrames}.png) found in “{Path.GetFileName(folder.TrimEnd('\\', '/'))}”.");
        Adopt(library, found, result);
        return result;
    }

    /// <summary>The folder itself, its img/, one level deeper, and img/&lt;Name&gt; (shimeji-ee's own layout).</summary>
    private static IEnumerable<string> ImageFolders(string root)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> Candidates()
        {
            yield return root;
            var img = Path.Combine(root, "img");
            if (Directory.Exists(img))
            {
                yield return img;
                foreach (var d in Directory.EnumerateDirectories(img)) yield return d;
            }
            foreach (var d in Directory.EnumerateDirectories(root))
            {
                yield return d;
                var inner = Path.Combine(d, "img");
                if (Directory.Exists(inner)) yield return inner;
            }
        }
        foreach (var dir in Candidates())
            if (seen.Add(Path.GetFullPath(dir))) yield return dir;
    }

    private static string NameOfFolder(string dir, string root)
    {
        var name = Path.GetFileName(dir.TrimEnd('\\', '/'));
        if (name.Equals("img", StringComparison.OrdinalIgnoreCase))
            name = Path.GetFileName(Path.GetDirectoryName(dir.TrimEnd('\\', '/')) ?? "");
        return string.IsNullOrWhiteSpace(name) ? Path.GetFileName(root.TrimEnd('\\', '/')) : name;
    }

    // ---- zips ------------------------------------------------------------------------------------

    public static PetImportResult ImportZip(PetLibrary library, string zipPath)
    {
        if (PetdexReader.ImportZip(library, zipPath) is { } petdex) return petdex;
        if (ShimejiBundle.ImportZip(library, zipPath) is { } bundle) return bundle;
        var result = new PetImportResult(new(), new());
        var fallbackName = Path.GetFileNameWithoutExtension(zipPath);
        var groups = new Dictionary<string, Dictionary<int, byte[]>>(StringComparer.OrdinalIgnoreCase);
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // hanami-pet.json and conf/actions.xml by path
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries.Take(MaxZipEntries))
            {
                if (entry.Name.Length == 0) continue;
                var path = entry.FullName.Replace('\\', '/');
                if (entry.Name.Equals(MappingFile, StringComparison.OrdinalIgnoreCase)
                    || (entry.Name.Equals("actions.xml", StringComparison.OrdinalIgnoreCase) && path.Contains("/conf/", StringComparison.OrdinalIgnoreCase)))
                {
                    if (entry.Length <= MaxMappingBytes && !path.Split('/').Contains(".."))
                    {
                        using var tr = new StreamReader(entry.Open());
                        texts[path] = tr.ReadToEnd();
                    }
                    continue;
                }
                if (FrameNumber(entry.Name) is not { } n) continue;
                if (path.Split('/').Contains("..") || path.StartsWith('/') || path.Contains(':')) continue;   // never trust entry paths
                var dir = path[..(path.LastIndexOf('/') + 1)].TrimEnd('/');
                if (!groups.TryGetValue(dir, out var frames)) groups[dir] = frames = new();
                if (frames.Count >= MaxFilesPerFolder) continue;
                if (entry.Length > MaxPngBytes) { frames[n] = []; continue; }
                using var input = entry.Open();
                using var ms = new MemoryStream();
                input.CopyTo(ms);
                frames[n] = ms.ToArray();
            }
        }
        catch (InvalidDataException)
        {
            result.Rejected.Add($"“{Path.GetFileName(zipPath)}” isn't a readable zip file.");
            return result;
        }

        string? Text(string dir, string rel) => texts.GetValueOrDefault(dir.Length == 0 ? rel : $"{dir}/{rel}");
        var found = groups.Select(kv => new Candidate(NameOfZipFolder(kv.Key, fallbackName), kv.Value,
            ReadMapping(Text(kv.Key, MappingFile), Text(kv.Key, "conf/actions.xml")))).ToList();
        if (found.Count == 0) result.Rejected.Add($"No Shimeji images (shime1.png … shime{ShimejiFrames.NumFrames}.png) found in “{Path.GetFileName(zipPath)}”.");
        Adopt(library, found, result);
        return result;
    }

    private static string NameOfZipFolder(string dir, string fallback)
    {
        var parts = dir.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var i = parts.Length - 1;
        if (i >= 0 && parts[i].Equals("img", StringComparison.OrdinalIgnoreCase)) i--;
        return i >= 0 ? parts[i] : fallback;
    }

    // ---- validate + store ------------------------------------------------------------------------

    private static void Adopt(PetLibrary library, List<Candidate> found, PetImportResult result)
    {
        foreach (var candidate in found)
        {
            var c = candidate;
            if (PetFrameSizes.Equalize(c.Frames, c.Mapping) is { } equal) c = c with { Frames = equal.Frames, Mapping = equal.Mapping };
            var check = Validate(c.Frames, c.Mapping);
            if (check.Error is { } error) { result.Rejected.Add($"“{c.Name}”: {error}"); continue; }
            result.Imported.Add(library.Add(c.Name, c.Frames, check.Width, check.Height, c.Mapping));
        }
    }

    public sealed record Validation(string? Error, int Width, int Height, PetAnimations? Animations = null);

    /// <summary>
    /// Checks every PNG decodes and all frames share one size, then that the frames the pack's animations need to stand,
    /// walk, fall and be dragged exist (the default numbering, or the pack's own <paramref name="mapping"/>).
    /// </summary>
    public static Validation Validate(IReadOnlyDictionary<int, byte[]> frames, PetMapping? mapping = null)
    {
        if (frames.Values.Sum(b => (long)b.Length) > MaxPackBytes)
            return new($"the images add up to more than {MaxPackBytes / 1024 / 1024} MB", 0, 0);

        int width = 0, height = 0;
        foreach (var (n, bytes) in frames.OrderBy(kv => kv.Key))
        {
            if (bytes.Length == 0) return new($"shime{n}.png is larger than {MaxPngBytes / 1024 / 1024} MB", 0, 0);
            if (!TryDecodeSize(bytes, out var w, out var h)) return new($"shime{n}.png isn't a valid PNG image", 0, 0);
            if (w > MaxFrameSize || h > MaxFrameSize) return new($"shime{n}.png is {w}×{h}, larger than {MaxFrameSize}×{MaxFrameSize}", 0, 0);
            if (width == 0) (width, height) = (w, h);
            else if ((w, h) != (width, height)) return new($"the frames aren't all the same size (shime{n}.png is {w}×{h}, others {width}×{height})", 0, 0);
        }
        if (width == 0) return new("it has no images", 0, 0);

        var animations = PetAnimations.FromMapping(mapping, width, height);
        var missing = animations.RequiredFrames.Where(n => !frames.ContainsKey(n)).ToList();
        if (missing.Count > 0)
            return new($"missing required frame{(missing.Count == 1 ? "" : "s")} {string.Join(", ", missing.Select(n => $"shime{n}"))}"
                + (missing.Count >= 5 && mapping is null ? " (this pack probably gives its images names like air.png instead of numbering them as shime2.png, which Hanami can't read yet)" : ""), 0, 0);
        return new(null, width, height, animations);
    }

    /// <summary>Whether <paramref name="bytes"/> is a PNG the system can decode, and its size.</summary>
    public static bool TryDecodeSize(byte[] bytes, out int width, out int height)
    {
        width = height = 0;
        try
        {
            if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47) return false;
            using var ms = new MemoryStream(bytes);
            var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            (width, height) = (frame.PixelWidth, frame.PixelHeight);
            return width > 0 && height > 0;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or InvalidOperationException or IOException or ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>The pet packs in Library/pets/: one folder per pack with manifest.json and img/shime&lt;N&gt;.png.</summary>
public sealed class PetLibrary
{
    public const string IdPrefix = "pet-";

    private readonly Library _library;

    public PetLibrary(Library library) => _library = library;

    public string Dir => Path.Combine(_library.Root, "pets");

    /// <summary>Ids also arrive from packs and settings: plain names only, no separators or "..".</summary>
    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 40 && id.StartsWith(IdPrefix, StringComparison.Ordinal)
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    public string DirOf(string id) =>
        IsValidId(id) ? Path.Combine(Dir, id) : throw new ArgumentException($"Invalid pet pack id: {id}");

    public string FramePath(string id, int frame) => Path.Combine(DirOf(id), "img", $"shime{frame}.png");

    public bool Exists(string id) => IsValidId(id) && File.Exists(Path.Combine(DirOf(id), "manifest.json"));

    public PetPackManifest? Read(string id)
    {
        try
        {
            var path = Path.Combine(DirOf(id), "manifest.json");
            var manifest = File.Exists(path) ? JsonSerializer.Deserialize<PetPackManifest>(File.ReadAllText(path), Json.Options) : null;
            return manifest is { IsPetdex: true } && manifest.MappingVersion < PetdexLayout.MappingVersion ? Upgrade(manifest) : manifest;
        }
        catch (Exception ex) when (ex is JsonException or IOException or ArgumentException) { return null; }
    }

    /// <summary>
    /// Gives a Petdex pack stored by an older version the current mapping (rebuilt from the frames it has) and saves it, so
    /// packs added before a mapping change behave like new ones. Left as it is when it can't be rebuilt.
    /// </summary>
    private PetPackManifest Upgrade(PetPackManifest m)
    {
        try
        {
            var stand = m.Mapping?.Animations?.GetValueOrDefault("stand")?.FirstOrDefault();
            var built = PetdexLayout.Rebuild(m.Frames, stand?.AnchorX ?? m.FrameWidth / 2, stand?.AnchorY ?? m.FrameHeight);
            if (built is null) return m;
            m.Mapping = built.Mapping;
            m.Abilities = built.Abilities;
            m.MappingVersion = PetdexLayout.MappingVersion;
            File.WriteAllText(Path.Combine(DirOf(m.Id), "manifest.json"), JsonSerializer.Serialize(m, Json.FileOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return m;
    }

    public IEnumerable<PetPackManifest> Manifests()
    {
        if (!Directory.Exists(Dir)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(Dir))
            if (Read(Path.GetFileName(dir)) is { } m && m.Id == Path.GetFileName(dir)) yield return m;
    }

    public List<PetPackInfo> List() => Manifests().OrderBy(m => m.CreatedAt).Select(Info).ToList();

    public PetPackInfo Info(PetPackManifest m)
    {
        var caps = m.CapabilitiesFor(m.Frames);
        var size = new DirectoryInfo(DirOf(m.Id)).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        return new PetPackInfo(m.Id, m.Name, $"{Library.Origin}/pets/{m.Id}/img/shime1.png", m.Frames.Count, size,
            m.FrameWidth, m.FrameHeight, caps, m.Kind,
            CreditFor(m));
    }

    /// <summary>"by &lt;name&gt; · Petdex", "· shimeji.org" or "· Hanami Shimeji 1.0.4" for a pack downloaded from one of them, "Shimeji bundle" for a bundle, else null.</summary>
    private static string? CreditFor(PetPackManifest m)
    {
        if (m.Source is { } src && SiteLabels.TryGetValue(src.Site, out var label))
        {
            if (!string.IsNullOrWhiteSpace(src.Version)) label += $" {src.Version}";
            return string.IsNullOrWhiteSpace(src.SubmittedBy) ? label : $"by {src.SubmittedBy} · {label}";
        }
        return m.Kind == PetPackManifest.KindBundle ? "Shimeji bundle" : null;
    }

    private static readonly Dictionary<string, string> SiteLabels = new() { ["petdex"] = "Petdex", ["shimeji.org"] = "shimeji.org", [HanamiShimejiSource.Site] = HanamiShimejiSource.Title };

    /// <summary>Records where a pack was downloaded from (so it is credited and the browse window can say "Added").</summary>
    public PetPackManifest SetSource(PetPackManifest m, PetSource source)
    {
        m.Source = source;
        File.WriteAllText(Path.Combine(DirOf(m.Id), "manifest.json"), JsonSerializer.Serialize(m, Json.FileOptions));
        return m;
    }

    /// <summary>Stores a validated image set as a new pack.</summary>
    public PetPackManifest Add(string name, IReadOnlyDictionary<int, byte[]> frames, int width, int height, PetMapping? mapping = null,
        string kind = PetPackManifest.KindShimeji, PetSource? source = null, PetCapabilities? abilities = null)
    {
        var id = IdPrefix + Guid.NewGuid().ToString("N")[..8];
        var dir = DirOf(id);
        var staging = dir + ".importing";
        Directory.CreateDirectory(Path.Combine(staging, "img"));
        try
        {
            foreach (var (n, bytes) in frames) File.WriteAllBytes(Path.Combine(staging, "img", $"shime{n}.png"), bytes);
            var manifest = new PetPackManifest
            {
                Id = id, Name = CleanName(name), CreatedAt = DateTime.UtcNow, FrameWidth = width, FrameHeight = height,
                Frames = frames.Keys.Order().ToList(), Mapping = mapping,
                Kind = kind, Source = source, Abilities = abilities,
            };
            manifest.StandHeight = PetSize.StandHeight(manifest.Animations(), n => frames.GetValueOrDefault(n));
            if (kind == PetPackManifest.KindPetdex) manifest.MappingVersion = PetdexLayout.MappingVersion;
            File.WriteAllText(Path.Combine(staging, "manifest.json"), JsonSerializer.Serialize(manifest, Json.FileOptions));
            Directory.Move(staging, dir);
            return manifest;
        }
        catch
        {
            try { Directory.Delete(staging, recursive: true); } catch { }
            throw;
        }
    }

    /// <summary>
    /// The manifest with its stand height measured and saved, when it had none (packs imported before sizes were normalised).
    /// Stays 0 when the frames can't be read.
    /// </summary>
    public PetPackManifest EnsureStandHeight(PetPackManifest m)
    {
        if (m.StandHeight > 0) return m;
        try
        {
            m.StandHeight = PetSize.StandHeight(m.Animations(), n => File.Exists(FramePath(m.Id, n)) ? File.ReadAllBytes(FramePath(m.Id, n)) : null);
            if (m.StandHeight > 0) File.WriteAllText(Path.Combine(DirOf(m.Id), "manifest.json"), JsonSerializer.Serialize(m, Json.FileOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return m;
    }

    /// <summary>
    /// Older packs that look like the same pet as <paramref name="added"/>: the same kind and name (ignoring case), oldest
    /// first. Only a guess (many Shimeji-ee sets are simply called "Shimeji"), so the caller asks before replacing them.
    /// </summary>
    public List<PetPackManifest> SameAs(PetPackManifest added) =>
        Manifests().Where(m => m.Id != added.Id && m.Kind == added.Kind && string.Equals(m.Name, added.Name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.CreatedAt).ToList();

    /// <summary>
    /// Makes <paramref name="added"/> take the place of <paramref name="replaced"/>: it gets their spot in the list (the oldest
    /// date) and, when it came without one, their credit; then they are deleted. The caller moves their pets over first.
    /// The new pack keeps its own id, so nothing that cached the old frames (pets, the settings page) shows stale art.
    /// The old folders are moved aside before anything is deleted: when one is in use this throws with every old pack still whole.
    /// </summary>
    public PetPackManifest TakeOver(PetPackManifest added, IReadOnlyList<PetPackManifest> replaced)
    {
        if (replaced.Count == 0) return added;
        foreach (var stale in Directory.EnumerateDirectories(Dir, IdPrefix + "*" + ReplacedSuffix).ToList()) DeleteReplaced(stale);   // left by an earlier try
        var aside = new List<string>();
        try
        {
            foreach (var m in replaced.Where(m => Exists(m.Id)))
            {
                Directory.Move(DirOf(m.Id), DirOf(m.Id) + ReplacedSuffix);
                aside.Add(DirOf(m.Id));
            }
            added.CreatedAt = replaced.Min(m => m.CreatedAt);
            added.Source ??= replaced.Select(m => m.Source).FirstOrDefault(s => s is not null);
            File.WriteAllText(Path.Combine(DirOf(added.Id), "manifest.json"), JsonSerializer.Serialize(added, Json.FileOptions));
        }
        catch
        {
            foreach (var dir in aside) Directory.Move(dir + ReplacedSuffix, dir);
            throw;
        }
        foreach (var dir in aside) DeleteReplaced(dir + ReplacedSuffix);
        return added;
    }

    /// <summary>A replaced pack's folder on its way out; the dot makes it an invalid id, so it is never listed.</summary>
    private const string ReplacedSuffix = ".replaced";

    private static void DeleteReplaced(string dir)
    {
        try { Directory.Delete(dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // the next TakeOver tries again
    }

    public void Rename(string id, string name)
    {
        var m = Read(id) ?? throw new InvalidOperationException("Pet pack not found.");
        m.Name = CleanName(name, m.Name);
        File.WriteAllText(Path.Combine(DirOf(id), "manifest.json"), JsonSerializer.Serialize(m, Json.FileOptions));
    }

    public void Delete(string id)
    {
        if (!Exists(id)) throw new InvalidOperationException("Pet pack not found.");
        Directory.Delete(DirOf(id), recursive: true);
    }

    /// <summary>
    /// Re-checks a pack that arrived from a .hanamipack (extracted to <paramref name="staging"/>): only
    /// manifest.json and img/shime&lt;N&gt;.png are accepted, and the images must pass the same validation as an import.
    /// </summary>
    public static string? VerifyExtracted(string staging)
    {
        try
        {
            var manifestPath = Path.Combine(staging, "manifest.json");
            if (!File.Exists(manifestPath)) return "has no manifest";
            var manifest = JsonSerializer.Deserialize<PetPackManifest>(File.ReadAllText(manifestPath), Json.Options);
            if (manifest is null || !IsValidId(manifest.Id)) return "has an invalid manifest";
            var frames = new Dictionary<int, byte[]>();
            var imgDir = Path.Combine(staging, "img");
            if (!Directory.Exists(imgDir)) return "has no images";
            foreach (var file in Directory.EnumerateFiles(imgDir).Take(PetPackReader.MaxFilesPerFolder))
            {
                if (PetPackReader.FrameNumber(Path.GetFileName(file), manifest.MaxFrame) is not { } n) continue;
                frames[n] = new FileInfo(file).Length > PetPackReader.MaxPngBytes ? [] : File.ReadAllBytes(file);
            }
            return PetPackReader.Validate(frames, manifest.Mapping).Error;
        }
        catch (Exception ex) when (ex is JsonException or IOException) { return "is unreadable"; }
    }

    private static string CleanName(string name, string fallback = "Pet")
    {
        var n = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (n.Length > 60) n = n[..60].TrimEnd();
        return n.Length == 0 ? fallback : n;
    }
}
