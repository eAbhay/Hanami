using System.Net.Http;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Hanami.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Hanami.App;

/// <summary>
/// What a browse window needs to know about a website: where to start, which hosts it may navigate to, which of its
/// pages is an item the user can take, and how to take it. Petdex is the first; a wallpaper site can plug in the same way.
/// </summary>
public sealed class BrowseSource
{
    public required string Title { get; init; }
    public required string StartUrl { get; init; }
    /// <summary>The label of the primary button (for example "Get pet").</summary>
    public required string ActionLabel { get; init; }
    /// <summary>Whether an https address may be navigated to inside the window; anything else opens in the default browser.</summary>
    public required Func<Uri, bool> AllowUrl { get; init; }
    /// <summary>The item a page address stands for (a pet's slug), or null when the page isn't an item.</summary>
    public required Func<string, string?> ItemFromUrl { get; init; }
    /// <summary>The item a file download of the site belongs to, or null when it isn't one of its items.</summary>
    public Func<string, Task<string?>>? ItemFromDownload { get; init; }
    /// <summary>Whether the library already has this item (the button then says "Added").</summary>
    public Func<string, bool>? IsAdded { get; init; }
    /// <summary>
    /// For a site that offers an item through an API: downloads and adds it. Reports short progress text; returns the message
    /// to show when done; throws a readable error. A source has this <i>or</i> <see cref="DownloadScript"/>.
    /// </summary>
    public Func<string, IProgress<string>, Task<string>>? GetAsync { get; init; }

    /// <summary>
    /// For a site whose own Download button is the only way to a file (it may ask for a human check first): a script that
    /// presses that button. The file the page then downloads is saved to a temporary file instead of the user's folder, and
    /// handed to <see cref="ImportDownloadAsync"/>. The same happens when the user presses the site's own button.
    /// </summary>
    public string? DownloadScript { get; init; }
    /// <summary>Whether a download the page starts may be saved (by its address).</summary>
    public Func<Uri, bool>? AllowDownload { get; init; }
    /// <summary>The item a download address belongs to, when it says so (so a Download button on a listing works too, not only the one on an item page); otherwise the item page the user is on.</summary>
    public Func<Uri, string?>? ItemFromDownloadUrl { get; init; }
    /// <summary>A script that runs in every page of the site before it loads (for example to hide what the window doesn't take).</summary>
    public string? PageScript { get; init; }
    public long MaxDownloadBytes { get; init; } = 40L * 1024 * 1024;
    /// <summary>Adds the downloaded file (item, temporary file, the page, progress); returns the message to show. The file is deleted afterwards.</summary>
    public Func<string, string, IBrowsePage, IProgress<string>, Task<string>>? ImportDownloadAsync { get; init; }

    /// <summary>
    /// For a page of Hanami's own (Hanami Shimeji): a made-up host whose every request <see cref="ServeAsync"/> answers, so
    /// nothing on it touches the network or a folder of Hanami's. The page still gets no bridge.
    /// </summary>
    public string? ServedHost { get; init; }
    public Func<Uri, Task<BrowseResponse>>? ServeAsync { get; init; }
    /// <summary>A link of the page that means "get this item" (the page's own button): the navigation is cancelled and runs <see cref="GetAsync"/>.</summary>
    public Func<Uri, string?>? ItemFromGetUrl { get; init; }
    /// <summary>A script run in the page after a Get ends (whether it worked, the message shown), so the page can update itself.</summary>
    public Func<bool, string, string>? AfterGetScript { get; init; }
}

/// <summary>An answer for <see cref="BrowseSource.ServeAsync"/>.</summary>
public sealed record BrowseResponse(int Status, string ContentType, byte[] Body)
{
    public static BrowseResponse NotFound() => new(404, "text/plain; charset=utf-8", "Not found"u8.ToArray());
}

/// <summary>What a source may ask of the page it is browsing.</summary>
public interface IBrowsePage
{
    /// <summary>Runs a script in the page and returns its result as text (empty when it fails).</summary>
    Task<string> ScriptAsync(string script);
}

/// <summary>
/// One site in the browse window (a tab): a toolbar with Back, Forward, Reload, the page title and a primary
/// button, above a WebView2. <b>It shows a third-party site, so it is locked down:</b> it never gets the settings bridge, the
/// app's virtual hosts or the library; it has its own browser profile, apart from Hanami's; it may navigate only to the
/// source's hosts; links elsewhere and new windows open in the default browser; the site's own downloads are cancelled
/// (a download that belongs to an item is handed to the same "get" as the button); and every permission is denied.
/// </summary>
public sealed class BrowseView : DockPanel, IBrowsePage
{
    private static CoreWebView2Environment? _env;

