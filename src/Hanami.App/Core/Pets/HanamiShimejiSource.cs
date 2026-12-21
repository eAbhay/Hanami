using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hanami.Core.Pets;

/// <summary>One pack of the Hanami Shimeji catalogue, as checked by <see cref="HanamiShimejiSource.ParseCatalog"/>.</summary>
public sealed record ShimejiCatalogPack(
    string Slug, string Name, string Description, string Version,
    string AuthorName, string? AuthorUrl,
    string CharacterName, string CharacterSource, string RightsHolder, bool Original,
    string LicenceName, string LicenceBasis, string? LicenceUrl, string Attribution,
    int FrameWidth, int FrameHeight, IReadOnlyList<int> Frames, PetCapabilities Capabilities,
    Uri PreviewImage, Uri? PreviewAnimation, Uri? PreviewContactSheet,
    Uri DownloadUrl, string Sha256, long SizeBytes,
    IReadOnlyList<string> Tags, string PublishedAt, string? UpdatedAt)
{
    public PetSource ToSource() => new() { Site = HanamiShimejiSource.Site, Slug = Slug, SubmittedBy = AuthorName };

    /// <summary>A preview's address by its name in the page's paths (image, animation, contactSheet), or null.</summary>
    public Uri? Preview(string kind) => kind switch
    {
        "image" => PreviewImage,
        "animation" => PreviewAnimation,
        "contactSheet" => PreviewContactSheet,
        _ => null,
    };
}

/// <summary>
/// The pure parts of browsing the Hanami Shimeji catalogue (the companion repo eAbhay/Hanami-Shimeji): its addresses, the
/// page's addresses, and reading <c>data/catalog.json</c>, which is treated as untrusted input. The tab shows a page of
/// Hanami's own on the made-up host <see cref="PageHost"/>; the host fetches the catalogue and previews for it (see
/// docs/CONTRACTS.md, "Browsing Hanami Shimeji").
/// </summary>
public static class HanamiShimejiSource
{
    public const string Site = "hanami-shimeji";
    public const string Title = "Hanami Shimeji";

    /// <summary>
    /// Whether the catalogue is public. Until the owner publishes it (repo public, release out) the tab only shows in dev mode
    /// or with <see cref="CatalogOverrideVariable"/> set, so released builds don't show a tab that can't load.
    /// </summary>
    public const bool Launched = false;

    /// <summary>Overrides the catalogue for testing: an allowed https address, or a local catalog.json path (see <see cref="HanamiShimejiClient"/>).</summary>
    public const string CatalogOverrideVariable = "HANAMI_SHIMEJI_CATALOG";

    public const string CatalogUrl = "https://raw.githubusercontent.com/eAbhay/Hanami-Shimeji/main/data/catalog.json";

    /// <summary>The page's host: never resolved, every request to it is answered by Hanami (WebResourceRequested).</summary>
    public const string PageHost = "shimeji.hanami";
    public const string StartUrl = "https://" + PageHost + "/";

    public const long MaxCatalogBytes = 2L * 1024 * 1024;
    public const int MaxPacks = 500;
    /// <summary>The schema's own limit for a pack ZIP (41943040 bytes).</summary>
    public const long MaxDownloadBytes = 40L * 1024 * 1024;
    public const long MaxPreviewBytes = 8L * 1024 * 1024;

    public static readonly string[] PreviewKinds = ["image", "animation", "contactSheet"];
    public static readonly string[] LicenceBases = ["original", "permission", "open-licence", "fan-work-policy", "public-domain"];

