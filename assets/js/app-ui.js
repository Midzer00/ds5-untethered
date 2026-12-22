// Live previews of the app's own UI, built from assets/app-ui/labels.json (generated from the app's sources by
// site-yeni/tools/extract_app_ui.py). Every control is a real button or input; changes bubble as "au:change" events.
import { base } from './assets.js';
import { lang } from './core.js';

let L = {}, PRESETS = [], ICONS = {}, NAV = {}, WEIGHT = 1.6;
export const T = k => L[k] ?? k;
export const presets = () => PRESETS;

export async function loadUi() {
  try {
    const r = await fetch(`${base}app-ui/labels.json`, { cache: 'no-cache' });
    const j = await r.json();
    L = j[lang] || j.en; PRESETS = j.presets || []; ICONS = j.icons || {}; NAV = j.navIcons || {}; WEIGHT = j.iconWeight || 1.6;
    return true;
  } catch { return false; }
}

const SVG = 'http://www.w3.org/2000/svg';
export function h(tag, cls, attrs = {}, kids = []) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  for (const [k, v] of Object.entries(attrs)) if (v !== undefined && v !== null) e.setAttribute(k, v);
  for (const k of [].concat(kids)) if (k !== null && k !== undefined) e.append(k);
  return e;
}
export function icon(name, cls = '') {
  const s = document.createElementNS(SVG, 'svg');
  s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('class', `au-ic ${cls}`.trim()); s.setAttribute('aria-hidden', 'true');
  const p = document.createElementNS(SVG, 'path');
  p.setAttribute('d', ICONS[name] || name); p.setAttribute('stroke-width', WEIGHT);
  s.append(p);
  return s;
}
const chevron = () => { const s = icon('M6.5,9.5 L12,15 L17.5,9.5'); s.classList.add('au-chev'); return s; };
export const still = el => { el.inert = true; el.classList.add('au-still'); return el; };
const emit = (el, key, value) => el.dispatchEvent(new CustomEvent('au:change', { bubbles: true, detail: { key, value } }));
export const pct = v => (lang === 'tr' ? `%${Math.round(v)}` : `${Math.round(v)}%`);

// Segmented choice: radio buttons in one track.
export function seg(key, items, index, label) {
  const el = h('div', 'au-seg', { role: 'radiogroup', 'aria-label': label });
  const btns = items.map((t, i) => h('button', '', { type: 'button', role: 'radio' }, t));
  const set = (i, user) => {
    btns.forEach((b, n) => { b.setAttribute('aria-checked', n === i); b.tabIndex = n === i ? 0 : -1; });
    el.value = i; if (user) emit(el, key, i);
  };
  btns.forEach((b, i) => {
    b.addEventListener('click', () => set(i, true));
    b.addEventListener('keydown', e => {
      const d = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }[e.key]; if (!d) return;
      e.preventDefault(); const n = (el.value + d + btns.length) % btns.length; set(n, true); btns[n].focus();
    });
  });
  el.append(...btns); el.set = set; set(index);
  return el;
}

// Picker: a button with the chosen text; with options it opens a list above itself (as in the Overview).
export function combo(key, text, { iconName, options, index = 0, label } = {}) {
  const wrap = h('div', 'au-combo-wrap');
  const btn = h('button', 'au-combo', { type: 'button', 'aria-label': label, 'aria-haspopup': options ? 'listbox' : null, 'aria-expanded': options ? 'false' : null });
  const txt = h('span', '', {}, text);
  btn.append(...(iconName ? [icon(iconName)] : []), txt, chevron());
  wrap.append(btn); wrap.button = btn;
  if (!options) return wrap;
  const pop = h('div', 'au-pop', { role: 'listbox', 'aria-label': label });
  const opts = options.map((o, i) => h('button', '', { type: 'button', role: 'option', tabindex: '-1' }, o));
  pop.append(...opts); wrap.append(pop); wrap.pop = pop; wrap.options = opts;
  wrap.open = (o, user) => { pop.classList.toggle('open', o); btn.setAttribute('aria-expanded', o); if (o && user) opts[wrap.value]?.focus({ preventScroll: true }); };
  wrap.select = (i, user) => {
    wrap.value = i; txt.textContent = options[i];
    opts.forEach((b, n) => b.setAttribute('aria-selected', n === i));
    if (user) { wrap.open(false); btn.focus({ preventScroll: true }); emit(wrap, key, i); }
  };
  btn.addEventListener('click', () => wrap.open(!pop.classList.contains('open'), true));
  opts.forEach((b, i) => b.addEventListener('click', () => wrap.select(i, true)));
  pop.addEventListener('keydown', e => {
    const d = { ArrowDown: 1, ArrowUp: -1 }[e.key], cur = opts.indexOf(document.activeElement);
    if (d) { e.preventDefault(); opts[(cur + d + opts.length) % opts.length].focus(); }
    if (e.key === 'Escape') { wrap.open(false); btn.focus(); }
  });
  wrap.select(index);
  return wrap;
}

