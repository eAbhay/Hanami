using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Hanami.Core;
using Hanami.Core.Pets;
using Hanami.Platform;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace Hanami.App;

/// <summary>Owns the running app: settings, library, wallpapers, tray and the settings window.</summary>
public sealed class HanamiHost
{
    private readonly AppPaths _paths;
    private readonly bool _openSettingsOnStart;
    private readonly string? _updateFeed;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private SettingsStore _store = null!;
    private Library _library = null!;
    private PetLibrary _petLibrary = null!;
    private CoreWebView2Environment _env = null!;
    private WallpaperManager _wallpapers = null!;
    private ScreensaverManager _screensaver = null!;
    private bool _petsSawScreensaver;
    private LockScreenSync _lockSync = null!;
    private TrayIcon _tray = null!;
    private UpdateService _updates = null!;
    private string _lastUpdateStatus = "idle";
    private ThemeWatch _theme = null!;
    private PetManager _pets = null!;
    private SettingsWindow? _settingsWindow;
    private DispatcherTimer? _displayDebounce;
    private bool _quitting;

    public HanamiHost(AppPaths paths, bool openSettingsOnStart, string? updateFeed = null)
    {
        _paths = paths;
        _openSettingsOnStart = openSettingsOnStart;
        _updateFeed = updateFeed;
    }

    public async Task StartAsync()
    {
        Log.Info($"Hanami {AppPaths.Version} starting from {_paths.InstallDir}{(_paths.IsDev ? " (dev)" : "")}");
        _paths.ExtractWebAssets();
        _store = new SettingsStore(_paths.ConfigPath);
        _library = new Library(_paths.LibraryDir) { BuiltinStillDir = _paths.LockScreenDir };
        if (!File.Exists(_paths.ConfigPath)) _store.Save();
        _petLibrary = new PetLibrary(_library);
        _store.PruneLooks(_library.Exists);
        _store.PrunePets(_petLibrary.Exists);
        SyncStartupRegistration();
        if (!_paths.IsDev)
        {
            // Start menu shortcut and the Apps & features entry (with its Uninstall action); idempotent.
            try { Registration.RegisterApp(_paths.ExePath, AppPaths.Version); }
            catch (Exception ex) { Log.Warn($"App registration failed: {ex.Message}"); }
        }

        var browserArgs = "--autoplay-policy=no-user-gesture-required";
        // Dev only: lets tools/devtools scripts drive the pages over the Chrome DevTools Protocol.
        if (_paths.IsDev && Environment.GetEnvironmentVariable("HANAMI_DEBUG_PORT") is { Length: > 0 } port)
            browserArgs += $" --remote-debugging-port={port}";
        var options = new CoreWebView2EnvironmentOptions(browserArgs);
        _env = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewDataDir, options);

        _theme = new ThemeWatch();
        _theme.Changed += () => _ui.BeginInvoke(OnThemeChanged);
        _tray = new TrayIcon(OpenSettings, () => OpenSettingsTab("general"), InstallUpdateFromTray, () => _ = SetPausedAsync(!_store.Current.Paused), () => SetPetsEnabled(!_store.Current.Pets.Enabled), SetThemeMode, Quit);
        _wallpapers = new WallpaperManager(_env, _paths, () => _store.Current, IsDark, _library);
        _wallpapers.StatusChanged += OnStatusChanged;
        await _wallpapers.StartAsync();
        _screensaver = new ScreensaverManager(_env, _paths, () => _store.Current, IsDark, _library,
            () => _wallpapers.Power, () => _wallpapers.SessionLocked);
        _screensaver.Changed += OnScreensaverChanged;
        _lockSync = new LockScreenSync(_paths, () => _store.Current, IsDark, _library, new Platform.LockScreenImage());
        _lockSync.Changed += BroadcastState;
        _screensaver.Lock = _lockSync;
        _ = _lockSync.WarmCurtainAsync();
        _lockSync.RequestRefresh();
        _screensaver.Start();
        _pets = new PetManager(_petLibrary, () => _store.Current, () => ModeResolver.Resolve(_store.Current, _wallpapers.Power, default, _wallpapers.SessionLocked).Mode, () => OpenSettingsTab("pets"), () => SetPetsEnabled(false));
        _pets.Changed += OnStatusChanged;
        _pets.Sync();
        _updates = new UpdateService(_paths, _store, _updateFeed);
        _updates.Changed += OnUpdateChanged;
        _updates.Announce += offer => _tray.NotifyUpdate(offer.Version);
        _updates.Start();
        OnStatusChanged();

        SystemEvents.DisplaySettingsChanged += (_, _) => _ui.BeginInvoke(ScheduleRebuild);
        SystemEvents.SessionSwitch += (_, e) => _ui.BeginInvoke(() => OnSessionSwitch(e.Reason));
        SystemEvents.PowerModeChanged += (_, e) => _ui.BeginInvoke(() => OnPowerModeChanged(e.Mode));

