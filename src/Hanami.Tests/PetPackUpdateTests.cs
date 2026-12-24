using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Hanami.Core;
using Hanami.Core.Pets;
using Xunit;

namespace Hanami.Tests;

/// <summary>Packs from Hanami Shimeji following the website's version (docs/CONTRACTS.md, "Keeping packs up to date").</summary>
public sealed class PetPackUpdateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hanami-update-" + Guid.NewGuid().ToString("N"));
    private readonly PetLibrary _pets;
    private readonly SettingsStore _store;

    public PetPackUpdateTests()
    {
        Directory.CreateDirectory(_dir);
        _pets = new PetLibrary(new Library(Path.Combine(_dir, "Library")));
        _store = new SettingsStore(Path.Combine(_dir, "settings.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static byte[] Png(int size = 1)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, new byte[size * size * 4], size * 4)));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private PetPackManifest Installed(string name, string? slug, string? version, string site = HanamiShimejiSource.Site)
    {
        var m = _pets.Add(name, Enumerable.Range(1, 46).ToDictionary(n => n, _ => Png()), 1, 1);
        return slug is null ? m : _pets.SetSource(m, new PetSource { Site = site, Slug = slug, SubmittedBy = "Ana", Version = version });
    }

    private static HanamiShimejiSource.Catalog Catalog(params (string slug, string version)[] packs) =>
        new(packs.Select(p => new ShimejiCatalogPack(p.slug, p.slug, p.version, "Ana", new Uri("https://github.com/x.zip"), new string('0', 64), 1)).ToList(), 0);

    /// <summary>A local catalogue whose demo-cat is 1.0.4 with 2 px frames, so new art can be told from old.</summary>
    private HanamiShimejiClient Site()
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var n in Enumerable.Range(1, 46))
                using (var s = z.CreateEntry($"img/Demo Cat/shime{n}.png").Open()) s.Write(Png(2));
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "site")).FullName;
        File.WriteAllBytes(Path.Combine(dir, "Demo-Cat.zip"), ms.ToArray());
        File.WriteAllText(Path.Combine(dir, "catalog.json"), new JsonObject
        {
            ["schemaVersion"] = 1,
            ["packs"] = new JsonArray(new JsonObject
            {
                ["slug"] = "demo-cat", ["name"] = "Demo Cat", ["version"] = "1.0.4", ["author"] = new JsonObject { ["name"] = "Ana" },
                ["download"] = new JsonObject { ["url"] = "https://github.com/x/Demo-Cat.zip", ["sha256"] = HanamiShimejiSource.Sha256Hex(ms.ToArray()), ["sizeBytes"] = ms.Length },
            }),
        }.ToJsonString());
        return new HanamiShimejiClient(Path.Combine(dir, "catalog.json"));
    }

    [Theory]
    [InlineData("1.0.3", "1.0.4", true)]
    [InlineData("1.0.9", "1.0.10", true)]
    [InlineData("1.0.4-beta", "1.0.4", true)]
    [InlineData(null, "1.0.0", true)]        // added before versions were recorded
    [InlineData("1.0.4", "1.0.4", false)]
    [InlineData("1.1.0", "1.0.4", false)]    // never back
    [InlineData("1.0.0", "newest", false)]
    public void IsOlder_ComparesVersions(string? installed, string latest, bool older) => Assert.Equal(older, PetPackUpdate.IsOlder(installed, latest));

    [Fact]
    public void Outdated_OnlyPacksFromTheSiteThatAreBehind()
    {
        var behind = Installed("Cat", "cat", "1.0.0");
        var unknown = Installed("Dog", "dog", null);
        Installed("Fox", "fox", "2.0.0");
        Installed("Gone", "gone", "1.0.0");                    // no longer in the catalogue
        Installed("Cat", "cat", "1.0.0", site: "shimeji.org");  // same slug, other site
        Installed("cat", null, null);                            // imported by hand
        var found = PetPackUpdate.Outdated(_pets.Manifests(), Catalog(("cat", "1.0.4"), ("dog", "1.0.0"), ("fox", "2.0.0")));
        Assert.Equal(new[] { behind.Id, unknown.Id }.Order(), found.Select(x => x.Installed.Id).Order());
        Assert.All(found, x => Assert.Equal(x.Installed.Source!.Slug, x.Latest.Slug));
    }

    [Fact]
    public async Task AnUpdate_BringsTheNewArt_AndKeepsNamePlaceAndPets()
    {
        var old = Installed("My Kitty", "demo-cat", "1.0.3");
        var pet = _store.AddPet(old.Id);
        var client = Site();
        var latest = Assert.Single(PetPackUpdate.Outdated(_pets.Manifests(), await client.CatalogAsync())).Latest;

        PetPackUpdate.Swap(_pets, _store, old, await client.AddPackAsync(_pets, latest));

        var now = Assert.Single(_pets.Manifests());
        Assert.Equal(("My Kitty", old.CreatedAt, "1.0.4", 2), (now.Name, now.CreatedAt, now.Source!.Version, now.FrameWidth));
        Assert.Equal((pet.Id, now.Id), (Assert.Single(_store.Current.Pets.Items).Id, _store.Current.Pets.Items[0].PackId));
        Assert.Equal("by Ana · Hanami Shimeji 1.0.4", _pets.Info(now).Credit);
        Assert.Empty(PetPackUpdate.Outdated(_pets.Manifests(), await client.CatalogAsync()));   // settled: not fetched again
        Assert.Single(Directory.EnumerateDirectories(_pets.Dir));                                // no leftovers
    }

    [Fact]
    public async Task AnUpdateThatCantReplaceTheOldFiles_LeavesEverythingAsItWas()
    {
        var old = Installed("Demo Cat", "demo-cat", "1.0.3");
        _store.AddPet(old.Id);
        var client = Site();
        var added = await client.AddPackAsync(_pets, (await client.CatalogAsync()).Find("demo-cat")!);
        using (File.Open(_pets.FramePath(old.Id, 1), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => PetPackUpdate.Swap(_pets, _store, old, added));

        var left = Assert.Single(_pets.Manifests());
        Assert.Equal((old.Id, "1.0.3"), (left.Id, left.Source!.Version));
        Assert.Equal(46, Directory.GetFiles(Path.Combine(_pets.DirOf(old.Id), "img")).Length);
        Assert.Equal(old.Id, Assert.Single(_store.Current.Pets.Items).PackId);
    }

    [Fact]
    public void TheSetting_IsOnByDefault_AndCanBeTurnedOff()
    {
        Assert.True(_store.Current.Updates.PetPacks);
        _store.Patch(new JsonObject { ["updates"] = new JsonObject { ["petPacks"] = false } });
        Assert.False(new SettingsStore(Path.Combine(_dir, "settings.json")).Current.Updates.PetPacks);
    }
}
