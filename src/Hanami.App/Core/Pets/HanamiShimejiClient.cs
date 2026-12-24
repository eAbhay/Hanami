using System.Net;
using System.Net.Http;

namespace Hanami.Core.Pets;

/// <summary>A readable failure of the Hanami Shimeji catalogue (the browse tab shows <see cref="Exception.Message"/>).</summary>
public sealed class ShimejiCatalogException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Fetches the Hanami Shimeji catalogue and pack ZIPs: https only, from <see cref="HanamiShimejiSource.IsAllowedUrl"/>
/// addresses (each redirect checked by hand), with size caps checked against the header and while reading. With a local
/// override (<see cref="HanamiShimejiSource.CatalogOverrideVariable"/> naming a catalog.json file) everything is read from that
/// file's folder instead: a pack's address maps to the file named like its last path segment, so a folder with catalog.json and
/// (broken) ZIPs shows how each failure looks.
/// </summary>
public sealed class HanamiShimejiClient
{
    private const int MaxRedirects = 5;

    private readonly HttpClient _http;
    private readonly Uri _catalogUrl;
    private readonly string? _localDir;
    private HanamiShimejiSource.Catalog? _catalog;
    private List<ReleaseInfo> _releases = [];

    /// <param name="catalogOverride">An https catalogue address (must pass the allowlist) or a local catalog.json path; null = the published catalogue.</param>
    /// <param name="http">For tests; it must not follow redirects itself.</param>
    public HanamiShimejiClient(string? catalogOverride = null, HttpClient? http = null)
    {
        _http = http ?? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None }) { Timeout = TimeSpan.FromSeconds(60) };
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Hanami");   // a plain client name, nothing about the user

        if (string.IsNullOrWhiteSpace(catalogOverride)) _catalogUrl = new Uri(HanamiShimejiSource.CatalogUrl);
        else if (Uri.TryCreate(catalogOverride.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
            _catalogUrl = HanamiShimejiSource.IsAllowedUrl(u) ? u : throw new ShimejiCatalogException($"{HanamiShimejiSource.CatalogOverrideVariable} is not an allowed catalogue address.");
        else
        {
            var path = Path.GetFullPath(catalogOverride.Trim().Trim('"'));
            if (Directory.Exists(path)) path = Path.Combine(path, "catalog.json");
            _localDir = Path.GetDirectoryName(path)!;
            _catalogUrl = new Uri(path);
        }
    }

    /// <summary>"local" when reading a local catalogue folder, else "remote".</summary>
    public string Mode => _localDir is null ? "remote" : "local";

    /// <summary>Which addresses a pack may name: the allowlist, or (local) any https address, since only its file name is used.</summary>
    private bool AllowAsset(Uri u) => _localDir is null ? HanamiShimejiSource.IsAllowedUrl(u) : u.Scheme is "https" or "file";

    /// <summary>The catalogue with every pack at its latest release, fetched once per client (a browse window's session) unless <paramref name="refresh"/>.</summary>
    public async Task<HanamiShimejiSource.Catalog> CatalogAsync(bool refresh = false, CancellationToken ct = default)
    {
        if (_catalog is not null && !refresh) return _catalog;
        var bytes = await ReadAsync(_catalogUrl, HanamiShimejiSource.MaxCatalogBytes, null, ct, what: "The Hanami Shimeji catalogue");
        HanamiShimejiSource.Catalog catalog;
        try
        {
            catalog = HanamiShimejiSource.ParseCatalog(System.Text.Encoding.UTF8.GetString(bytes), _catalogUrl, AllowAsset);
        }
        catch (FormatException ex) { throw new ShimejiCatalogException($"The Hanami Shimeji catalogue couldn't be read: {ex.Message}", ex); }
        if (catalog.Dropped > 0) Log.Warn($"Hanami Shimeji: {catalog.Dropped} catalogue entr{(catalog.Dropped == 1 ? "y was" : "ies were")} dropped by the checks");

        if (_localDir is not null) return _catalog = catalog;   // a test folder is used as it is
        try { _releases = await ReleasesAsync(ct); }
        catch (Exception ex) when (ex is ShimejiCatalogException or System.Text.Json.JsonException or InvalidOperationException)
        {
            // Not worth failing over (GitHub allows 60 of these an hour): the last list read, else the catalogue's own versions.
            Log.Warn($"Hanami Shimeji: couldn't read the releases, so packs may not be at their latest version: {ex.Message}");
        }
        return _catalog = HanamiShimejiSource.WithLatestReleases(catalog, _releases);
    }

    private async Task<List<ReleaseInfo>> ReleasesAsync(CancellationToken ct)
    {
        var all = new List<ReleaseInfo>();
        for (var page = 1; page <= HanamiShimejiSource.MaxReleasePages; page++)
        {
            var address = new Uri(HanamiShimejiSource.ReleasesUrl + (page == 1 ? "" : $"&page={page}"));
            var bytes = await ReadAsync(address, HanamiShimejiSource.MaxReleasesBytes, null, ct, what: "The releases list");
            var list = UpdatePolicy.ParseReleases(System.Text.Encoding.UTF8.GetString(bytes));
            all.AddRange(list);
            if (list.Count < HanamiShimejiSource.ReleasesPerPage) break;
        }
        return all;
    }

    /// <summary>
    /// Downloads a pack's ZIP into memory (at most the catalogue's <c>sizeBytes</c>), checks its SHA-256 against the catalogue,
    /// and only then writes it to <paramref name="destination"/>. Throws a readable <see cref="ShimejiCatalogException"/>.
    /// </summary>
    public async Task DownloadPackAsync(ShimejiCatalogPack pack, string destination, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var bytes = await ReadAsync(pack.DownloadUrl, pack.SizeBytes, progress, ct, what: $"{pack.Name}'s download");
        if (!HanamiShimejiSource.ChecksumMatches(bytes, pack.Sha256))
            throw new ShimejiCatalogException($"{pack.Name}'s download doesn't match the catalogue's checksum, so it was not added. Try again later.");
        await File.WriteAllBytesAsync(destination, bytes, ct);
    }

    /// <summary>
    /// Downloads a pack (checked as above) and adds it to the library, credited, named and versioned as the catalogue has it. Kept only
    /// when the ZIP is exactly one pack with nothing rejected; else nothing is added and a readable exception says why.
    /// </summary>
    public async Task<PetPackManifest> AddPackAsync(PetLibrary library, ShimejiCatalogPack pack, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"hanami-shimeji-{Guid.NewGuid():N}.zip");
        try
        {
            await DownloadPackAsync(pack, temp, progress, ct);
            var result = await Task.Run(() => PetPackReader.ImportZip(library, temp), CancellationToken.None);
            foreach (var reason in result.Rejected) Log.Warn($"Hanami Shimeji {pack.Slug}: {reason}");
            if (result.Imported.Count != 1 || result.Rejected.Count > 0)
            {
                foreach (var m in result.Imported) { try { library.Delete(m.Id); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { } }
                throw new ShimejiCatalogException(result.Rejected.FirstOrDefault() is { } why
                    ? $"{pack.Name} couldn't be added: {why}"
                    : $"{pack.Name}'s download isn't a single pet pack, so it was not added.");
            }
            var added = result.Imported[0];
            library.Rename(added.Id, pack.Name);
            return library.SetSource(library.Read(added.Id) ?? added, pack.ToSource());
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }

    // ---- reading ---------------------------------------------------------------------------------

    private async Task<byte[]> ReadAsync(Uri address, long cap, IProgress<double>? progress, CancellationToken ct, string what = "The file")
    {
        if (_localDir is not null) return ReadLocal(address, cap, what);

        var current = address;
        for (var hop = 0; ; hop++)
        {
            if (hop == 0 ? !(HanamiShimejiSource.IsAllowedUrl(current) || HanamiShimejiSource.IsReleasesUrl(current)) : !HanamiShimejiSource.IsAllowedRedirect(current))
                throw new ShimejiCatalogException($"{what} is on an address Hanami doesn't download from.");
            HttpResponseMessage response;
            try { response = await _http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, ct); }
            catch (HttpRequestException ex) { throw new ShimejiCatalogException("Couldn't reach the Hanami Shimeji catalogue. Check your connection and try again.", ex); }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested) { throw new ShimejiCatalogException("The Hanami Shimeji catalogue took too long to answer. Try again.", ex); }
            using (response)
            {
                var status = (int)response.StatusCode;
                if (status is 301 or 302 or 303 or 307 or 308)
                {
                    if (hop >= MaxRedirects || response.Headers.Location is not { } next) throw new ShimejiCatalogException($"{what} was redirected too often.");
                    current = next.IsAbsoluteUri ? next : new Uri(current, next);
                    continue;
                }
                if (status is 404 or 410) throw new ShimejiCatalogException($"{what} isn't available any more (the pack may have been removed from the catalogue).");
                if (!response.IsSuccessStatusCode) throw new ShimejiCatalogException($"{what} couldn't be downloaded (the server said {status}). Try again later.");
                return await ReadCappedAsync(response, cap, progress, what, ct);
            }
        }
    }

    private byte[] ReadLocal(Uri address, long cap, string what)
    {
        // The catalogue itself is the file; an asset is the file of the same name in the catalogue's folder (no folders, no "..").
        var path = address == _catalogUrl ? address.LocalPath : Path.Combine(_localDir!, LocalName(address) ?? throw new ShimejiCatalogException($"{what} has no file name."));
        if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(_localDir!) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ShimejiCatalogException($"{what} is outside the local catalogue folder.");
        if (!File.Exists(path))
            throw new ShimejiCatalogException(address == _catalogUrl
                ? $"The local test catalogue ({Path.GetFileName(path)} in {HanamiShimejiSource.CatalogOverrideVariable}'s folder) wasn't found."
                : $"{what} isn't available any more (not in the local catalogue folder).");
        if (new FileInfo(path).Length > cap) throw new ShimejiCatalogException(TooLarge(what, cap));
        return File.ReadAllBytes(path);
    }

    private static string? LocalName(Uri address)
    {
        var name = Uri.UnescapeDataString(address.Segments.LastOrDefault() ?? "");
        return name.Length == 0 || name.IndexOfAny(['/', '\\', ':']) >= 0 || name is "." or ".." ? null : name;
    }

    private static string TooLarge(string what, long cap) =>
        $"{what} is larger than the catalogue says ({(cap >= 1024 * 1024 ? $"{cap / 1024.0 / 1024:0.#} MB" : $"{cap / 1024} KB")}), so it was stopped.";

    private static async Task<byte[]> ReadCappedAsync(HttpResponseMessage response, long cap, IProgress<double>? progress, string what, CancellationToken ct)
    {
        var length = response.Content.Headers.ContentLength;
        if (length > cap) throw new ShimejiCatalogException(TooLarge(what, cap));
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + read > cap) throw new ShimejiCatalogException(TooLarge(what, cap));
            ms.Write(buffer, 0, read);
            progress?.Report((double)ms.Length / (length is > 0 ? length.Value : cap));
        }
        return ms.ToArray();
    }
}