        if (_openSettingsOnStart) OpenSettings();
    }

    /// <summary>The active theme: forced by the settings, else Windows' apps theme.</summary>
    private bool IsDark() => _store.Current.Theme.IsDark(_theme.WindowsDark);

    private void OnThemeChanged()
    {
        _wallpapers.PushConfigAll();
        _screensaver.PushConfigAll();
        _lockSync.RequestRefresh();
        OnStatusChanged();
    }

    /// <summary>The tray's and the pet menu's Hide pets / Show pets: nothing but the Show pets setting (the switch on the Pets tab).</summary>
    private void SetPetsEnabled(bool enabled)
    {
        _store.Patch(new JsonObject { ["pets"] = new JsonObject { ["enabled"] = enabled } });
        _ = AfterSettingsChangedAsync();
    }

    private void SetThemeMode(string mode)
    {
        _store.Patch(new JsonObject { ["theme"] = new JsonObject { ["mode"] = mode } });
        OnThemeChanged();
    }

    // ---- lifecycle -------------------------------------------------------------------------

    public void OpenSettings() => OpenSettingsTab(null);

    public void OpenSettingsTab(string? tab)
    {
        if (_settingsWindow is { } w)
        {
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            if (tab is not null) w.PostEvent("showTab", tab);
            return;
        }
        _settingsWindow = new SettingsWindow(_env, _paths, DispatchAsync, tab);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _ = QuitAsync();
    }

    private async Task QuitAsync()
    {
        Log.Info("Quitting");
        _settingsWindow?.Close();
        _browseWindow?.Close();
        if (_lockSync is not null) await _lockSync.RevertOnExitAsync();   // the lock screen gets its previous picture back
        _pets?.Dispose();
        _theme?.Dispose();
        _updates?.Dispose();
        _lockSync?.Dispose();
        _screensaver?.Dispose();
        _wallpapers?.Dispose();
        _tray?.Dispose();
        Application.Current.Shutdown();
    }

    private void ScheduleRebuild()
    {
        _displayDebounce ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, async (_, _) =>
        {
            _displayDebounce!.Stop();
            Log.Info("Display configuration changed");
            _pets.OnDisplayChanged();
            await _wallpapers.RebuildAsync(force: true);
            BroadcastState();
        }, _ui);
        _displayDebounce.Stop();
        _displayDebounce.Start();
    }

    private async void OnSessionSwitch(SessionSwitchReason reason)
    {
        var locked = reason switch
        {
            SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect => true,
            SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect => false,
            _ => _wallpapers.SessionLocked,
        };
        if (locked == _wallpapers.SessionLocked) return;
        _wallpapers.SessionLocked = locked;
        _pets.SessionLocked = locked;
        if (locked) _screensaver.End("Windows locked");
        await _wallpapers.ApplyModesAsync();
    }

    private void OnPowerModeChanged(PowerModes mode)
    {
        if (mode == PowerModes.Suspend)
        {
            _screensaver.End("going to sleep");
        }
        else if (mode == PowerModes.Resume)
        {
            _screensaver.ResetIdle();
            ScheduleRebuild();
        }
    }

    private async void OnScreensaverChanged()
    {
        // While the screensaver slides away the desktop wallpaper behind it must be live, so it counts as gone for the wallpapers
        // (not for pets, which stay hidden until the slide ends).
        var coversDesktop = _screensaver.Showing && !_screensaver.Revealing;
        if (_wallpapers.ScreensaverShowing != coversDesktop || _petsSawScreensaver != _screensaver.Showing || _wallpapers.IdleFrozen != _screensaver.IdleFrozen)
        {
            _wallpapers.ScreensaverShowing = coversDesktop;
            _petsSawScreensaver = _screensaver.Showing;
            _pets.ScreensaverShowing = _screensaver.Showing;
            _wallpapers.IdleFrozen = _screensaver.IdleFrozen;
            await _wallpapers.ApplyModesAsync();
        }
        BroadcastState();
    }

    private void OnStatusChanged()
    {
        var (_, reason) = SummaryMode();
        _tray.Update(_store.Current.Paused, reason);
        _tray.UpdatePets(_pets?.HasPets ?? false, !_store.Current.Pets.Enabled);
        _tray.UpdateTheme(_store.Current.Theme.Split, _store.Current.Theme.Mode);
        BroadcastState();
    }

    private void OnUpdateChanged()
    {
        var (status, version) = (_updates.Status, _updates.Offer?.Version);
        _tray.ShowUpdate(UpdateAttention.For(status, version, _updates.Progress));
        if (status == "failed" && version is not null && _lastUpdateStatus != "failed") _tray.NotifyUpdateFailed(version, _updates.Error);
        _lastUpdateStatus = status;
        BroadcastState();
    }

    /// <summary>The tray's "install" item: its click is the user's click, the same as the Update button.</summary>
    private void InstallUpdateFromTray()
    {
        _ = _updates.InstallAsync();   // sets "downloading" before its first await; the rest reports through Changed
        if (_updates.Status == "downloading" && _updates.Offer is { } offer) _tray.NotifyUpdateStarted(offer.Version);
    }

    private (Mode mode, string reason) SummaryMode()
    {
        var modes = _wallpapers.Modes.Values.ToList();
        if (!_wallpapers.Enabled) return (Mode.Paused, "Wallpaper off");
        if (modes.Count == 0) return (Mode.Paused, "No desktop found");
        var best = modes.MaxBy(m => m.Mode);
        return best.Mode == Mode.Full ? (Mode.Full, "Running") : (best.Mode, $"{(best.Mode == Mode.Reduced ? "Reduced" : "Paused")} — {best.Reason}");
    }

    private void SyncStartupRegistration()
    {
        if (_paths.IsDev) return;
        try { Registration.SetStartWithWindows(_store.Current.StartWithWindows, _paths.ExePath); }
        catch (Exception ex) { Log.Warn($"Startup registration failed: {ex.Message}"); }
    }

    private async Task SetPausedAsync(bool paused)
    {
        _store.Patch(new JsonObject { ["paused"] = paused });
        await _wallpapers.ApplyModesAsync();
        OnStatusChanged();
    }

    // ---- settings bridge -------------------------------------------------------------------

    private void BroadcastState() => _settingsWindow?.PostEvent("stateChanged", BuildState());

    private void Progress(string task, long done, long total, string label) =>
        _settingsWindow?.PostEvent("progress", new JsonObject { ["task"] = task, ["done"] = done, ["total"] = total, ["label"] = label });

    private JsonObject BuildState() => new()
    {
        ["version"] = AppPaths.Version,
        ["installDir"] = _paths.InstallDir,
        ["libraryDir"] = _paths.LibraryDir,
        ["settings"] = Json.ToNode(_store.Current),
        ["monitors"] = Json.ToNode(_wallpapers.CurrentMonitors),
        ["modes"] = new JsonObject(_wallpapers.Modes.Select(kv => KeyValuePair.Create(kv.Key,
            (JsonNode?)new JsonObject { ["mode"] = WallpaperView.ModeName(kv.Value.Mode), ["reason"] = kv.Value.Reason }))),
        ["power"] = new JsonObject
        {
            ["onBattery"] = _wallpapers.Power.OnBattery,
            ["batteryPercent"] = _wallpapers.Power.BatteryPercent,
            ["energySaver"] = _wallpapers.Power.EnergySaver,
        },
        ["wallpapers"] = Json.ToNode(_library.List()),
        ["petPacks"] = Json.ToNode(_petLibrary.List()),
        ["screensaver"] = ScreensaverState(),
        ["update"] = _updates?.ToState(),
        ["theme"] = new JsonObject
        {
            ["active"] = IsDark() ? ThemeSettings.Dark : ThemeSettings.Light,
            ["windows"] = _theme.WindowsDark ? ThemeSettings.Dark : ThemeSettings.Light,
        },
    };

    private JsonObject ScreensaverState()
    {
        var (displayOff, sleep) = Native.Win32.DisplayTimeouts(onBattery: false);
        return new JsonObject
        {
            ["active"] = _screensaver.Showing,
            ["status"] = _screensaver.Showing ? "Showing" : _screensaver.Status,
            ["windowsDisplayOffMinutes"] = displayOff,
            ["windowsSleepMinutes"] = sleep,
            ["lockScreen"] = new JsonObject
            {
                ["status"] = _lockSync.Status,
                ["error"] = _lockSync.Error,
                ["updatedAt"] = _lockSync.UpdatedAt?.ToString("o"),
                ["hasBackup"] = _lockSync.HasBackup,
            },
        };
    }

    private async Task<JsonNode?> DispatchAsync(string method, JsonNode? p, IReadOnlyList<string> droppedFiles)
    {
        switch (method)
        {
            case "getState":
                return BuildState();

            case "updateSettings":
            {
                var before = _store.Current.StartWithWindows;
                var previousBackground = _store.Current.Screensaver.WallpaperId ?? _store.Current.Assignments["*"].WallpaperId;
                _store.Patch(p as JsonObject ?? new JsonObject());
                _store.EnsureScreensaverLook(previousBackground);
                if (_store.Current.StartWithWindows != before) SyncStartupRegistration();
                await AfterSettingsChangedAsync();
                return BuildState();
            }

            case "setAssignment":
                _store.SetAssignment((string?)p?["monitorKey"] ?? "*", (string?)p?["wallpaperId"], (string?)p?["theme"] == ThemeSettings.Dark);
                await AfterSettingsChangedAsync();
                return BuildState();

            case "setLook":
                _store.SetLook(Required(p, "wallpaperId"), LookPatch(p));
                await AfterSettingsChangedAsync();
                return BuildState();

            case "setEffectTuning":
                _store.SetEffectTuning(Required(p, "preset"), p?["tuning"] as JsonObject,
                    (string?)p?["wallpaperId"], (string?)p?["target"] ?? "desktop");
                await AfterSettingsChangedAsync();
                return BuildState();

            case "importMedia":
                return await ExclusiveImportAsync(ImportMediaAsync);

            case "openBrowser":
                OpenBrowser((string?)p?["site"]);
                return BuildState();

            case "importDropped":
                return await ExclusiveImportAsync(() => ImportDroppedAsync(droppedFiles));

            case "renameWallpaper":
                _library.Rename(Required(p, "id"), Required(p, "name"));
                _wallpapers.PushConfigAll();
                return BuildState();

            case "deleteWallpaper":
                await DeleteWallpaperAsync(Required(p, "id"));
                return BuildState();

            case "importPet":
            {
                var source = (string?)p?["source"] ?? "zip";
                return await ExclusiveImportAsync(() => ImportPetAsync(source));
            }

            case "renamePet":
                _petLibrary.Rename(Required(p, "id"), Required(p, "name"));
                return BuildState();

            case "deletePet":
                _store.RemovePack(Required(p, "id"));
                _petLibrary.Delete(Required(p, "id"));
                await AfterSettingsChangedAsync();
                return BuildState();

            case "addPet":
                _store.AddPet(Required(p, "packId"));
                await AfterSettingsChangedAsync();
                return BuildState();

            case "callPet":
                _pets.CallHere(Required(p, "id"));
                return BuildState();

            case "removePet":
                _store.RemovePet(Required(p, "id"));
                await AfterSettingsChangedAsync();
                return BuildState();

            case "saveThumbnail":
                _library.SaveThumbnail(Required(p, "id"), Required(p, "dataUrl"),
                    (int?)p?["width"], (int?)p?["height"], (double?)p?["durationSec"]);
                return new JsonObject { ["ok"] = true };

            case "saveLockStill":
                _library.SaveLockStill(Required(p, "id"), Required(p, "dataUrl"), (double?)p?["frameSec"], (string?)p?["fit"]);
                _lockSync.RequestRefresh();
                return new JsonObject { ["ok"] = true };

            case "setPaused":
                await SetPausedAsync((bool?)p?["paused"] ?? false);
                return BuildState();

            case "openLibraryFolder":
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_paths.LibraryDir}\"") { UseShellExecute = true });
                return new JsonObject { ["ok"] = true };

            case "getExportItems":
                return Json.ToNode(PackService.Items(_library));

            case "exportPack":
                return await ExportPackAsync(p);

            case "importPack":
                return await ImportPackAsync();

            case "getFonts":
                return await GetFontsAsync();

            case "importFont":
                return ImportFont();

            case "deleteFont":
                DeleteFont(Required(p, "id"));
                return BuildState();

            case "restoreLockScreen":
                if (!await _lockSync.RestoreAsync()) throw new InvalidOperationException(_lockSync.Error ?? "There is no earlier picture to restore.");
                return BuildState();

            case "openLockScreenSettings":
                LockScreenSync.OpenWindowsSettings();
                return new JsonObject { ["ok"] = true };

            case "previewScreensaver":
                await _screensaver.PreviewAsync();
                return new JsonObject { ["ok"] = true };

            case "uninstall":
                if (_paths.IsDev) throw new InvalidOperationException("Uninstall isn't available in the dev copy.");
                if (!Uninstaller.PromptAndStart(_settingsWindow, _paths.InstallDir)) return new JsonObject { ["cancelled"] = true };
                _ = _ui.BeginInvoke(Quit);   // the helper waits for this copy to exit, then removes it
                return new JsonObject { ["started"] = true };

            case "checkForUpdates":
                await _updates.CheckAsync(manual: true);
                return BuildState();

            case "installUpdate":
                _ = _updates.InstallAsync();   // sets "downloading" before its first await; the rest reports through Changed
                return BuildState();

            case "skipUpdate":
                _updates.Skip();
                return BuildState();

            case "openUpdatePage":
                _updates.OpenPage();
                return new JsonObject { ["ok"] = true };

            case "quit":
                _ = _ui.BeginInvoke(Quit);
                return null;

            default:
                throw new InvalidOperationException($"Unknown method: {method}");
        }
    }

    /// <summary>The look part of a setLook request: everything except the wallpaper id.</summary>
    private static JsonObject LookPatch(JsonNode? p)
    {
        var patch = new JsonObject();
        foreach (var key in new[] { "desktop", "screensaver" })
            if (p?[key] is JsonObject part) patch[key] = part.DeepClone();
        return patch;
    }

    private async Task AfterSettingsChangedAsync()
    {
        _pets.Sync();
        await _wallpapers.SyncEnabledAsync();
        _wallpapers.PushConfigAll();
        _screensaver.PushConfigAll();
        _lockSync.RequestRefresh();
        await _wallpapers.ApplyModesAsync();
        OnStatusChanged();
    }

    private BrowseWindow? _browseWindow;
    /// <summary>The site of the tab last asked for (null = none yet: the first tab), and the site of each open tab in order.</summary>
    private string? _lastBrowseSite;
    private readonly List<string> _browseSites = [];

    /// <summary>The catalogue override for testing (<see cref="HanamiShimejiSource.CatalogOverrideVariable"/>), or null.</summary>
    private static string? ShimejiCatalogOverride =>
        Environment.GetEnvironmentVariable(HanamiShimejiSource.CatalogOverrideVariable) is { Length: > 0 } v ? v : null;

    /// <summary>The Hanami Shimeji tab shows once the catalogue is public, and before that in dev mode or with a catalogue override.</summary>
    private bool ShowHanamiShimeji => HanamiShimejiSource.Launched || _paths.IsDev || ShimejiCatalogOverride is not null;

    /// <summary>
    /// Opens the browse window (Hanami Shimeji first when it is shown, then Petdex and shimeji.org; one window, a second
    /// request brings it to the front). <paramref name="site"/> "hanami-shimeji", "petdex" or "shimeji" picks the tab;
    /// without it the tab used last is shown, the first tab the first time.
    /// </summary>
    private void OpenBrowser(string? site)
    {
        if (_browseWindow is { } open)
        {
            if (site is not null && _browseSites.IndexOf(site) is var i and >= 0) { open.Select(i); _lastBrowseSite = site; }
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var sources = new List<BrowseSource>();
        _browseSites.Clear();
        if (ShowHanamiShimeji && HanamiShimejiBrowseSource() is { } hs) { sources.Add(hs); _browseSites.Add(HanamiShimejiSource.Site); }
        sources.Add(PetdexBrowseSource()); _browseSites.Add(PetdexSource.Site);
        sources.Add(ShimejiBrowseSource()); _browseSites.Add("shimeji");   // openBrowser's value for shimeji.org
        if (site is not null) _lastBrowseSite = site;
        var tab = _lastBrowseSite is null ? 0 : Math.Max(0, _browseSites.IndexOf(_lastBrowseSite));
        _browseWindow = new BrowseWindow(sources, _paths.IsDev, tab);
        _browseWindow.Closed += (_, _) => _browseWindow = null;
        _browseWindow.Show();
        _browseWindow.Activate();
    }

    private BrowseSource PetdexBrowseSource()
    {
        var client = new PetdexClient();   // its pet list is fetched once per window
        return new BrowseSource
        {
            Title = "Petdex",
            StartUrl = PetdexSource.StartUrl,
            ActionLabel = "Get pet",
            AllowUrl = PetdexSource.IsAllowedUrl,
            ItemFromUrl = PetdexSource.SlugFromUrl,
            IsAdded = slug => _petLibrary.Manifests().Any(m => m.Source is { Site: PetdexSource.Site } s && s.Slug == slug),
            ItemFromDownload = async url =>
                PetdexSource.IsAssetUrl(url) ? (await client.ListAsync()).Values.FirstOrDefault(e => e.ZipUrl == url)?.Slug : null,
            GetAsync = (slug, progress) => GetPetdexPetAsync(client, slug, progress),
        };
    }

    private BrowseSource ShimejiBrowseSource() => new()
    {
        Title = "shimeji.org",
        StartUrl = ShimejiOrgSource.StartUrl,
        ActionLabel = "Get pet",
        AllowUrl = ShimejiOrgSource.IsAllowedUrl,
        ItemFromUrl = ShimejiOrgSource.IdFromUrl,
        IsAdded = id => _petLibrary.Manifests().Any(m => m.Source is { Site: ShimejiOrgSource.Site } s && s.Slug == id),
        DownloadScript = ShimejiOrgSource.ClickDownloadScript,
        AllowDownload = ShimejiOrgSource.IsAllowedDownload,
        ItemFromDownloadUrl = ShimejiOrgSource.IdFromDownloadUrl,
        PageScript = ShimejiOrgSource.ListingFilterScript,
        MaxDownloadBytes = ShimejiOrgSource.MaxDownloadBytes,
        ImportDownloadAsync = AddShimejiDownloadAsync,
    };

    /// <summary>A zip the shimeji.org page downloaded: imported like a dropped zip (Shimeji-ee sets, bundles), credited to its artist and the site.</summary>
    private async Task<string> AddShimejiDownloadAsync(string id, string file, IBrowsePage page, IProgress<string> progress)
    {
        progress.Report("Adding the pet…");
        var artist = (await page.ScriptAsync(ShimejiOrgSource.ArtistScript)).Trim();
        var result = await Task.Run(() => PetPackReader.ImportZip(_petLibrary, file));
        foreach (var reason in result.Rejected) Log.Warn($"shimeji.org {id}: {reason}");
        if (result.Imported.Count == 0)
            throw new InvalidOperationException(result.Rejected.FirstOrDefault() ?? "This download has no pet Hanami can use.");
        var source = new PetSource { Site = ShimejiOrgSource.Site, Slug = id, SubmittedBy = artist.Length > 0 ? artist : null };
        foreach (var m in result.Imported) _petLibrary.SetSource(m, source);
        BroadcastState();
        return $"Added {string.Join(", ", result.Imported.Select(m => m.Name))}. Find it on the Pets tab.";
    }

    /// <summary>
    /// The Hanami Shimeji tab: a page of Hanami's own (web/shimeji/) on the made-up host shimeji.hanami, every request answered
    /// here (catalogue and previews fetched and checked by <see cref="HanamiShimejiClient"/>, once per window). Null when the
    /// catalogue override can't be used.
    /// </summary>
    private BrowseSource? HanamiShimejiBrowseSource()
    {
        HanamiShimejiClient client;
        try { client = new HanamiShimejiClient(ShimejiCatalogOverride); }
        catch (ShimejiCatalogException ex) { Log.Warn($"Hanami Shimeji: {ex.Message}"); return null; }
        if (client.Mode == "local") Log.Info($"Hanami Shimeji: reading the catalogue from a local folder ({HanamiShimejiSource.CatalogOverrideVariable})");
        return new BrowseSource
        {
            Title = HanamiShimejiSource.Title,
            StartUrl = HanamiShimejiSource.StartUrl,
            ActionLabel = "Get pet",
            AllowUrl = HanamiShimejiSource.IsPageUrl,
            ItemFromUrl = HanamiShimejiSource.ItemFromUrl,
            IsAdded = slug => HanamiShimejiSource.IsAdded(_petLibrary.Manifests(), slug),
            GetAsync = (slug, progress) => GetHanamiShimejiPackAsync(client, slug, progress),
            ServedHost = HanamiShimejiSource.PageHost,
            ServeAsync = uri => ServeHanamiShimejiAsync(client, uri),
            ItemFromGetUrl = HanamiShimejiSource.ItemFromGetUrl,
            AfterGetScript = (ok, message) => $"window.hanamiAfterGet && window.hanamiAfterGet({System.Text.Json.JsonSerializer.Serialize(new { ok, message })})",
            MaxDownloadBytes = HanamiShimejiSource.MaxDownloadBytes,
        };
    }

    private static readonly Dictionary<string, (string File, string Type)> ShimejiPageFiles = new()
    {
        ["/"] = ("index.html", "text/html; charset=utf-8"),
        ["/shimeji.css"] = ("shimeji.css", "text/css; charset=utf-8"),
        ["/shimeji.js"] = ("shimeji.js", "text/javascript; charset=utf-8"),
    };

    /// <summary>Answers a request of the Hanami Shimeji page: its own files, the checked catalogue, or a checked preview image.</summary>
    private async Task<BrowseResponse> ServeHanamiShimejiAsync(HanamiShimejiClient client, Uri uri)
    {
        var path = uri.AbsolutePath;
        if (ShimejiPageFiles.TryGetValue(path, out var file))
            return new BrowseResponse(200, file.Type, await File.ReadAllBytesAsync(Path.Combine(_paths.WebDir, "shimeji", file.File)));

        if (path == "/catalog.json")
        {
            try
            {
                var catalog = await client.CatalogAsync(refresh: uri.Query.Contains("refresh=1", StringComparison.Ordinal));
                var manifests = _petLibrary.Manifests().ToList();
                var body = new System.Text.Json.Nodes.JsonObject
                {
                    ["source"] = client.Mode,
                    ["packs"] = new System.Text.Json.Nodes.JsonArray(catalog.Packs.Select(p => (System.Text.Json.Nodes.JsonNode)HanamiShimejiSource.PageView(p, HanamiShimejiSource.IsAdded(manifests, p.Slug))).ToArray()),
                };
                return new BrowseResponse(200, "application/json; charset=utf-8", System.Text.Encoding.UTF8.GetBytes(body.ToJsonString()));
            }
            catch (ShimejiCatalogException ex)
            {
                Log.Warn($"Hanami Shimeji: {ex.Message}");
                return new BrowseResponse(502, "application/json; charset=utf-8", System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { error = ex.Message }));
            }
        }

        if (HanamiShimejiSource.PreviewFromPath(path) is var (slug, kind))
        {
            try
            {
                if (await client.PreviewAsync(slug, kind) is { } image) return new BrowseResponse(200, image.Type, image.Bytes);
            }
            catch (ShimejiCatalogException) { }
        }
        return BrowseResponse.NotFound();
    }

    /// <summary>
    /// Gets a Hanami Shimeji pack: still in the catalogue, downloaded with the catalogue's size as the cap, SHA-256 checked before
    /// anything is written, imported as a Shimeji-ee ZIP, and kept only when it is exactly one pack with nothing rejected.
    /// </summary>
    private async Task<string> GetHanamiShimejiPackAsync(HanamiShimejiClient client, string slug, IProgress<string> progress)
    {
        progress.Report("Looking the pack up…");
        var catalog = await client.CatalogAsync(refresh: true);   // a pack removed since the page loaded is caught here
        if (catalog.Find(slug) is not { } pack)
            throw new ShimejiCatalogException("This pack is no longer in the Hanami Shimeji catalogue, so it can't be added.");
        if (HanamiShimejiSource.IsAdded(_petLibrary.Manifests(), slug)) return $"{pack.Name} is already in your library.";

        var temp = Path.Combine(Path.GetTempPath(), $"hanami-shimeji-{Guid.NewGuid():N}.zip");
        try
        {
            await client.DownloadPackAsync(pack, temp, new Progress<double>(f => progress.Report($"Downloading {pack.Name}… {(int)(f * 100)}%")));
            progress.Report($"Checksum OK. Adding {pack.Name}…");
            var result = await Task.Run(() => PetPackReader.ImportZip(_petLibrary, temp));
            foreach (var reason in result.Rejected) Log.Warn($"Hanami Shimeji {slug}: {reason}");
            if (result.Imported.Count != 1 || result.Rejected.Count > 0)
            {
                foreach (var m in result.Imported) { try { _petLibrary.Delete(m.Id); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { } }
                throw new ShimejiCatalogException(result.Rejected.FirstOrDefault() is { } why
                    ? $"{pack.Name} couldn't be added: {why}"
                    : $"{pack.Name}'s download isn't a single pet pack, so it was not added.");
            }
            var added = result.Imported[0];
            _petLibrary.Rename(added.Id, pack.Name);
            _petLibrary.SetSource(_petLibrary.Read(added.Id) ?? added, pack.ToSource());
            BroadcastState();
            return $"Added {pack.Name} (checksum verified). Find it on the Pets tab.";
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }

    /// <summary>The browse window's "Get pet": looks the pet up in Petdex's list, downloads its zip (assets host only, 20 MB at most) and adds it with its credit.</summary>
    private async Task<string> GetPetdexPetAsync(PetdexClient client, string slug, IProgress<string> progress)
    {
        progress.Report("Looking the pet up…");
        var list = await client.ListAsync();
        if (!list.TryGetValue(slug, out var entry)) throw new InvalidOperationException("Petdex's pet list doesn't have this pet yet. Try again later.");
        if (_petLibrary.Manifests().Any(m => m.Source is { Site: PetdexSource.Site } s && s.Slug == slug)) return $"{entry.DisplayName} is already in your library.";

        var temp = Path.Combine(Path.GetTempPath(), $"hanami-petdex-{Guid.NewGuid():N}.zip");
        try
        {
            await client.DownloadZipAsync(entry, temp, new Progress<double>(f => progress.Report($"Downloading {entry.DisplayName}… {(int)(f * 100)}%")));
            progress.Report($"Adding {entry.DisplayName}…");
            var result = await Task.Run(() => PetdexReader.ImportZip(_petLibrary, temp, entry.ToSource()));
            foreach (var reason in result?.Rejected ?? []) Log.Warn($"Petdex {slug}: {reason}");
            if (result is null || result.Imported.Count == 0)
                throw new InvalidOperationException(result?.Rejected.FirstOrDefault() ?? "This pet couldn't be added.");
            BroadcastState();
            return $"Added {result.Imported[0].Name}. Find it on the Pets tab.";
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }

    private bool _importing;

    /// <summary>One import at a time (a dialog import, a drop, a pet import): a second one is refused, not queued.</summary>
    private async Task<JsonNode> ExclusiveImportAsync(Func<Task<JsonNode>> work)
    {
        if (_importing) throw new InvalidOperationException("Another import is still running.");
        _importing = true;
        try { return await work(); }
        finally { _importing = false; }
    }

    private async Task<JsonNode> ImportMediaAsync()
    {
        var exts = string.Join(";", Library.VideoExtensions.Concat(Library.ImageExtensions).Select(e => "*" + e));
        var dlg = new OpenFileDialog
        {
            Title = "Import wallpapers",
            Multiselect = true,
            Filter = $"Videos and images|{exts}|Videos|{string.Join(";", Library.VideoExtensions.Select(e => "*" + e))}|Images|{string.Join(";", Library.ImageExtensions.Select(e => "*" + e))}",
        };
        if (dlg.ShowDialog(_settingsWindow) != true) return new JsonObject { ["cancelled"] = true };

        var imported = await ImportFilesAsync(dlg.FileNames, onFailure: null);
        return new JsonObject { ["imported"] = new JsonArray(imported.Select(i => Json.ToNode(i)).ToArray()) };
    }

    /// <summary>Copies videos and images into the library with progress; the dialog and a drop share this. A failing file throws unless <paramref name="onFailure"/> takes it.</summary>
    private async Task<List<WallpaperInfo>> ImportFilesAsync(IReadOnlyList<string> files, Action<string, string>? onFailure)
    {
        var imported = new List<WallpaperInfo>();
        var totalBytes = files.Sum(f => new FileInfo(f).Length);
        long before = 0;
        var lastReport = DateTime.MinValue;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            var progress = new Progress<(long done, long total)>(x =>
            {
                if (DateTime.UtcNow - lastReport < TimeSpan.FromMilliseconds(100) && x.done < x.total) return;
                lastReport = DateTime.UtcNow;
                Progress("import", before + x.done, totalBytes, name);
            });
            try
            {
                imported.Add(await Task.Run(() => _library.ImportAsync(file, progress)));
            }
            catch (Exception ex) when (onFailure is not null && ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Log.Warn($"Import of {name} failed: {ex.Message}");
                onFailure(name, ex.Message);
            }
            before += new FileInfo(file).Length;
        }
        Progress("import", totalBytes, totalBytes, "Done");
        BroadcastState();
        return imported;
    }

    /// <summary>Sorts what was dropped on the settings window and imports each part: photos and videos as wallpapers, zips and folders as pets.</summary>
    private async Task<JsonNode> ImportDroppedAsync(IReadOnlyList<string> paths)
    {
        var rejected = new List<(string name, string reason)>();
        var items = DropClassifier.Classify(paths);
        foreach (var r in items.Where(i => i.Kind == DropKind.Rejected)) rejected.Add((r.Name, r.Reason ?? "it can't be imported"));

        var media = items.Where(i => i.Kind is DropKind.Photo or DropKind.Video).Select(i => i.Path).ToList();
        var wallpapers = media.Count == 0 ? new() : await ImportFilesAsync(media, (name, reason) => rejected.Add((name, reason)));

        var pets = 0;
        foreach (var pack in items.Where(i => i.Kind == DropKind.PetPack))
        {
            var result = await Task.Run(() => Directory.Exists(pack.Path) ? PetPackReader.ImportFolder(_petLibrary, pack.Path) : PetPackReader.ImportZip(_petLibrary, pack.Path));
            pets += result.Imported.Count;
            foreach (var reason in result.Rejected) rejected.Add((pack.Name, reason));
            await OfferToReplaceAsync(result.Imported);
        }
        if (pets > 0) BroadcastState();

        return new JsonObject
        {
            ["wallpapers"] = wallpapers.Count,
            ["pets"] = pets,
            ["rejected"] = new JsonArray(rejected.Select(r => (JsonNode)new JsonObject { ["name"] = r.name, ["reason"] = r.reason }).ToArray()),
        };
    }

    /// <summary>
    /// After a hand import (Import or a drop): for each new pack named like one already in the library, asks whether it
    /// replaces the old one. Yes moves the old pack's pets to the new one (same place and options) and deletes the old pack;
    /// No keeps both. Asked rather than assumed, because different Shimeji-ee sets often share a name such as "Shimeji".
    /// </summary>
    private async Task OfferToReplaceAsync(IReadOnlyList<PetPackManifest> imported)
    {
        var changed = false;
        foreach (var added in imported)
        {
            var same = _petLibrary.SameAs(added).Where(m => !imported.Any(i => i.Id == m.Id)).ToList();   // not one from this same import
            if (same.Count == 0) continue;
            var text = same.Count == 1
                ? $"“{added.Name}” is already in your library. Replace it with the one you just imported?"
                : $"There are already {same.Count} pets called “{added.Name}” in your library. Replace them with the one you just imported?";
            text += "\n\nYes: pets using it switch to the new one.\nNo: keep both.";
            var answer = _settingsWindow is { } owner
                ? MessageBox.Show(owner, text, "Hanami", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes)
                : MessageBox.Show(text, "Hanami", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (answer != MessageBoxResult.Yes) continue;
            try
            {
                foreach (var old in same) _store.RepointPets(old.Id, added.Id);
                _petLibrary.TakeOver(added, same);
                Log.Info($"Pet import: {added.Id} replaced {string.Join(", ", same.Select(m => m.Id))}");
                changed = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Pet import: couldn't replace {added.Name}: {ex.Message}");   // both stay; the pets already use the new one
                changed = true;
            }
        }
        if (changed) await AfterSettingsChangedAsync();
    }

    /// <summary>Imports Petdex pets or Shimeji image sets from a folder or from .zip files; fails with the reasons when none was usable.</summary>
    private async Task<JsonNode> ImportPetAsync(string source)
    {
        Func<PetImportResult>? work = null;
        if (source == "folder")
        {
            var dlg = new OpenFolderDialog { Title = "Choose a folder with a Petdex pet, a shimeji.org bundle or a Shimeji image set" };
            if (dlg.ShowDialog(_settingsWindow) != true) return new JsonObject { ["cancelled"] = true };
            var folder = dlg.FolderName;
            work = () => PetPackReader.ImportFolder(_petLibrary, folder);
        }
        else
        {
            var dlg = new OpenFileDialog { Title = "Import a pet .zip (Petdex, shimeji.org or Shimeji)", Multiselect = true, Filter = "Zip files (*.zip)|*.zip|All files (*.*)|*.*" };
            if (dlg.ShowDialog(_settingsWindow) != true) return new JsonObject { ["cancelled"] = true };
            var files = dlg.FileNames;
            work = () =>
            {
                var all = new PetImportResult(new(), new());
                foreach (var f in files)
                {
                    var r = PetPackReader.ImportZip(_petLibrary, f);
                    all.Imported.AddRange(r.Imported);
                    all.Rejected.AddRange(r.Rejected);
                }
                return all;
            };
        }
        var result = await Task.Run(work);
        foreach (var reason in result.Rejected) Log.Warn($"Pet import: {reason}");
        if (result.Imported.Count == 0) throw new InvalidOperationException(string.Join(" ", result.Rejected));
        await OfferToReplaceAsync(result.Imported);
        BroadcastState();
        return new JsonObject
        {
            ["imported"] = Json.ToNode(result.Imported.Select(_petLibrary.Info).ToList()),
            ["rejected"] = Json.ToNode(result.Rejected),
        };
    }

    private async Task DeleteWallpaperAsync(string id)
    {
        // Move anything showing it to a built-in first so the page lets go of the file.
        var patch = new JsonObject();
        foreach (var (key, a) in _store.Current.Assignments)
            if (a.WallpaperId == id) patch[key] = new JsonObject { ["wallpaperId"] = "builtin:twilight" };
            else if (a.DarkWallpaperId == id) patch[key] = new JsonObject { ["darkWallpaperId"] = null };
        if (patch.Count > 0)
        {
            _store.Patch(new JsonObject { ["assignments"] = patch });
            _wallpapers.PushConfigAll();
            await Task.Delay(900);
        }
        if (_store.Current.Screensaver.WallpaperId == id) _store.Patch(new JsonObject { ["screensaver"] = new JsonObject { ["wallpaperId"] = null } });
        _store.ForgetWallpaper(id);
        for (var attempt = 0; ; attempt++)
        {
            try { _library.Delete(id); break; }
            catch (IOException) when (attempt < 4) { await Task.Delay(500); }
            catch (UnauthorizedAccessException) when (attempt < 4) { await Task.Delay(500); }
        }
        BroadcastState();
    }

    private static string[]? _systemFonts;

    private async Task<JsonNode> GetFontsAsync()
    {
        // Enumerating the installed families can take a moment on a big font folder: do it once, off the UI thread.
        _systemFonts ??= await Task.Run(() =>
        {
            var en = System.Windows.Markup.XmlLanguage.GetLanguage("en-us");
            return System.Windows.Media.Fonts.SystemFontFamilies
                .Select(f => f.FamilyNames.TryGetValue(en, out var n) ? n : f.Source)
                .Where(n => !string.IsNullOrWhiteSpace(n) && !n.StartsWith('@'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        });
        return new JsonObject
        {
            ["bundled"] = new JsonArray(new JsonObject { ["id"] = "", ["name"] = "Tilt Warp", ["src"] = "https://app.hanami/wallpaper/fonts/TiltWarp.ttf" }),
            ["system"] = new JsonArray(_systemFonts.Select(n => (JsonNode?)n).ToArray()),
            ["imported"] = Json.ToNode(new FontLibrary(_library).List()),
        };
    }

    private JsonNode ImportFont()
    {
        var exts = string.Join(";", FontLibrary.Extensions.Select(e => "*" + e));
        var dlg = new OpenFileDialog { Title = "Import a font", Filter = $"Fonts|{exts}" };
        if (dlg.ShowDialog(_settingsWindow) != true) return new JsonObject { ["cancelled"] = true };
        var info = new FontLibrary(_library).Import(dlg.FileName);
        return new JsonObject { ["imported"] = Json.ToNode(info) };
    }

    private void DeleteFont(string id)
    {
        var used = $"{FontLibrary.LibraryPrefix}{id}";
        foreach (var (wallpaperId, look) in _store.Current.Looks.ToList())
            if (look.Screensaver.Clock.Font == used)
                _store.SetLook(wallpaperId, new JsonObject { ["screensaver"] = new JsonObject { ["clock"] = new JsonObject { ["font"] = null } } });
        new FontLibrary(_library).Delete(id);
        BroadcastState();
    }

    private async Task<JsonNode> ExportPackAsync(JsonNode? p)
    {
        var ids = (p?["ids"] as JsonArray)?.Select(x => (string)x!).ToList() ?? new List<string>();
        var includeSettings = (bool?)p?["includeSettings"] ?? false;
        var dlg = new SaveFileDialog
        {
            Title = "Export Hanami pack",
            FileName = $"Hanami-{DateTime.Now:yyyy-MM-dd}{PackService.Extension}",
            Filter = $"Hanami pack|*{PackService.Extension}",
            DefaultExt = PackService.Extension,
        };
        if (dlg.ShowDialog(_settingsWindow) != true) return new JsonObject { ["cancelled"] = true };
        var destination = PackService.NormalizeExportPath(dlg.FileName);

        var progress = ThrottledProgress("export");
        var settings = includeSettings ? _store.Current : null;
        var looks = _store.Current.Looks;
        await Task.Run(() => PackService.ExportAsync(_library, settings, ids, destination, AppPaths.Version, progress, looks));
        return new JsonObject { ["path"] = destination };
    }

    private async Task<JsonNode> ImportPackAsync()
    {
        var dlg = new OpenFileDialog { Title = "Import Hanami pack", Filter = $"Hanami pack (*{PackService.Extension})|*{PackService.Extension}|All files (*.*)|*.*" };
        if (dlg.ShowDialog(_settingsWindow) != true) return new JsonObject { ["cancelled"] = true };

        var progress = ThrottledProgress("importPack");
        var (result, settings) = await Task.Run(() => PackService.ImportAsync(_library, dlg.FileName, progress));
        if (settings is not null)
        {
            // Keep this PC's own run state; take everything else from the pack.
            settings.Paused = _store.Current.Paused;
            settings.Updates = _store.Current.Updates;   // update choices belong to this install
            settings.Tips = _store.Current.Tips;         // so does what the user dismissed
            foreach (var a in settings.Assignments.Values)
            {
                if (a.WallpaperId is { } wid && !_library.Exists(wid)) a.WallpaperId = "builtin:twilight";
                if (a.DarkWallpaperId is { } did && !_library.Exists(did)) a.DarkWallpaperId = null;
            }
            if (settings.Screensaver.DarkWallpaperId is { } sdid && !_library.Exists(sdid)) settings.Screensaver.DarkWallpaperId = null;
            var fonts = new FontLibrary(_library);
            foreach (var look in settings.Looks.Values)
                if (look.Screensaver.Clock.Font is { } font && font.StartsWith(FontLibrary.LibraryPrefix, StringComparison.Ordinal)
                    && !fonts.Exists(font[FontLibrary.LibraryPrefix.Length..]))
                    look.Screensaver.Clock.Font = null;
            _store.Replace(settings);
            _store.PruneLooks(_library.Exists);
            _store.PrunePets(_petLibrary.Exists);
            SyncStartupRegistration();
        }
        // A wallpaper's own look comes with it, unless this PC already has one for it.
        foreach (var (id, look) in result.Looks)
            if (!_store.Current.Looks.ContainsKey(id) && _library.Exists(id))
                _store.SetLook(id, (JsonObject)Json.ToNode(look)!);
        await AfterSettingsChangedAsync();
        return new JsonObject { ["imported"] = result.Wallpapers, ["skipped"] = result.Skipped, ["settings"] = result.Settings, ["pets"] = result.Pets };
    }

    private IProgress<(long done, long total, string label)> ThrottledProgress(string task)
    {
        var last = DateTime.MinValue;
        return new Progress<(long done, long total, string label)>(x =>
        {
            if (DateTime.UtcNow - last < TimeSpan.FromMilliseconds(100) && x.done < x.total) return;
            last = DateTime.UtcNow;
            Progress(task, x.done, x.total, x.label);
        });
    }

    private static string Required(JsonNode? p, string name) =>
        (string?)p?[name] ?? throw new ArgumentException($"Missing parameter: {name}");
}
