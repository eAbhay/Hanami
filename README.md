# Hanami 🌸

**Website:** [eabhay.github.io/Hanami](https://eabhay.github.io/Hanami/)

Live wallpapers for Windows 11 with interactive particle effects. It runs from the
system tray as a single self-contained `.exe`.

## Download

Get `Hanami.exe` from the [latest release](https://github.com/eAbhay/Hanami/releases/latest) and run it. It asks where to
install, copies itself there and lives in the tray. See [Install](#install) for what it does.

- **Requirements:** Windows 11 (64-bit). The WebView2 runtime Hanami draws with is built into Windows 11, so there is
  nothing else to install.
- **Updating:** when a new version is waiting, the tray icon and the General tab show a small dot until you update or skip it. Choose
  **Update available: install x.y.z** at the top of the tray menu, or press **Update** in Settings → General. It downloads the new exe over HTTPS,
  checks its size and SHA-256 against the release's `Hanami.exe.sha256`, swaps it in and restarts Hanami; your settings and library are kept.
  If anything fails, Hanami keeps running and the banner offers **Open download page**. Or download the new `Hanami.exe` yourself and run it:
  it offers to replace the installed copy. What changed is in the [changelog](CHANGELOG.md).
- **Update checks:** by default Hanami asks GitHub's public releases list for a newer version about once a day and tells you in the tray;
  it never installs a new Hanami without your click. That request is all it sends: nothing about you or your PC. Turn it off, or
  switch between **Stable** and **Beta** (which also offers early releases), in Settings → General → Updates. If you have pets from
  Hanami Shimeji, it also looks for newer versions of them on that website and GitHub every few hours, with its own switch in the same place.
- **Windows SmartScreen:** the exe isn't code-signed, so Windows may say "Windows protected your PC" the first time. Choose
  **More info → Run anyway**. To check you have the file the release published, compare the hash: running
  `Get-FileHash .\Hanami.exe -Algorithm SHA256` in PowerShell should print the value in `Hanami.exe.sha256` on the same release page.

![Hanami's settings window](docs/img/settings.jpg)

- **Video, image or built-in animated scenes** play behind your desktop icons, one per monitor.
- **Each feature has its own switch.** The Wallpaper, Screensaver and Pets tabs each open with an on/off row. Want only pets? Turn the
  wallpaper off at the top of the Wallpaper tab: Hanami draws nothing on the desktop and Windows' own wallpaper shows.
- **Interactive effects** draw over the wallpaper: sakura petals, snow, autumn leaves, fireflies,
  rain, sparkles and flame embers. They react to the mouse (repel, attract, or a gust of wind),
  and can burst when you click the desktop (off by default). Each effect has its own settings
  (density, speed, size, opacity up to 200%, flicker for fireflies, sparkles and embers, wind,
  cursor interaction, click burst): click the gear on an effect's tile.
- **Every wallpaper remembers its own look.** Its effect and slider tuning, and (as a screensaver
  background) its clock position, size, font and effect, are saved with the wallpaper, so
  switching wallpapers back and forth brings each one's settings back. The screensaver effect can
  be *Same as desktop* (one set of settings for both) or its own. A wallpaper you pick for the
  first time starts from a copy of the look of the one it replaces. *Use as default for <effect>*
  in the effect drawer sets what wallpapers that haven't tuned it start from.
- **Light and dark wallpapers (optional, off by default).** Turn it on in Power and each slot
  (every monitor's desktop, and the screensaver background) can hold a light and a dark wallpaper.
  Hanami switches with Windows' light/dark setting, or you force Light or Dark from Power or the
  tray's Theme menu. Each wallpaper keeps its own look, so only the wallpaper changes.
- **Desktop pets.** Little companions that walk along the taskbar and the tops of your windows, up to 8 at a time. On the Pets tab:
  - **Browse pets** opens [Hanami Shimeji](https://eabhay.github.io/Hanami-Shimeji/) (packs made for Hanami), Petdex and shimeji.org inside Hanami, a tab
    each, and **Get pet** on a pet's page adds it to your library, credited to its artist. The sites' own Download buttons, on a pet's page or on a
    list card, add it too. Hanami Shimeji packs come from their latest release and are checked against its checksum first, and
    when the website gets a newer version, Hanami switches your copy to it by itself (Settings → General → Updates turns that off). The shimeji.org tab hides
    the sets made for phones.
  - **Import** takes a `.zip` or a folder, and you can also **drop** photos, videos, pet zips and folders anywhere on the settings window: Hanami sorts them itself.
    Importing a pet with the same name as one you already have asks whether to replace it (its pets switch to the new one) or keep both.
  - Formats: **Petdex** pets (a `pet.json` and a sprite sheet), **shimeji.org** bundles (`manifest.json`, `animation.json` and numbered sprites, for computers or phones),
    and classic **Shimeji-ee** image sets (`shime1.png … shime46.png`, even when a pack's frames differ a little in size). Frame meanings come from the pack's own
    `conf/actions.xml` or a `hanami-pet.json` next to the images, else Shimeji-ee's default numbering. A few Shimeji-ee packs that name their images
    (`air.png`, `bounce01.png`) instead of numbering them can't be read yet.
  - **Pet art is not included.** Every pet belongs to its artist and keeps their licence, so check it before sharing a pack. Hanami shows the credit
    ("by <artist> · Petdex", "· shimeji.org" or "· Hanami Shimeji") on the Pets tab and carries it in exported packs.
  - Every pet is drawn about the same height, whatever the size of its art, unless its pack asks to be smaller or bigger (a cat among
    humanoids: `"scale": 0.4` in its `hanami-pet.json`); the Size slider scales them all (50% to 200%).
- **What pets do.** They climb window sides and screen edges, fall when a window moves away (with a startled hop), come over to your cursor now and then, and can be
  picked up (they dangle from the cursor by the top of the head) and thrown or set down: let go gently on a window's title bar, the taskbar, a screen edge or the top of the screen and they sit or hang there for a while.
  They hop up to windows that block their way, get shaken off a window you shake, say hello to each other, and like being stroked (rest the cursor on one) or clicked.
  Right-click: Sit / Sleep / Stay here / Follow me / Hide pets. They never move or resize your windows, hide while a fullscreen app or the screensaver is up, and freeze
  when the power rules pause Hanami. Size, activity (calm / normal / lively), "climb windows" and "play together" are on the Pets tab, which also has the Show pets
  switch; "Hide pets" / "Show pets" in the tray menu and a pet's right-click menu flip that same switch.
  - **Extras.** Pets whose pack has the frames also do something special now and then: wave, stretch, sneak, trot along carrying something, dash off, flop on
    their face, slide down or leap off a wall, and pull themselves up onto a window. Every one gets its turn; packs without those frames simply skip them.
  - **Petdex pets** run, climb (on their running frames, upright), jump and fall; they wave when clicked, sit on their "waiting" row, sleep and lie down on their
    "failed" row, and now and then do something from their running, review and turning rows. They never hang from a ceiling, and a pet whose sheet lacks the sitting
    or sleeping row simply doesn't sit or sleep. Shimeji-ee sets and bundles do whatever their frames allow, ceilings included.
- **Battery-aware.** Each condition (plugged in, on battery, low battery, Energy Saver, a
  maximized window, a fullscreen app) can be set to run *Full*, *Reduced* (video frozen,
  effects at 30 fps) or *Paused*. By default it pauses on battery, and you can override that
  to keep it running. A paused wallpaper keeps showing its frozen frame (even under a window), so
  Win+D never flashes your normal wallpaper. Shortly before the screensaver or Windows turns the
  screen off, a playing video freezes so it never keeps the screen on.
- **Live screensaver** (plugged in only). After a set idle time (default 2 minutes) it covers
  every monitor with the live wallpaper and a glass clock and date, and keeps the screen on. You
  choose where the clock sits (drag it in the Screensaver tab's preview), how big it is and its
  font: the bundled [Tilt Warp](https://github.com/googlefonts/Tilt-Fonts) (SIL Open Font License,
  `web/wallpaper/fonts/`), any installed Windows font, or a `.ttf`/`.otf`/`.woff`/`.woff2` you import
  (kept in `Library/fonts/` and carried by packs exported with settings). A
  key press or mouse click slides it up off the screen (or, with "require sign-in", locks Windows straight away); moving the mouse doesn't end it. On battery,
  or when Hanami isn't running, Windows' own screen-off and sleep timers apply. Hanami never
  changes Windows power settings, and closing the lid always follows your Windows lid setting.
- **Matching lock screen (optional).** Screensaver → *Lock screen*: sets your Windows lock screen to a still picture of the
  screensaver's wallpaper (no clock; Windows can't show a live wallpaper there). Hanami saves that picture ahead of time, when
  you import or pick the wallpaper (for a video, one frame near the start, or the frame you choose with the slider in that card), so nothing flashes on screen
  when the lock screen is updated; it changes when the wallpaper or the theme changes, not each time the screensaver starts.
  Off by default. It needs the lock screen set to *Picture* in Windows (Windows Spotlight
  overrides it, and apps can't switch Spotlight). Hanami keeps a copy of your previous picture and puts it back by itself when you turn the option off or quit Hanami
  (also at the next start after a crash). *Restore my previous picture* (shown while the option is off) does it by hand. Hanami deliberately doesn't touch the registry or Windows policies for this, so with "require sign-in" you still press once to leave Windows' lock screen and again to reach the PIN box.
- **Uninstall.** General → *Uninstall Hanami…*, or Windows' own Settings → Apps (and the Start menu's right-click
  Uninstall). It asks whether to **keep** or **delete** your wallpapers, pet packs and settings; keeping them lets a
  later install into the same folder pick up where you left off.
- **Library.** Imported videos and images are copied into the app's own `Library` folder, so
  deleting the original download doesn't break the wallpaper.
- **Export / import.** A `.hanamipack` file moves any selection of the library, plus your
  settings, to another PC.

> Status: released and in use; see the [changelog](CHANGELOG.md). Not built yet: an interactive
> Live2D character inside the wallpaper. Other ideas are in [docs/PLAN.md](docs/PLAN.md).

## Install

1. Build it (below), or take `dist/Hanami.exe`.
2. Run `Hanami.exe`. On first run it asks where to install. The default is
   `%LocalAppData%\Programs\Hanami`. It copies itself there, creates `Library/` and
   `config/`, and optionally registers itself to start with Windows.
3. Hanami lives in the tray. Click the 🌸 icon to open settings (tabs: Wallpaper, Screensaver,
   Pets, Power, General, Export / Import). Wallpaper and Screensaver choose *what shows*; Power
   decides *when things run*, including the screensaver's timing. The settings window shows in
   the taskbar while it is open; closing it leaves Hanami running in the tray (tray menu → *Quit*
   to stop it).

**Trying it without installing:** build the debug version and run it with `--dev` (see
[Develop](#develop)). It uses the repo's `devroot/` folder and doesn't touch the registry or
startup.

**Updating:** Hanami tells you when a newer release is out, with a dot on the tray icon and the General tab (the check contacts GitHub and
sends nothing else). Choose **Update available: install x.y.z** in the tray menu or press **Update** in Settings → General, and it downloads,
verifies and installs the new version, then restarts. Or run a newer `Hanami.exe` from
anywhere: it offers to replace the installed copy, then restarts Hanami. Your settings and library are kept either way.

**Moving to another PC:** Settings → Export / Import → choose items → *Export*. On the other
PC, install Hanami and use *Import pack*.

The first launch of an unsigned exe can show a SmartScreen "unknown publisher" prompt
(*More info → Run anyway*).

## Build

Requires the .NET 10 SDK (`winget install Microsoft.DotNet.SDK.10`). ffmpeg is optional and
only used by the asset scripts in `tools/`.

```powershell
powershell -ExecutionPolicy Bypass -File tools\build.ps1          # runs tests, then publishes dist\Hanami.exe and Hanami.exe.sha256
powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Version 0.2.0   # the same, stamped with that version (a release does this from its tag)
dotnet test --project src\Hanami.Tests\Hanami.Tests.csproj         # tests only
```

### Releasing

Pushing a tag runs `.github/workflows/release.yml`: it runs the tests, builds `Hanami.exe` stamped with the tag's version and
publishes a GitHub release with `Hanami.exe` and `Hanami.exe.sha256` attached and the matching `CHANGELOG.md` section as notes.
Each step below needs the tag and changelog heading to agree, or the workflow stops.

1. Add a section to the top of [CHANGELOG.md](CHANGELOG.md) whose heading is exactly the version without the `v` (`## 0.2.0`,
   `## 0.3.0-beta.1`). Write it for people using Hanami. Commit and push to `main`.
2. Tag and push: `git tag v0.2.0` then `git push origin v0.2.0`.
3. Watch the run under the repo's **Actions** tab, then check the release page and, on a spare folder, that the downloaded exe's
   hash matches `Hanami.exe.sha256`.

- **Stable release:** a plain version tag (`v0.2.0`, `v0.2.1`). Everyone on Stable or Beta is offered it, and the README's
  *latest release* link moves to it.
- **Beta release:** a tag with a prerelease suffix (`v0.3.0-beta.1`, `v0.1.0-rc.2`). GitHub marks it as a prerelease, so only
  people on the **Beta** channel are offered it and the *latest release* link is unchanged. Use betas for small or risky changes
  and promote one by tagging the plain version when it has proved itself. Versions order as in semver: `0.1.0-rc.2` < `0.1.0`
  and `rc.2` < `rc.10`.
- **Dry run:** Actions → Release → *Run workflow* does the same tests and build but only uploads the exe as a workflow artifact.
- **Never reuse or move a tag:** installed copies compare versions, so fix a bad release with a new, higher version.
- **Frozen for old copies:** the repo's releases URL, the asset names `Hanami.exe` and `Hanami.exe.sha256`, the checksum format and
  the `--apply-update` flag (see [docs/CONTRACTS.md](docs/CONTRACTS.md)). Changing them strands every installed version.

## Develop

```powershell
powershell -ExecutionPolicy Bypass -File tools\make-demo-assets.ps1   # placeholder videos in devroot\Library
dotnet build src\Hanami.App\Hanami.App.csproj
src\Hanami.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Hanami.exe --dev
```

`--dev` uses `devroot/` as the install folder and serves `web/` straight from the repo,
so HTML/JS edits apply when the page reloads. Dev mode also enables the WebView2 dev tools
and context menu.

The web pages also run in a normal browser with mocked host messages:
`python -m http.server 8765 --directory web`, then open
`http://localhost:8765/wallpaper/index.html?dev` or `http://localhost:8765/settings/index.html`.

The website is in `site/` and uses the app's own scenes, particles, clock and settings page from `web/`. Run
`node tools/dev/site.mjs` and open `http://localhost:8770/`. Pushing a change to `main` publishes it (`.github/workflows/pages.yml`);
its design rules are in [docs/SITE-DESIGN.md](docs/SITE-DESIGN.md).

To script the running app's pages, set `HANAMI_DEBUG_PORT=9333` before starting with `--dev`,
then e.g. `node tools/cdp.mjs settings "await (await import('/settings/bridge.js')).call('getState')"`.

Logs: `%LocalAppData%\Hanami\hanami.log`. How to verify changes in the running app (real-screen
captures, synthetic input, power state): [docs/TESTING.md](docs/TESTING.md). Work in progress is
tracked in [docs/PLAN.md](docs/PLAN.md).

## How it works

```
Hanami.exe (C#, WPF, .NET 10) ── tray, install/update, power & window watching, library
 ├─ per-monitor WebView2 windows parented behind the desktop icons ──► web/wallpaper/
 └─ settings window (WebView2) ⇄ JSON bridge ──────────────────────► web/settings/
                                       both use web/shared/effects.js
```

- **Behind the icons:** sending Explorer's `Progman` window the undocumented `0x052C`
  message creates a layer between the wallpaper and the icons. On Windows 11 24H2+ our
  window becomes a layered child of `Progman`, placed just below `SHELLDLL_DefView`. On
  older builds it goes into the spawned `WorkerW`. See `src/Hanami.App/Platform/DesktopHost.cs`.
  If Explorer restarts or the desktop is recreated, Hanami re-attaches within a second or two.
- **Mouse input:** the desktop windows sit above the wallpaper, so it never receives mouse
  events directly. The host polls the cursor position (~60 Hz, only while a wallpaper is live)
  and the button state, and forwards both to the page on that monitor. It uses no global
  hooks.
- **Message formats** between host and pages are specified in [docs/CONTRACTS.md](docs/CONTRACTS.md).

```
src/Hanami.App/    C# host           (App/ lifecycle & UI, Core/ settings·library·packs, Platform/ Win32)
src/Hanami.Tests/  xUnit tests for the pure logic (mode rules, settings, library, packs)
web/shared/        effects.js particle engine
web/wallpaper/     the page behind the icons
web/settings/      the settings UI
tools/             build, icon and demo-asset scripts, CDP helper
```

## Licence

Hanami is released under the [MIT licence](LICENSE).

- The bundled clock font [Tilt Warp](https://github.com/googlefonts/Tilt-Fonts) is under the SIL Open Font License (`web/wallpaper/fonts/OFL.txt`).
- Licences and credits for everything else Hanami includes (.NET, WebView2, Shimeji-ee's frame timings) are in
  [THIRD-PARTY-NOTICES.md](web/THIRD-PARTY-NOTICES.md), which is also built into the exe and shown in Settings → General.
- Pet packs and wallpapers you import or download are not part of Hanami: they keep their authors' licences, so check the terms of each pack before sharing it.
  Hanami only downloads a pet when you press Get pet or a site's own Download button.
- **Credits:** pets come from [Hanami Shimeji](https://github.com/eAbhay/Hanami-Shimeji), the community on [Petdex](https://petdex.dev) (its code is MIT, [github.com/crafter-station/petdex](https://github.com/crafter-station/petdex)) and
  [shimeji.org](https://shimeji.org), and from the original [Shimeji-ee](https://github.com/chaoskagami/shimeji-ee). Thank you to everyone who draws, packs and shares them.
- Hanami reads Shimeji image sets but contains no code from Shimeji-ee; its frame table is a record of that project's default frame numbering.
