using System.Net;
using System.Net.Http;

namespace Hanami.Core.Pets;

/// <summary>A readable failure of the Hanami Shimeji catalogue (the browse tab shows <see cref="Exception.Message"/>).</summary>
public sealed class ShimejiCatalogException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Fetches the Hanami Shimeji catalogue, its previews and pack ZIPs: https only, from <see cref="HanamiShimejiSource.IsAllowedUrl"/>
/// addresses (each redirect checked by hand), with size caps checked against the header and while reading. With a local
/// override (<see cref="HanamiShimejiSource.CatalogOverrideVariable"/> naming a catalog.json file) everything is read from that
/// file's folder instead: an asset address maps to the file named like its last path segment, so a folder with catalog.json,
/// the release ZIP and the previews stands in for a release that isn't published yet.
/// </summary>
public sealed class HanamiShimejiClient
{
    private const int MaxRedirects = 5;

    private readonly HttpClient _http;
    private readonly Uri _catalogUrl;
    private readonly string? _localDir;
    private HanamiShimejiSource.Catalog? _catalog;
    private readonly Dictionary<(string, string), (byte[] Bytes, string Type)?> _previews = new();
    private long _previewBytes;
    private const long MaxCachedPreviewBytes = 64L * 1024 * 1024;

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

    /// <summary>The catalogue, fetched once per client (a browse window's session) unless <paramref name="refresh"/>.</summary>
    public async Task<HanamiShimejiSource.Catalog> CatalogAsync(bool refresh = false, CancellationToken ct = default)
    {
        if (_catalog is not null && !refresh) return _catalog;
        var bytes = await ReadAsync(_catalogUrl, HanamiShimejiSource.MaxCatalogBytes, null, ct, what: "The Hanami Shimeji catalogue");
        try
        {
            _catalog = HanamiShimejiSource.ParseCatalog(System.Text.Encoding.UTF8.GetString(bytes), _catalogUrl, AllowAsset);
        }
        catch (FormatException ex) { throw new ShimejiCatalogException($"The Hanami Shimeji catalogue couldn't be read: {ex.Message}", ex); }
        if (_catalog.Dropped > 0) Log.Warn($"Hanami Shimeji: {_catalog.Dropped} catalogue entr{(_catalog.Dropped == 1 ? "y was" : "ies were")} dropped by the checks");
        return _catalog;
    }

    /// <summary>A preview's bytes and image type, or null when the pack has no such preview or it isn't a usable image. Kept in memory per client.</summary>
    public async Task<(byte[] Bytes, string Type)?> PreviewAsync(string slug, string kind, CancellationToken ct = default)
    {
        if (_previews.TryGetValue((slug, kind), out var cached)) return cached;
        var pack = (await CatalogAsync(ct: ct)).Find(slug);
        (byte[], string)? result = null;
        if (pack?.Preview(kind) is { } address)
        {
            try
            {
                var bytes = await ReadAsync(address, HanamiShimejiSource.MaxPreviewBytes, null, ct);
                if (HanamiShimejiSource.ImageType(bytes) is { } type) result = (bytes, type);
                else Log.Warn($"Hanami Shimeji: the {kind} preview of {slug} isn't an image");
            }
            catch (ShimejiCatalogException ex) { Log.Info($"Hanami Shimeji: no {kind} preview for {slug}: {ex.Message}"); }
        }
        if (result is { } r && _previewBytes + r.Item1.Length > MaxCachedPreviewBytes) return result;   // served, not kept
        _previewBytes += result?.Item1.Length ?? 0;
        _previews[(slug, kind)] = result;
        return result;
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

    // ---- reading ---------------------------------------------------------------------------------

    private async Task<byte[]> ReadAsync(Uri address, long cap, IProgress<double>? progress, CancellationToken ct, string what = "The file")
    {
        if (_localDir is not null) return ReadLocal(address, cap, what);

        var current = address;
        for (var hop = 0; ; hop++)
        {
            if (hop == 0 ? !HanamiShimejiSource.IsAllowedUrl(current) : !HanamiShimejiSource.IsAllowedRedirect(current))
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
