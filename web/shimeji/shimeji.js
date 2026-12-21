// The Hanami Shimeji browse page (https://shimeji.hanami/ in the browse window). It has no bridge: it reads the checked
// catalogue from /catalog.json, shows previews from /preview/<slug>/<kind>, and adds a pack by navigating to /get/<slug>,
// which the host cancels and turns into the toolbar's Get. After a Get the host calls window.hanamiAfterGet({ok, message}).
// All text goes in with textContent, never as HTML.

const view = document.getElementById("view");
const search = document.getElementById("search");
const toast = document.getElementById("toast");
let packs = null;          // ShimejiPackView[] (docs/CONTRACTS.md)
let error = null;
let getting = null;        // slug while a Get started from this page runs

const CAPS = [
  ["climb", "Climbs walls"],
  ["ceiling", "Ceilings"],
  ["sit", "Sits"],
  ["sleep", "Sleeps"],
];
const BASIS = {
  "original": "Original character",
  "permission": "Shared with permission",
  "open-licence": "Open licence",
  "fan-work-policy": "Unofficial fan work",
  "public-domain": "Public domain",
};

// ---- tiny DOM helper -------------------------------------------------------------------------------

function el(tag, props = {}, ...children) {
  const [name, ...classes] = tag.split(".");
  const node = document.createElement(name);
  if (classes.length) node.className = classes.join(" ");
  for (const [k, v] of Object.entries(props)) {
    if (v == null || v === false) continue;
    if (k.startsWith("on")) node.addEventListener(k.slice(2), v);
    else if (k === "text") node.textContent = v;
    else node.setAttribute(k, v === true ? "" : v);
  }
  for (const c of children.flat()) if (c != null && c !== false) node.append(c instanceof Node ? c : document.createTextNode(String(c)));
  return node;
}

function size(bytes) {
  return bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

function date(iso) {
  const d = new Date(iso);
  return isNaN(d) ? "" : d.toLocaleDateString(undefined, { year: "numeric", month: "short", day: "numeric" });
}

/** An image that falls back along a list of sources, then to a blank tile. */
function preview(sources, alt, cls = "") {
  const list = sources.filter(Boolean);
  const img = el(`img${cls}`, { alt, decoding: "async", draggable: "false" });
  let i = 0;
  const next = () => {
    if (i < list.length) img.src = list[i++];
    else img.replaceWith(el("div.blank", { "aria-label": alt, role: "img" }, el("span", { text: "No preview" })));
  };
  img.addEventListener("error", next);
  next();
  return img;
}

function badges(p) {
  return el("div.badges", {}, CAPS.map(([key, label]) => el(`span.badge${p.capabilities[key] ? ".on" : ".off"}`, { text: label, title: p.capabilities[key] ? label : `No ${label.toLowerCase()} frames` })));
}

function showToast(message, ok) {
  toast.textContent = message;
  toast.className = `toast ${ok ? "ok" : "bad"}`;
  toast.hidden = false;
  clearTimeout(showToast.timer);
  showToast.timer = setTimeout(() => { toast.hidden = true; }, 6000);
}

// ---- data ------------------------------------------------------------------------------------------

async function load(refresh = false) {
  try {
    const r = await fetch(`/catalog.json${refresh ? "?refresh=1" : ""}`, { cache: "no-store" });
    const body = await r.json();
    if (!r.ok) throw new Error(body?.error || "The catalogue couldn't be loaded.");
    packs = Array.isArray(body.packs) ? body.packs : [];
    error = null;
    document.getElementById("local").hidden = body.source !== "local";
  } catch (e) {
    packs = null;
    error = e instanceof SyntaxError ? "The catalogue couldn't be read." : e.message;
  }
  render();
}

window.hanamiAfterGet = ({ ok, message } = {}) => {
  getting = null;
  if (message) showToast(message, ok);
  load();
};

// ---- views -----------------------------------------------------------------------------------------

function currentSlug() {
  const m = /(?:^|&)pack=([a-z0-9-]+)/.exec(location.hash.slice(1));
  return m ? m[1] : null;
}

function render() {
  const slug = currentSlug();
  document.body.classList.toggle("detail-open", !!slug);
  search.hidden = !!slug;
  view.replaceChildren(slug ? detail(slug) : list());
  if (!slug) document.title = "Hanami Shimeji";
}

function stateBox(title, text, action) {
  return el("section.state", {}, el("h2", { text: title }), el("p", { text }), action ?? null);
}

function retryButton() {
  return el("button.btn", { type: "button", onclick: () => { view.replaceChildren(loading()); load(true); } }, "Retry");
}

function loading() {
  return el("div.grid", { "aria-busy": "true" }, Array.from({ length: 6 }, () => el("div.card.skeleton", {}, el("div.thumb"), el("div.lines"))));
}

function list() {
  if (error) return stateBox("Can't load the catalogue", error, retryButton());
  if (!packs) return loading();
  const q = search.value.trim().toLowerCase();
  const shown = packs.filter((p) => !q || [p.name, p.author.name, p.character.name, p.character.source, ...p.tags].some((t) => t.toLowerCase().includes(q)));
  if (packs.length === 0) return stateBox("No packs yet", "The catalogue is empty for now. Check back later.");
  if (shown.length === 0) return stateBox("Nothing matches", `No pack matches “${search.value.trim()}”.`);
  return el("div.grid", {}, shown.map(card));
}

function card(p) {
  const open = () => { location.hash = `pack=${p.slug}`; };
  return el("article.card", { tabindex: "0", role: "link", "aria-label": `${p.name} by ${p.author.name}`, onclick: open, onkeydown: (e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); open(); } } },
    el("div.thumb", {}, preview([p.previews.animation, p.previews.image], `${p.name} preview`), p.added ? el("span.added", { text: "Added" }) : null),
    el("div.body", {},
      el("h3", { text: p.name }),
      el("p.by", { text: `by ${p.author.name}` }),
      el("p.char", { text: `${p.character.name} · ${p.character.source}` }),
      badges(p),
      el("p.meta", {}, el("span", { text: `v${p.version}` }), el("span", { text: size(p.sizeBytes) }), el("span", { text: `${p.frames.length} frames` }))));
}

