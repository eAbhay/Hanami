using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using Hanami.Core;
using Hanami.Core.Pets;
using Xunit;

namespace Hanami.Tests;

/// <summary>
/// The Hanami Shimeji catalogue: reading catalog.json as untrusted input, the page's addresses, the checksum, "Added", the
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
        Assert.Equal(("Demo", "Demo Game", "Demo Studio"), (p.CharacterName, p.CharacterSource, p.RightsHolder));
        Assert.Equal(("fan-work-policy", 256, 256, 46), (p.LicenceBasis, p.FrameWidth, p.FrameHeight, p.Frames.Count));
        Assert.Equal(new PetCapabilities(true, true, true, true), p.Capabilities);
        Assert.Equal(1900633, p.SizeBytes);
        Assert.Equal(Release + "Demo-Cat.zip", p.DownloadUrl.AbsoluteUri);
        Assert.Equal(Release + "preview.gif", p.PreviewAnimation!.AbsoluteUri);
        Assert.Equal(["demo", "cat"], p.Tags);   // a tag that isn't a slug is dropped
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
        { "no rights holder", e => e["character"]!.AsObject().Remove("rightsHolder") },
        { "unknown licence basis", e => e["licence"]!["basis"] = "trust-me" },
        { "no attribution", e => e["attribution"] = "   " },
        { "bad version", e => e["version"] = "v1" },
        { "tiny frames", e => e["frameSize"]!["width"] = 8 },
        { "frame 47", e => e["frames"]!.AsArray().Add(47) },
        { "missing walk frames", e => e["frames"] = new JsonArray(1, 11, 12) },
        { "short checksum", e => e["download"]!["sha256"] = "abc" },
        { "uppercase checksum", e => e["download"]!["sha256"] = new string('A', 64) },
        { "oversized", e => e["download"]!["sizeBytes"] = HanamiShimejiSource.MaxDownloadBytes + 1 },
        { "zero size", e => e["download"]!["sizeBytes"] = 0 },
        { "http download", e => e["download"]!["url"] = "http://github.com/eAbhay/Hanami-Shimeji/releases/download/x/a.zip" },
        { "other repo", e => e["download"]!["url"] = "https://github.com/someone/else/releases/download/x/a.zip" },
        { "other host", e => e["download"]!["url"] = "https://evil.example/eAbhay/Hanami-Shimeji/a.zip" },
        { "no preview", e => e.Remove("preview") },
        { "preview elsewhere", e => e["preview"]!["image"] = "https://evil.example/p.png" },
        { "no capabilities", e => e.Remove("capabilities") },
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
    public void ParseCatalog_CleansText_DropsDuplicates_AndResolvesRelativePreviews()
    {
        var e = Entry();
        e["name"] = "  Demo\u0000 Cat\u202E  ";
        e["description"] = new string('x', 900);
        e["preview"]!["image"] = "../packs/demo-cat/preview.png";
        e["preview"]!["animation"] = "https://evil.example/a.gif";   // optional preview elsewhere: just left out
        e["author"]!["url"] = "javascript:alert(1)";
        var catalog = HanamiShimejiSource.ParseCatalog(Catalog(e, Entry()), CatalogAddress);
        var p = Assert.Single(catalog.Packs);
        Assert.Equal(1, catalog.Dropped);   // the second entry has the same slug
        Assert.Equal("Demo Cat", p.Name);
        Assert.Equal(500, p.Description.Length);
        Assert.Equal("https://raw.githubusercontent.com/eAbhay/Hanami-Shimeji/main/packs/demo-cat/preview.png", p.PreviewImage.AbsoluteUri);
        Assert.Null(p.PreviewAnimation);
        Assert.Null(p.AuthorUrl);
    }

    [Fact]
    public void PageView_GivesThePageOnlyItsOwnPreviewPaths()
    {
        var p = HanamiShimejiSource.ParseCatalog(Catalog(Entry()), CatalogAddress).Packs[0];
        var view = HanamiShimejiSource.PageView(p, added: true);
        Assert.Equal("/preview/demo-cat/animation", (string?)view["previews"]!["animation"]);
        Assert.Equal("/preview/demo-cat/contactSheet", (string?)view["previews"]!["contactSheet"]);
        Assert.True((bool)view["added"]!);
        Assert.DoesNotContain("releases/download", view.ToJsonString());   // no preview or download address reaches the page
        Assert.Equal("https://github.com/ana", (string?)view["author"]!["url"]);   // only the author's link, opened outside
    }

    // ---- addresses --------------------------------------------------------------------------------

    [Theory]
    [InlineData("https://shimeji.hanami/#pack=omen-cat", "omen-cat")]
    [InlineData("https://shimeji.hanami/#view=grid&pack=omen-cat", "omen-cat")]
    [InlineData("https://SHIMEJI.hanami/?x=1#pack=a1-b2", "a1-b2")]
    public void ItemFromUrl_ReadsThePackPage(string url, string slug) => Assert.Equal(slug, HanamiShimejiSource.ItemFromUrl(url));

    [Theory]
    [InlineData("https://shimeji.hanami/")]
    [InlineData("https://shimeji.hanami/#")]
    [InlineData("https://shimeji.hanami/#pack=")]
    [InlineData("https://shimeji.hanami/#pack=Omen%20Cat")]
    [InlineData("https://shimeji.hanami/#pack=..%2Fx")]
    [InlineData("https://shimeji.hanami/#notpack=omen-cat")]
    [InlineData("https://shimeji.hanami/other#pack=omen-cat")]
    [InlineData("http://shimeji.hanami/#pack=omen-cat")]
    [InlineData("https://shimeji.hanami.evil.example/#pack=omen-cat")]
    [InlineData("https://eabhay.github.io/Hanami-Shimeji/#pack=omen-cat")]
    [InlineData("not a url")]
    [InlineData(null)]
    public void ItemFromUrl_IsNullElsewhere(string? url) => Assert.Null(HanamiShimejiSource.ItemFromUrl(url));

    [Theory]
    [InlineData("https://shimeji.hanami/get/omen-cat", "omen-cat")]
    [InlineData("https://shimeji.hanami/get/omen-cat/", "omen-cat")]
    [InlineData("https://shimeji.hanami/get/Omen-Cat", null)]
    [InlineData("https://shimeji.hanami/get/", null)]
    [InlineData("https://shimeji.hanami/get/a/b", null)]
    [InlineData("https://elsewhere.example/get/omen-cat", null)]
    public void ItemFromGetUrl_OnlyThePagesOwnLink(string url, string? slug) => Assert.Equal(slug, HanamiShimejiSource.ItemFromGetUrl(new Uri(url)));

    [Theory]
    [InlineData("/preview/omen-cat/animation", "omen-cat", "animation")]
    [InlineData("/preview/omen-cat/contactSheet", "omen-cat", "contactSheet")]
    [InlineData("/preview/omen-cat/download", null, null)]
    [InlineData("/preview/../x/image", null, null)]
    [InlineData("/preview/omen-cat", null, null)]
    public void PreviewFromPath_KnowsOnlyThePreviewKinds(string path, string? slug, string? kind) =>
        Assert.Equal(slug is null ? null : (slug, kind!), HanamiShimejiSource.PreviewFromPath(path));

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
    [InlineData("https://shimeji.hanami/", true)]
    [InlineData("https://shimeji.hanami/get/x", true)]
    [InlineData("https://github.com/eAbhay", false)]
    [InlineData("http://shimeji.hanami/", false)]
    public void TheTab_StaysOnItsOwnHost(string url, bool allowed) => Assert.Equal(allowed, HanamiShimejiSource.IsPageUrl(new Uri(url)));

    // ---- checksum, images, added, credit ----------------------------------------------------------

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
    public void ImageType_KnowsPreviewFormats_AndNothingElse()
    {
        Assert.Equal("image/png", HanamiShimejiSource.ImageType(Png()));
        Assert.Equal("image/gif", HanamiShimejiSource.ImageType("GIF89a......"u8));
        Assert.Equal("image/webp", HanamiShimejiSource.ImageType("RIFF\0\0\0\0WEBPVP8 "u8));
        Assert.Equal("image/jpeg", HanamiShimejiSource.ImageType(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }));
        Assert.Null(HanamiShimejiSource.ImageType("<svg onload=alert(1)>"u8));
        Assert.Null(HanamiShimejiSource.ImageType("<html>"u8));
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
    public async Task LocalMirror_ServesOnlyRealImagesAsPreviews()
    {
        var (_, client) = Mirror();
        File.WriteAllBytes(Path.Combine(_dir, "mirror", "preview.png"), Png());
        File.WriteAllText(Path.Combine(_dir, "mirror", "preview.gif"), "<script>not a gif</script>");
        Assert.Equal("image/png", (await client.PreviewAsync("demo-cat", "image"))?.Type);
        Assert.Null(await client.PreviewAsync("demo-cat", "animation"));
        Assert.Null(await client.PreviewAsync("demo-cat", "contactSheet"));   // no such file
        Assert.Null(await client.PreviewAsync("no-such-pack", "image"));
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
