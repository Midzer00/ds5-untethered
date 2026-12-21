// What's new: the home screen's "New" note and the What's new section's rows.
// The note shows once per release: closing it or following its link stores the release in ds5-news. Without JS it stays hidden.

const KEY = 'ds5-news', SHOW_MS = 400, GAP = 24, STRIP_H = 40;
// Where the note sits beside the controller (spec slots): [width, right, top]. 'card' keeps the title, 'compact' drops it.
const SLOTS = { card: [300, 56, 150], compact: [264, 40, 96] };
const MODES = ['card', 'compact', 'strip'];

let el = null, mode = 'strip', on = false;

// hero.js asks before it places the controller. g: the hero's own layout before any room is made: key (desktop|mobile),
// vw, top0 and bottom (the controller's box), right (its right edge), top (the title stack's top), osd (the top OSD's lower edge).
// Picks where the note goes and returns the lowest point the controller may start at (0: no room needed).
export function newsLid(g) {
  if (!el || !on) return 0;
  let pick = 'strip', place = null;
  if (g.key === 'desktop') {
    for (const m of ['card', 'compact']) {
      const [w, r, t] = SLOTS[m];
      if (g.vw - r - w < g.right + GAP) continue;
      setMode(m);
      const h = el.offsetHeight;
      if (t < g.osd + 16 || t + h > g.top - GAP || (m === 'compact' && h > 250)) continue;
      pick = m; place = { top: t }; break;
    }
  }
  setMode(pick);
  if (pick !== 'strip') { el.style.top = `${place.top}px`; return 0; }
  const top = Math.round(g.osd + 2);
  el.style.top = `${top}px`;
  return top + STRIP_H + 8;
}

function setMode(m) {
  if (mode === m) return;
  mode = m;
  el.classList.remove(...MODES.map(x => `nw-${x}`));
  el.classList.add(`nw-${m}`);
}

export function initNews() {
  initRows();
  el = document.getElementById('news');
  if (!el) return;
  const ver = el.dataset.ver;
  let seen = null;
  try { seen = localStorage.getItem(KEY); } catch { /* storage may be blocked */ }
  if (seen === ver) return;
  on = true;
  el.hidden = false; // laid out but not shown (visibility) until the intro is over, so its size can be measured
  el.classList.add('nw-strip');
  const home = document.getElementById('home');
  let timer = 0;
  const sync = () => {
    clearTimeout(timer);
    if (!on) return;
    if (home.classList.contains('done') && !home.classList.contains('intro')) timer = setTimeout(() => { if (on) el.classList.add('show'); }, SHOW_MS);
    else el.classList.remove('show');
  };
  new MutationObserver(sync).observe(home, { attributes: true, attributeFilter: ['class'] });
  sync();
  const remember = () => {
    on = false; clearTimeout(timer);
    try { localStorage.setItem(KEY, ver); } catch { /* storage may be blocked */ }
    el.classList.remove('show'); el.hidden = true;
  };
  const close = () => { remember(); document.querySelector('#home .hp-dl')?.focus(); };
  el.querySelector('.nw-x').addEventListener('click', close);
  el.querySelector('.nw-go').addEventListener('click', remember);
  el.addEventListener('keydown', e => { if (e.key === 'Escape') { e.stopPropagation(); close(); } });
}

// The section: the numbered rows swap the large picture (tabs on wide screens; phones read the stacked list instead).
function initRows() {
  const sec = document.getElementById('whats-new');
  if (!sec) return;
  const tabs = [...sec.querySelectorAll('.wn-tabs [role=tab]')], panels = [...sec.querySelectorAll('.wn-stage [role=tabpanel]')];
  if (!tabs.length) return;
  let cur = 0;
  const pick = (i, focus) => {
    cur = (i + tabs.length) % tabs.length;
    tabs.forEach((t, n) => { t.setAttribute('aria-selected', n === cur); t.tabIndex = n === cur ? 0 : -1; });
    panels.forEach((p, n) => { p.hidden = n !== cur; });
    if (focus) tabs[cur].focus();
  };
  tabs.forEach((t, i) => t.addEventListener('click', () => pick(i)));
  tabs[0].parentElement.addEventListener('keydown', e => {
    const d = { ArrowDown: 1, ArrowRight: 1, ArrowUp: -1, ArrowLeft: -1 }[e.key];
    if (d) { e.preventDefault(); pick(cur + d, true); }
    if (e.key === 'Home') { e.preventDefault(); pick(0, true); }
    if (e.key === 'End') { e.preventDefault(); pick(tabs.length - 1, true); }
  });
  pick(0);
}

