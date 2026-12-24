# Changelog

One section per version, newest first. The section for a version is used as that release's notes on GitHub, so each is written
for people using Hanami, not for developers. The heading is just the version number (`## 0.1.0`, `## 0.2.0-beta.1`), and a tag
without a matching section stops the release. Versions with a `-` (release candidates, betas) are prereleases.

## 0.2.1

**Pets made for Hanami: a website of their own, more to do, and updates that arrive by themselves.**

- **Hanami Shimeji:** Browse pets has a new first tab, [Hanami Shimeji](https://eabhay.github.io/Hanami-Shimeji/), with pets made for Hanami. **Get pet** or the site's own Download buttons add one to your library. Hanami checks each download before adding it.
- **Pets update themselves:** when a pet you got from Hanami Shimeji has a newer version on the website, Hanami switches to it on its own. It keeps its name and settings. The Pets tab shows which version you have. Pets from other places and ones you imported yourself are left alone. Turn it off in Settings → General → Updates.
- **More to see:** Hanami Shimeji pets now use every drawing in their pack. Now and then they creep, slide, dash, flop over, leap off a wall, pull themselves up onto a window or wave when you click them.
- **Carrying a pet** feels better: it hangs from the cursor by the top of its head and trails behind as you move.
- **Importing a pet you already have** asks whether to replace the old one or keep both. If you replace it, the pets on your desktop switch to the new one.
- **Packs can set their own size,** so a cat can be smaller than the people around it. The Size slider still scales them all.

**Known gaps:**

- When a pet on your desktop updates, it drops in again from the top of the screen.

**Credits:** Hanami Shimeji packs are unofficial fan art. Each pack's page names its author and who owns the character.

## 0.2.0

**Pets get a lot bigger: browse and add them from Petdex and shimeji.org without leaving Hanami.**

- **Browse pets:** a new button on the Pets tab opens one window with two tabs, **Petdex** and **shimeji.org**, showing the real websites. On a pet's page, **Get pet** adds it to your library; the sites' own Download buttons (on a pet's page or on a list card) add it too instead of saving a file. The shimeji.org tab hides the sets made for phones. Each pet keeps its artist's name, shown on the Pets tab as "by <artist> · Petdex" or "· shimeji.org". Browsing happens in a locked-down window that can't see your settings or library.
- **Petdex pets:** import a Petdex zip or folder (or get it with Browse). They run both ways with real right-facing frames, climb window sides, jump, fall and wave when you click them. Their "waiting" row is used for sitting, the "failed" row for sleeping and lying down, and the running, review and turning rows give them things to do while standing.
- **shimeji.org bundles** (the zips with `manifest.json` and `animation.json`, made for computers or phones) import too, with real left and right walking, wall and ceiling climbing, sitting and lying down where the bundle has them.
- **Shimeji packs import more often:** a pack whose frames differ a few pixels in size is now accepted.
- **Drag and drop:** drop photos, videos, pet zips or folders anywhere on the settings window and Hanami sorts them: wallpapers go to the library, pets to the Pets tab. Only one import runs at a time.
- **Pets are one size:** every pet now stands about the same height whatever the size of its art, and the Size slider scales them all. Packs with big art are smaller than before.
- **Hide pets works properly:** "Hide pets" in the tray menu or a pet's right-click menu now simply flips the Show pets switch, so you can always bring them back from the Pets tab or the tray.
- **Shaking a window:** a Petdex pet shaken off a window can be shaken off again straight away.
- **Tidier Pets tab:** the header has a Browse pets button and one Import button (from a zip or from a folder), like the Wallpaper tab.

**Known gaps:**

- A few Shimeji-ee packs that name their images (`air.png`, `bounce01.png`) instead of numbering them (`shime2.png`) can't be read yet; Hanami says so when you try. Roughly 2 of 14 shimeji.org uploads we tried.
- Pets added from a shimeji.org list card have no artist name (the list doesn't show it); the ones added from a pet's page do.
- Importing a large bundle can take several seconds with no progress shown.
- If a site asks you to prove you're human before a download, do that in the window; Get pet waits for it.
- The sign-in pages of Petdex and shimeji.org aren't needed and haven't been tried.

**Credits:** the pets come from the Petdex and shimeji.org communities and from the original Shimeji-ee, and belong to their artists. Hanami never bundles them. See the README and Settings → General → Open-source notices.

## 0.1.3

- **A switch at the top of each feature tab:** the Wallpaper, Screensaver and Pets tabs each open with an on/off row. The screensaver's switch moved there from Power, and **Show pets** moved up from Behaviour.
- **Turn the wallpaper off:** want only pets? Switch the wallpaper off on the Wallpaper tab. Hanami then draws nothing on the desktop and Windows' own wallpaper shows. Pets and the screensaver keep working, and switching it on again brings the wallpaper back.
- **A tip about the taskbar:** a small notice above the settings tabs explains how to keep Hanami's icon on your taskbar, so you can see when an update is waiting. Dismiss it with **Got it**.

## 0.1.2

- **Settings tabs reorganised:** **Light and dark** moved from General to Power, since it applies to both the Wallpaper and Screensaver tabs. **Require sign-in** moved to the Screensaver tab's Lock screen card, and the Screensaver tab's link to Power is gone. On the Pets tab, Your pets and Pet library now come before Behaviour.
- The **Keep running on battery** text now says it covers pets as well as wallpapers.
- **Lock screen card, less to read:** the long description is now two lines, and the Picture-not-Spotlight reminder sits beside **Lock screen settings…**. The frame picker has a short header instead of instructions.

## 0.1.1

- **Updates are harder to miss:** while a new version is waiting, the tray icon has a small dot and its tooltip names the version. The dot stays until you update or skip that version.
- **Update from the tray:** the top of the tray menu now offers **Update available: install x.y.z**, which downloads and installs in one click. The tooltip shows the progress, and a notification tells you if it fails. **View details** opens Settings → General.
- **One reminder:** if a new version is still waiting about 3 days after Hanami first told you, you get one more notification. Skipping the version or turning off **Tell me when updates are available** stops it.
- **Settings:** the General tab's button has a matching dot.
- A failed **Check now** no longer hides a version Hanami has already found.

## 0.1.0

First public release. Hanami is a tray app for Windows 11 that puts a live wallpaper behind your desktop icons.

- **Wallpapers:** play a video or show an image on each monitor, or pick one of the built-in animated scenes. Imported files are
  copied into Hanami's own library, so deleting the original doesn't break anything.
- **Effects:** sakura petals, snow, leaves, fireflies, rain, sparkles and embers drift over the wallpaper and react to your
  mouse. Every wallpaper remembers its own effect settings.
- **Light and dark:** optionally use a different wallpaper when Windows is in dark mode.
- **Desktop pets:** import Shimeji image sets and let them walk along your taskbar and windows. Pet packs are not included.
- **Live screensaver:** after a few idle minutes (plugged in) the wallpaper covers every monitor with a glass clock. A key press or
  click slides it away, or locks Windows if you ask it to.
- **Matching lock screen (optional):** your Windows lock screen can show a still of the screensaver's wallpaper, with a
  frame picker for videos. Hanami never changes it unless you turn this on, and puts your old picture back when you turn it off or quit Hanami.
- **Battery-aware:** pause or reduce the wallpaper on battery, Energy Saver, or when a window is maximized or fullscreen.
- **Export and import** your library and settings as a `.hanamipack` file to move to another PC.

Hanami is a single `Hanami.exe`: run it and it offers to install itself. Running a newer `Hanami.exe` later updates the
installed copy and keeps your settings and library. It is not code-signed, so Windows SmartScreen may warn the first time
(choose **More info**, then **Run anyway**).
