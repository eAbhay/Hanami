using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Hanami.Core.Pets;

/// <summary>What getting a pack needs from its catalogue entry, as checked by <see cref="HanamiShimejiSource.ParseCatalog"/> (the website shows the rest).</summary>
public sealed record ShimejiCatalogPack(string Slug, string Name, string Version, string AuthorName, Uri DownloadUrl, string Sha256, long SizeBytes)
{
    public PetSource ToSource() => new() { Site = HanamiShimejiSource.Site, Slug = Slug, SubmittedBy = AuthorName, Version = Version };
}

/// <summary>
/// The pure parts of browsing the Hanami Shimeji website (the companion repo eAbhay/Hanami-Shimeji): its addresses, and
/// reading the <c>data/catalog.json</c> it publishes, which is treated as untrusted input. The tab shows the real site; its
/// Download buttons are taken by Hanami (see docs/CONTRACTS.md, "Browsing Hanami Shimeji").
/// </summary>
public static class HanamiShimejiSource
{
    public const string Site = "hanami-shimeji";
    public const string Title = "Hanami Shimeji";

    /// <summary>Overrides the catalogue for testing: an allowed https address, or a local catalog.json path (see <see cref="HanamiShimejiClient"/>).</summary>
    public const string CatalogOverrideVariable = "HANAMI_SHIMEJI_CATALOG";

    public const string StartUrl = "https://eabhay.github.io/Hanami-Shimeji/";
    public const string CatalogUrl = StartUrl + "data/catalog.json";

    /// <summary>The repo's releases, betas included (<c>/releases/latest</c> can't see those, and it knows one release per repo, not per pack).</summary>
    public const string ReleasesUrl = "https://api.github.com/repos/eAbhay/Hanami-Shimeji/releases?per_page=100";
    public const int ReleasesPerPage = 100, MaxReleasePages = 5;
    public const long MaxReleasesBytes = 4L * 1024 * 1024;

    public const long MaxCatalogBytes = 2L * 1024 * 1024;
    public const int MaxPacks = 500;
    /// <summary>The schema's own limit for a pack ZIP (41943040 bytes).</summary>
    public const long MaxDownloadBytes = 40L * 1024 * 1024;

