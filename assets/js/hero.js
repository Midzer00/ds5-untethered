// The hero rests on a still until the viewer plays the intro. Beats are fractions of its duration.
import { base } from './assets.js';
import { root, sstep, cine } from './core.js';
import { filmTime } from './fx.js';
import { newsLid } from './news.js';

const DEFAULTS = { release: 0.6, igniteStart: 0.6, igniteEnd: 0.8 };
// Where the controller rests in the film's frame: centre x, centre y and width as fractions of the frame (manifest: settleBox).
const SETTLE_BOX = { desktop: [0.5, 0.315, 0.4], mobile: [0.5, 0.27, 0.8] }, CTRL_ASPECT = 0.6;
// The film starts only once it can play through; if that takes longer than LOAD_LIMIT_MS it is skipped for the still.
const BEAT_MS = 350, LOAD_LIMIT_MS = 2500;
// Short phones: the smallest the resting controller is drawn before the stack's gaps close, and after (fractions of its size).
const FILM_MIN = 0.65, FILM_LAST = 0.5;

// Development only: ?proxy=1 plays the proxy film in assets/dev/hero-proxy/ with its events.json; the manifest is not changed.
async function withProxy(M) {
  if (new URLSearchParams(location.search).get('proxy') !== '1') return M;
  let j = {};
  try { j = await (await fetch(`${base}dev/hero-proxy/events.json`, { cache: 'no-cache' })).json(); } catch { /* defaults */ }
  const hero = {};
  for (const k of ['desktop', 'mobile']) {
    const p = `dev/hero-proxy/hero-${k}`;
    hero[k] = { ...M.hero[k], mp4: `${p}.mp4`, webm: null, types: { mp4: 'video/mp4' }, first: `${p}-first.webp`, last: `${p}-last.webp`,
      frames: j.frames || M.hero[k].frames, fps: j.fps || M.hero[k].fps, events: j.events || M.hero[k].events, w: 0, h: 0 };
  }
  return { ...M, hero };
}