function detail(slug) {
  if (error) return stateBox("Can't load the catalogue", error, retryButton());
  if (!packs) return loading();
  const p = packs.find((x) => x.slug === slug);
  const back = el("a.back", { href: "#" }, "← All packs");
  if (!p) return el("div", {}, back, stateBox("Pack not available", "This pack is no longer in the Hanami Shimeji catalogue. It may have been removed by its author or for rights reasons."));
  document.title = `${p.name} — Hanami Shimeji`;

  const busy = getting === p.slug;
  const action = p.added
    ? el("button.btn.done", { type: "button", disabled: true }, "In your library ✓")
    : el("a.btn.primary", {
        href: `/get/${p.slug}`, "aria-disabled": busy ? "true" : null,
        onclick: (e) => { if (getting) { e.preventDefault(); return; } getting = p.slug; e.currentTarget.textContent = "Getting…"; e.currentTarget.setAttribute("aria-disabled", "true"); },
      }, busy ? "Getting…" : "Add to Hanami");

  const sheet = p.previews.contactSheet
    ? el("figure.sheet", {},
        el("figcaption", {}, "Every frame", el("span.hint", { text: " · click to zoom" })),
        (() => { const img = preview([p.previews.contactSheet], `${p.name}: all ${p.frames.length} frames`); img.addEventListener("click", () => img.classList.toggle("zoom")); return img; })())
    : null;

  const author = p.author.url ? el("a", { href: p.author.url, rel: "noreferrer", text: p.author.name }) : document.createTextNode(p.author.name);
  const licence = p.licence.url ? el("a", { href: p.licence.url, rel: "noreferrer", text: p.licence.name }) : document.createTextNode(p.licence.name);
  const full = p.frames.length === 46;
  const row = (k, ...v) => [el("dt", { text: k }), el("dd", {}, ...v)];

  return el("div.detail", {},
    back,
    el("section.hero", {},
      el("div.stage", {}, preview([p.previews.animation, p.previews.image], `${p.name} animated preview`, ".big")),
      el("div.info", {},
        el("h2", { text: p.name }),
        el("p.by", {}, "by ", author),
        el("p.char", { text: `${p.character.name} · ${p.character.source}` }),
        el("div.chips", {},
          el("span.chip.basis", { text: BASIS[p.licence.basis] || p.licence.basis }),
          full ? el("span.chip", { text: "Full 46-frame set" }) : null,
          el("span.chip", { text: `v${p.version}` })),
        p.description ? el("p.desc", { text: p.description }) : null,
        badges(p),
        el("div.action", {}, action, el("p.note", { text: `${size(p.sizeBytes)} download. Hanami checks it against the catalogue's SHA-256 before adding it.` })),
        p.previews.animation ? el("div.still", {}, preview([p.previews.image], `${p.name} still`), el("span", { text: "Still preview" })) : null)),
    el("section.facts", {},
      el("dl", {},
        row("Author", author.cloneNode(true)),
        row("Character", `${p.character.name}${p.character.original ? " (original)" : ""}`),
        row("Source", p.character.source),
        row("Rights holder", p.character.rightsHolder),
        row("Licence", licence.cloneNode(true), el("span.sub", { text: ` · ${BASIS[p.licence.basis] || p.licence.basis}` })),
        row("Frames", `${p.frames.length} frames · ${p.frameWidth}×${p.frameHeight} px${full ? " · walk, climb, ceiling, sit, sleep" : ""}`),
        row("Version", p.version),
        row("Size", size(p.sizeBytes)),
        row("Published", date(p.publishedAt) + (p.updatedAt && p.updatedAt !== p.publishedAt ? ` · updated ${date(p.updatedAt)}` : "")),
        p.tags.length ? row("Tags", p.tags.join(", ")) : null),
      el("blockquote.attribution", { text: p.attribution })),
    sheet);
}

// ---- start -----------------------------------------------------------------------------------------

search.addEventListener("input", () => render());
window.addEventListener("hashchange", () => { window.scrollTo(0, 0); render(); });
view.replaceChildren(loading());
load();