    private static readonly Regex SlugPattern = new(@"^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant);
    private static readonly Regex Sha256Pattern = new(@"^[a-f0-9]{64}$", RegexOptions.CultureInvariant);
    /// <summary>A pack ZIP of one of the repo's releases (GitHub ignores case in the owner and repo, not in the tag).</summary>
    private static readonly Regex ReleaseZipPattern = new(@"^/(?i:eAbhay/Hanami-Shimeji)/releases/download/(?<slug>[a-z0-9]+(?:-[a-z0-9]+)*)-v\d[0-9A-Za-z.-]*/[^/]+\.zip$", RegexOptions.CultureInvariant);
    private static readonly Regex VersionPattern = new(@"^\d{1,6}\.\d{1,6}\.\d{1,6}(?:-[0-9A-Za-z.-]{1,40})?$", RegexOptions.CultureInvariant);

    public static bool IsValidSlug(string? slug) => slug is { Length: > 0 and <= 80 } && SlugPattern.IsMatch(slug);

    // ---- addresses -------------------------------------------------------------------------------

    /// <summary>Where the catalogue and pack ZIPs may come from: the website, the repo's releases and its raw files.</summary>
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

    /// <summary>A page of <see cref="ReleasesUrl"/>: the only thing asked of GitHub's API, and never an address a pack may name.</summary>
    public static bool IsReleasesUrl(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && (uri.AbsoluteUri == ReleasesUrl || uri.AbsoluteUri.StartsWith(ReleasesUrl + "&page=", StringComparison.Ordinal));

    /// <summary>Whether a redirect may be followed: an allowed address, or one of GitHub's release file hosts.</summary>
    public static bool IsAllowedRedirect(Uri? uri) =>
        IsAllowedUrl(uri)
        || (uri is { IsAbsoluteUri: true, Scheme: "https" } && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo)
            && RedirectHosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether the tab may navigate to an address: only the website itself (other links open in the default browser).</summary>
    public static bool IsPageUrl(Uri? uri) => IsAllowedUrl(uri) && uri!.Host.Equals("eabhay.github.io", StringComparison.OrdinalIgnoreCase);

    /// <summary>A pack's details on the site, <c>…/Hanami-Shimeji/#pack=&lt;slug&gt;</c> (other fragment parameters and the query ignored): the slug, else null.</summary>
    public static string? ItemFromUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsPageUrl(uri)) return null;
        foreach (var part in uri.Fragment.TrimStart('#').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0 || part[..eq] != "pack") continue;
            var slug = Uri.UnescapeDataString(part[(eq + 1)..]);
            return IsValidSlug(slug) ? slug : null;
        }
        return null;
    }

    /// <summary>The pack a Download button of the site is for (its link is the ZIP of a release tagged <c>&lt;slug&gt;-v&lt;version&gt;</c>), else null.</summary>
    public static string? ItemFromDownloadUrl(Uri? uri) =>
        IsAllowedUrl(uri) && uri!.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && ReleaseZipPattern.Match(uri.AbsolutePath) is { Success: true } m && IsValidSlug(m.Groups["slug"].Value) ? m.Groups["slug"].Value : null;

    // ---- the catalogue ---------------------------------------------------------------------------

    /// <summary>The packs of a catalogue that passed every check, and how many entries were dropped.</summary>
    public sealed record Catalog(IReadOnlyList<ShimejiCatalogPack> Packs, int Dropped)
    {
        public ShimejiCatalogPack? Find(string slug) => Packs.FirstOrDefault(p => p.Slug == slug);
    }

    /// <summary>
    /// Reads <c>data/catalog.json</c> (schema version 1). Throws <see cref="FormatException"/> when the file as a whole can't be
    /// used; drops single packs that fail a check (see docs/CONTRACTS.md for the list). <paramref name="allowUrl"/> decides
    /// which download addresses are acceptable (<see cref="IsAllowedUrl"/> unless testing against local files).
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
        var version = Str(p["version"], 60);
        if (name is null || version is null || !VersionPattern.IsMatch(version)) return null;
        if (p["author"] is not JsonObject author || Str(author["name"], 80) is not { } authorName) return null;

        if (p["download"] is not JsonObject download) return null;
        var sha = Str(download["sha256"], 64);
        if (sha is null || !Sha256Pattern.IsMatch(sha)) return null;
        var bytes = Long(download["sizeBytes"]) ?? 0;
        if (bytes is < 1 or > MaxDownloadBytes) return null;
        if (Address(download["url"], baseUri, allowUrl) is not { } downloadUrl) return null;

        return new ShimejiCatalogPack(slug!, name, version, authorName, downloadUrl, sha, bytes);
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

    // ---- the latest release ------------------------------------------------------------------------

    /// <summary>
    /// Points every pack at its latest release, whatever version the catalogue names: the highest-versioned proper release, or
    /// the highest beta while the pack has no proper one. A pack without a usable release stays as the catalogue has it.
    /// </summary>
    public static Catalog WithLatestReleases(Catalog catalog, IReadOnlyCollection<ReleaseInfo> releases, Func<Uri, bool>? allowUrl = null) =>
        catalog with { Packs = catalog.Packs.Select(p => WithLatestRelease(p, releases, allowUrl ?? IsAllowedUrl)).ToList() };

    private static ShimejiCatalogPack WithLatestRelease(ShimejiCatalogPack pack, IEnumerable<ReleaseInfo> releases, Func<Uri, bool> allowUrl)
    {
        var prefix = pack.Slug + "-v";   // the repo's tags are <slug>-v<version>
        ShimejiCatalogPack? best = null;
        SemVer? bestVersion = null;
        var bestIsBeta = true;
        foreach (var r in releases)
        {
            if (r.Draft || !r.Tag.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var text = r.Tag[prefix.Length..];
            if (!VersionPattern.IsMatch(text) || !SemVer.TryParse(text, out var version)) continue;
            var beta = r.Prerelease || version.IsPrerelease;
            if (bestVersion is not null && (beta == bestIsBeta ? !(version > bestVersion) : beta)) continue;
            if (FromRelease(pack, r, text, allowUrl) is not { } candidate) continue;
            (best, bestVersion, bestIsBeta) = (candidate, version, beta);
        }
        return best ?? pack;
    }

    /// <summary>The pack as a release has it, or null when the release can't be used: it needs exactly one ZIP, with GitHub's SHA-256 of it.</summary>
    private static ShimejiCatalogPack? FromRelease(ShimejiCatalogPack pack, ReleaseInfo release, string version, Func<Uri, bool> allowUrl)
    {
        if (version == pack.Version) return pack;   // the catalogue describes this very release: keep its own checksum

        var zips = release.Assets.Where(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        if (zips.Count != 1 || zips[0] is not { Digest: { } digest, Size: >= 1 and <= MaxDownloadBytes } zip) return null;
        if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || !Sha256Pattern.IsMatch(digest[7..])) return null;
        if (!Uri.TryCreate(zip.Url, UriKind.Absolute, out var url) || !allowUrl(url)) return null;
        return pack with { Version = version, DownloadUrl = url, Sha256 = digest[7..], SizeBytes = zip.Size };
    }

    // ---- checks ---------------------------------------------------------------

    public static string Sha256Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>Whether <paramref name="bytes"/> hash to the catalogue's checksum (lowercase hex; compared in constant time).</summary>
    public static bool ChecksumMatches(ReadOnlySpan<byte> bytes, string expectedSha256) =>
        Sha256Pattern.IsMatch(expectedSha256)
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sha256Hex(bytes)), Encoding.ASCII.GetBytes(expectedSha256));

    /// <summary>Whether a pack from this catalogue is already in the library (its source names the slug).</summary>
    public static bool IsAdded(IEnumerable<PetPackManifest> manifests, string slug) =>
        manifests.Any(m => m.Source is { Site: Site } s && s.Slug == slug);
}
