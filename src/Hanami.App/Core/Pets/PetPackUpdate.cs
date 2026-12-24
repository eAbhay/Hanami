namespace Hanami.Core.Pets;

/// <summary>
/// Brings packs that were downloaded from Hanami Shimeji up to the website's version: which ones are behind, and swapping one
/// for its new version without its pets noticing. The timer is <c>App/PetPackUpdater</c>. See docs/CONTRACTS.md, "Keeping packs up to date".
/// </summary>
public static class PetPackUpdate
{
    /// <summary>
    /// The downloaded packs older than the catalogue has them. One without a recorded version (added before versions were kept)
    /// counts as older, so it is fetched once. Hand imports have no source and are never touched.
    /// </summary>
    public static List<(PetPackManifest Installed, ShimejiCatalogPack Latest)> Outdated(IEnumerable<PetPackManifest> manifests, HanamiShimejiSource.Catalog catalog) =>
        manifests.Where(IsFromSite)
            .Select(m => (Installed: m, Latest: catalog.Find(m.Source!.Slug)))
            .Where(x => x.Latest is not null && IsOlder(x.Installed.Source!.Version, x.Latest.Version))
            .Select(x => (x.Installed, x.Latest!)).ToList();

    public static bool IsFromSite(PetPackManifest m) => m.Source is { Site: HanamiShimejiSource.Site };

    public static bool IsOlder(string? installed, string latest) =>
        SemVer.TryParse(latest, out var to) && (!SemVer.TryParse(installed, out var from) || to > from);

    /// <summary>
    /// Puts <paramref name="added"/> in the place of <paramref name="installed"/>: same name (the user may have renamed it), same place in
    /// the list, and its pets move over. <paramref name="petsMoved"/> runs once they have. On failure everything is as it was and the new copy is gone.
    /// </summary>
    public static void Swap(PetLibrary library, SettingsStore store, PetPackManifest installed, PetPackManifest added, Action? petsMoved = null)
    {
        try
        {
            library.Rename(added.Id, installed.Name);
            added = library.Read(added.Id) ?? throw new IOException("The new version couldn't be read back.");
            store.RepointPets(installed.Id, added.Id);
            petsMoved?.Invoke();
            library.TakeOver(added, [installed]);
        }
        catch
        {
            store.RepointPets(added.Id, installed.Id);
            petsMoved?.Invoke();
            try { library.Delete(added.Id); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { }
            throw;
        }
    }
}
