// A small pet for the page: walks along the bottom of the window and on [data-ledge] elements, climbs the screen edges, can be thrown.
// The app's real pets are C# (src/Hanami.App/Core/Pets); this copies their behaviour, not their code.
// Frames follow the Shimeji numbering (1-46), 8 per row in img/omen-cat.webp, drawn facing left.
const GRAVITY = 2300, WALK = 62, CLIMB = 70;
const CLIPS = {   // [frame, seconds] …; foot = how far down the drawing the feet are (0–1)
  walk: [[1, .16], [2, .16], [1, .16], [3, .16]],
  stand: [[1, 9]],
  sit: [[11, 2.4], [26, .5]],
  dangle: [[30, .9], [31, .25], [32, .7], [31, .25], [33, .7]],
  climb: [[14, .3], [12, .16], [13, .3], [12, .16]],
  jump: [[22, 9]],
  fall: [[4, 9]],
  land: [[18, .22], [19, .25]],
  sleep: [[21, 3], [45, 99]],
  wave: [[29, .22], [44, .18], [29, .22], [44, .18], [29, .5]],
  stretch: [[40, .9], [46, .7]],
  roll: [[39, 1.1]],
  startle: [[41, .7]],
};
const FOOT = { dangle: 188 / 256 };
const rand = (a, b) => a + Math.random() * (b - a);
const pick = (a) => a[(Math.random() * a.length) | 0];