    private readonly BrowseSource _source;
    private readonly bool _dev;
    private readonly WebView2 _web = new();
    private readonly Button _back = Tool("◀", "Back"), _forward = Tool("▶", "Forward"), _reload = Tool("⟳", "Reload");
    private readonly TextBlock _title = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.White, Margin = new Thickness(10, 0, 10, 0) };
    private readonly Button _get = new() { Padding = new Thickness(16, 5, 16, 5), MinWidth = 96, FontWeight = FontWeights.SemiBold, IsEnabled = false };
    private readonly TextBlock _status = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xcf, 0xc8, 0xe0)), Margin = new Thickness(10, 5, 10, 5), TextTrimming = TextTrimming.CharacterEllipsis };
    private bool _busy;
    /// <summary>Set while the Get button waits for the page to start its download (see <see cref="BrowseSource.DownloadScript"/>).</summary>
    private TaskCompletionSource<bool>? _downloadWanted;

    public BrowseView(BrowseSource source, bool dev)
    {
        _source = source;
        _dev = dev;
        _web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x1c, 0x1a, 0x22);

        _get.Content = source.ActionLabel;
        _back.Click += (_, _) => { if (_web.CanGoBack) _web.GoBack(); };
        _forward.Click += (_, _) => { if (_web.CanGoForward) _web.GoForward(); };
        _reload.Click += (_, _) => _web.Reload();
        _get.Click += async (_, _) => await GetCurrentAsync();

        var bar = new DockPanel { Margin = new Thickness(8, 6, 8, 6), LastChildFill = true };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(_back); left.Children.Add(_forward); left.Children.Add(_reload);
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(_get, Dock.Right);
        bar.Children.Add(left);
        bar.Children.Add(_get);
        bar.Children.Add(_title);

        var top = new Border { Child = bar, Background = new SolidColorBrush(Color.FromRgb(0x25, 0x22, 0x2d)) };
        var bottom = new Border { Child = _status, Background = new SolidColorBrush(Color.FromRgb(0x25, 0x22, 0x2d)) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        Children.Add(top);
        Children.Add(bottom);
        Children.Add(_web);
    }

    /// <summary>Releases the browser. The window calls this when it closes.</summary>
    public void Close() => _web.Dispose();

    private static Button Tool(string glyph, string tip) => new() { Content = glyph, ToolTip = tip, Width = 34, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(0, 4, 0, 4), IsEnabled = false };

    /// <summary>The browse profile's environment. Dev only: with HANAMI_DEBUG_PORT set, its DevTools listen on that port + 1 (docs/TESTING.md).</summary>
    private static async Task<CoreWebView2Environment> EnvAsync(bool dev)
    {
        if (_env is not null) return _env;
        var options = dev && int.TryParse(Environment.GetEnvironmentVariable("HANAMI_DEBUG_PORT"), out var port)
            ? new CoreWebView2EnvironmentOptions($"--remote-debugging-port={port + 1}") : null;
        return _env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hanami", "WebView2-Browse"), options);
    }

    private bool _started;

    /// <summary>Starts the browser and loads the site; the first time this tab is shown (a tab that is never opened never touches the network).</summary>
    public async Task StartAsync()
    {
        if (_started) return;
        _started = true;
        try
        {
            await _web.EnsureCoreWebView2Async(await EnvAsync(_dev));
        }
        catch (Exception ex)
        {
            Log.Warn($"Browse window could not start: {ex.Message}");
            _status.Text = "The browser couldn't start. Is the WebView2 runtime installed?";
            return;
        }

        var core = _web.CoreWebView2;
        if (_source.PageScript is { } pageScript) await core.AddScriptToExecuteOnDocumentCreatedAsync(pageScript);
        // No ConfigureCore, no WebMessageReceived, no virtual hosts: this page gets nothing of Hanami's.
        var s = core.Settings;
        s.IsWebMessageEnabled = false;
        s.AreHostObjectsAllowed = false;
        s.AreDevToolsEnabled = _dev;
        s.AreBrowserAcceleratorKeysEnabled = _dev;
        s.IsGeneralAutofillEnabled = false;
        s.IsPasswordAutosaveEnabled = false;

        if (_source is { ServedHost: { } servedHost, ServeAsync: { } serve })
        {
            core.AddWebResourceRequestedFilter($"https://{servedHost}/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += async (_, e) =>
            {
                if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var u) || !u.Host.Equals(servedHost, StringComparison.OrdinalIgnoreCase)) return;
                using var deferral = e.GetDeferral();
                BrowseResponse r;
                try { r = e.Request.Method == "GET" ? await serve(u) : BrowseResponse.NotFound(); }
                catch (Exception ex)
                {
                    Log.Warn($"{_source.Title}: serving {u.AbsolutePath} failed: {ex.Message}");
                    r = new BrowseResponse(500, "text/plain; charset=utf-8", "Error"u8.ToArray());
                }
                var headers = $"Content-Type: {r.ContentType}\r\nX-Content-Type-Options: nosniff\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n" +
                    "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
                e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(r.Body), r.Status, r.Status == 200 ? "OK" : "Error", headers);
            };
        }

        core.NavigationStarting += (_, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var nav) && _source.ItemFromGetUrl?.Invoke(nav) is { } wanted)
            {
                e.Cancel = true;
                if (_source.GetAsync is not null) _ = GetAsync(wanted);
                return;
            }
            if (IsAllowed(e.Uri, frame: false)) return;
            Log.Info($"{_source.Title}: not opened here, sent to the default browser: {HostOf(e.Uri)}");
            e.Cancel = true;
            OpenInDefaultBrowser(e.Uri);
        };
        core.FrameNavigationStarting += (_, e) => { if (!IsAllowed(e.Uri, frame: true)) e.Cancel = true; };
        core.NewWindowRequested += (_, e) => { e.Handled = true; OpenInDefaultBrowser(e.Uri); };
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, e) =>
        {
            Log.Info($"{_source.Title}: the page started a download from {HostOf(e.DownloadOperation.Uri)}");
            if (_source.ImportDownloadAsync is not null && CaptureDownload(e)) return;
            e.Cancel = true;
            e.Handled = true;
            _ = HandleSiteDownloadAsync(e.DownloadOperation.Uri);
        };
        core.DocumentTitleChanged += (_, _) => RefreshUi();
        core.HistoryChanged += (_, _) => RefreshUi();
        core.SourceChanged += (_, _) => RefreshUi();
        core.NavigationCompleted += (_, e) =>
        {
            if (!e.IsSuccess) Log.Info($"{_source.Title}: navigation ended with {e.WebErrorStatus} ({HostOf(core.Source)})");
            // A navigation that turns into a download ends "aborted"; that is not a lost connection.
            if (e.IsSuccess && CurrentItem() is null) _lastItem = null;
            if (!e.IsSuccess && e.WebErrorStatus is CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.HostNameNotResolved or CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.Timeout)
                _status.Text = $"Can't reach {_source.Title}. Check your connection, then press Reload.";
            RefreshUi();
        };
        core.ProcessFailed += (_, e) => Log.Warn($"Browse window web process failed: {e.ProcessFailedKind}");
        core.Navigate(_source.StartUrl);
    }

    /// <summary>Whether the window may go there: https on an allowed host. Frames may also use about:, blob: and data: (challenge widgets).</summary>
    private bool IsAllowed(string uri, bool frame)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u)) return false;
        if (u.Scheme == Uri.UriSchemeHttps) return _source.AllowUrl(u);
        return frame ? u.Scheme is "about" or "blob" or "data" : uri.Equals("about:blank", StringComparison.OrdinalIgnoreCase);
    }

    private static void OpenInDefaultBrowser(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return;
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn($"Could not open {u.Host} in the default browser: {ex.Message}"); }
    }

    private static string HostOf(string uri) => Uri.TryCreate(uri, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Host}{u.AbsolutePath}" : "(unreadable address)";

    private string? CurrentItem() => _web.CoreWebView2 is { } core ? _source.ItemFromUrl(core.Source) : null;

    private void RefreshUi()
    {
        var core = _web.CoreWebView2;
        if (core is null) return;
        _back.IsEnabled = core.CanGoBack;
        _forward.IsEnabled = core.CanGoForward;
        _reload.IsEnabled = true;
        _title.Text = string.IsNullOrWhiteSpace(core.DocumentTitle) ? _source.Title : core.DocumentTitle;
        var item = CurrentItem();
        if (item is not null) _lastItem = item;
        var added = item is not null && _source.IsAdded?.Invoke(item) == true;
        _get.Content = _busy ? "Getting…" : added ? "Added" : _source.ActionLabel;
        _get.IsEnabled = item is not null && !_busy && !added;
        if (_busy && _capturing) _get.Content = "Getting…";
    }

    private async Task GetCurrentAsync()
    {
        if (CurrentItem() is not { } item) return;
        if (_source.GetAsync is not null) await GetAsync(item);
        else if (_source.DownloadScript is not null) await RequestPageDownloadAsync();
    }

    public async Task<string> ScriptAsync(string script)
    {
        if (_web.CoreWebView2 is null) return "";
        try
        {
            var json = await _web.CoreWebView2.ExecuteScriptAsync(script);
            return System.Text.Json.JsonSerializer.Deserialize<string>(json) ?? "";
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or COMException) { return ""; }
    }

    /// <summary>The Get button of a site that only has its own Download button: presses it, then waits for the page to start the download.</summary>
    private async Task RequestPageDownloadAsync()
    {
        if (_busy || _source.DownloadScript is null) return;
        _busy = true;
        RefreshUi();
        _status.Text = "Asking the site for the file… If it asks you to verify you're human, do that in the window.";
        var wanted = _downloadWanted = new TaskCompletionSource<bool>();
        try
        {
            if (await ScriptAsync(_source.DownloadScript) == "no-button")
            {
                _status.Text = "This page has no Download button.";
                return;
            }
            // CaptureDownload completes the wait when the page starts a download; the rest of the work follows from there.
            var started = await Task.WhenAny(wanted.Task, Task.Delay(TimeSpan.FromSeconds(120)));
            if (started != wanted.Task) _status.Text = "The site didn't start a download. Try its own Download button.";
        }
        finally
        {
            _downloadWanted = null;
            if (_status.Text.StartsWith("Asking", StringComparison.Ordinal)) _status.Text = "";
            _busy = _capturing;
            RefreshUi();
        }
    }

    private bool _capturing;
    /// <summary>
    /// The last item page shown. When the page's Download button starts a download the window's address already points at the
    /// download (or the navigation is being turned into one), so the item is the page the user was on.
    /// </summary>
    private string? _lastItem;

    /// <summary>
    /// A download the page starts on an item page (by the Get button or the site's own button): saved to a temporary file, with
    /// no download UI, and added through <see cref="BrowseSource.ImportDownloadAsync"/>. Returns false to leave it to the
    /// default handling (cancelled).
    /// </summary>
    private bool CaptureDownload(CoreWebView2DownloadStartingEventArgs e)
    {
        var op = e.DownloadOperation;
        if (_capturing || !Uri.TryCreate(op.Uri, UriKind.Absolute, out var uri) || _source.AllowDownload?.Invoke(uri) != true) return false;
        // The download's own address says which item it is, else the item page the user is on.
        if ((_source.ItemFromDownloadUrl?.Invoke(uri) ?? CurrentItem() ?? _lastItem) is not { } item)
        {
            Log.Info($"{_source.Title}: a download that belongs to no item was not taken");
            _status.Text = "That download isn't one of this site's pets, so it was not taken.";
            return false;
        }
        var file = Path.Combine(Path.GetTempPath(), $"hanami-download-{Guid.NewGuid():N}.zip");
        e.ResultFilePath = file;
        e.Handled = true;   // no download bubble: the file goes to the temporary path above
        _capturing = true;
        _busy = true;
        _downloadWanted?.TrySetResult(true);
        RefreshUi();
        _status.Text = "Downloading…";

        void Cleanup() { try { File.Delete(file); } catch { } _capturing = false; _busy = false; RefreshUi(); }
        op.BytesReceivedChanged += (_, _) =>
        {
            long total = op.TotalBytesToReceive is { } t ? (long)t : 0, received = (long)op.BytesReceived;
            if (received > _source.MaxDownloadBytes || total > _source.MaxDownloadBytes)
            {
                op.Cancel();
                return;
            }
            _status.Text = total > 0 ? $"Downloading… {(int)(received * 100 / total)}%" : $"Downloading… {received / 1024} KB";
        };
        op.StateChanged += async (_, _) =>
        {
            if (op.State == CoreWebView2DownloadState.InProgress) return;
            if (op.State != CoreWebView2DownloadState.Completed)
            {
                _status.Text = (long)op.BytesReceived > _source.MaxDownloadBytes ? $"The download is larger than {_source.MaxDownloadBytes / 1024 / 1024} MB, so it was stopped." : "The download didn't finish. Check your connection and try again.";
                Cleanup();
                return;
            }
            try
            {
                _status.Text = await _source.ImportDownloadAsync!(item, file, this, new Progress<string>(t => _status.Text = t));
            }
            catch (Exception ex)
            {
                Log.Warn($"{_source.Title}: {ex.Message}");
                _status.Text = ex.Message;
            }
            finally { Cleanup(); }
        };
        return true;
    }

    /// <summary>A download the site started itself: cancelled, and, when it is one of the source's items, taken like the button would.</summary>
    private async Task HandleSiteDownloadAsync(string uri)
    {
        if (_source.ItemFromDownload is null || _busy) return;
        try
        {
            if (await _source.ItemFromDownload(uri) is { } item) await GetAsync(item);
        }
        catch (Exception ex) { _status.Text = ex.Message; }
    }

    private async Task GetAsync(string item)
    {
        if (_busy) return;
        _busy = true;
        RefreshUi();
        _status.Text = "Getting…";
        var ok = false;
        try
        {
            _status.Text = await _source.GetAsync!(item, new Progress<string>(t => _status.Text = t));
            ok = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"{_source.Title}: {ex.Message}");
            _status.Text = ex is HttpRequestException or TaskCanceledException ? $"Couldn't reach {_source.Title}: check your connection and try again." : ex.Message;
        }
        finally
        {
            _busy = false;
            RefreshUi();
        }
        if (_source.AfterGetScript is { } after) await ScriptAsync(after(ok, _status.Text));
    }
}