// Quick toggle tile.
export function tile(key, iconName, label, on, { more, cls = '' } = {}) {
  const b = h('button', `au-tile ${cls}`.trim(), { type: 'button', 'aria-pressed': on, 'aria-label': label });
  const state = h('span', 'au-tile-state');
  b.append(icon(iconName), h('span', 'au-tile-text', {}, [h('span', 'au-tile-label', {}, label), state]));
  if (more) { b.append(h('span', 'au-tile-more', {}, icon('ChevronRight', 'sm'))); b.querySelector('.au-tile-text').style.marginRight = '30px'; }
  b.set = (v, user) => { b.on = v; b.setAttribute('aria-pressed', v); state.textContent = T(v ? 'on' : 'off'); if (user) emit(b, key, v); };
  b.addEventListener('click', () => b.set(!b.on, true));
  b.set(on);
  return b;
}

export function slider(key, label, value, max, fmt = pct) {
  const ctl = h('div', 'au-ctl wide');
  const input = h('input', 'au-slider', { type: 'range', min: 0, max, step: 1, value, 'aria-label': label });
  const out = h('span', 'au-value');
  const paint = () => { input.style.setProperty('--p', `${(input.value / max) * 100}%`); out.textContent = fmt(+input.value); };
  input.addEventListener('input', () => { paint(); emit(input, key, +input.value); });
  ctl.append(input, out); ctl.input = input;
  ctl.set = v => { input.value = v; paint(); };
  paint();
  return ctl;
}

export function toggle(key, label, on) {
  const b = h('button', 'au-switch', { type: 'button', role: 'switch', 'aria-checked': on, 'aria-label': label });
  b.set = (v, user) => { b.on = v; b.setAttribute('aria-checked', v); if (user) emit(b, key, v); };
  b.addEventListener('click', () => b.set(!b.on, true));
  b.set(on);
  return b;
}

function chips(key, items, index, label) {
  const el = h('div', 'au-ctl wrap', { role: 'radiogroup', 'aria-label': label });
  const btns = items.map(t => h('button', 'au-chip', { type: 'button', role: 'radio' }, t));
  el.set = (i, user) => { btns.forEach((b, n) => b.setAttribute('aria-checked', n === i)); el.value = i; if (user) emit(el, key, i); };
  btns.forEach((b, i) => b.addEventListener('click', () => el.set(i, true)));
  el.append(...btns); el.set(index);
  return el;
}

const srow = (title, note, control, tag) => h('div', 'au-srow', {}, [
  h('div', 'au-srow-text', {}, [h('div', 'au-srow-title', {}, [h('span', '', {}, title), tag ? h('span', 'au-tag', {}, tag) : null]), note ? h('span', 'au-note', {}, note) : null]),
  control,
]);
const qrow = (iconName, label, control) => h('div', 'au-qrow', {}, [icon(iconName), h('span', 'au-label', {}, label), control]);
const cardHead = (iconName, title, note) => h('div', 'au-card-head', { style: 'margin-bottom:4px' }, [
  h('div', '', { style: 'display:flex;align-items:center;gap:8px' }, [iconName ? icon(iconName, 'accent') : null, h('span', 'au-h2', {}, title)]),
  note ? h('p', 'au-caption', { style: 'margin-top:2px' }, note) : null,
]);