// Returns a function that takes the pet off the page.
export function startCat({ el, moving, at, x = innerWidth * 0.72 }) {
  const ledges = [...document.querySelectorAll("[data-ledge]")];
  const cat = { x, y: -20, vx: 0, vy: 0, dir: -1, clip: "fall", t: 0, left: 9, on: null, wall: 0 };
  let size = 132, held = null, last = 0, floor = innerHeight, place = null, gone = false;

  const play = (clip, secs) => {
    if (cat.clip !== clip) cat.t = 0;
    cat.clip = clip;
    cat.left = secs;
  };
  const drop = (vx = 0, vy = 0) => { cat.on = null; cat.wall = 0; cat.vx = vx; cat.vy = vy; play(vy < 0 ? "jump" : "fall", 9); };
  const top = (ledge) => (ledge ? ledge.getBoundingClientRect() : { left: 0, right: innerWidth, top: floor });
  const usable = (r) => r.top > size * 0.9 && r.top < floor - 40;

  function leap(ledge) {
    const r = ledge.getBoundingClientRect();
    const tx = Math.min(innerWidth - size * 0.6, rand(r.left + size * 0.4, Math.max(r.left + size * 0.5, r.right - size * 0.4)));
    const over = 70, up = Math.max(0, cat.y - r.top) + over;
    const vy = -Math.sqrt(2 * GRAVITY * up);
    const time = -vy / GRAVITY + Math.sqrt((2 * Math.max(over, over + r.top - cat.y)) / GRAVITY);
    cat.dir = Math.sign(tx - cat.x) || 1;
    drop((tx - cat.x) / time, vy);
  }

  // What to do next, once the current thing is over.
  function decide() {
    if (cat.on?.dataset.ledge === "bed") return play("sleep", 60);
    const bed = ledges.find((l) => l.dataset.ledge === "bed");
    const open = ledges.filter((l) => l !== cat.on && usable(l.getBoundingClientRect()));
    if (at() === "download" && open.includes(bed)) return leap(bed);
    if (!cat.on && open.length && Math.random() < 0.55) return leap(pick(open.filter((l) => l !== bed).concat(open)));
    const r = Math.random();
    if (r < 0.5) { cat.dir = Math.random() < 0.7 ? cat.dir : -cat.dir; play("walk", rand(2, 6)); }
    else if (r < 0.66) play(cat.on ? "dangle" : "sit", rand(3, 6));
    else if (r < 0.76) play("stretch", 1.6);
    else if (r < 0.84) play("roll", 1.1);
    else if (r < 0.92) play("sit", rand(2, 4));
    else play("sleep", rand(5, 9));
  }

  function step(dt) {
    cat.t += dt;
    cat.left -= dt;
    if (at() !== place) {   // a new section may have somewhere better to be
      place = at();
      if (place === "download" || place === "pets") cat.left = Math.min(cat.left, 0.5);
    }
    if (cat.wall) {
      cat.y -= CLIMB * dt;
      cat.x = cat.wall < 0 ? 0 : innerWidth;
      if (cat.left <= 0 || cat.y < size * 1.3) { cat.dir = -cat.wall; drop(-cat.wall * rand(180, 420), -260); }
      return;
    }
    if (cat.clip === "fall" || cat.clip === "jump") {
      const before = cat.y;
      cat.vy = Math.min(1900, cat.vy + GRAVITY * dt);
      cat.x += cat.vx * dt;
      cat.y += cat.vy * dt;
      if (cat.x < size * 0.3 || cat.x > innerWidth - size * 0.3) { cat.x = Math.min(innerWidth - size * 0.3, Math.max(size * 0.3, cat.x)); cat.vx *= -0.4; }
      if (cat.vy <= 0) return;
      const hit = ledges.find((l) => {
        const r = l.getBoundingClientRect();
        return usable(r) && cat.x > r.left && cat.x < r.right && before <= r.top + 12 && cat.y >= r.top;
      });
      if (!hit && cat.y < floor) return;
      const speed = cat.vy;
      cat.on = hit ?? null;
      cat.vx = cat.vy = 0;
      play("land", speed > 700 ? 0.47 : 0.2);
      return;
    }
    const r = top(cat.on);
    if (cat.on && (r.top < size * 0.7 || r.top > floor)) return drop(0, 0);   // scrolled out from under it
    cat.y = r.top;
    if (cat.clip === "walk") {
      cat.x += cat.dir * WALK * dt;
      const lo = Math.max(size * 0.35, r.left + size * 0.2), hi = Math.min(innerWidth - size * 0.35, r.right - size * 0.2);
      if (cat.x <= lo || cat.x >= hi) {
        const side = cat.x <= lo ? -1 : 1;
        cat.x = side < 0 ? lo : hi;
        if (!cat.on && Math.random() < 0.5) { cat.wall = cat.dir = side; return play("climb", rand(2, 5)); }
        cat.dir = -side;
      }
    }
    if (cat.left <= 0) decide();
  }

  function frameNow() {
    if (held) return [Math.abs(held.vx) < 120 ? 7 : Math.abs(held.vx) < 600 ? 9 : 10, 0];
    const clip = CLIPS[cat.clip];
    let t = cat.t % clip.reduce((s, c) => s + c[1], 0);
    for (const [f, d] of clip) { if (t < d) return [f, 0]; t -= d; }
    return [clip[0][0], 0];
  }

  function draw() {
    const [f] = frameNow();
    const flip = cat.dir > 0;
    let left = cat.x - size / 2, topY = cat.y - size * (FOOT[cat.clip] ?? 1);
    if (held) { topY = cat.y - size * 0.07; left = cat.x - size * (flip ? 0.62 : 0.38); }
    else if (cat.wall) left = cat.wall < 0 ? -size * 0.09 : innerWidth - size * 0.91;
    el.style.transform = `translate(${left.toFixed(1)}px, ${topY.toFixed(1)}px) scaleX(${flip ? -1 : 1})`;
    el.style.backgroundPosition = `${(((f - 1) % 8) / 7) * 100}% ${(((f - 1) >> 3) / 5) * 100}%`;
  }

  function measure() { size = el.offsetWidth; floor = innerHeight; }

  function loop(ts) {
    if (gone) return;
    requestAnimationFrame(loop);
    const dt = Math.min(0.05, (ts - last) / 1000 || 0);
    last = ts;
    if (held) { held.vx *= 0.92; held.vy *= 0.92; }
    else if (moving()) step(dt);
    else if (cat.on) {   // frozen, but still attached to what it stands on
      const r = top(cat.on);
      if (r.top < size * 0.7 || r.top > floor) { cat.on = null; cat.y = floor; play("sit", 2); } else cat.y = r.top;
    } else if (!cat.wall && cat.clip !== "fall" && cat.clip !== "jump") cat.y = floor;
    draw();
  }

  let moved = false;
  el.addEventListener("pointerdown", (e) => {
    e.preventDefault();
    el.setPointerCapture(e.pointerId);
    held = { vx: 0, vy: 0, t: e.timeStamp, sx: e.clientX, sy: e.clientY, real: false };
    moved = false;
    cat.wall = 0;
    cat.on = null;
    cat.x = e.clientX;
    cat.y = e.clientY;
    el.classList.add("held");
  });
  el.addEventListener("pointermove", (e) => {
    if (!held) return;
    const dt = Math.max(0.004, (e.timeStamp - held.t) / 1000);
    held.vx = held.vx * 0.6 + ((e.clientX - cat.x) / dt) * 0.4;
    held.vy = held.vy * 0.6 + ((e.clientY - cat.y) / dt) * 0.4;
    held.t = e.timeStamp;
    if (Math.hypot(e.clientX - held.sx, e.clientY - held.sy) > 6) moved = true;
    if (Math.abs(held.vx) > 60) cat.dir = Math.sign(held.vx);
    cat.x = e.clientX;
    cat.y = e.clientY;
  });
  const letGo = () => {
    if (!held) return;
    const { vx, vy } = held;
    held = null;
    el.classList.remove("held");
    cat.y = Math.min(floor, cat.y + size * 0.85);   // it hung by the hood; its feet are lower
    const cap = (v) => Math.max(-1500, Math.min(1500, v));
    if (moving()) drop(moved ? cap(vx) : 0, moved ? cap(vy) : -300);
    else { cat.y = floor; play("sit", 2); }
  };
  el.addEventListener("pointerup", letGo);
  el.addEventListener("pointercancel", letGo);
  // keyboard: a click event with no pointer behind it
  el.addEventListener("click", (e) => { if (e.detail === 0 && moving() && cat.clip !== "fall" && cat.clip !== "jump" && !cat.wall) play("wave", 1.3); });

  addEventListener("resize", () => { measure(); cat.x = Math.min(cat.x, innerWidth - size / 2); if (!cat.on && !cat.wall) cat.y = Math.min(cat.y, floor); });
  measure();
  if (!moving()) { cat.y = floor; play("sit", 2); }
  requestAnimationFrame(loop);
  return () => { gone = true; el.remove(); };
}
