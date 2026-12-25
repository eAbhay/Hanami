// Paints a cherry tree (the opening and the ending), once per size: [0] trunk, branches and the blossom behind them, [1] the blossom in front.
// CSS sways the two canvases separately, so no frame is ever redrawn. The light comes from the left, where the dawn scene's sun is.
const PINKS = ["#c9628f", "#e78db1", "#f8b3cc", "#ffd3e2", "#fff0f5"];   // shade → light

function random(seed) {
  let a = seed;
  return () => {
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), a | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function flower(x, cx, cy, r, turn, petal, heart) {
  x.fillStyle = petal;
  for (let i = 0; i < 5; i++) {
    const a = turn + (i * Math.PI * 2) / 5;
    x.beginPath();
    x.ellipse(cx + Math.cos(a) * r * 0.55, cy + Math.sin(a) * r * 0.55, r * 0.56, r * 0.4, a, 0, 7);
    x.fill();
  }
  x.fillStyle = heart;
  x.beginPath();
  x.arc(cx, cy, r * 0.2, 0, 7);
  x.fill();
}

export function paintTree([back, front], seed = 21) {
  const w = back.clientWidth, full = back.clientHeight, h = Math.min(full, innerHeight * 1.2), dpr = Math.min(2, devicePixelRatio || 1);
  const key = `${w}x${full}@${dpr}`;
  if (!w || !h || back.dataset.key === key) return;
  back.dataset.key = key;
  const [b, f] = [back, front].map((c) => {
    c.width = w * dpr; c.height = full * dpr;
    const x = c.getContext("2d");
    x.scale(dpr, dpr);
    return x;
  });
  const rng = random(seed), u = Math.min(w, h * 1.05) / 100;   // drawing unit
  const limbs = [], tips = [];

  (function grow(x, y, angle, len, thick, depth) {
    const bend = (rng() - 0.5) * 0.5;
    const mx = x + Math.cos(angle + bend) * len * 0.5, my = y + Math.sin(angle + bend) * len * 0.5;
    const ex = x + Math.cos(angle) * len, ey = y + Math.sin(angle) * len;
    limbs.push([x, y, mx, my, ex, ey, thick, thick * 0.66]);
    if (depth >= 3) tips.push([ex, ey, depth], [mx, my, depth]);
    if (depth >= 7) return;
    const kids = depth < 2 ? 3 : 2;
    for (let i = 0; i < kids; i++) {
      const spread = (i / (kids - 1) - 0.5) * (depth < 2 ? 1.5 : 1.15);
      let a = angle + spread + (rng() - 0.5) * 0.35;
      a += (-Math.PI * 0.62 - a) * 0.03;   // lean towards the open sky on the left
      grow(ex, ey, a, len * (0.62 + rng() * 0.15), thick * 0.62, depth + 1);
    }
  })(w - 20 * u, full + 2 * u, -Math.PI * 0.54, 30 * u, 7.5 * u, 0);

  const puff = (x, cx, cy, r, tone) => {
    x.fillStyle = PINKS[tone];
    x.beginPath();
    for (let i = 0; i < 6; i++) {
      const a = (i / 6) * Math.PI * 2, d = r * 0.55;
      x.moveTo(cx + Math.cos(a) * d + r * 0.55, cy + Math.sin(a) * d);
      x.arc(cx + Math.cos(a) * d, cy + Math.sin(a) * d, r * (0.45 + rng() * 0.2), 0, 7);
    }
    x.fill();
  };

  // blossom behind the wood, in shade
  for (const [x, y] of tips) if (rng() < 0.6) puff(b, x + (rng() - 0.3) * 7 * u, y + (rng() - 0.3) * 6 * u, (2.6 + rng() * 2.6) * u, rng() < 0.55 ? 0 : 1);

  // wood: tapered limbs with a lit left edge
  const limb = (x, [x0, y0, mx, my, x1, y1, t0, t1], color, shift, k) => {
    const a = Math.atan2(y1 - y0, x1 - x0) + Math.PI / 2, c = Math.cos(a), s = Math.sin(a);
    const p = (px, py, t) => [px + c * t * k * 0.5 + shift * t, py + s * t * k * 0.5];
    const q = (px, py, t) => [px - c * t * k * 0.5 + shift * t, py - s * t * k * 0.5];
    const tm = (t0 + t1) / 2;
    x.fillStyle = color;
    x.beginPath();
    x.moveTo(...p(x0, y0, t0));
    x.quadraticCurveTo(...p(mx, my, tm), ...p(x1, y1, t1));
    x.arc(x1 + shift * t1, y1, t1 * k * 0.5, 0, 7);
    x.lineTo(...q(x1, y1, t1));
    x.quadraticCurveTo(...q(mx, my, tm), ...q(x0, y0, t0));
    x.fill();
  };
  for (const l of limbs) limb(b, l, "#3a1f3d", 0, 1);
  for (const l of limbs) if (l[6] > 0.8 * u) limb(b, l, "#7b4a63", -0.22, 0.34);

  // blossom in front: mid tones, then light on the side facing the sun, then single flowers for detail
  for (const [x, y] of tips) puff(f, x + (rng() - 0.5) * 5 * u, y + (rng() - 0.5) * 5 * u, (1.8 + rng() * 2.3) * u, rng() < 0.35 ? 1 : 2);
  for (const [x, y] of tips) if (rng() < 0.75) puff(f, x - (0.8 + rng() * 2.4) * u, y - (0.6 + rng() * 2.4) * u, (1 + rng() * 1.5) * u, 3);
  for (const [x, y] of tips) for (let i = 0; i < 3; i++) {
    flower(f, x + (rng() - 0.6) * 9 * u, y + (rng() - 0.6) * 8 * u, (0.7 + rng() * 0.75) * u, rng() * 6, PINKS[rng() < 0.6 ? 4 : 3], "#d0608f");
  }
}