// ---- Overview (0.2.8): header, Quick Settings, toast ----------------------------------------------------------------------
// A level as the app draws it: track, fill and thumb. It only shows a value: the window is never used, see scene-mouse.js.
function level(value, max = 100, stepped) {
  const bar = h('span', 'au-lvl', {}, [h('i', 'au-lvl-fill'), h('i', 'au-lvl-thumb')]), out = h('span', 'au-lvl-val');
  const el = h('div', `au-level${stepped ? ' stepped' : ''}`, {}, stepped ? [icon('Minus', 'sm'), bar, icon('Plus', 'sm'), out] : [bar, out]);
  el.set = v => { bar.style.setProperty('--p', v / max); out.textContent = pct(v); };
  el.set(value);
  return el;
}
export function overview() {
  const back = h('button', 'au-btn lg', { type: 'button', 'data-au': 'back' }, [icon('Gamepad', 'accent'), T('backToGame')]);
  const head = h('div', 'au-head', {}, [
    h('div', 'au-head-title', {}, [h('span', 'au-h1', {}, T('overview')), h('span', 'au-body', {}, T('running'))]),
    back,
    still(h('button', 'au-btn lg', { type: 'button' }, [icon('Cross', 'accent'), T('closeGame')])),
    still(h('button', 'au-btn lg', { type: 'button' }, [icon('Power', 'accent'), T('turnOffController')])),
  ]);
  const P = {
    lowPower: tile('lowPower', 'Leaf', T('lowPower'), false, { cls: 'wide' }),
    mouse: tile('mouse', 'Mouse', T('mouseMode'), false),
    shortcuts: tile('shortcuts', 'Shortcut', T('shortcuts'), true, { more: true }),
    padType: still(combo('padType', T('automatic'), { label: T('controllerType') })),
    haptics: level(PROFILES[0].haptics, 300),
    trigger: level(PROFILES[0].trigger),
    light: level(80),
    profile: combo('profile', T('default'), { options: [T('default'), ...profileNames()], index: 0, label: T('profile') }),
  };
  // A profile brings its own strengths, as in the app
  P.useProfile = i => { P.profile.select(i); P.haptics.set(PROFILES[i].haptics); P.trigger.set(PROFILES[i].trigger); };
  const card = h('div', 'au-panel au-quick', {}, [
    h('div', 'au-quick-top', {}, [h('span', 'au-h2', {}, T('quickSettings')), still(h('button', 'au-link', { type: 'button' }, T('advanced')))]),
    h('div', 'au-tiles', {}, [P.lowPower, P.mouse, P.shortcuts]),
    h('div', 'au-qrows', {}, [
      qrow('Gamepad', T('controllerType'), P.padType),
      qrow('Haptics', T('hapticsStrength'), P.haptics),
      qrow('Trigger', T('triggerStrength'), P.trigger),
      qrow('Light', T('light'), P.light),
      qrow('Profile', T('profile'), P.profile),
    ]),
  ]);
  return { head, card, back, P };
}
// Example strengths of the example profiles: Default, Racing, Relaxed (light haptics and triggers, as in the Profiles section)
const PROFILES = [{ haptics: 150, trigger: 100 }, { haptics: 200, trigger: 100 }, { haptics: 80, trigger: 40 }];
// Example profile names, the same ones as the Profiles section of the site
function profileNames() { return lang === 'tr' ? ['Yarış', 'Rahat'] : ['Racing', 'Relaxed']; }

const MARK = () => {
  const s = document.createElementNS(SVG, 'svg'); s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('aria-hidden', 'true');
  s.innerHTML = '<circle cx="12" cy="12" r="7.5" fill="none" stroke="currentColor" stroke-width="3"/><path d="M19.5 2.5 4.5 21.5" stroke="currentColor" stroke-width="2.6"/>';
  return s;
};
export function toast(base) {
  // As the app draws it: its icon and name, a close cross, then its controller picture beside the title and the body
  const title = h('div', 'au-toast-title'), text = h('div', 'au-toast-text'), art = `${base}app-ui/img/controller-028.webp`;
  const el = h('div', 'au au-toast', { role: 'status' }, [
    h('div', 'au-toast-head', {}, [h('img', 'au-toast-icon', { src: `${base}app-ui/img/icon.webp`, alt: '' }), h('span', 'au-toast-name', {}, T('appName')), h('span', 'au-toast-x', { 'aria-hidden': 'true' }, icon('M7,7 L17,17 M17,7 L7,17', 'sm'))]),
    h('div', 'au-toast-body', {}, [h('img', 'au-toast-art', { src: art, alt: '' }), h('div', '', { style: 'min-width:0' }, [title, text])]),
  ]);
  el.show = on => { title.textContent = T(on ? 'mouseOnTitle' : 'mouseOffTitle'); text.textContent = T(on ? 'mouseOnBody' : 'mouseOffBody'); };
  el.show(true);
  return el;
}

