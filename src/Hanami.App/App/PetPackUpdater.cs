using System.Windows.Threading;
using Hanami.Core;
using Hanami.Core.Pets;

namespace Hanami.App;

/// <summary>
/// Keeps packs from Hanami Shimeji at the website's version, by itself: shortly after start, then every few hours. Asks the
/// network for nothing while the library has no such pack or the setting is off. Runs in the dev copy too. UI thread only.
/// </summary>
public sealed class PetPackUpdater : IDisposable
{
    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Tick = TimeSpan.FromHours(1);   // also how soon a failed check is tried again
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

    private readonly PetLibrary _library;
    private readonly SettingsStore _store;
    private readonly Func<HanamiShimejiClient> _newClient;
    private readonly Action _petsMoved, _libraryChanged;
    private readonly DispatcherTimer _timer = new() { Interval = FirstCheckDelay };
    private readonly CancellationTokenSource _stop = new();
    private HanamiShimejiClient? _client;
    private DateTime _lastCheckUtc = DateTime.MinValue;
    private bool _checking;

    /// <param name="petsMoved">Pets were moved to another pack: the ones on screen must follow before the old files go.</param>
    /// <param name="libraryChanged">Packs changed: the settings page needs the new list.</param>
    public PetPackUpdater(PetLibrary library, SettingsStore store, Func<HanamiShimejiClient> newClient, Action petsMoved, Action libraryChanged)
    {
        (_library, _store, _newClient, _petsMoved, _libraryChanged) = (library, store, newClient, petsMoved, libraryChanged);
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = Tick;
            if (DateTime.UtcNow - _lastCheckUtc >= CheckEvery) await CheckAsync();
        };
    }

    public void Start() => _timer.Start();

    /// <summary>One check now, if the setting allows it. Never throws: a failure is logged and tried again later.</summary>
    public async Task CheckAsync()
    {
        if (_checking || !_store.Current.Updates.PetPacks || !_library.Manifests().Any(PetPackUpdate.IsFromSite)) return;
        _checking = true;
        try
        {
            _client ??= _newClient();
            var catalog = await _client.CatalogAsync(refresh: true, _stop.Token);
            var outdated = PetPackUpdate.Outdated(_library.Manifests(), catalog);
            if (outdated.Count == 0) Log.Info("Pet updates: every pack is up to date.");
            foreach (var (installed, latest) in outdated)
            {
                if (!_store.Current.Updates.PetPacks) return;   // turned off meanwhile
                try { await UpdateAsync(_client, installed.Id, latest, null, _stop.Token); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn($"Pet updates: {latest.Slug} stays as it is: {ex.Message}"); }
            }
            _lastCheckUtc = DateTime.UtcNow;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warn($"Pet updates: check failed: {ex.Message}"); }
        finally { _checking = false; }
    }

    /// <summary>Downloads <paramref name="latest"/> and swaps it in for the installed pack. False when that pack was deleted or updated meanwhile.</summary>
    public async Task<bool> UpdateAsync(HanamiShimejiClient client, string installedId, ShimejiCatalogPack latest, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var added = await client.AddPackAsync(_library, latest, progress, ct);
        // Read again: during the download the user may have renamed, replaced or deleted it (or a Get on the website updated it).
        if (ct.IsCancellationRequested || _library.Read(installedId) is not { } installed || !PetPackUpdate.IsFromSite(installed)
            || installed.Source!.Slug != latest.Slug || !PetPackUpdate.IsOlder(installed.Source.Version, latest.Version))
        {
            _library.Delete(added.Id);
            return false;
        }
        var from = installed.Source.Version ?? "an unknown version";
        PetPackUpdate.Swap(_library, _store, installed, added, _petsMoved);
        Log.Info($"Pet updates: {latest.Slug} went from {from} to {latest.Version}");
        _libraryChanged();
        return true;
    }

    public void Dispose()
    {
        _timer.Stop();
        _stop.Cancel();
    }
}