/// <summary>
/// The browse window: a tab for each site (Petdex, shimeji.org, Hanami Shimeji), each a locked-down <see cref="BrowseView"/> started the first time
/// its tab is shown. One window at a time; the host brings it to the front and selects a tab when asked again.
/// </summary>
public sealed class BrowseWindow : Window
{
    private readonly List<(BrowseSource Source, BrowseView View, Button Tab)> _tabs = new();
    private static readonly Brush Bar = new SolidColorBrush(Color.FromRgb(0x25, 0x22, 0x2d));
    private static readonly Brush Selected = new SolidColorBrush(Color.FromRgb(0x7b, 0x5c, 0xd6));
    private static readonly Brush Idle = new SolidColorBrush(Color.FromRgb(0x38, 0x34, 0x45));

    public BrowseWindow(IReadOnlyList<BrowseSource> sources, bool dev, int selected = 0)
    {
        Title = "Browse pets — Hanami";
        Width = 1100;
        Height = 790;
        MinWidth = 640;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x1c, 0x1a, 0x22));
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/hanami.ico"));

        var tabBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 8, 0) };
        var content = new Grid();
        foreach (var source in sources)
        {
            var view = new BrowseView(source, dev) { Visibility = Visibility.Collapsed };
            var tab = new Button
            {
                Content = source.Title, Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(0, 0, 6, 0), FontWeight = FontWeights.SemiBold,
                BorderThickness = new Thickness(0), Foreground = Brushes.White, Background = Idle, Template = FlatTabTemplate(),
            };
            var index = _tabs.Count;
            tab.Click += (_, _) => Select(index);
            _tabs.Add((source, view, tab));
            tabBar.Children.Add(tab);
            content.Children.Add(view);
        }

        var root = new DockPanel();
        var top = new Border { Child = tabBar, Background = Bar, BorderThickness = new Thickness(0, 0, 0, 0) };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(content);
        Content = root;

        Loaded += (_, _) => Select(selected);
        Closed += (_, _) => { foreach (var t in _tabs) t.View.Close(); };
    }

    /// <summary>A plain rounded tab: the default button chrome would paint its own colours over the selected state.</summary>
    private static ControlTemplate FlatTabTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    /// <summary>Shows a tab by its position, starting its browser the first time.</summary>
    public void Select(int index)
    {
        if (index < 0 || index >= _tabs.Count) index = 0;
        for (var i = 0; i < _tabs.Count; i++)
        {
            var (_, view, tab) = _tabs[i];
            view.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
            tab.Background = i == index ? Selected : Idle;
        }
        _ = _tabs[index].View.StartAsync();
    }
}