// ---- Feature cards -----------------------------------------------------------------------------------------------------
export function card(name) {
  const C = {};
  let el;
  if (name === 'effects') {
    C.haptics = slider('gameHaptics', T('gameHaptics'), 150, 200);
    C.trigger = slider('triggerStrength', T('triggerStrength'), 100, 100);
    el = h('div', 'au-panel', {}, [cardHead('Haptics', T('gameEffects'), T('gameEffectsNote')),
      srow(T('gameHaptics'), T('gameHapticsNote'), C.haptics), h('div', 'au-divider'), srow(T('triggerStrength'), T('triggerStrengthNote'), C.trigger)]);
  } else if (name === 'trigger') {
    C.trigger = slider('triggerStrength', T('triggerStrength'), 100, 100);
    el = h('div', 'au-panel', { style: 'padding-top:6px;padding-bottom:6px' }, [srow(T('triggerStrength'), T('triggerStrengthNote'), C.trigger)]);
  } else if (name === 'xbox') {
    C.xbox = toggle('xboxRumble', T('xboxRumble'), false);
    el = h('div', '', {}, [h('p', 'au-section', {}, T('triggers')),
      h('div', 'au-panel', { style: 'padding-top:4px;padding-bottom:4px' }, [srow(T('xboxRumble'), T('xboxRumbleNote'), h('div', 'au-ctl', {}, C.xbox), T('experimental'))])]);
  } else if (name === 'classic') {
    C.rumble = slider('rumble', T('rumble'), 100, 200);
    C.feel = chips('rumbleFeel', [T('soft'), T('punchy')], 0, T('rumbleFeel'));
    el = h('div', 'au-panel', {}, [cardHead('Haptics', T('classicRumble'), T('classicRumbleNote')),
      srow(T('rumble'), T('rumbleNote'), C.rumble), h('div', 'au-divider'), srow(T('rumbleFeel'), T('rumbleFeelNote'), C.feel)]);
  } else if (name === 'light') {
    const name0 = h('span', 'au-body');
    const sw = h('div', 'au-swatches', { role: 'radiogroup', 'aria-label': T('lightbarColour') });
    const btns = PRESETS.map(p => h('button', 'au-swatch', { type: 'button', role: 'radio', 'aria-label': p.name[lang] || p.name.en }, h('i', '', { style: `background:${p.rgb}` })));
    sw.set = (i, user) => {
      btns.forEach((b, n) => { b.setAttribute('aria-checked', n === i); b.tabIndex = n === i ? 0 : -1; });
      name0.textContent = PRESETS[i].name[lang] || PRESETS[i].name.en; sw.value = i;
      if (user) emit(sw, 'colour', i);
    };
    btns.forEach((b, i) => {
      b.addEventListener('click', () => sw.set(i, true));
      b.addEventListener('keydown', e => { const d = { ArrowRight: 1, ArrowLeft: -1 }[e.key]; if (!d) return; e.preventDefault(); const n = (sw.value + d + btns.length) % btns.length; sw.set(n, true); btns[n].focus(); });
    });
    sw.append(...btns); sw.set(0); C.swatches = sw;
    el = h('div', 'au-panel', {}, [
      h('div', 'au-srow', { style: 'min-height:40px' }, [h('span', 'au-h2', {}, T('lightMode')), h('div', 'au-ctl', { style: 'width:200px' }, still(combo('lightMode', T('static'), { label: T('lightMode') })))]),
      h('p', 'au-body', { style: 'margin:6px 0 14px' }, T('staticNote')), h('div', 'au-divider'),
      h('div', '', { style: 'display:flex;justify-content:space-between;align-items:baseline;margin:14px 0 10px' }, [h('span', 'au-h2', {}, T('lightbarColour')), name0]),
      sw,
    ]);
  } else if (name === 'audio') {
    C.speaker = tile('speaker', 'Speaker', T('speaker'), true);
    C.mic = tile('mic', 'Microphone', T('microphone'), true);
    C.micButton = seg('micButton', [T('mute'), T('turnOff')], 1, T('micButton'));
    el = h('div', 'au-panel au-quick', { style: 'width:auto' }, [h('div', 'au-tiles', {}, [C.speaker, C.mic]), h('div', 'au-qgap'),
      still(combo('micDevice', T('controllerMic'), { iconName: 'Microphone', label: T('microphone') })), h('div', 'au-qgap'), qrow('MicButton', T('micButton'), C.micButton)]);
  } else if (name === 'rightClick') {
    C.rc = seg('rightClick', [T('rcOff'), T('rcRightSide'), T('rcTwoFingers')], 0, T('rightClick'));
    el = h('div', 'au-panel', { style: 'padding:4px 14px' }, [h('div', 'au-srow', { style: 'min-height:44px' }, [h('span', '', {}, T('rightClick')), h('div', 'au-ctl', { style: 'width:240px' }, C.rc)])]);
    C.rc.style.width = '100%';
  }
  el.classList.add('au');
  return { el, C };
}

