// The "every screen" section: three small screens, each running the app's own scene and particles.
import { createScene } from "./web/wallpaper/scenes.js";
import { EffectsEngine, PRESET_DEFAULTS } from "./web/shared/effects.js";

const LOOKS = [["dawn", "sakura"], ["twilight", "leaves"], ["night", "fireflies"], ["twilight", "embers"], ["night", "snow"], ["dawn", "sparkles"]];
const START = [{ light: 0, dark: 2 }, { light: 1, dark: 4 }, { light: 5, dark: 3 }];   // per screen: index into LOOKS

export function startDesk(section, moving) {
  let mode = "dark", visible = false;
  const screens = [...section.querySelectorAll(".mon")].map((el, i) => {
    const [sky, fx] = el.querySelectorAll("canvas");
    return { el, sky, fx, look: { ...START[i] }, scene: null, engine: null };
  });

  function run() {
    const go = visible && moving();
    for (const s of screens) {
      if (go) { s.scene?.start(); s.engine?.start(); } else { s.scene?.stop(); s.engine?.stop(); }
    }
  }
  function paint(s) {
    const [scene, preset] = LOOKS[s.look[mode]];
    s.scene?.destroy();
    s.scene = createScene(scene, s.sky);
    const config = { ...PRESET_DEFAULTS[preset], density: 3, size: 0.6, interaction: "none" };
    if (s.engine) s.engine.setConfig(config); else s.engine = new EffectsEngine(s.fx, config);
  }

  for (const s of screens) s.el.addEventListener("click", () => { s.look[mode] = (s.look[mode] + 1) % LOOKS.length; paint(s); run(); });
  const modes = section.querySelector("#modes");
  modes.addEventListener("click", (e) => {
    const b = e.target.closest("button");
    if (!b) return;
    mode = b.dataset.mode;
    for (const o of modes.querySelectorAll("button")) o.setAttribute("aria-pressed", String(o === b));
    screens.forEach(paint);
    run();
  });
  new IntersectionObserver(([e]) => {
    visible = e.isIntersecting;
    if (visible && !screens[0].scene) screens.forEach(paint);
    run();
  }, { rootMargin: "100px" }).observe(section);
  // pausing, unplugging and hiding the tab all end up as data-still on the root
  new MutationObserver(run).observe(document.documentElement, { attributeFilter: ["data-still"] });
  let sized = 0;
  addEventListener("resize", () => { clearTimeout(sized); sized = setTimeout(() => { for (const s of screens) s.scene?.resize(); }, 150); });
}
