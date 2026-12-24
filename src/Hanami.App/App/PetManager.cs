using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Hanami.Core;
using Hanami.Core.Pets;
using Hanami.Native;
using Hanami.Platform;

namespace Hanami.App;

/// <summary>A pack's frames, decoded once and shared by every pet that uses the pack.</summary>
internal sealed class PetFrames
{
    public required Dictionary<int, BitmapSource> Images { get; init; }
    public required HashSet<int> Set { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required PetCapabilities Caps { get; init; }
    public required PetAnimations Anims { get; init; }
    public bool IsPetdex { get; init; }
    /// <summary>Visible height of the stand frame in image pixels (0 = unknown); see <see cref="PetSize"/>.</summary>
    public int StandHeight { get; init; }
    /// <summary>Where the cursor holds the pet when it is carried, in image pixels from the frame's top (-1 = unknown); see <see cref="PetSize.HoldY"/>.</summary>
    public int HoldY { get; init; } = -1;
    /// <summary>The size the pack declares for itself (its mapping's <c>scale</c>), bounded; 1 when it declares none.</summary>
    public double PackScale { get; init; } = 1;

    /// <summary>
    /// How far below the cursor the pet's feet hang while it is carried, in screen px at scale <paramref name="ps"/>: from
    /// the hold point down to the standing anchor (the feet), so the cursor holds the top of the pet, not its feet.
    /// </summary>
    public double HoldOffset(double ps)
    {
        var st = Anims.Stand[0];
        var feet = Anims.ImagePixels ? st.AnchorY : st.AnchorY * Height / 128.0;
        var hold = HoldY >= 0 ? HoldY : Height * 8 / 128.0;   // unmeasured: where Shimeji-ee holds a pet, 8 px into a 128 px frame
        return Math.Max(0, feet - hold) * ps;
    }

    /// <summary>
    /// The pet's height on screen at scale <paramref name="ps"/>, for how far it hops and which walls it bumps into: most of
    /// the frame, as always, except for a pack that declares its own scale. Such a pack (Omen Cat) draws a small character in
    /// a big canvas, so its measured stand height is used instead.
    /// </summary>
    public double BodyHeight(double ps) => (PackScale != 1 && StandHeight > 0 ? StandHeight : Height * 0.85) * ps;

    private static int TopOf(BitmapSource image)
    {
        try
        {
            var converted = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var (w, h) = (converted.PixelWidth, converted.PixelHeight);
            var pixels = new byte[w * h * 4];
            converted.CopyPixels(pixels, w * 4, 0);
            return PetSize.VisibleTop(pixels, w, h);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException) { return -1; }
    }

    public static PetFrames? Load(PetLibrary library, string packId)
    {
        var manifest = library.Read(packId);
        if (manifest is null) return null;
        manifest = library.EnsureStandHeight(manifest);
        var images = new Dictionary<int, BitmapSource>();
        foreach (var n in manifest.Frames)
        {
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                img.UriSource = new Uri(library.FramePath(packId, n));
                img.EndInit();
                img.Freeze();
                images[n] = img;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException) { }
        }
        if (!images.ContainsKey(1)) return null;
        var anims = manifest.Animations();
        var holdY = PetSize.HoldY(anims.Swing.Distinct().Select(n => images.TryGetValue(n, out var img) ? TopOf(img) : -1), manifest.FrameHeight);
        return new PetFrames { Images = images, Set = images.Keys.ToHashSet(), Width = manifest.FrameWidth, Height = manifest.FrameHeight, Caps = manifest.CapabilitiesFor(images.Keys.ToList()), Anims = anims, IsPetdex = manifest.IsExplicit, StandHeight = manifest.StandHeight, HoldY = holdY, PackScale = PetSize.PackScale(manifest.Mapping?.Scale) };
    }
}

/// <summary>
/// Owns the pets: one <see cref="PetWindow"/> and <see cref="PetBrain"/> per settings item, one timer for all
/// of them (stopped while none is visible), the world they live in (monitors' work areas and, when enabled,
/// application windows) and the rules that hide or freeze them: a fullscreen app on their monitor, the screensaver,
/// a locked session, and each monitor's power mode. Runs on the UI thread.
/// </summary>
public sealed class PetManager : IDisposable
{
    private const double TickMs = 1000.0 / ShimejiFrames.TickRate;
    private static readonly TimeSpan ScanEvery = TimeSpan.FromMilliseconds(500);

