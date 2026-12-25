# Website design rules

The rules the website (`site/`) is built and reviewed against. Read this before changing it.

## The idea

**The page is a Hanami desktop, not a page about one.** The sky is the app's real built-in scenes, the petals are the real
particle engine, the clock is the real screensaver clock and the pets are real pet packs. Scrolling takes you through one day:
dawn, dusk, night, and dawn again at the download. A feature is shown by letting it happen to the page.

## Leave out

Each of these is a common mark of a generated page. The percentages are from a count of 15 patterns on 500 Show HN sites.

- [ ] Purple or indigo gradient backgrounds, gradient text (28%)
- [ ] Badge, centred headline, two buttons (centred title 23.5%)
- [ ] A grid of three or six identical icon cards (20.1%), or a bento grid
- [ ] Capitalised, letter-spaced or monospace labels above headings (20.3% with a dark theme)
- [ ] Glass panels (17.1%). The clock is the exception: glass is what it is in the app
- [ ] Inter, Geist, Space Grotesk, Fraunces, Instrument Serif, Syne (15.8%)
- [ ] Coloured stripes on card edges (13%), rows of big statistics (12.2%), 01/02/03 on things that aren't a sequence (9.4%)
- [ ] One coloured or italic word in a headline, arrows after links, emoji as icons, pills, sparkles
- [ ] Everything fading up as it scrolls into view; hover lift on everything; a glow that follows the cursor
- [ ] Invented testimonials, user counts or logos
- [ ] Copy that would fit a competitor's site; "not X, it's Y"; vague buttons such as "Get started"
- [ ] Japanese motifs as decoration (torii, waves, brush strokes). Japanese type appears once, to explain the name

## Do instead

- [ ] **Demonstrate.** Every main section has something the visitor can do, and it changes the whole page
- [ ] **One big idea,** carried from first screen to last, instead of many small effects
- [ ] **Native scrolling.** Never change its speed or direction. No important text inside a pinned scene
- [ ] **Text is there at load.** Nothing waits for a scroll to become readable
- [ ] **Two typefaces with jobs:** a mincho for headlines, a gothic for reading, at strongly different sizes
- [ ] **Colour comes from the sky.** One text colour per time of day, one accent (blossom pink) for the download only
- [ ] **Vary density.** A nearly empty screen (the clock) next to a dense one (the details). Empty space is a decision
- [ ] **Each section has its own layout,** decided by its content
- [ ] **Honest copy:** Windows 11 only, unsigned exe, what it sends. Say it before the visitor finds out
- [ ] **Small rewards** for people who poke at things: shake the tree, throw the pets, drag the clock, pull the plug
- [ ] **Colour in the scenery, not the chrome.** The cherry trees open and close the page; controls stay plain and pink

## Quality floor

- [ ] Works at 360 px wide with no sideways scroll; touch works for the demos
- [ ] `prefers-reduced-motion` starts still; a visible pause button for everyone else
- [ ] Text contrast at least 4.5:1 over every sky it can sit on (3:1 for headline-size type)
- [ ] Keyboard reachable, visible focus, real buttons and links
- [ ] Animation stops when the tab is hidden; only visible scenes run
- [ ] No copyrighted wallpapers. The pets are credited as fan art
- [ ] A visitor's own picture stays in their browser (object URL); it is never uploaded

## Sources

- [60 signs of AI slop in UI design](https://supercharge.design/blog/60-signs-of-ai-slop-in-ui-design), Supercharge
- [The design-pattern count on 500 Show HN sites](https://www.gigazine.net/gsc_news/en/20260423-design-slop), Gigazine on Adrian Krebs's analysis
- [Improving frontend design through Skills](https://claude.com/resources/articles/improving-frontend-design-through-skills) and the
  [frontend-design skill](https://github.com/anthropics/skills/blob/main/skills/frontend-design/SKILL.md), Anthropic
- [Scrolljacking 101](https://www.nngroup.com/articles/scrolljacking-101/) and [Scroll fading 101](https://www.nngroup.com/articles/scroll-fading-101/), Nielsen Norman Group
- [Japanese web design](https://www.utsubo.com/blog/japanese-web-design-style-guide), Utsubo (a studio's own guide)