    private static readonly Regex SlugPattern = new(@"^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant);
    private static readonly Regex Sha256Pattern = new(@"^[a-f0-9]{64}$", RegexOptions.CultureInvariant);
    private static readonly Regex VersionPattern = new(@"^\d{1,6}\.\d{1,6}\.\d{1,6}(?:-[0-9A-Za-z.-]{1,40})?$", RegexOptions.CultureInvariant);

    public static bool IsValidSlug(string? slug) => slug is { Length: > 0 and <= 80 } && SlugPattern.IsMatch(slug);

    // ---- addresses -------------------------------------------------------------------------------

    /// <summary>Where the catalogue, its previews and pack ZIPs may come from: the repo's raw files, its GitHub pages (releases) and its Pages site.</summary>
    private static readonly (string host, string pathPrefix)[] Allowed =
    [
        ("raw.githubusercontent.com", "/eAbhay/Hanami-Shimeji/"),
        ("github.com", "/eAbhay/Hanami-Shimeji/"),
        ("eabhay.github.io", "/Hanami-Shimeji/"),
    ];

    /// <summary>Where GitHub sends a release download: any path, as the address is signed and one-off.</summary>
    private static readonly string[] RedirectHosts = ["objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    /// <summary>An https address on the default port under one of the catalogue's allowed host/path pairs (the path compared case-insensitively, as GitHub does).</summary>
    public static bool IsAllowedUrl(Uri? uri) =>
        uri is { IsAbsoluteUri: true, Scheme: "https" } && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo)
        && !uri.AbsolutePath.Contains("/../", StringComparison.Ordinal)
        && Allowed.Any(a => uri.Host.Equals(a.host, StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.StartsWith(a.pathPrefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a redirect may be followed: an allowed address, or one of GitHub's release file hosts.</summary>
    public static bool IsAllowedRedirect(Uri? uri) =>
        IsAllowedUrl(uri)
        || (uri is { IsAbsoluteUri: true, Scheme: "https" } && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo)
            && RedirectHosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether the tab may navigate to an address: only the page's own host.</summary>
    public static bool IsPageUrl(Uri? uri) =>
        uri is { IsAbsoluteUri: true, Scheme: "https" } && uri.IsDefaultPort && uri.Host.Equals(PageHost, StringComparison.OrdinalIgnoreCase);

    /// <summary>A pack page, <c>https://shimeji.hanami/#pack=&lt;slug&gt;</c> (other fragment parameters and the query ignored): the slug, else null.</summary>
    public static string? ItemFromUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsPageUrl(uri) || uri.AbsolutePath != "/") return null;
        var fragment = uri.Fragment.TrimStart('#');
        foreach (var part in fragment.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0 || part[..eq] != "pack") continue;
            var slug = Uri.UnescapeDataString(part[(eq + 1)..]);
            return IsValidSlug(slug) ? slug : null;
        }
        return null;
    }

    /// <summary>The page's "Add to Hanami" link, <c>https://shimeji.hanami/get/&lt;slug&gt;</c>: the slug, else null.</summary>
    public static string? ItemFromGetUrl(Uri? uri)
    {
        if (!IsPageUrl(uri)) return null;
        var parts = uri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 && parts[0] == "get" && IsValidSlug(parts[1]) ? parts[1] : null;
    }

    /// <summary>A preview request, <c>/preview/&lt;slug&gt;/&lt;kind&gt;</c>: the slug and kind, else null.</summary>
    public static (string Slug, string Kind)? PreviewFromPath(string absolutePath)
    {
        var parts = absolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3 && parts[0] == "preview" && IsValidSlug(parts[1]) && PreviewKinds.Contains(parts[2]) ? (parts[1], parts[2]) : null;
    }

    // ---- the catalogue ---------------------------------------------------------------------------

    /// <summary>The packs of a catalogue that passed every check, and how many entries were dropped.</summary>
    public sealed record Catalog(IReadOnlyList<ShimejiCatalogPack> Packs, int Dropped)
    {
        public ShimejiCatalogPack? Find(string slug) => Packs.FirstOrDefault(p => p.Slug == slug);
    }

    /// <summary>
    /// Reads <c>data/catalog.json</c> (schema version 1). Throws <see cref="FormatException"/> when the file as a whole can't be
    /// used; drops single packs that fail a check (see docs/CONTRACTS.md for the list). <paramref name="allowUrl"/> decides
    /// which download/preview addresses are acceptable (<see cref="IsAllowedUrl"/> unless testing against local files).
    /// </summary>
    public static Catalog ParseCatalog(string json, Uri catalogAddress, Func<Uri, bool>? allowUrl = null)
    {
        allowUrl ??= IsAllowedUrl;
        JsonNode? root;
        try { root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 16 }); }
        catch (JsonException) { throw new FormatException("The catalogue isn't valid JSON."); }
        if (root is not JsonObject obj) throw new FormatException("The catalogue isn't a JSON object.");
        if (Int(obj["schemaVersion"]) != 1) throw new FormatException("The catalogue is a newer version than this Hanami can read. Update Hanami.");
        if (obj["packs"] is not JsonArray array) throw new FormatException("The catalogue has no pack list.");