// ---- The whole Overview window (1280 x 720 app px, the app at its 16:9 size) ---------------------------------------------
const svg = (viewBox, cls, inner) => {
  const s = document.createElementNS(SVG, 'svg'); s.setAttribute('viewBox', viewBox); s.setAttribute('class', cls); s.setAttribute('aria-hidden', 'true');
  s.innerHTML = inner;
  return s;
};
const CHARGE = 82;
const battery = () => svg('0 0 22 11', 'au-batt', `<rect x=".75" y=".75" width="18.5" height="9.5" rx="2.5" fill="none" stroke="currentColor" stroke-width="1.3"/><rect x="20.2" y="3.5" width="1.4" height="4" rx=".6" fill="currentColor"/><rect x="2.6" y="2.6" width="${(14.8 * CHARGE / 100).toFixed(1)}" height="5.8" rx="1.2" fill="currentColor"/>`);
// The delay chart, read off the app's own picture: the worst and the typical delay of the last minute, px above the base line
const WORST = [22, 26.8, 24.4, 30.4, 29.2, 29.2, 31.6, 36.8, 36.4, 33.2, 31.6, 31.6, 28, 25.2, 26.8, 23.6, 23.6, 24.8, 30.4, 30, 34, 34.8, 34.4, 34.8, 33.6, 31.6, 30, 28.8, 26.4, 24.8, 24, 24.4, 25.2, 28, 32.8, 33.2, 35.2, 36, 33.2, 30.8, 30, 30, 28, 25.6, 26.8, 24.8, 26.4, 28.4, 30, 29.2, 34.4, 32.4, 36, 31.2, 33.4, 32, 30, 27.6, 21.2, 23.6, 24.8];
const TYPICAL = [9.6, 9.6, 9.6, 12, 11.2, 12.4, 12.8, 13.6, 13.6, 14, 12, 12, 11.2, 9.6, 9.6, 8.8, 10.4, 10.4, 10.4, 11.2, 13.6, 13.6, 13.6, 12.8, 12, 12, 12, 10.4, 9.2, 8.8, 9.6, 10.4, 10, 10.4, 12.4, 13.6, 13.6, 13.6, 13.2, 12, 11.2, 11.2, 9.6, 9.6, 10.4, 10.4, 10.8, 11.2, 11.2, 12, 12.8, 12.8, 14.4, 14, 11.6, 10.8, 11.2, 10, 8.8, 8.4, 8.8];
function graph() {
  const line = v => v.map((y, i) => `${(i * 400 / (v.length - 1)).toFixed(1)},${(104 - y).toFixed(1)}`).join(' ');
  return svg('0 0 400 105', 'au-graph', `<polygon points="0,104 ${line(WORST)} 400,104" class="g-f"/><line x1="0" y1="104.5" x2="400" y2="104.5" class="g-l"/><polyline points="${line(TYPICAL)}" class="g-t"/><polyline points="${line(WORST)}" class="g-w"/>`);
}
// The link's quality: a half ring of three pieces (QualityGauge: 52 degrees each, 12 between them)
function gauge() {
  const at = d => { const a = d * Math.PI / 180; return `${(38 - 35.5 * Math.cos(a)).toFixed(2)} ${(38 - 35.5 * Math.sin(a)).toFixed(2)}`; };
  return svg('0 0 76 41', 'au-gauge', [0, 64, 128].map(d => `<path d="M${at(d)}A35.5 35.5 0 0 1 ${at(d + 52)}"/>`).join(''));
}
const levelRow = (iconName, value) => h('div', 'au-levelrow', {}, [h('span', 'au-lvl-icon', {}, icon(iconName)), level(value, 100, true)]);
const device = (iconName, text) => still(combo('device', text, { iconName }));

