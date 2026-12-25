// The page is a Hanami desktop: scenes, particles and clock are the app's own modules (web/), driven by scroll position.
// site.mjs (local) and pages.yml (live) both serve the repo's web/ folder next to this file.
import { createScene } from "./web/wallpaper/scenes.js";
import { EffectsEngine, PRESET_DEFAULTS } from "./web/shared/effects.js";
import { mountClock } from "./web/wallpaper/clock.js";
import { startCat } from "./cat.js";

const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];
const root = document.documentElement;
const calm = matchMedia("(prefers-reduced-motion: reduce)");

// ── what is showing, and whether it moves ──
const sections = $$("main > section");
const state = { at: null, sky: "dawn", fx: "sakura", manner: "repel", paused: calm.matches, unplugged: false };
const weather = { sky: "dawn", fx: "sakura" };   // what the visitor picked; applies while the effects section is on screen
const moving = () => !state.paused && !state.unplugged && !document.hidden;

const scenes = {};
for (const c of $$("#sky canvas[data-scene]")) scenes[c.dataset.scene] = { canvas: c, scene: null, off: 0 };
const scene = (name) => (scenes[name].scene ??= createScene(name, scenes[name].canvas));   // built when first needed

const effectConfig = () => ({
  ...PRESET_DEFAULTS[state.fx],
  interaction: state.manner,
  interactionStrength: 1.4,
  interactionRadius: 190,
  clickBurst: true,
  // sparser behind the page's longest text
  density: state.at?.id === "rest" ? 0.35 : innerWidth < 700 ? 1.6 : PRESET_DEFAULTS[state.fx].density,
});
const engine = new EffectsEngine($("#fx"), { ...PRESET_DEFAULTS.sakura, clickBurst: true });

function applyMotion() {
  const go = moving();
  for (const [name, s] of Object.entries(scenes)) {
    if (!s.scene) continue;
    clearTimeout(s.off);
    if (go && name === state.sky) s.scene.start();
    else if (go) s.off = setTimeout(() => s.scene.stop(), 1500);   // let the crossfade finish
    else s.scene.stop();
  }
  go ? engine.start() : engine.stop();
}

function show(sky, fx) {
  if (sky !== state.sky || !scenes[sky].scene) {
    state.sky = sky;
    scene(sky);
    for (const [name, s] of Object.entries(scenes)) s.canvas.classList.toggle("on", name === sky);
    root.dataset.tone = sky;
    applyMotion();
  }
  state.fx = fx;
  engine.setConfig(effectConfig());
}

// ── which part of the day it is ──
function locate() {
  const mid = innerHeight * 0.55;
  const at = sections.find((s) => { const r = s.getBoundingClientRect(); return r.top <= mid && r.bottom > mid; }) ?? state.at ?? sections[0];
  if (at === state.at) return;
  state.at = at;
  root.dataset.at = at.id;
  root.toggleAttribute("data-alone", "alone" in at.dataset);
  for (const a of $$(".apps a")) {
    if (a.hash === `#${at.id}`) a.setAttribute("aria-current", "true"); else a.removeAttribute("aria-current");
  }
  if (at.id !== "power" && state.unplugged) setUnplugged(false);
  const { sky, fx } = at.id === "weather" ? weather : at.dataset;
  show(sky, fx);
}
let queued = false, lastY = scrollY;
addEventListener("scroll", () => {
  if (queued) return;
  queued = true;
  requestAnimationFrame(() => { queued = false; locate(); fadeBar(); });
}, { passive: true });

// ── top bar: gone on the way down, back on the way up, at the top, or when the mouse goes looking for it ──
const showBar = (on) => root.toggleAttribute("data-gone", !on);
function fadeBar() {
  const y = scrollY;
  if (y < 80) showBar(true);
  else if (Math.abs(y - lastY) < 6) return;   // too small to mean anything; keep adding up
  else showBar(y < lastY);
  lastY = y;
}
addEventListener("pointermove", (e) => { if (e.pointerType === "mouse" && e.clientY < 72) showBar(true); }, { passive: true });

// ── pointer ──
const release = () => engine.setPointer(-1e4, -1e4, false);
addEventListener("pointermove", (e) => engine.setPointer(e.clientX, e.clientY, true), { passive: true });
addEventListener("pointerup", (e) => { if (e.pointerType !== "mouse") release(); });
addEventListener("pointercancel", release);
document.addEventListener("pointerleave", release);
addEventListener("click", (e) => { if (!e.target.closest("a, button, .window")) engine.click(e.clientX, e.clientY); });

