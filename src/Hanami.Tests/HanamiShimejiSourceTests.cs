using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using Hanami.Core;
using Hanami.Core.Pets;
using Xunit;

namespace Hanami.Tests;

/// <summary>
/// The Hanami Shimeji catalogue: reading catalog.json as untrusted input, the website's addresses, the checksum, "Added", the
/// credit, and the client's download path (local mirror and a fake network), all with small synthetic packs.
/// </summary>
public sealed class HanamiShimejiSourceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hanami-tests-" + Guid.NewGuid().ToString("N"));
    private static readonly Uri CatalogAddress = new(HanamiShimejiSource.CatalogUrl);
    private const string Release = "https://github.com/eAbhay/Hanami-Shimeji/releases/download/demo-v1.0.0/";

    public HanamiShimejiSourceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    /// <summary>A catalogue entry shaped like the published omen-cat one (field for field), with made-up values.</summary>
    private static JsonObject Entry(string slug = "demo-cat", string sha = "e2665ace922d9ee4bf45631a6b5287b2d9ff4e7898c804f78d5385e65e6f44e0", long size = 1900633) => new()
    {
        ["schemaVersion"] = 1, ["slug"] = slug, ["name"] = "Demo Cat",
        ["description"] = "A test pack.",
        ["author"] = new JsonObject { ["name"] = "Ana Artist", ["url"] = "https://github.com/ana" },
        ["character"] = new JsonObject { ["name"] = "Demo", ["source"] = "Demo Game", ["rightsHolder"] = "Demo Studio", ["original"] = false },
        ["licence"] = new JsonObject { ["name"] = "Unofficial fan work, non-commercial", ["basis"] = "fan-work-policy" },
        ["attribution"] = "Unofficial fan-made pack by Ana Artist.",
        ["version"] = "1.0.0",
        ["frameSize"] = new JsonObject { ["width"] = 256, ["height"] = 256 },
        ["frames"] = new JsonArray(Enumerable.Range(1, 46).Select(n => (JsonNode)n).ToArray()),
        ["capabilities"] = new JsonObject { ["climb"] = true, ["ceiling"] = true, ["sit"] = true, ["sleep"] = true },
        ["preview"] = new JsonObject { ["image"] = Release + "preview.png", ["animation"] = Release + "preview.gif", ["contactSheet"] = Release + "preview-contact-sheet-full.png" },
        ["download"] = new JsonObject { ["url"] = Release + "Demo-Cat.zip", ["sha256"] = sha, ["sizeBytes"] = size },
        ["tags"] = new JsonArray("demo", "cat", "Not A Tag"),
        ["publishedAt"] = "2026-12-21T14:50:08Z", ["updatedAt"] = "2026-12-21T14:50:08Z",
    };

    private static string Catalog(params JsonNode[] packs) =>
        new JsonObject { ["schemaVersion"] = 1, ["generatedAt"] = "2026-12-21T14:50:08Z", ["packs"] = new JsonArray(packs) }.ToJsonString();

    // ---- parsing ----------------------------------------------------------------------------------

    [Fact]
    public void ParseCatalog_ReadsAPublishedEntry()
    {
        var catalog = HanamiShimejiSource.ParseCatalog(Catalog(Entry()), CatalogAddress);
        var p = Assert.Single(catalog.Packs);
        Assert.Equal(0, catalog.Dropped);
        Assert.Equal(("demo-cat", "Demo Cat", "1.0.0", "Ana Artist"), (p.Slug, p.Name, p.Version, p.AuthorName));
        Assert.Equal(1900633, p.SizeBytes);
        Assert.Equal(Release + "Demo-Cat.zip", p.DownloadUrl.AbsoluteUri);
        Assert.Equal(new PetSource { Site = "hanami-shimeji", Slug = "demo-cat", SubmittedBy = "Ana Artist" }.SubmittedBy, p.ToSource().SubmittedBy);
    }

    [Fact]
    public void ParseCatalog_ReadsTheRealCatalogueFileShape()
    {
        // The exact top-level shape of eAbhay/Hanami-Shimeji data/catalog.json (schemaVersion 1, generatedAt, packs).
        var json = "{\"schemaVersion\":1,\"generatedAt\":\"2026-12-21T14:50:08Z\",\"packs\":[" + Entry("omen-cat").ToJsonString() + "]}";
        Assert.Equal("omen-cat", Assert.Single(HanamiShimejiSource.ParseCatalog(json, CatalogAddress).Packs).Slug);
    }

    public static TheoryData<string, Action<JsonObject>> BadEntries => new()
    {
        { "bad slug", e => e["slug"] = "Omen Cat" },
        { "slug with dots", e => e["slug"] = "../x" },
        { "no name", e => e.Remove("name") },
        { "no author", e => e.Remove("author") },
        { "bad version", e => e["version"] = "v1" },
        { "short checksum", e => e["download"]!["sha256"] = "abc" },
        { "uppercase checksum", e => e["download"]!["sha256"] = new string('A', 64) },
        { "oversized", e => e["download"]!["sizeBytes"] = HanamiShimejiSource.MaxDownloadBytes + 1 },
        { "zero size", e => e["download"]!["sizeBytes"] = 0 },
        { "http download", e => e["download"]!["url"] = "http://github.com/eAbhay/Hanami-Shimeji/releases/download/x/a.zip" },
        { "other repo", e => e["download"]!["url"] = "https://github.com/someone/else/releases/download/x/a.zip" },
        { "other host", e => e["download"]!["url"] = "https://evil.example/eAbhay/Hanami-Shimeji/a.zip" },
    };

    [Theory]
    [MemberData(nameof(BadEntries))]
    public void ParseCatalog_DropsAnEntryThatFailsACheck(string why, Action<JsonObject> spoil)
    {
        var bad = Entry("bad-one");
        spoil(bad);
        var catalog = HanamiShimejiSource.ParseCatalog(Catalog(bad, Entry("good-one")), CatalogAddress);
        Assert.True(catalog.Packs.Count == 1 && catalog.Packs[0].Slug == "good-one", why);
        Assert.Equal(1, catalog.Dropped);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"schemaVersion\":2,\"packs\":[]}")]
    [InlineData("{\"schemaVersion\":1}")]
    public void ParseCatalog_RefusesAFileItCantUse(string json) =>
        Assert.Throws<FormatException>(() => HanamiShimejiSource.ParseCatalog(json, CatalogAddress));

    [Fact]
    public void ParseCatalog_CleansText_DropsDuplicates_AndResolvesRelativeDownloads()
    {
        var e = Entry();
        e["name"] = "  Demo\u0000 Cat\u202E  ";
        e["author"]!["name"] = new string('x', 900);
        e["download"]!["url"] = "../packs/demo-cat/Demo-Cat.zip";
        var catalog = HanamiShimejiSource.ParseCatalog(Catalog(e, Entry()), CatalogAddress);
        var p = Assert.Single(catalog.Packs);
        Assert.Equal(1, catalog.Dropped);   // the second entry has the same slug
        Assert.Equal("Demo Cat", p.Name);
        Assert.Equal(80, p.AuthorName.Length);
        Assert.Equal("https://eabhay.github.io/Hanami-Shimeji/packs/demo-cat/Demo-Cat.zip", p.DownloadUrl.AbsoluteUri);
    }

    // ---- addresses --------------------------------------------------------------------------------

    [Theory]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/#pack=omen-cat", "omen-cat")]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/#view=grid&pack=omen-cat", "omen-cat")]
    [InlineData("https://EABHAY.github.io/Hanami-Shimeji/?x=1#pack=a1-b2", "a1-b2")]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/", null)]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/#catalogue", null)]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/#pack=", null)]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/#pack=Omen%20Cat", null)]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/#pack=..%2Fx", null)]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/#notpack=omen-cat", null)]
    [InlineData("https://eabhay.github.io/other/#pack=omen-cat", null)]
    [InlineData("http://eabhay.github.io/Hanami-Shimeji/#pack=omen-cat", null)]
    [InlineData("https://github.com/eAbhay/Hanami-Shimeji/#pack=omen-cat", null)]
    [InlineData("not a url", null)]
    [InlineData(null, null)]
    public void ItemFromUrl_ReadsThePackOfTheSitesDetails(string? url, string? slug) => Assert.Equal(slug, HanamiShimejiSource.ItemFromUrl(url));

    [Theory]
    [InlineData("https://github.com/eAbhay/Hanami-Shimeji/releases/download/omen-cat-v1.0.2/Omen-Cat.zip", "omen-cat")]
    [InlineData("https://github.com/eabhay/hanami-shimeji/releases/download/a1-v2-v10.0.0-rc.1/A.zip", "a1-v2")]
    [InlineData("https://github.com/eAbhay/Hanami-Shimeji/releases/download/omen-cat-v1.0.2/preview.png", null)]
    [InlineData("https://github.com/eAbhay/Hanami-Shimeji/releases/download/Omen-Cat-v1.0.2/Omen-Cat.zip", null)]
    [InlineData("https://github.com/eAbhay/Hanami-Shimeji/releases/download/v1.0.2/Omen-Cat.zip", null)]
    [InlineData("https://github.com/eAbhay/Hanami-Shimeji/releases/tag/omen-cat-v1.0.2", null)]
    [InlineData("https://github.com/eAbhay/Hanami/releases/download/omen-cat-v1.0.2/Omen-Cat.zip", null)]
    [InlineData("https://eabhay.github.io/eAbhay/Hanami-Shimeji/releases/download/omen-cat-v1.0.2/Omen-Cat.zip", null)]
    [InlineData("http://github.com/eAbhay/Hanami-Shimeji/releases/download/omen-cat-v1.0.2/Omen-Cat.zip", null)]
    public void ItemFromDownloadUrl_ReadsTheSitesDownloadLinks(string url, string? slug) => Assert.Equal(slug, HanamiShimejiSource.ItemFromDownloadUrl(new Uri(url)));

    [Theory]
    [InlineData("https://raw.githubusercontent.com/eAbhay/Hanami-Shimeji/main/data/catalog.json", true)]
    [InlineData("https://github.com/eAbhay/Hanami-Shimeji/releases/download/omen-cat-v1.0.0/Omen-Cat.zip", true)]
    [InlineData("https://github.com/eabhay/hanami-shimeji/releases/download/omen-cat-v1.0.0/Omen-Cat.zip", true)]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/data/catalog.json", true)]
    [InlineData("https://github.com/eAbhay/Hanami/releases/download/v0.2.0/Hanami.exe", false)]
    [InlineData("https://github.com/eAbhay/Hanami-Shimeji-evil/x", false)]
    [InlineData("https://github.com:8443/eAbhay/Hanami-Shimeji/x", false)]
    [InlineData("https://user@github.com/eAbhay/Hanami-Shimeji/x", false)]
    [InlineData("http://github.com/eAbhay/Hanami-Shimeji/x", false)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1", false)]   // only as a redirect
    public void IsAllowedUrl_OnlyTheCataloguesOwnAddresses(string url, bool allowed) => Assert.Equal(allowed, HanamiShimejiSource.IsAllowedUrl(new Uri(url)));

    [Theory]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1?sig=x", true)]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1", true)]
    [InlineData("https://evil.githubusercontent.com/x", false)]
    [InlineData("http://objects.githubusercontent.com/x", false)]
    public void IsAllowedRedirect_AddsGitHubsReleaseHosts(string url, bool allowed) => Assert.Equal(allowed, HanamiShimejiSource.IsAllowedRedirect(new Uri(url)));

    [Theory]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/", true)]
    [InlineData("https://eabhay.github.io/another-site/", false)]
    [InlineData("https://github.com/eAbhay/Hanami-Shimeji/blob/main/docs/SUBMISSIONS.md", false)]
    [InlineData("http://eabhay.github.io/Hanami-Shimeji/", false)]
    public void TheTab_StaysOnTheWebsite(string url, bool allowed) => Assert.Equal(allowed, HanamiShimejiSource.IsPageUrl(new Uri(url)));

    // ---- checksum, added, credit ----------------------------------------------------------

    [Fact]
    public void ChecksumMatches_OnlyTheExactBytes()
    {
        var bytes = "hanami"u8.ToArray();
        var sha = HanamiShimejiSource.Sha256Hex(bytes);
        Assert.Equal(64, sha.Length);
        Assert.True(HanamiShimejiSource.ChecksumMatches(bytes, sha));
        Assert.False(HanamiShimejiSource.ChecksumMatches("hanamI"u8, sha));
        Assert.False(HanamiShimejiSource.ChecksumMatches(bytes, sha.ToUpperInvariant()));
        Assert.False(HanamiShimejiSource.ChecksumMatches(bytes, "nope"));
    }

    [Fact]
    public void IsAdded_MatchesThisSitesSlugOnly()
    {
        var lib = Library_();
        var m = AddPack(lib, "One");
        Assert.False(HanamiShimejiSource.IsAdded(lib.Manifests(), "demo-cat"));
        lib.SetSource(m, new PetSource { Site = "shimeji.org", Slug = "demo-cat" });
        Assert.False(HanamiShimejiSource.IsAdded(lib.Manifests(), "demo-cat"));   // same slug, other site
        lib.SetSource(m, new PetSource { Site = HanamiShimejiSource.Site, Slug = "demo-cat", SubmittedBy = "Ana Artist" });
        Assert.True(HanamiShimejiSource.IsAdded(lib.Manifests(), "demo-cat"));
        Assert.False(HanamiShimejiSource.IsAdded(lib.Manifests(), "demo-dog"));
        Assert.Equal("by Ana Artist · Hanami Shimeji", lib.Info(lib.Read(m.Id)!).Credit);
    }

    // ---- the client against a local mirror ---------------------------------------------------------

    [Fact]
    public async Task LocalMirror_DownloadsVerifiesAndImports()
    {
        var (zip, client) = Mirror();
        var pack = (await client.CatalogAsync()).Find("demo-cat")!;
        Assert.Equal("local", client.Mode);
        var dest = Path.Combine(_dir, "got.zip");
        await client.DownloadPackAsync(pack, dest);
        Assert.Equal(File.ReadAllBytes(zip), File.ReadAllBytes(dest));

        var result = PetPackReader.ImportZip(Library_(), dest);
        var m = Assert.Single(result.Imported);
        Assert.Empty(result.Rejected);
        Assert.Equal("Demo Cat", m.Name);
        Assert.Equal(46, m.Frames.Count);
        Assert.Equal((128, 8), (m.Mapping!.Animations!["grabCeiling"][0].AnchorX, m.Mapping.Animations["grabCeiling"][0].AnchorY));   // hanami-pet.json anchors kept
    }

    [Fact]
    public async Task LocalMirror_RefusesAChecksumMismatch_WithoutWritingAFile()
    {
        var (_, client) = Mirror(sha: new string('0', 64));
        var pack = (await client.CatalogAsync()).Find("demo-cat")!;
        var dest = Path.Combine(_dir, "got.zip");
        var ex = await Assert.ThrowsAsync<ShimejiCatalogException>(() => client.DownloadPackAsync(pack, dest));
        Assert.Contains("checksum", ex.Message);
        Assert.False(File.Exists(dest));
    }

    [Fact]
    public async Task LocalMirror_RefusesAFileLargerThanTheCatalogueSays()
    {
        var (_, client) = Mirror(sizeDelta: -1);
        var pack = (await client.CatalogAsync()).Find("demo-cat")!;
        var ex = await Assert.ThrowsAsync<ShimejiCatalogException>(() => client.DownloadPackAsync(pack, Path.Combine(_dir, "got.zip")));
        Assert.Contains("larger than the catalogue says", ex.Message);
    }

    [Fact]
    public async Task LocalMirror_AMissingZipIsNoLongerAvailable()
    {
        var (zip, client) = Mirror();
        File.Delete(zip);
        var pack = (await client.CatalogAsync()).Find("demo-cat")!;
        var ex = await Assert.ThrowsAsync<ShimejiCatalogException>(() => client.DownloadPackAsync(pack, Path.Combine(_dir, "got.zip")));
        Assert.Contains("isn't available any more", ex.Message);
    }

    [Fact]
    public async Task AMissingCatalogue_IsAReadableError()
    {
        var client = new HanamiShimejiClient(Path.Combine(_dir, "nowhere", "catalog.json"));
        var ex = await Assert.ThrowsAsync<ShimejiCatalogException>(() => client.CatalogAsync());
        Assert.Contains("catalogue", ex.Message);
    }

    [Fact]
    public void AnOverrideOnAnotherHost_IsRefused() =>
        Assert.Throws<ShimejiCatalogException>(() => new HanamiShimejiClient("https://evil.example/catalog.json"));

    // ---- the client against a fake network ----------------------------------------------------------

    [Fact]
    public async Task Remote_FollowsGitHubsReleaseRedirect_AndVerifies()
    {
        var zip = PackZip();
        var net = new FakeNet
        {
            [HanamiShimejiSource.CatalogUrl] = Ok(Catalog(Entry(sha: HanamiShimejiSource.Sha256Hex(zip), size: zip.Length))),
            [Release + "Demo-Cat.zip"] = Redirect("https://release-assets.githubusercontent.com/asset/1?sig=x"),
            ["https://release-assets.githubusercontent.com/asset/1?sig=x"] = Ok(zip),
        };
        var client = new HanamiShimejiClient(http: new HttpClient(net));
        var pack = (await client.CatalogAsync()).Find("demo-cat")!;
        var dest = Path.Combine(_dir, "got.zip");
        await client.DownloadPackAsync(pack, dest);
        Assert.Equal(zip, File.ReadAllBytes(dest));
    }

    [Fact]
    public async Task Remote_RefusesARedirectElsewhere()
    {
        var zip = PackZip();
        var net = new FakeNet
        {
            [HanamiShimejiSource.CatalogUrl] = Ok(Catalog(Entry(sha: HanamiShimejiSource.Sha256Hex(zip), size: zip.Length))),
            [Release + "Demo-Cat.zip"] = Redirect("https://evil.example/zip"),
        };
        var client = new HanamiShimejiClient(http: new HttpClient(net));
        var pack = (await client.CatalogAsync()).Find("demo-cat")!;
        await Assert.ThrowsAsync<ShimejiCatalogException>(() => client.DownloadPackAsync(pack, Path.Combine(_dir, "got.zip")));
        Assert.DoesNotContain("https://evil.example/zip", net.Requested);
    }

    [Fact]
    public async Task Remote_AGoneDownload_SaysSo()
    {
        var net = new FakeNet
        {
            [HanamiShimejiSource.CatalogUrl] = Ok(Catalog(Entry())),
            [Release + "Demo-Cat.zip"] = () => new HttpResponseMessage(HttpStatusCode.Gone),
        };
        var client = new HanamiShimejiClient(http: new HttpClient(net));
        var pack = (await client.CatalogAsync()).Find("demo-cat")!;
        var ex = await Assert.ThrowsAsync<ShimejiCatalogException>(() => client.DownloadPackAsync(pack, Path.Combine(_dir, "got.zip")));
        Assert.Contains("isn't available any more", ex.Message);
    }

    [Fact]
    public async Task Remote_StopsADownloadOverTheStatedSize_EvenWithoutALengthHeader()
    {
        var zip = PackZip();
        var net = new FakeNet
        {
            [HanamiShimejiSource.CatalogUrl] = Ok(Catalog(Entry(sha: HanamiShimejiSource.Sha256Hex(zip), size: zip.Length - 10))),
            [Release + "Demo-Cat.zip"] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(zip)) },   // no Content-Length
        };
        var client = new HanamiShimejiClient(http: new HttpClient(net));
        var pack = (await client.CatalogAsync()).Find("demo-cat")!;
        var ex = await Assert.ThrowsAsync<ShimejiCatalogException>(() => client.DownloadPackAsync(pack, Path.Combine(_dir, "got.zip")));
        Assert.Contains("larger than the catalogue says", ex.Message);
    }

    [Fact]
    public async Task Remote_AnUnreachableCatalogue_IsAReadableError()
    {
        var client = new HanamiShimejiClient(http: new HttpClient(new FakeNet()));   // every request fails to connect
        var ex = await Assert.ThrowsAsync<ShimejiCatalogException>(() => client.CatalogAsync());
        Assert.Contains("Couldn't reach", ex.Message);
    }

    // ---- the latest release -------------------------------------------------------------------------

    private const string NewSha = "aa1f2ccbd774d35a337c2cf95663c9c944bda458841f57ad937c97dd5680c38b";

    /// <summary>A release as GitHub's API lists it: the ZIP and a preview.</summary>
    private static JsonObject ReleaseJson(string tag, bool beta = false, string sha = NewSha, long size = 1234, bool draft = false)
    {
        var at = $"https://github.com/eAbhay/Hanami-Shimeji/releases/download/{tag}/";
        JsonObject Asset(string name, long bytes, string digest) => new() { ["name"] = name, ["size"] = bytes, ["digest"] = "sha256:" + digest, ["browser_download_url"] = at + name };
        return new JsonObject
        {
            ["tag_name"] = tag, ["draft"] = draft, ["prerelease"] = beta,
            ["assets"] = new JsonArray(Asset("Demo-Cat.zip", size, sha), Asset("preview.png", 10, NewSha)),
        };
    }

    private static string Releases(params JsonNode[] releases) => new JsonArray(releases).ToJsonString();

    private static ShimejiCatalogPack Latest(params JsonNode[] releases) =>
        Assert.Single(HanamiShimejiSource.WithLatestReleases(HanamiShimejiSource.ParseCatalog(Catalog(Entry()), CatalogAddress), UpdatePolicy.ParseReleases(Releases(releases))).Packs);

    [Fact]
    public void Latest_TakesTheHighestBeta_WhileThereIsNoProperRelease()
    {
        var p = Latest(ReleaseJson("demo-cat-v1.0.9", beta: true), ReleaseJson("demo-cat-v1.0.10", beta: true), ReleaseJson("demo-cat-v1.0.0", beta: true));
        Assert.Equal(("1.0.10", NewSha, 1234L), (p.Version, p.Sha256, p.SizeBytes));
        Assert.EndsWith("/demo-cat-v1.0.10/Demo-Cat.zip", p.DownloadUrl.AbsoluteUri);
    }

    [Fact]
    public void Latest_PrefersAProperRelease_OverANewerBeta_InAnyOrder()
    {
        JsonNode[] list = [ReleaseJson("demo-cat-v2.0.0", beta: true), ReleaseJson("demo-cat-v1.1.0"), ReleaseJson("demo-cat-v1.2.0"), ReleaseJson("demo-cat-v1.3.0-rc.1")];
        Assert.Equal("1.2.0", Latest(list.Select(n => n.DeepClone()).ToArray()).Version);
        Assert.Equal("1.2.0", Latest(list.Reverse().Select(n => n.DeepClone()).ToArray()).Version);
    }

    [Fact]
    public void Latest_KeepsTheCataloguesOwnChecksum_ForTheVersionItDescribes() =>
        Assert.Equal(Entry()["download"]!["sha256"]!.GetValue<string>(), Latest(ReleaseJson("demo-cat-v1.0.0", beta: true)).Sha256);

    [Fact]
    public void Latest_IgnoresReleasesItCannotUse()
    {
        var noDigest = ReleaseJson("demo-cat-v3.0.0");
        noDigest["assets"]![0]!.AsObject().Remove("digest");
        var elsewhere = ReleaseJson("demo-cat-v3.0.1");
        elsewhere["assets"]![0]!["browser_download_url"] = "https://evil.example/Demo-Cat.zip";
        var noZip = ReleaseJson("demo-cat-v3.0.2");
        noZip["assets"]!.AsArray().RemoveAt(0);
        var p = Latest(noDigest, elsewhere, noZip, ReleaseJson("demo-cat-v3.0.3", size: HanamiShimejiSource.MaxDownloadBytes + 1),
            ReleaseJson("demo-cat-v3.0.4", draft: true), ReleaseJson("demo-cat-vnext"), ReleaseJson("demo-v9.0.0"), ReleaseJson("other-demo-cat-v9.0.0"));
        Assert.Equal("1.0.0", p.Version);
        Assert.Equal(Release + "Demo-Cat.zip", p.DownloadUrl.AbsoluteUri);
    }

    [Theory]
    [InlineData(HanamiShimejiSource.ReleasesUrl, true)]
    [InlineData(HanamiShimejiSource.ReleasesUrl + "&page=2", true)]
    [InlineData("https://api.github.com/repos/eAbhay/Hanami/releases?per_page=100", false)]
    public void IsReleasesUrl_IsOnlyTheReleasesList(string url, bool allowed)
    {
        Assert.Equal(allowed, HanamiShimejiSource.IsReleasesUrl(new Uri(url)));
        Assert.False(HanamiShimejiSource.IsAllowedUrl(new Uri(url)));   // never an address a pack may name
    }

    [Fact]
    public async Task Remote_DownloadsTheLatestRelease_NotTheCataloguesVersion()
    {
        var zip = PackZip();
        var net = new FakeNet
        {
            [HanamiShimejiSource.CatalogUrl] = Ok(Catalog(Entry())),
            [HanamiShimejiSource.ReleasesUrl] = Ok(Releases(ReleaseJson("demo-cat-v1.1.0", beta: true, HanamiShimejiSource.Sha256Hex(zip), zip.Length))),
            ["https://github.com/eAbhay/Hanami-Shimeji/releases/download/demo-cat-v1.1.0/Demo-Cat.zip"] = Ok(zip),
        };
        var client = new HanamiShimejiClient(http: new HttpClient(net));
        var pack = (await client.CatalogAsync()).Find("demo-cat")!;
        Assert.Equal("1.1.0", pack.Version);
        var dest = Path.Combine(_dir, "got.zip");
        await client.DownloadPackAsync(pack, dest);
        Assert.Equal(zip, File.ReadAllBytes(dest));
    }

    [Fact]
    public async Task Remote_ReadsMoreThanOnePageOfReleases()
    {
        var first = Enumerable.Range(0, HanamiShimejiSource.ReleasesPerPage).Select(i => (JsonNode)ReleaseJson($"other-v1.0.{i}")).ToArray();
        var net = new FakeNet
        {
            [HanamiShimejiSource.CatalogUrl] = Ok(Catalog(Entry())),
            [HanamiShimejiSource.ReleasesUrl] = Ok(Releases(first)),
            [HanamiShimejiSource.ReleasesUrl + "&page=2"] = Ok(Releases(ReleaseJson("demo-cat-v1.1.0"))),
        };
        Assert.Equal("1.1.0", (await new HanamiShimejiClient(http: new HttpClient(net)).CatalogAsync()).Find("demo-cat")!.Version);
    }

    [Fact]
    public async Task Remote_WithoutTheReleasesList_UsesTheCatalogue_OrTheLastListRead()
    {
        var net = new FakeNet { [HanamiShimejiSource.CatalogUrl] = Ok(Catalog(Entry())) };
        var client = new HanamiShimejiClient(http: new HttpClient(net));
        Assert.Equal("1.0.0", (await client.CatalogAsync()).Find("demo-cat")!.Version);
        net[HanamiShimejiSource.ReleasesUrl] = Ok(Releases(ReleaseJson("demo-cat-v1.1.0")));
        Assert.Equal("1.1.0", (await client.CatalogAsync(refresh: true)).Find("demo-cat")!.Version);
        net[HanamiShimejiSource.ReleasesUrl] = () => new HttpResponseMessage(HttpStatusCode.Forbidden);   // the hourly limit
        Assert.Equal("1.1.0", (await client.CatalogAsync(refresh: true)).Find("demo-cat")!.Version);
    }

    // ---- helpers ----------------------------------------------------------------------------------

    private PetLibrary Library_() => new(new Library(Path.Combine(_dir, "Library")));

    private static byte[] Png() => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static PetPackManifest AddPack(PetLibrary lib, string name) =>
        lib.Add(name, Enumerable.Range(1, ShimejiFrames.NumFrames).ToDictionary(n => n, _ => Png()), 1, 1);

    /// <summary>A release-shaped ZIP: img/Demo Cat/shime1..46.png plus hanami-pet.json with a custom ceiling anchor.</summary>
    private static byte[] PackZip()
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var n in Enumerable.Range(1, 46))
                using (var s = z.CreateEntry($"img/Demo Cat/shime{n}.png").Open()) s.Write(Png());
            using var w = new StreamWriter(z.CreateEntry("img/Demo Cat/hanami-pet.json").Open());
            w.Write("{\"imagePixels\":true,\"animations\":{\"grabCeiling\":[{\"frame\":23,\"ticks\":250,\"anchorX\":128,\"anchorY\":8}]}}");
        }
        return ms.ToArray();
    }

    /// <summary>A local mirror folder: catalog.json naming GitHub release addresses, and the ZIP beside it.</summary>
    private (string Zip, HanamiShimejiClient Client) Mirror(string? sha = null, int sizeDelta = 0)
    {
        var dir = Path.Combine(_dir, "mirror");
        Directory.CreateDirectory(dir);
        var bytes = PackZip();
        var zip = Path.Combine(dir, "Demo-Cat.zip");
        File.WriteAllBytes(zip, bytes);
        File.WriteAllText(Path.Combine(dir, "catalog.json"), Catalog(Entry(sha: sha ?? HanamiShimejiSource.Sha256Hex(bytes), size: bytes.Length + sizeDelta)));
        return (zip, new HanamiShimejiClient(Path.Combine(dir, "catalog.json")));
    }

    private static Func<HttpResponseMessage> Ok(string text) => () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) };
    private static Func<HttpResponseMessage> Ok(byte[] bytes) => () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    private static Func<HttpResponseMessage> Redirect(string to) => () => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(to) } };

    /// <summary>A network of fixed answers by address; anything else fails like a lost connection.</summary>
    private sealed class FakeNet : HttpMessageHandler, System.Collections.IEnumerable
    {
        private readonly Dictionary<string, Func<HttpResponseMessage>> _answers = new();
        public List<string> Requested { get; } = new();
        public Func<HttpResponseMessage> this[string url] { set => _answers[url] = value; }
        public System.Collections.IEnumerator GetEnumerator() => _answers.GetEnumerator();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requested.Add(url);
            return _answers.TryGetValue(url, out var answer) ? Task.FromResult(answer()) : throw new HttpRequestException("no route");
        }
    }
}