    private sealed class Pet
    {
        public required PetItem Item { get; init; }
        /// <summary>The pack <see cref="Frames"/> came from: the item itself is changed in place when its pack is replaced.</summary>
        public required string PackId { get; init; }
        public required PetFrames Frames { get; init; }
        public required PetWindow Window { get; init; }
        public PetBrain Brain { get; set; } = null!;
        public double Ps;
        public string Activity = "normal";
        public bool Pressed, Dragging, Hidden;
        /// <summary>"Stay here" and "Follow me" from the pet's menu: session only, re-applied whenever the brain is rebuilt.</summary>
        public bool Stay, Follow;
        public long HoverSince = -1;           // when the cursor came onto the pet, -1 = not over it
        public bool Stroking;
        public Win32.POINT PressAt;
        public readonly List<(long ms, int x, int y)> Samples = new();
    }

    private readonly PetLibrary _library;
    private readonly Func<AppSettings> _settings;
    private readonly Func<Mode> _mode;
    private readonly Action _openPetSettings;
    /// <summary>The pet menu's "Hide pets": the host turns the Show pets setting off (the one switch, also on the Pets tab and in the tray).</summary>
    private readonly Action _hidePets;
    private readonly Dictionary<string, Pet> _pets = new();
    private readonly Dictionary<string, PetFrames?> _frames = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly uint _pid = (uint)Environment.ProcessId;
    private readonly Random _rng = new();
    private readonly PetSocial _social = new();
    private double _owed;                      // ms of simulation still to run
    private long _lastMs, _lastScanMs, _lastCoverageMs, _lastAreasMs, _tickCount;
    private List<MonitorInfo> _monitors = new();
    private World _world = World.Build([new PxRect(0, 0, 1920, 1040)]);
    private WindowChangeWatch? _watch;
    private HashSet<IntPtr> _fullscreen = new();
    private bool _windowTerrain;
    private bool _screensaverShowing, _locked;