export function overviewWindow(base) {
  const O = overview(), art = `${base}app-ui/img/controller-028.webp`, line = h('div', 'au-caption'), use = O.P.useProfile;
  O.P.useProfile = i => { use(i); line.textContent = `${T('profile')} · ${O.P.profile.options[i].textContent}`; };
  O.P.useProfile(0);
  const navKeys = [['Overview', 'navOverview'], ['SupportedGames', 'navGames'], ['Controller', 'navController'], ['Light', 'navLight'], ['Settings', 'navSettings']];
  const nav = h('div', 'au-nav', {}, navKeys.map(([ic, k], i) => still(h('div', `au-navitem${i ? '' : ' sel'}`, {}, [icon(NAV[ic] || ic), h('span', '', {}, T(k))]))));
  const charge = () => h('div', 'au-dev-row', {}, [battery(), h('span', '', {}, pct(CHARGE))]);
  const side = h('aside', 'au-side', {}, [
    h('img', 'au-logo', { src: `${base}app-ui/img/logo.webp`, alt: '' }),
    nav,
    h('div', 'au-side-foot', {}, [
      h('div', 'au-pills', {}, [still(h('span', 'au-pill support', {}, [icon('Heart'), T('support')])), still(h('span', 'au-pill star', {}, [icon('Star'), T('star')]))]),
      h('div', 'au-panel au-dev', {}, [
        h('div', 'au-dev-top', {}, [h('img', 'au-dev-art', { src: art, alt: '' }),
          h('div', '', {}, [h('div', 'au-dev-name', {}, ['DS5', icon('Pencil', 'sm')]), charge()])]),
        h('div', 'au-dev-link', {}, [icon('Bluetooth', 'sm accent'), 'Bluetooth']),
        h('div', 'au-divider'),
        h('div', 'au-dev-row sp', {}, [h('span', '', {}, T('virtualController')), h('span', 'on', {}, T('on'))]),
        h('div', 'au-dev-row', {}, T('gameSees')),
        line,
      ]),
    ]),
  ]);
  const hero = h('div', 'au-panel au-hero', {}, [
    h('img', 'au-hero-art', { src: art, alt: '' }),
    h('div', 'au-hero-text', {}, [h('div', 'au-hero-name', {}, 'DS5'), charge(), h('div', 'au-hero-sees', {}, T('gameSees'))]),
    h('div', 'au-hero-link', {}, [icon('Bluetooth', 'sm accent'), T('connected')]),
  ]);
  const slot = h('div', 'au-slot', {}, [
    svg('0 0 486 135', 'au-slot-edge', '<rect x=".5" y=".5" width="485" height="134" rx="11.5"/>'),
    icon('Gamepad'), h('span', '', {}, T('placeholder')),
  ]);
  const live = h('div', 'au-panel au-now-live', {}, [
    h('div', 'au-delay', {}, [h('div', '', {}, [h('div', 'au-delay-num', {}, T('delay')), h('div', 'au-caption', {}, T('delayLine'))]),
      h('div', 'au-quality', {}, [gauge(), h('span', '', {}, T('good'))])]),
    h('div', 'au-chart', {}, [graph(), h('span', 'au-chart-top', {}, '10 ms')]),
    h('div', 'au-sound', {}, [
      h('div', 'au-levels', {}, [levelRow('Speaker', 45), levelRow('GamepadSound', 80), levelRow('Microphone', 60)]),
      h('span', 'au-mixer', {}, icon('Mixer')),
    ]),
    h('div', 'au-devices', {}, [device('Speaker', T('speakers')), device('Microphone', T('controller'))]),
    h('div', 'au-micline', {}, [icon('MicButton'), seg('micButton', [T('mute'), T('turnOff')], 1, T('micButton')), h('span', 'au-miclight', {}, icon('MicLed'))]),
  ]);
  const content = h('div', 'au-content', {}, [O.head, h('div', 'au-cards', {}, [hero, slot, live, O.card])]);
  const el = h('div', 'au au-window au-now', { role: 'group' }, [side, h('div', 'au-hair'), content]);
  return { el, O };
}