export async function heroFilm(M) {
  M = await withProxy(M);
  const home = document.getElementById('home'), video = home.querySelector('.hero-video'), still = home.querySelector('.hero-still');
  const placeholder = home.querySelector('.hero-placeholder');
  const skip = document.getElementById('skip'), replay = document.getElementById('replay'), source = document.getElementById('source');
  let key = '', set = null, E = DEFAULTS, frac = 0, ready = false, started = false, playing = false, vfc = false, timer = 0, inView = true, past = false;

  const pick = () => (innerWidth <= 820 || innerWidth / innerHeight < 0.9 ? 'mobile' : 'desktop');
  const use = k => { key = k; set = M.hero[k]; E = { ...DEFAULTS, ...set.events }; E.settle ??= E.igniteEnd; placeTitle(); };
  const stack = home.querySelector('.hero-title'), osdTop = document.querySelector('.osd-top'), osdLow = document.querySelector('.osd-bottom');
  const phone = matchMedia('(max-width:860px)');
  // While the hero reaches below the screen (extra > 0), the bottom strip rides its lower edge until that edge scrolls into view.
  let extra = 0, drop = 0;
  const lowerStrip = () => {
    const d = Math.max(0, Math.round(extra - scrollY));
    if (d !== drop && osdLow) { drop = d; osdLow.style.transform = d ? `translateY(${d}px)` : ''; }
  };
  // Phones: the stack (name, line, release, pills) keeps its full size and ends clear of the bottom strip. When it does not fit
  // under the controller, the film rises and shrinks (to FILM_MIN), then the stack's gaps close and the film may shrink to
  // FILM_LAST; only then does the hero grow past the screen. Returns the stack's top.
  // lid: the What's new strip's lower edge (news.js); the controller then starts below it, moving down if it must.
  const fitPhone = (top0, bottom, room, lid = 0) => {
    const ceil = Math.max(Math.min(top0, osdEdge() + 8), lid), size = bottom - top0;
    // Where the controller's lower edge can go: k is its scale, end its new lower edge.
    const film = kmin => {
      const t = room - stack.offsetHeight - 28;
      if (t >= bottom && top0 >= ceil) return { k: 1, y: 0, end: bottom };
      if (t - size >= ceil) { const y = top0 < ceil ? ceil - top0 : t - bottom; return { k: 1, y, end: bottom + y }; }
      const k = Math.max(kmin, (t - ceil) / size);
      return { k, y: ceil - top0, end: ceil + k * size };
    };
    let f = film(FILM_MIN);
    if (f.end + 28 + stack.offsetHeight > room) { home.classList.add('squeeze'); f = film(FILM_LAST); }
    if (f.k < 1 || f.y) {
      home.classList.add('lift');
      home.style.setProperty('--film-o', `${top0.toFixed(1)}px`);
      home.style.setProperty('--film-y', `${f.y.toFixed(1)}px`);
      home.style.setProperty('--film-k', f.k.toFixed(4));
    }
    filmTop = top0 + f.y;
    const top = f.end + 28;
    extra = Math.max(0, Math.ceil(top + stack.offsetHeight - room));
    return top;
  };
  const osdEdge = () => (osdTop ? osdTop.getBoundingClientRect().bottom : 52);
  let filmTop = 0;
  // Phones: the stack also ends at least 12 px above the strip, however tall its text makes it.
  const roomFor = vh => {
    if (!phone.matches || !osdLow) return vh - 72;
    return Math.min(vh - 72, vh - osdLow.offsetHeight - (parseFloat(getComputedStyle(osdLow).bottom) || 0) - 12);
  };
  // The name sits under the controller's resting place, wherever the film's frame lands on this screen.
  const placeTitle = () => {
    if (!set) return;
    // A grown hero keeps its height while this measures (the page does not shrink under the reader); vh is the screen's part.
    const was = extra; extra = 0;
    home.classList.remove('tight', 'lift', 'squeeze');
    const fw = video.videoWidth || still.naturalWidth || set.w || 16, fh = video.videoHeight || still.naturalHeight || set.h || 9, vw = home.clientWidth, vh = home.clientHeight - was;
    const s = (getComputedStyle(video).objectFit === 'contain' ? Math.min : Math.max)(vw / fw, vh / fh), oy = (vh - fh * s) / 2;
    const [, cy, w] = set.settleBox || SETTLE_BOX[key], bottom = oy + (cy * fh + (w * fw * CTRL_ASPECT) / 2) * s;
    // The stack (name, buttons, hint) clears the controller and ends above the bottom OSD; if the screen is too short the hint's line goes first.
    const top0 = bottom - w * fw * CTRL_ASPECT * s, right = vw / 2 + (w * fw * s) / 2;
    filmTop = top0;
    const want = bottom + Math.max(52, vh * 0.06), room = roomFor(vh);
    let top = Math.min(want, room - stack.offsetHeight);
    if (top < bottom + 28) {
      home.classList.add('tight');
      // Desktop: the hint may reach into the strip's empty middle, as before. Phones: the pills span the strip, so they must clear it.
      if (!phone.matches) top = Math.max(bottom + 28, room - stack.offsetHeight);
      else if (bottom + 28 + stack.offsetHeight <= room) top = bottom + 28;
      else top = fitPhone(top0, bottom, room);
    }
    // The What's new note picks its place from this layout; a strip above the controller needs the film to start under it.
    const lid = newsLid({ key, vw, top0, bottom, right, top, osd: osdEdge() });
    if (lid > filmTop) {
      extra = 0; home.classList.remove('lift', 'squeeze'); home.classList.add('tight');
      top = fitPhone(top0, bottom, room, lid);
    }
    home.style.setProperty('--title-top', `${Math.round(top)}px`);
    if (extra !== was) { home.classList.toggle('grow', extra > 0); if (extra) home.style.height = `calc(max(100svh, 560px) + ${extra}px)`; else home.style.removeProperty('height'); }
    lowerStrip();
  };
  // Phones get H.264 first (hardware decoding, same size); on desktop the VP9 file is about a fifth smaller.
  const sources = () => (key === 'mobile' ? ['mp4', 'webm'] : ['webm', 'mp4'])
    .map(f => ({ src: set[f], type: set.types?.[f] || `video/${f}` }))
    .filter(s => s.src && video.canPlayType(s.type))
    .sort((a, b) => (video.canPlayType(b.type) === 'probably') - (video.canPlayType(a.type) === 'probably'));
  // Stops a film that will not be shown from downloading further.
  const unload = () => { ready = false; video.removeAttribute('poster'); video.replaceChildren(); video.load(); };
  const status = () => {
    const usb = !past && frac < E.release;
    if (source) { const t = source.dataset[usb ? 'on' : 'off']; if (source.textContent !== t) source.textContent = t; }
    root.classList.toggle('usb', usb);
  };
  const render = () => {
    status();
    filmTime(frac * set.frames / set.fps);
    home.style.setProperty('--ig', sstep(E.igniteStart, E.igniteEnd, frac).toFixed(3));
    const end = frac >= 1 ? 1 : 0; // at rest both are shown, whatever the film's timing
    const t1 = Math.max(end, sstep(E.settle, E.settle + 0.05, frac));
    home.style.setProperty('--t1', t1.toFixed(3));
    home.classList.toggle('titles-off', t1 < 0.5); // the buttons can only be clicked once they show
    home.style.setProperty('--t2', Math.max(end, sstep(E.settle + 0.06, E.settle + 0.12, frac)).toFixed(3));
  };
  // The still replaces the film once it is decoded, so a skip never shows an empty frame.
  const showStill = drop => {
    const want = base + set.last; still.src = want;
    still.decode().catch(() => {}).finally(() => { if (still.src === want && home.classList.contains('done')) { still.hidden = false; video.hidden = true; placeholder.hidden = true; if (drop) unload(); } });
  };
  // Rests on the last frame: the film's own, or the still when the film is skipped or cannot play.
  const finish = (useStill, drop) => {
    clearTimeout(timer); playing = false; started = false; video.pause();
    frac = 1; render();
    home.classList.remove('intro'); home.classList.add('done'); root.classList.remove('intro-on');
    if (useStill) showStill(drop);
  };
  const watch = () => {
    if (vfc || !video.requestVideoFrameCallback || video.paused || !playing) return;
    vfc = true;
    video.requestVideoFrameCallback((now, meta) => { vfc = false; if (playing && video.duration > 0) { frac = Math.min(1, meta.mediaTime / video.duration); render(); } watch(); });
  };
  const sync = () => {
    if (!started) return;
    if (inView && !document.hidden) { playing = true; video.play()?.then(watch).catch(e => { if (e.name !== 'AbortError') finish(true, true); }); } else video.pause();
  };
  const load = () => {
    video.poster = base + set.first;
    video.preload = 'auto';
    video.replaceChildren();
    const list = sources(), giveUp = () => { if (!ready) finish(true, true); };
    if (!list.length) { finish(true); return; }
    list.forEach(({ src, type }, i) => {
      const s = document.createElement('source'); s.src = base + src; s.type = type;
      if (i === list.length - 1) s.addEventListener('error', giveUp);
      video.appendChild(s);
    });
    video.load();
    timer = setTimeout(giveUp, LOAD_LIMIT_MS);
  };
  const intro = () => {
    home.classList.remove('done'); home.classList.add('intro'); root.classList.add('intro-on');
    placeholder.hidden = true; still.hidden = true; video.hidden = false; frac = 0; render();
    if (ready) { video.currentTime = 0; started = true; sync(); } else load();
  };

  use(pick());
  video.muted = true; video.defaultMuted = true; video.playsInline = true;
  // A backdrop, not a player: no picture-in-picture, casting or full-screen overlays from the browser.
  video.disablePictureInPicture = true; video.disableRemotePlayback = true; video.controls = false;
  // Ready when the browser expects to play to the end without stalling, or the whole film is already buffered; until then the first frame shows.
  const buffered = () => {
    const b = video.buffered, d = video.duration;
    if (!(d > 0) || video.readyState < 2) return false;
    for (let i = 0; i < b.length; i++) if (b.start(i) <= 0.1 && b.end(i) >= d - 0.1) return true;
    return false;
  };
  const onReady = () => {
    if (ready || !video.currentSrc) return;
    ready = true; clearTimeout(timer);
    if (home.classList.contains('intro')) timer = setTimeout(() => { started = true; sync(); }, BEAT_MS);
  };
  video.addEventListener('canplaythrough', onReady);
  for (const e of ['progress', 'loadeddata']) video.addEventListener(e, () => { if (buffered()) onReady(); });
  video.addEventListener('timeupdate', () => { if (playing && video.duration > 0) { frac = Math.min(1, video.currentTime / video.duration); render(); } });
  video.addEventListener('play', watch);
  video.addEventListener('loadedmetadata', placeTitle);
  still.addEventListener('load', placeTitle);
  document.fonts?.ready.then(placeTitle);
  video.addEventListener('ended', () => finish(false));
  document.addEventListener('visibilitychange', sync);
  new IntersectionObserver(([e]) => { inView = e.isIntersecting; sync(); }, { threshold: 0.2 }).observe(home);
  new IntersectionObserver(([e]) => home.classList.toggle('away', !e.isIntersecting)).observe(home);
  const onScroll = () => { const p = scrollY > innerHeight * 0.5; if (p !== past) { past = p; status(); } if (extra || drop) lowerStrip(); };
  addEventListener('scroll', onScroll, { passive: true });
  skip.addEventListener('click', () => { replay.focus({ preventScroll: true }); finish(true); });
  replay.addEventListener('click', () => { if (cine) { scrollTo(0, 0); intro(); skip.focus({ preventScroll: true }); } });
  addEventListener('resize', () => {
    placeTitle();
    if (pick() === key) return;
    use(pick()); ready = false;
    if (home.classList.contains('done')) showStill(); else { started = false; clearTimeout(timer); load(); }
  });

  onScroll();
  finish(true);
}