    public PetManager(PetLibrary library, Func<AppSettings> settings, Func<Mode> mode, Action openPetSettings, Action hidePets)
    {
        _library = library;
        _settings = settings;
        _mode = mode;
        _openPetSettings = openPetSettings;
        _hidePets = hidePets;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(30) };
        _timer.Tick += (_, _) => Tick();
        RefreshMonitors();
    }

    public bool ScreensaverShowing { set { _screensaverShowing = value; Apply(); } }
    public bool SessionLocked { set { _locked = value; Apply(); } }
    public bool HasPets => _pets.Count > 0;
    public event Action? Changed;

    private bool ShouldShow => _settings().Pets.Enabled && !_screensaverShowing && !_locked && _pets.Count > 0;

    // ---- keeping up with the settings ------------------------------------------------------------

    /// <summary>Reconciles the pets with the settings (added, removed, resized, shown or hidden) without touching the others.</summary>
    public void Sync()
    {
        var s = _settings().Pets;
        if (!_timer.IsEnabled) RebuildWorld();   // new pets spawn into an up-to-date world
        var wanted = s.Items.ToDictionary(i => i.Id);
        foreach (var id in _pets.Keys.Where(id => !wanted.ContainsKey(id)).ToList()) Remove(id);
        foreach (var item in s.Items)
        {
            if (_pets.TryGetValue(item.Id, out var existing))
            {
                if (existing.PackId != item.PackId) { Remove(item.Id); Add(item); }
                continue;
            }
            Add(item);
        }
        // A pack that was deleted or re-imported must be decoded again.
        foreach (var packId in _frames.Keys.Where(id => !_library.Exists(id)).ToList()) _frames.Remove(packId);
        Apply();
        Changed?.Invoke();
    }

    public void OnDisplayChanged()
    {
        RefreshMonitors();
        RebuildWorld();
    }

    private void RefreshMonitors() => _monitors = Monitors.Enumerate();

    private void Add(PetItem item)
    {
        if (!_frames.TryGetValue(item.PackId, out var frames)) _frames[item.PackId] = frames = PetFrames.Load(_library, item.PackId);
        if (frames is null) { Log.Warn($"Pet pack {item.PackId} could not be loaded"); return; }

        var pet = new Pet { Item = item, PackId = item.PackId, Frames = frames, Window = new PetWindow() };
        pet.Window.Pressed += p => OnPressed(pet, p);
        pet.Window.Moved += p => OnMoved(pet, p);
        pet.Window.Released += p => OnReleased(pet, p);
        pet.Window.RightClicked += () => ShowMenu(pet);
        pet.Window.HoverStarted += () => pet.HoverSince = _clock.ElapsedMilliseconds;
        pet.Window.HoverEnded += () => { pet.HoverSince = -1; EndStroke(pet); };
        _pets[item.Id] = pet;
        Reset(pet);
    }

    private void Remove(string id)
    {
        if (!_pets.Remove(id, out var pet)) return;
        _social.Forget(id);
        pet.Window.Close();
    }

    /// <summary>Starts a pet over: a new brain for the current size and monitor, falling from above the primary monitor.</summary>
    private void Reset(Pet pet, double? x = null, double? y = null)
    {
        var settings = _settings().Pets;
        pet.Ps = PetSize.ScaleFor(pet.Frames.StandHeight, settings.Scale, ScaleAt(x ?? 0, y ?? 0), pet.Frames.PackScale);
        pet.Activity = settings.Activity;
        pet.Brain = new PetBrain(new PetProfile(pet.Frames.Caps, pet.Frames.Set, pet.Ps, settings.Activity, pet.Frames.Anims,
            BodyHeight: pet.Frames.BodyHeight(pet.Ps), Petdex: pet.Frames.IsPetdex, HoldOffset: pet.Frames.HoldOffset(pet.Ps),
            AnchorScale: pet.Frames.Anims.ImagePixels ? 1 : pet.Frames.Height / 128.0), new Random(_rng.Next()));
        pet.Brain.Stay = pet.Stay;
        if (pet.Follow) pet.Brain.SetFollowCursor(true);
        pet.Stroking = false;
        var (sx, sy) = x is null ? _world.SpawnPoint(_rng) : (x.Value, y!.Value);
        pet.Brain.Spawn(sx, sy);
        pet.Hidden = false;
    }

    /// <summary>The pet's display scale (monitor DPI) at a point; the primary monitor's when it is over none.</summary>
    private double ScaleAt(double x, double y)
    {
        var m = MonitorAt(x, y);
        return m?.Scale ?? 1.0;
    }

    private MonitorInfo? MonitorAt(double x, double y) =>
        _monitors.FirstOrDefault(m => x >= m.Bounds.Left && x < m.Bounds.Right && y > m.Bounds.Top - 1 && y <= m.Bounds.Bottom)
        ?? _monitors.FirstOrDefault();

    // ---- visibility and the timer ----------------------------------------------------------------

    private void Apply()
    {
        var show = ShouldShow;
        if (show != _timer.IsEnabled)
            Log.Info(show ? $"Pets: showing {_pets.Count}" : $"Pets: hidden (enabled {_settings().Pets.Enabled}, screensaver {_screensaverShowing}, locked {_locked}, pets {_pets.Count})");
        if (show && !_timer.IsEnabled)
        {
            _lastMs = _clock.ElapsedMilliseconds;
            _owed = 0;
            UpdateWatch();
            RebuildWorld();
            _timer.Start();
        }
        else if (!show && _timer.IsEnabled)
        {
            _timer.Stop();
            StopWatch();
            foreach (var p in _pets.Values) p.Window.Conceal();
        }
        else if (show) { UpdateWatch(); RebuildWorld(); }
    }

    private void UpdateWatch()
    {
        _windowTerrain = _settings().Pets.ClimbWindows;
        if (_windowTerrain) _watch ??= new WindowChangeWatch();
        else StopWatch();
    }

    private void StopWatch()
    {
        _watch?.Dispose();
        _watch = null;
    }

    private void RebuildWorld()
    {
        var areas = WindowScan.WorkAreas(_monitors);
        var windows = _windowTerrain ? WindowScan.Read(_monitors, _pid) : null;
        _world = World.Build(areas, windows);
        _lastScanMs = _clock.ElapsedMilliseconds;
        if (_watch is not null) _watch.Changed = false;
    }

    private void Tick()
    {
        var now = _clock.ElapsedMilliseconds;
        _owed = Math.Min(_owed + (now - _lastMs), TickMs * 4);   // never try to catch up more than a few ticks
        _lastMs = now;

        // Rescan: when a hook says something moved (at most once per tick), and every 500 ms as a safety net.
        if (_windowTerrain && ((_watch?.Changed ?? false) || now - _lastScanMs >= ScanEvery.TotalMilliseconds)) RebuildWorld();
        if (now - _lastCoverageMs >= 1000) { _lastCoverageMs = now; ReadCoverage(); }
        // The taskbar moving or resizing, Explorer restarting, a monitor coming or going: the work areas change
        // without a message we listen for, so look every couple of seconds and rebuild the world when they did.
        if (now - _lastAreasMs >= 2000)
        {
            _lastAreasMs = now;
            var fresh = Monitors.Enumerate();
            if (!WindowScan.WorkAreas(fresh).SequenceEqual(WindowScan.WorkAreas(_monitors))) { _monitors = fresh; RebuildWorld(); }
        }

        var steps = 0;
        while (_owed >= TickMs)
        {
            _owed -= TickMs;
            steps++;
            StepSocial();
            foreach (var pet in _pets.Values) StepPet(pet);
        }
        if (steps == 0) return;
        _tickCount += steps;
        foreach (var pet in _pets.Values) Draw(pet);
    }

    private void ReadCoverage()
    {
        _fullscreen = CoverageProbe.Read(_monitors, _pid).Where(kv => kv.Value.Fullscreen).Select(kv => kv.Key).ToHashSet();
    }

    /// <summary>
    /// How hard pets may work: the power rules (manual pause, battery, Energy Saver) without the
    /// maximized/fullscreen rules, since pets live on top of windows. A fullscreen app hides them separately.
    /// </summary>
    private Mode ModeOf(Pet pet) => _mode();

    /// <summary>Lets pets that are close notice each other (every 10 ticks) and tells each follower where its leader is.</summary>
    private void StepSocial()
    {
        if (_pets.Count < 2 || !_settings().Pets.Socialize || _mode() == Mode.Paused)
        {
            foreach (var p in _pets.Values) p.Brain.PetTargetX = null;
            return;
        }
        var list = _pets.Select(kv => (kv.Key, kv.Value.Brain)).ToList();
        if (++_socialTick % PetSocial.EveryTicks == 0) _social.Update(list, _socialTick, _settings().Pets.Activity, _rng);
        foreach (var (id, brain) in list) brain.PetTargetX = _social.TargetX(id, list);
    }

    private long _socialTick;       // simulation ticks while two or more pets are out: the clock of the pair cooldowns

    private void StepPet(Pet pet)
    {
        if (pet.Brain.IsHeld) { pet.Brain.Step(_world); return; }
        if (ModeOf(pet) == Mode.Paused) return;    // sits still, no animation

        // The cursor resting on a pet for 0.6 s (button up) strokes it.
        if (!pet.Stroking && pet.HoverSince >= 0 && !pet.Pressed && !pet.Dragging && _clock.ElapsedMilliseconds - pet.HoverSince >= 600)
        {
            pet.Brain.BeginStroke();
            pet.Stroking = pet.Brain.State == PetState.Stroked;
        }
        if (pet.Stroking && pet.Brain.State != PetState.Stroked) pet.Stroking = false;   // ended by itself
        if (pet.Follow && !pet.Brain.FollowCursor) pet.Follow = false;                   // a minute passed, or the pet was clicked

        var wantScale = PetSize.ScaleFor(pet.Frames.StandHeight, _settings().Pets.Scale, ScaleAt(pet.Brain.X, pet.Brain.Y), pet.Frames.PackScale);
        if (Math.Abs(wantScale - pet.Ps) > 0.01 || _settings().Pets.Activity != pet.Activity) { Reset(pet, pet.Brain.X, pet.Brain.Y); return; }
        if (Win32.GetCursorPos(out var cursor)) pet.Brain.SetCursor(cursor.X, cursor.Y);
        pet.Brain.Step(_world);
    }

    private void Draw(Pet pet)
    {
        var b = pet.Brain;
        var mon = MonitorAt(b.X, b.Y);
        pet.Hidden = mon is not null && _fullscreen.Contains(mon.Handle);
        if (pet.Hidden) { pet.Window.Conceal(); return; }
        if (!b.IsHeld && ModeOf(pet) == Mode.Reduced && (_tickCount & 1) == 1) return;   // at most ~12 fps

        var f = pet.Frames;
        var frame = f.Images[b.Frame];
        var flip = b.Mirrored;
        // Default-table anchors are authored for 128 px frames; a pack's own anchors are already in image pixels.
        var (kx, ky) = f.Anims.ImagePixels ? (1.0, 1.0) : (f.Width / 128.0, f.Height / 128.0);
        var ax = b.Pose.AnchorX * kx;
        if (flip) ax = f.Width - ax;
        var ay = b.Pose.AnchorY * ky;
        var x = (int)Math.Round(b.X - ax * pet.Ps);
        var y = (int)Math.Round(b.Y - ay * pet.Ps);
        pet.Window.Present(frame, flip, x, y, (int)Math.Round(f.Width * pet.Ps), (int)Math.Round(f.Height * pet.Ps), b.MarkProgress, b.Mark == PetMark.Startled);
    }

    private void EndStroke(Pet pet)
    {
        if (!pet.Stroking) return;
        pet.Stroking = false;
        pet.Brain.EndStroke();
    }

    // ---- mouse -----------------------------------------------------------------------------------

    private void OnPressed(Pet pet, Win32.POINT p)
    {
        if (ModeOf(pet) == Mode.Paused) return;
        EndStroke(pet);
        pet.Pressed = true;
        pet.Dragging = false;
        pet.PressAt = p;
        pet.Samples.Clear();
        pet.Samples.Add((_clock.ElapsedMilliseconds, p.X, p.Y));
    }

    private void OnMoved(Pet pet, Win32.POINT p)
    {
        if (!pet.Pressed) return;
        var now = _clock.ElapsedMilliseconds;
        if (!pet.Dragging)
        {
            var slop = 4 * pet.Ps;
            if (Math.Abs(p.X - pet.PressAt.X) < slop && Math.Abs(p.Y - pet.PressAt.Y) < slop) return;
            pet.Dragging = true;
            pet.Brain.BeginDrag(p.X, p.Y);
        }
        pet.Brain.DragTo(p.X, p.Y);
        pet.Samples.Add((now, p.X, p.Y));
        pet.Samples.RemoveAll(s => now - s.ms > 120);
        Draw(pet);   // follow the cursor at full rate, not at 25 Hz
    }

    private void OnReleased(Pet pet, Win32.POINT p)
    {
        if (!pet.Pressed) return;
        pet.Pressed = false;
        if (!pet.Dragging) { pet.Brain.Click(); return; }
        pet.Dragging = false;
        // The cursor's velocity over the last ~80 ms, in pixels per simulation tick.
        var now = _clock.ElapsedMilliseconds;
        var recent = pet.Samples.Where(s => now - s.ms <= 80).ToList();
        double vx = 0, vy = 0;
        if (recent.Count >= 2)
        {
            var (first, last) = (recent[0], recent[^1]);
            var dt = Math.Max(1, last.ms - first.ms);
            vx = (last.x - first.x) / dt * TickMs;
            vy = (last.y - first.y) / dt * TickMs;
        }
        if (_windowTerrain) RebuildWorld();   // the last scan can be half a second old, and the pet may have been dropped on a window that just moved
        pet.Brain.EndDrag(vx, vy, _world);
    }

    /// <summary>"Call here": the pet falls again from above the centre of the primary monitor.</summary>
    public void CallHere(string itemId)
    {
        if (!_pets.TryGetValue(itemId, out var pet)) return;
        var a = _world.WorkAreas[0];
        Reset(pet, a.Left + a.Width / 2.0, a.Top - 160);
        Draw(pet);
    }

    private void ShowMenu(Pet pet)
    {
        var menu = new ContextMenu();
        var sit = new MenuItem { Header = "Sit", IsEnabled = pet.Frames.Caps.Sit };
        sit.Click += (_, _) => pet.Brain.Command(PetCommand.Sit);
        var sleep = new MenuItem { Header = "Sleep", IsEnabled = pet.Frames.Caps.Sleep };
        sleep.Click += (_, _) => pet.Brain.Command(PetCommand.Sleep);
        var stay = new MenuItem { Header = "Stay here", IsCheckable = true, IsChecked = pet.Stay };
        stay.Click += (_, _) => { pet.Stay = stay.IsChecked; if (pet.Stay) pet.Follow = false; pet.Brain.Stay = pet.Stay; };
        var follow = new MenuItem { Header = "Follow me", IsCheckable = true, IsChecked = pet.Follow };
        follow.Click += (_, _) =>
        {
            pet.Follow = follow.IsChecked;
            if (pet.Follow) { pet.Stay = false; pet.Brain.Stay = false; }
            pet.Brain.SetFollowCursor(pet.Follow);
        };
        var hide = new MenuItem { Header = "Hide pets" };
        hide.Click += (_, _) => _hidePets();
        var settings = new MenuItem { Header = "Pet settings" };
        settings.Click += (_, _) => _openPetSettings();
        menu.Items.Add(sit);
        menu.Items.Add(sleep);
        menu.Items.Add(new Separator());
        menu.Items.Add(stay);
        menu.Items.Add(follow);
        menu.Items.Add(new Separator());
        menu.Items.Add(hide);
        menu.Items.Add(settings);
        menu.PlacementTarget = pet.Window;
        menu.IsOpen = true;
    }

    public void Dispose()
    {
        _timer.Stop();
        StopWatch();
        foreach (var p in _pets.Values) p.Window.Close();
        _pets.Clear();
    }
}