// ── effects ──
const press = (group, on) => { for (const b of $$("button", group)) b.setAttribute("aria-pressed", String(b === on)); };
$("#effects").addEventListener("click", (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  press(e.currentTarget, b);
  Object.assign(weather, { sky: b.dataset.on, fx: b.dataset.effect });
  show(weather.sky, weather.fx);
});
$("#manners").addEventListener("click", (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  press(e.currentTarget, b);
  state.manner = b.dataset.manner;
  engine.setConfig(effectConfig());
});

// ── power ──
const cable = $(".cable");
const plugged = "M-20 250C300 250 420 152 640 152S860 152 930 152";
const pulled = "M-20 250C260 262 380 290 520 250S650 196 742 192";
cable.setAttribute("d", plugged);
function setUnplugged(on) {
  state.unplugged = on;
  root.toggleAttribute("data-unplugged", on);
  cable.setAttribute("d", on ? pulled : plugged);
  $("#plug .word").textContent = on ? "Plug back in" : "Unplug";
  $("#plug").setAttribute("aria-pressed", String(on));
  $("#plugnote").textContent = on ? "On battery. Everything stopped, even the cat." : "Plugged in, running in full.";
  applyMotion();
}
$("#plug").addEventListener("click", () => setUnplugged(!state.unplugged));

// ── pause (like the app's tray menu, and what reduced motion starts with) ──
function setPaused(on) {
  state.paused = on;
  $("#pause").textContent = on ? "Play" : "Pause";
  applyMotion();
}
$("#pause").addEventListener("click", () => setPaused(!state.paused));
calm.addEventListener("change", () => setPaused(calm.matches));
document.addEventListener("visibilitychange", applyMotion);

// ── screensaver clock ──
const clock = mountClock($("#clock-stage"));
const place = { x: 0.5, y: 0.4 };
const setClock = () => clock.set({ ...place, size: Math.min(1.35, Math.max(0.5, innerWidth / innerHeight / 1.15)), tint: "#eef2ff" });
setClock();
const face = $("#clock text.face");
face.addEventListener("pointerdown", (e) => {
  if (e.pointerType === "touch") return;   // a finger there is scrolling
  e.preventDefault();
  face.setPointerCapture(e.pointerId);
  const from = { ...place }, sx = e.clientX, sy = e.clientY;
  const move = (m) => {
    place.x = Math.min(0.95, Math.max(0.05, from.x + (m.clientX - sx) / innerWidth));
    place.y = Math.min(0.9, Math.max(0.1, from.y + (m.clientY - sy) / innerHeight));
    setClock();
  };
  face.addEventListener("pointermove", move);
  const end = () => face.removeEventListener("pointermove", move);
  face.addEventListener("pointerup", end, { once: true });
  face.addEventListener("pointercancel", end, { once: true });
});

// ── settings window: loaded as it comes near, usable once asked ──
const frame = $("#settings"), screen = $(".screen");
const fit = () => { frame.style.transform = `scale(${screen.clientWidth / 1100})`; };
new ResizeObserver(fit).observe(screen);
const near = new IntersectionObserver((es) => {
  if (!es.some((e) => e.isIntersecting)) return;
  near.disconnect();
  frame.src = frame.dataset.src;
}, { rootMargin: "800px" });
near.observe(screen);
frame.addEventListener("load", () => {   // close the app's first-run tip so the window opens on its content
  const tip = () => [...(frame.contentDocument?.querySelectorAll("button") ?? [])].find((b) => b.textContent.trim() === "Got it")?.click();
  setTimeout(tip, 600);
});
$("#try").addEventListener("click", () => {
  frame.inert = false;
  frame.removeAttribute("tabindex");
  $("#try").hidden = true;
  frame.focus();
});

// ── latest release (the links work without this) ──
fetch("https://api.github.com/repos/eAbhay/Hanami/releases/latest")
  .then((r) => (r.ok ? r.json() : Promise.reject(r.status)))
  .then((r) => {
    const exe = r.assets.find((a) => a.name === "Hanami.exe");
    if (!exe) return;
    for (const el of $$("[data-release]")) el.textContent = `Version ${r.tag_name.replace(/^v/, "")}, ${Math.round(exe.size / 1e6)} MB.`;
  })
  .catch(() => {});
$("#other-os").hidden = /Windows/.test(navigator.userAgent);

// ── go ──
let sized = 0;
addEventListener("resize", () => {
  clearTimeout(sized);
  sized = setTimeout(() => { for (const s of Object.values(scenes)) s.scene?.resize(); setClock(); locate(); }, 120);
});
locate();
setPaused(state.paused);
startCat({ el: $("#cat"), moving, at: () => state.at?.id });