        var packs = new List<ShimejiCatalogPack>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var dropped = 0;
        foreach (var node in array.Take(MaxPacks))
        {
            if (node is JsonObject p && ParsePack(p, catalogAddress, allowUrl) is { } pack && seen.Add(pack.Slug)) packs.Add(pack);
            else dropped++;
        }
        dropped += Math.Max(0, array.Count - MaxPacks);
        return new Catalog(packs, dropped);
    }

    private static ShimejiCatalogPack? ParsePack(JsonObject p, Uri baseUri, Func<Uri, bool> allowUrl)
    {
        var slug = Str(p["slug"], 80);
        if (!IsValidSlug(slug)) return null;
        var name = Str(p["name"], 80);
        var description = Str(p["description"], 500) ?? "";
        var version = Str(p["version"], 60);
        var attribution = Str(p["attribution"], 300);
        if (name is null || version is null || !VersionPattern.IsMatch(version) || attribution is null) return null;

        if (p["author"] is not JsonObject author || Str(author["name"], 80) is not { } authorName) return null;
        if (p["character"] is not JsonObject character
            || Str(character["name"], 120) is not { } charName || Str(character["source"], 160) is not { } charSource
            || Str(character["rightsHolder"], 160) is not { } rightsHolder) return null;
        if (p["licence"] is not JsonObject licence || Str(licence["name"], 120) is not { } licenceName
            || Str(licence["basis"], 40) is not { } basis || !LicenceBases.Contains(basis)) return null;

        if (p["frameSize"] is not JsonObject size) return null;
        var w = Int(size["width"]) ?? 0;
        var h = Int(size["height"]) ?? 0;
        if (w is < 64 or > 1024 || h is < 64 or > 1024) return null;
        if (p["frames"] is not JsonArray frameArray) return null;
        var frames = new SortedSet<int>();
        foreach (var f in frameArray.Take(100))
        {
            var n = Int(f) ?? 0;
            if (n is < 1 or > ShimejiFrames.NumFrames) return null;
            frames.Add(n);
        }
        if (!Enumerable.Range(1, 10).All(frames.Contains)) return null;   // stand, walk, fall and drag: what every pack needs

        if (p["capabilities"] is not JsonObject caps) return null;
        var capabilities = new PetCapabilities(Bool(caps["climb"]), Bool(caps["ceiling"]), Bool(caps["sit"]), Bool(caps["sleep"]));

        if (p["download"] is not JsonObject download) return null;
        var sha = Str(download["sha256"], 64);
        if (sha is null || !Sha256Pattern.IsMatch(sha)) return null;
        var bytes = Long(download["sizeBytes"]) ?? 0;
        if (bytes is < 1 or > MaxDownloadBytes) return null;
        if (Address(download["url"], baseUri, allowUrl) is not { } downloadUrl) return null;

        if (p["preview"] is not JsonObject preview || Address(preview["image"], baseUri, allowUrl) is not { } image) return null;

        var tags = p["tags"] is JsonArray tagArray
            ? tagArray.Take(12).Select(t => Str(t, 40)).Where(IsValidSlug).Select(t => t!).Distinct().ToList()
            : new List<string>();

        return new ShimejiCatalogPack(
            slug!, name, description, version,
            authorName, Address(author["url"], baseUri, u => u.Scheme == Uri.UriSchemeHttps)?.AbsoluteUri,
            charName, charSource, rightsHolder, p["character"]?["original"] is JsonValue o && Bool(o),
            licenceName, basis, Address(licence["url"], baseUri, u => u.Scheme == Uri.UriSchemeHttps)?.AbsoluteUri, attribution,
            w, h, frames.ToList(), capabilities,
            image, Address(preview["animation"], baseUri, allowUrl), Address(preview["contactSheet"], baseUri, allowUrl),
            downloadUrl, sha, bytes,
            tags, Str(p["publishedAt"], 40) ?? "", Str(p["updatedAt"], 40));
    }

    /// <summary>An address from the catalogue (relative ones resolved against the catalogue's), when <paramref name="allow"/> takes it.</summary>
    private static Uri? Address(JsonNode? node, Uri baseUri, Func<Uri, bool> allow)
    {
        var text = Str(node, 2000);
        if (text is null || !Uri.TryCreate(baseUri, text, out var uri)) return null;
        return allow(uri) ? uri : null;
    }

    /// <summary>A trimmed string without control characters, at most <paramref name="max"/> characters; null when missing or empty.</summary>
    private static string? Str(JsonNode? node, int max)
    {
        if (node is not JsonValue v || !v.TryGetValue<string>(out var s)) return null;
        var clean = new StringBuilder(Math.Min(s.Length, max));
        foreach (var c in s)
        {
            if (char.IsControl(c) || c is '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E' or '\u2066' or '\u2067' or '\u2068' or '\u2069') continue;
            clean.Append(c);
        }
        var t = clean.ToString().Trim();
        if (t.Length > max) t = t[..max].TrimEnd();
        return t.Length == 0 ? null : t;
    }

    private static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    private static long? Long(JsonNode? node) => node is JsonValue v && v.TryGetValue<long>(out var l) ? l : null;
    private static bool Bool(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    // ---- checks and the page's view ---------------------------------------------------------------

    public static string Sha256Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Whether <paramref name="bytes"/> hash to the catalogue's checksum (lowercase hex; compared in constant time).</summary>
    public static bool ChecksumMatches(ReadOnlySpan<byte> bytes, string expectedSha256) =>
        Sha256Pattern.IsMatch(expectedSha256)
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sha256Hex(bytes)), Encoding.ASCII.GetBytes(expectedSha256));

    /// <summary>Whether a pack from this catalogue is already in the library (its source names the slug).</summary>
    public static bool IsAdded(IEnumerable<PetPackManifest> manifests, string slug) =>
        manifests.Any(m => m.Source is { Site: Site } s && s.Slug == slug);

    /// <summary>The image type of preview bytes (PNG, GIF, WebP or JPEG), else null: anything else is never served to the page.</summary>
    public static string? ImageType(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (b.Length >= 6 && (b[..6].SequenceEqual("GIF87a"u8) || b[..6].SequenceEqual("GIF89a"u8))) return "image/gif";
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        return null;
    }

    /// <summary>What the page gets for one pack (ShimejiPackView in docs/CONTRACTS.md): checked fields only, previews as the page's own paths.</summary>
    public static JsonObject PageView(ShimejiCatalogPack p, bool added) => new()
    {
        ["slug"] = p.Slug, ["name"] = p.Name, ["description"] = p.Description, ["version"] = p.Version,
        ["author"] = new JsonObject { ["name"] = p.AuthorName, ["url"] = p.AuthorUrl },
        ["character"] = new JsonObject { ["name"] = p.CharacterName, ["source"] = p.CharacterSource, ["rightsHolder"] = p.RightsHolder, ["original"] = p.Original },
        ["licence"] = new JsonObject { ["name"] = p.LicenceName, ["basis"] = p.LicenceBasis, ["url"] = p.LicenceUrl },
        ["attribution"] = p.Attribution,
        ["frameWidth"] = p.FrameWidth, ["frameHeight"] = p.FrameHeight,
        ["frames"] = new JsonArray(p.Frames.Select(f => (JsonNode)f).ToArray()),
        ["capabilities"] = new JsonObject { ["climb"] = p.Capabilities.Climb, ["ceiling"] = p.Capabilities.Ceiling, ["sit"] = p.Capabilities.Sit, ["sleep"] = p.Capabilities.Sleep },
        ["previews"] = new JsonObject
        {
            ["image"] = $"/preview/{p.Slug}/image",
            ["animation"] = p.PreviewAnimation is null ? null : $"/preview/{p.Slug}/animation",
            ["contactSheet"] = p.PreviewContactSheet is null ? null : $"/preview/{p.Slug}/contactSheet",
        },
        ["sizeBytes"] = p.SizeBytes,
        ["tags"] = new JsonArray(p.Tags.Select(t => (JsonNode)t).ToArray()),
        ["publishedAt"] = p.PublishedAt, ["updatedAt"] = p.UpdatedAt,
        ["added"] = added,
    };
}
