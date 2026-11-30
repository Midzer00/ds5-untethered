(function () {
  'use strict';

  const SITE_BASE = '../../assets/';
  const MONO = '"Cascadia Mono", Consolas, "Liberation Mono", monospace';

  const clamp = (v, a = 0, b = 1) => Math.min(b, Math.max(a, v));
  const lerp = (a, b, t) => a + (b - a) * t;
  const sstep = (a, b, v) => { const t = clamp((v - a) / (b - a)); return t * t * (3 - 2 * t); };
  const pulse = (v, c, w) => { const d = Math.abs(v - c) / w; return d >= 1 ? 0 : 0.5 + 0.5 * Math.cos(Math.PI * d); };

  // Sabit RGB tablosu (file:// protokolünde getImageData hatası vermemesi için)
  const RGB = {
    '--raven': '10,5,6',
    '--paper': '244,239,233',
    '--mute': '178,168,166',
    '--powder': '182,221,243',
    '--powder-deep': '127,182,217',
    '--powder-core': '234,246,253',
    '--poppy': '227,10,31',
    '--led-blue': '127,182,217',
    '#2F6BFF': '47,107,255',
    '#FF3B3B': '255,59,59',
    '#2FD27A': '47,210,122',
    '#9B5CFF': '155,92,255',
    '#FF8A2F': '255,138,47',
    '#F2F2F2': '242,242,242',
  };
  function col(token, a = 1) {
    const c = RGB[token] || '182,221,243';
    return `rgba(${c},${a})`;
  }

  function fit(canvas, cap = 2) {
    const w = canvas.clientWidth;
    const h = canvas.clientHeight;
    const dpr = Math.min(window.devicePixelRatio || 1, cap);
    const bw = Math.max(1, Math.round(w * dpr));
    const bh = Math.max(1, Math.round(h * dpr));
    if (canvas.width !== bw || canvas.height !== bh) {
      canvas.width = bw;
      canvas.height = bh;
    }
    const ctx = canvas.getContext('2d');
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    return { ctx, w, h, dpr };
  }

  // Manifest ve önceden hesaplanmış maske kutuları (file:// uyumlu)
  const STAGE = {
    file: 'img/stage.webp',
    w: 2000,
    h: 1190,
    masks: {
      strip: 'img/stage-mask-strip.webp',
      player: 'img/stage-mask-player.webp',
      touchpad: 'img/stage-mask-touchpad.webp',
      'grip-left': 'img/stage-mask-grip-left.webp',
      'grip-right': 'img/stage-mask-grip-right.webp',
      triggers: 'img/stage-mask-triggers.webp',
      mic: 'img/stage-mask-mic.webp',
      speaker: 'img/stage-mask-speaker.webp',
      ps: 'img/stage-mask-ps.webp',
    },
    bboxes: {
      strip: [520, 224, 952, 456],
      player: [992, 680, 16, 8],
      touchpad: [544, 200, 912, 464],
      'grip-left': [80, 672, 456, 440],
      'grip-right': [1464, 672, 456, 440],
      triggers: [200, 80, 1600, 136],
      mic: [952, 880, 88, 16],
      speaker: [896, 704, 208, 48],
      ps: [944, 768, 112, 96],
    },
    touchSurface: [544, 196, 910, 466],
    gripLeft: [0.14601 * 2000, 0.7417 * 1190],
    gripRight: [0.85294 * 2000, 0.74253 * 1190],
    triggerLeft: [0.18402 * 2000, 0.1539 * 1190],
    triggerRight: [0.81621 * 2000, 0.15467 * 1190],
    speaker: [0.49976 * 2000, 0.60904 * 1190],
    mute: [0.49922 * 2000, 0.74382 * 1190],
    ps: [0.49953 * 2000, 0.68568 * 1190, 2000 * 0.028],
    hot: [
      { id: 'gripLeft', x: 0.14601 * 2000, y: 0.7417 * 1190, f: 'haptics' },
      { id: 'gripRight', x: 0.85294 * 2000, y: 0.74253 * 1190, f: 'haptics' },
      { id: 'triggerLeft', x: 0.18402 * 2000, y: 0.1539 * 1190, f: 'triggers' },
      { id: 'triggerRight', x: 0.81621 * 2000, y: 0.15467 * 1190, f: 'xbox' },
      { id: 'strip', x: 0.695 * 2000, y: 0.45504 * 1190, f: 'light' },
      { id: 'speaker', x: 0.49976 * 2000, y: 0.60904 * 1190, f: 'audio' },
      { id: 'mic', x: 0.49922 * 2000, y: 0.74382 * 1190, f: 'audio' },
    ],
  };

  const TV_CFG = {
    file: 'img/tv-dark.webp',
    reflection: 'img/tv-reflection.webp',
    w: 2000,
    h: 1362,
    screenQuad: [[0.06627, 0.09724], [0.93373, 0.09724], [0.93373, 0.8133], [0.06627, 0.8133]],
    screenCornerRadius: 0.03509,
    indicator: [0.89458, 0.8796],
  };

  // Türkçe Arayüz Etiketleri & İkonlar
  const L = {
    overview: 'Genel Bakış', running: 'Çalışıyor · Oyun', game: 'Oyun',
    backToGame: 'Oyuna Dön', turnOffController: 'Kumandayı Kapat',
    quickSettings: 'Hızlı Ayarlar', advanced: 'Gelişmiş Ayarlar ›',
    lowPower: 'Düşük Güç', on: 'Açık', off: 'Kapalı', mouseMode: 'Fare Modu',
    shortcuts: 'Kısayollar', speaker: 'Hoparlör', microphone: 'Mikrofon',
    controllerMic: 'Kumanda Mikrofonu', micButton: 'Mikrofon Tuşu',
    mute: 'Sessize Al', turnOff: 'Kapat', controllerType: 'Kumanda Türü',
    automatic: 'Otomatik (Oyuna Göre)', hapticsStrength: 'Haptik Gücü',
    triggerStrength: 'Tetik Gücü', light: 'Işık', profile: 'Profil',
    default: 'Varsayılan', stepLight: 'Hafif', stepMedium: 'Normal', stepStrong: 'Güçlü',
    stepOff: 'Kapalı', stepLow: 'Düşük', stepHigh: 'Yüksek',
    mouseOnTitle: 'Fare Modu Açık', mouseOnBody: 'Kumanda fare oldu.',
    mouseOffTitle: 'Fare Modu Kapalı', mouseOffBody: 'Kumanda oyunlara döndü.',
    rightClick: 'Sağ Tık', rcOff: 'Kapalı', rcRightSide: 'Sağ Taraf', rcTwoFingers: 'İki Parmak',
    triggers: 'Tetikler', xboxRumble: 'Xbox Tetik Titreşimi', experimental: 'Deneysel',
    xboxRumbleNote: 'Xbox tetik titreşimi olan oyunlarda titreşimi DS5 tetiklerine taşır.',
    gameEffects: 'Oyunun Kendi Efektleri',
    gameEffectsNote: "DS5'i destekleyen oyunların gönderdiği haptik ve tetik efektlerinin gücü.",
    gameHaptics: 'Oyun Haptiği', gameHapticsNote: 'Oyunun gönderdiği haptik sesin gücü. Önerilen: %150.',
    triggerStrengthNote: 'Oyunun tetik efektlerinin gücü. %0 tetikleri kapatır.',
    classicRumble: 'Xbox ve DS4 Titreşimi',
    classicRumbleNote: 'Oyun yalnızca klasik titreşim gönderdiğinde kumandada haptik olarak çalınır.',
    rumble: 'Titreşim', rumbleNote: 'Oyunun titreşimi kumandada haptik olarak çalınır.',
    rumbleFeel: 'Titreşim Hissi', rumbleFeelNote: 'Yumuşak: pes, akıcı tonlar. Sert: keskin vuruşlar.',
    soft: 'Yumuşak', punchy: 'Sert', lightMode: 'Işık Modu', static: 'Sabit',
    staticNote: 'Işık çubuğu seçtiğin renkte sabit yanar.', lightbarColour: 'Işık Çubuğu Rengi',
    navOverview: 'Genel Bakış', navGames: 'Oyunlar', navHaptics: 'Titreşim ve Tetikler',
    navController: 'Kumanda', navLight: 'Işık', navSettings: 'Ayarlar',
    support: 'Destek Ol', star: 'Yıldızla', viaBluetooth: 'Bluetooth ile Bağlı',
    virtualController: 'Sanal Kumanda', gameSees: 'Oyun Şunu Görüyor: DS5',
    profileLine: 'Profil: Varsayılan', live: 'Canlı', last30: 'Son 30 sn',
    delay: '1,2 ms', delayWorst: 'Gecikme · en kötü 3,4 ms', good: 'İyi',
    underLimit: "30 ms'nin altında", inputRateLabel: 'Giriş Hızı',
    rateMin: 'en düşük 704', inputRate: '718 rapor/sn', liveTriggers: 'Tetikler',
    liveHaptics: 'Haptik', left: 'Sol', right: 'Sağ',
    allGood: 'Sorun yok · Sürücü, Gizleme, Steam Girişi, Adaptör, Sanal Kumanda',
    gameCaption: 'Oyun', appName: 'DS5 Untethered',
  };
  const T = (k) => L[k] ?? k;

  const PRESETS = [
    { rgb: '#2F6BFF', tr: 'Mavi' },
    { rgb: '#FF3B3B', tr: 'Kırmızı' },
    { rgb: '#2FD27A', tr: 'Yeşil' },
    { rgb: '#9B5CFF', tr: 'Mor' },
    { rgb: '#FF8A2F', tr: 'Turuncu' },
    { rgb: '#F2F2F2', tr: 'Beyaz' },
  ];

  const NAV = {
    Overview: 'M7.5,5.6 H16.5 C19,5.6 20.4,7.2 21,9.8 L22,15.1 C22.5,17.6 20.6,19.2 18.8,18 L16.2,15.4 H7.8 L5.2,18 C3.4,19.2 1.5,17.6 2,15.1 L3,9.8 C3.6,7.2 5,5.6 7.5,5.6 Z M7,9.1 V12.1 M5.5,10.6 H8.5 M16,9.6 L16.01,9.6 M17.8,11.6 L17.81,11.6',
    SupportedGames: 'M7.5,5.6 H16.5 C19,5.6 20.4,7.2 21,9.8 L22,15.1 C22.5,17.6 20.6,19.2 18.8,18 L16.2,15.4 H7.8 L5.2,18 C3.4,19.2 1.5,17.6 2,15.1 L3,9.8 C3.6,7.2 5,5.6 7.5,5.6 Z M9,10.6 L11,12.6 L15,8.6',
    Haptics: 'M2,12 H4.5 M7,8 V16 M10,4.5 V19.5 M13,8 V16 M16,6 V18 M19,10 V14 M21.5,12 H22',
    Controller: 'M7.5,5.6 H16.5 C19,5.6 20.4,7.2 21,9.8 L22,15.1 C22.5,17.6 20.6,19.2 18.8,18 L16.2,15.4 H7.8 L5.2,18 C3.4,19.2 1.5,17.6 2,15.1 L3,9.8 C3.6,7.2 5,5.6 7.5,5.6 Z M6,11.1 H9 L10.5,8.6 L13.5,13.6 L15,11.1 H18',
    Light: 'M12,9 A3,3 0 1 1 11.99,9 Z M12,2.5 V5 M12,19 V21.5 M2.5,12 H5 M19,12 H21.5 M5.3,5.3 L7,7 M17,17 L18.7,18.7 M5.3,18.7 L7,17 M17,7 L18.7,5.3',
    Settings: 'M4,7 H20 M4,17 H20 M9,4.5 V9.5 M15,14.5 V19.5',
  };

  const ICONS = {
    Heart: 'M12,19.5 C12,19.5 3.5,14.6 3.5,9 C3.5,6.4 5.4,4.5 7.9,4.5 C9.7,4.5 11.2,5.5 12,7.1 C12.8,5.5 14.3,4.5 16.1,4.5 C18.6,4.5 20.5,6.4 20.5,9 C20.5,14.6 12,19.5 12,19.5 Z',
    Star: 'M12,3.5 L14.6,8.9 L20.5,9.6 L16.1,13.6 L17.3,19.5 L12,16.6 L6.7,19.5 L7.9,13.6 L3.5,9.6 L9.4,8.9 Z',
    Pencil: 'M4.5,19.5 L5.3,15.7 L15.6,5.4 C16.4,4.6 17.8,4.6 18.6,5.4 C19.4,6.2 19.4,7.6 18.6,8.4 L8.3,18.7 Z M13.8,7.2 L16.8,10.2',
    Leaf: 'M5,19 C5,10.5 10,5 19,5 C19,13.5 13.5,19 5,19 Z M5,19 L12.5,11.5',
    Mouse: 'M12,3 C15.6,3 18,5.4 18,9 V15 C18,18.6 15.6,21 12,21 C8.4,21 6,18.6 6,15 V9 C6,5.4 8.4,3 12,3 Z M12,6.5 V9.5',
    Shortcut: 'M9,9 H15 V15 H9 Z M9,9 H6.5 A2.5,2.5 0 1 1 9,6.5 Z M15,9 V6.5 A2.5,2.5 0 1 1 17.5,9 Z M15,15 H17.5 A2.5,2.5 0 1 1 15,17.5 Z M9,15 V17.5 A2.5,2.5 0 1 1 6.5,15 Z',
    Speaker: 'M4,9.5 H7.5 L12,5.5 V18.5 L7.5,14.5 H4 Z M15.5,9.2 C16.6,10.8 16.6,13.2 15.5,14.8 M18.5,6.5 C20.8,9.6 20.8,14.4 18.5,17.5',
    Microphone: 'M12,3 C13.7,3 15,4.3 15,6 V11.5 C15,13.2 13.7,14.5 12,14.5 C10.3,14.5 9,13.2 9,11.5 V6 C9,4.3 10.3,3 12,3 Z M5.5,11 C5.5,14.8 8.4,17.5 12,17.5 C15.6,17.5 18.5,14.8 18.5,11 M12,17.5 V21 M9,21 H15',
    MicButton: 'M7,8 H17 C19.2,8 21,9.8 21,12 C21,14.2 19.2,16 17,16 H7 C4.8,16 3,14.2 3,12 C3,9.8 4.8,8 7,8 Z M9.5,12 H14.5',
    Gamepad: 'M7.5,6 H16.5 C19,6 20.4,7.6 21,10.2 L22,15.5 C22.5,18 20.6,19.6 18.8,18.4 L16.2,15.8 H7.8 L5.2,18.4 C3.4,19.6 1.5,18 2,15.5 L3,10.2 C3.6,7.6 5,6 7.5,6 Z M7,9.5 V12.5 M5.5,11 H8.5 M16,10 L16.01,10 M17.8,12 L17.81,12',
    Haptics: 'M2,12 H4.5 M7,8 V16 M10,4.5 V19.5 M13,8 V16 M16,6 V18 M19,10 V14 M21.5,12 H22',
    Trigger: 'M8,21 V11 C8,6.5 9.8,4 12,4 C14.2,4 16,6.5 16,11 V21 M8,13 C10.5,11.8 13.5,11.8 16,13',
    Light: 'M12,9 A3,3 0 1 1 11.99,9 Z M12,2.5 V5 M12,19 V21.5 M2.5,12 H5 M19,12 H21.5 M5.3,5.3 L7,7 M17,17 L18.7,18.7 M5.3,18.7 L7,17 M17,7 L18.7,5.3',
    Profile: 'M12,4 A4,4 0 1 1 11.99,4 Z M4.5,20.5 C5.3,16.6 8.3,14.5 12,14.5 C15.7,14.5 18.7,16.6 19.5,20.5',
    Back: 'M10,5.5 L3.5,12 L10,18.5 M4,12 H20.5',
    Power: 'M12,3 V11 M6.6,6.6 A7.5,7.5 0 1 0 17.4,6.6',
    ChevronRight: 'M9.5,6 L15.5,12 L9.5,18',
  };

  // ---------------- Maskeler ve Kumanda Katmanı ----------------
  const IMG_CACHE = new Map();
  const TINT_CACHE = new Map();
  const GRIP_FADE = { 'grip-left': 0.62, 'grip-right': 0.62 };

  class Overlay {
    constructor(pad, w, extraTop = 0) {
      this.w = w;
      this.extraTop = extraTop;
      this.cv = document.createElement('canvas');
      this.cv.className = 'ov';
      this.cv.setAttribute('aria-hidden', 'true');
      pad.appendChild(this.cv);
    }
    begin() {
      const { ctx, w, h, dpr } = fit(this.cv, 2);
      if (!w || !h) return null;
      ctx.clearRect(0, 0, w, h);
      this.k = w / this.w;
      ctx.setTransform(dpr * this.k, 0, 0, dpr * this.k, 0, dpr * this.extraTop * this.k);
      return ctx;
    }
  }

  class Masks {
    constructor(S, onload) {
      this.S = S;
      this.img = {};
      for (const [name, path] of Object.entries(S.masks)) {
        let i = IMG_CACHE.get(path);
        if (!i) {
          i = new Image();
          i.src = SITE_BASE + path;
          IMG_CACHE.set(path, i);
        }
        const done = () => { this.img[name] = i; onload?.(); };
        if (i.complete && i.naturalWidth) queueMicrotask(done);
        else i.addEventListener('load', done, { once: true });
      }
    }
    has(name) { return !!this.img[name]; }
    bbox(name) { return this.S.bboxes[name] || null; }
    tint(name, token) {
      const m = this.img[name];
      if (!m) return null;
      const key = `${name}|${token}`;
      let c = TINT_CACHE.get(key);
      if (!c) {
        c = document.createElement('canvas');
        TINT_CACHE.set(key, c);
        c.width = 1000;
        c.height = Math.round(1000 * this.S.h / this.S.w);
        const x = c.getContext('2d');
        x.drawImage(m, 0, 0, c.width, c.height);
        x.globalCompositeOperation = 'multiply';
        x.fillStyle = col(token);
        x.fillRect(0, 0, c.width, c.height);
        x.globalCompositeOperation = 'destination-in';
        x.drawImage(m, 0, 0, c.width, c.height);
        const fade = GRIP_FADE[name], box = fade && this.bbox(name);
        if (box) {
          const k = c.width / this.S.w, [bx, by, bw, bh] = box.map(v => v * k), cx = bx + bw / 2, cy = by + bh * 0.64;
          const f = x.createRadialGradient(cx, cy, bh * fade * 0.35, cx, cy, bh * fade);
          f.addColorStop(0, '#000');
          f.addColorStop(1, 'rgba(0,0,0,0)');
          x.fillStyle = f;
          x.fillRect(0, 0, c.width, c.height);
        }
        x.globalCompositeOperation = 'lighter';
        x.filter = 'blur(10px)';
        x.drawImage(c, 0, 0);
        x.filter = 'none';
      }
      return c;
    }
    draw(g, name, token, alpha) {
      if (!this.img[name] || alpha <= 0) return;
      const c = this.tint(name, token);
      g.save();
      g.globalAlpha = alpha;
      g.drawImage(c, 0, 0, this.S.w, this.S.h);
      g.restore();
    }
  }

  function glow(g, x, y, r, token, a) {
    const f = g.createRadialGradient(x, y, 0, x, y, r);
    f.addColorStop(0, col(token, a));
    f.addColorStop(1, col(token, 0));
    g.fillStyle = f;
    g.beginPath();
    g.arc(x, y, r, 0, Math.PI * 2);
    g.fill();
  }

  function mountPadArt(padEl) {
    padEl.style.setProperty('--ar', STAGE.w / STAGE.h);
    const img = new Image();
    img.alt = '';
    img.className = 'art';
    img.decoding = 'async';
    img.draggable = false;
    img.src = SITE_BASE + STAGE.file;
    padEl.insertBefore(img, padEl.firstChild);
    return img;
  }

  // ---------------- App-UI Mini Yardımcıları ----------------
  const SVG_NS = 'http://www.w3.org/2000/svg';
  function h(tag, cls, attrs = {}, kids = []) {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    for (const [k, v] of Object.entries(attrs)) if (v !== undefined && v !== null) e.setAttribute(k, v);
    for (const k of [].concat(kids)) if (k !== null && k !== undefined) e.append(k);
    return e;
  }
  function icon(name, cls = '') {
    const s = document.createElementNS(SVG_NS, 'svg');
    s.setAttribute('viewBox', '0 0 24 24');
    s.setAttribute('class', `au-ic ${cls}`.trim());
    s.setAttribute('aria-hidden', 'true');
    const p = document.createElementNS(SVG_NS, 'path');
    p.setAttribute('d', ICONS[name] || name);
    p.setAttribute('stroke-width', 1.6);
    s.append(p);
    return s;
  }
  const chevron = () => { const s = icon('M6.5,9.5 L12,15 L17.5,9.5'); s.classList.add('au-chev'); return s; };
  const still = (el) => { el.inert = true; el.classList.add('au-still'); return el; };
  const emit = (el, key, value) => el.dispatchEvent(new CustomEvent('au:change', { bubbles: true, detail: { key, value } }));
  const pct = (v) => `%${Math.round(v)}`;

  function seg(key, items, index, label) {
    const el = h('div', 'au-seg', { role: 'radiogroup', 'aria-label': label });
    const btns = items.map((t) => h('button', '', { type: 'button', role: 'radio' }, t));
    const set = (i, user) => {
      btns.forEach((b, n) => { b.setAttribute('aria-checked', n === i); b.tabIndex = n === i ? 0 : -1; });
      el.value = i;
      if (user) emit(el, key, i);
    };
    btns.forEach((b, i) => b.addEventListener('click', () => set(i, true)));
    el.append(...btns);
    el.set = set;
    set(index);
    return el;
  }

  function combo(key, text, { iconName, options, index = 0, label } = {}) {
    const wrap = h('div', 'au-combo-wrap');
    const btn = h('button', 'au-combo', { type: 'button', 'aria-label': label });
    const txt = h('span', '', {}, text);
    btn.append(...(iconName ? [icon(iconName)] : []), txt, chevron());
    wrap.append(btn);
    wrap.button = btn;
    if (!options) return wrap;
    const pop = h('div', 'au-pop', { role: 'listbox', 'aria-label': label });
    const opts = options.map((o) => h('button', '', { type: 'button', role: 'option', tabindex: '-1' }, o));
    pop.append(...opts);
    wrap.append(pop);
    wrap.pop = pop;
    wrap.options = opts;
    wrap.open = (o) => { pop.classList.toggle('open', o); btn.setAttribute('aria-expanded', o); };
    wrap.select = (i, user) => {
      wrap.value = i;
      txt.textContent = options[i];
      opts.forEach((b, n) => b.setAttribute('aria-selected', n === i));
      if (user) { wrap.open(false); emit(wrap, key, i); }
    };
    btn.addEventListener('click', () => wrap.open(!pop.classList.contains('open')));
    opts.forEach((b, i) => b.addEventListener('click', () => wrap.select(i, true)));
    wrap.select(index);
    return wrap;
  }

  function tile(key, iconName, label, on, { more, cls = '' } = {}) {
    const b = h('button', `au-tile ${cls}`.trim(), { type: 'button', 'aria-pressed': on, 'aria-label': label });
    const state = h('span', 'au-tile-state');
    b.append(icon(iconName), h('span', 'au-tile-text', {}, [h('span', 'au-tile-label', {}, label), state]));
    if (more) {
      b.append(h('span', 'au-tile-more', {}, icon('ChevronRight', 'sm')));
      b.querySelector('.au-tile-text').style.marginRight = '30px';
    }
    b.set = (v, user) => { b.on = v; b.setAttribute('aria-pressed', v); state.textContent = T(v ? 'on' : 'off'); if (user) emit(b, key, v); };
    b.addEventListener('click', () => b.set(!b.on, true));
    b.set(on);
    return b;
  }

  function slider(key, label, value, max) {
    const ctl = h('div', 'au-ctl wide');
    const input = h('input', 'au-slider', { type: 'range', min: 0, max, step: 1, value, 'aria-label': label });
    const out = h('span', 'au-value');
    const paint = () => { input.style.setProperty('--p', `${(input.value / max) * 100}%`); out.textContent = pct(+input.value); };
    input.addEventListener('input', () => { paint(); emit(input, key, +input.value); });
    ctl.append(input, out);
    ctl.set = (v) => { input.value = v; paint(); };
    paint();
    return ctl;
  }

  function toggle(key, label, on) {
    const b = h('button', 'au-switch', { type: 'button', role: 'switch', 'aria-checked': on, 'aria-label': label });
    b.set = (v, user) => { b.on = v; b.setAttribute('aria-checked', v); if (user) emit(b, key, v); };
    b.addEventListener('click', () => b.set(!b.on, true));
    b.set(on);
    return b;
  }

  function chips(key, items, index, label) {
    const el = h('div', 'au-ctl wrap', { role: 'radiogroup', 'aria-label': label });
    const btns = items.map((t) => h('button', 'au-chip', { type: 'button', role: 'radio' }, t));
    el.set = (i, user) => { btns.forEach((b, n) => b.setAttribute('aria-checked', n === i)); el.value = i; if (user) emit(el, key, i); };
    btns.forEach((b, i) => b.addEventListener('click', () => el.set(i, true)));
    el.append(...btns);
    el.set(index);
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

  function buildFeatureCard(name) {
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
      C.xbox = toggle('xboxRumble', T('xboxRumble'), true);
      el = h('div', 'au-panel', { style: 'padding-top:6px;padding-bottom:6px' }, [srow(T('xboxRumble'), T('xboxRumbleNote'), h('div', 'au-ctl', {}, C.xbox), T('experimental'))]);
    } else if (name === 'classic') {
      C.rumble = slider('rumble', T('rumble'), 120, 200);
      C.feel = chips('rumbleFeel', [T('soft'), T('punchy')], 0, T('rumbleFeel'));
      el = h('div', 'au-panel', {}, [srow(T('rumble'), T('rumbleNote'), C.rumble), h('div', 'au-divider'), srow(T('rumbleFeel'), T('rumbleFeelNote'), C.feel)]);
    } else if (name === 'light') {
      const name0 = h('span', 'au-body');
      const sw = h('div', 'au-swatches', { role: 'radiogroup', 'aria-label': T('lightbarColour') });
      const btns = PRESETS.map((p) => h('button', 'au-swatch', { type: 'button', role: 'radio', 'aria-label': p.tr }, h('i', '', { style: `background:${p.rgb}` })));
      sw.set = (i, user) => {
        btns.forEach((b, n) => { b.setAttribute('aria-checked', n === i); b.tabIndex = n === i ? 0 : -1; });
        name0.textContent = PRESETS[i].tr;
        sw.value = i;
        if (user) emit(sw, 'colour', i);
      };
      btns.forEach((b, i) => b.addEventListener('click', () => sw.set(i, true)));
      sw.append(...btns);
      sw.set(0);
      C.swatches = sw;
      el = h('div', 'au-panel', {}, [
        h('div', '', { style: 'display:flex;justify-content:space-between;align-items:baseline;margin-bottom:10px' }, [h('span', 'au-h2', {}, T('lightbarColour')), name0]),
        sw,
      ]);
    } else if (name === 'audio') {
      C.speaker = tile('speaker', 'Speaker', T('speaker'), true);
      C.mic = tile('mic', 'Microphone', T('microphone'), true);
      C.micButton = seg('micButton', [T('mute'), T('turnOff')], 1, T('micButton'));
      el = h('div', 'au-panel au-quick', { style: 'width:100%' }, [
        h('div', 'au-tiles', {}, [C.speaker, C.mic]),
        h('div', 'au-qgap'),
        qrow('MicButton', T('micButton'), C.micButton),
      ]);
    } else if (name === 'rightClick') {
      C.rc = seg('rightClick', [T('rcOff'), T('rcRightSide'), T('rcTwoFingers')], 0, T('rightClick'));
      el = h('div', 'au-panel', { style: 'padding:4px 14px' }, [h('div', 'au-srow', { style: 'min-height:44px' }, [h('span', '', {}, T('rightClick')), h('div', 'au-ctl', { style: 'width:240px' }, C.rc)])]);
      C.rc.style.width = '100%';
    }
    el.classList.add('au');
    return { el, C };
  }

  // Overview Window & Toast (Fare Modu TV Ekranı için)
  function battery(p = 78) {
    const s = document.createElementNS(SVG_NS, 'svg');
    s.setAttribute('viewBox', '0 0 22 11');
    s.setAttribute('class', 'au-batt');
    s.innerHTML = `<rect x=".75" y=".75" width="18.5" height="9.5" rx="2.5" fill="none" stroke="currentColor" stroke-width="1.3"/><rect x="20.2" y="3.5" width="1.4" height="4" rx=".6" fill="currentColor"/><rect x="2.6" y="2.6" width="${(14.8 * p / 100).toFixed(1)}" height="5.8" rx="1.2" fill="currentColor"/>`;
    return s;
  }
  function graphSvg() {
    const s = document.createElementNS(SVG_NS, 'svg');
    s.setAttribute('viewBox', '0 0 370 150');
    s.setAttribute('preserveAspectRatio', 'none');
    s.setAttribute('class', 'au-graph');
    const wave = (a, f, p, y0) => Array.from({ length: 75 }, (_, i) => `${i * 5},${(y0 + a * Math.sin((i * 5) / 370 * Math.PI * 2 * f + p)).toFixed(1)}`).join(' ');
    const top = wave(10, 2, 0.6, 92), low = wave(3, 2, 0.2, 128);
    s.innerHTML = `<line x1="0" y1="20" x2="370" y2="20" class="g-l"/><line x1="0" y1="75" x2="370" y2="75" class="g-l"/><line x1="0" y1="148" x2="370" y2="148" class="g-l"/><polygon points="0,150 ${top} 370,150" class="g-f"/><polyline points="${low}" class="g-t"/><polyline points="${top}" class="g-w"/><circle cx="366" cy="96" r="3.5" class="g-d"/>`;
    return s;
  }
  function makeToast() {
    const title = h('div', 'au-toast-title'), text = h('div', 'au-toast-text'), art = `${SITE_BASE}app-ui/img/controller.webp`;
    const el = h('div', 'au au-toast', { role: 'status' }, [
      h('div', 'au-toast-head', {}, [h('img', 'au-toast-icon', { src: `${SITE_BASE}app-ui/img/icon.webp`, alt: '' }), h('span', 'au-toast-name', {}, T('appName')), h('span', 'au-toast-x', {}, icon('M7,7 L17,17 M17,7 L7,17', 'sm'))]),
      h('div', 'au-toast-body', {}, [h('img', 'au-toast-art', { src: art, alt: '' }), h('div', '', { style: 'min-width:0' }, [title, text])]),
    ]);
    el.show = (on) => { title.textContent = T(on ? 'mouseOnTitle' : 'mouseOffTitle'); text.textContent = T(on ? 'mouseOnBody' : 'mouseOffBody'); };
    el.show(true);
    return el;
  }
  function makeOverviewWindow() {
    const back = h('button', 'au-btn lg primary', { type: 'button' }, [icon('Back'), T('backToGame')]);
    const head = h('div', 'au-head', {}, [
      h('div', 'au-head-title', {}, [h('span', 'au-h1', {}, T('overview')), h('span', 'au-body', {}, T('running'))]),
      back,
      still(h('button', 'au-btn lg', { type: 'button' }, [icon('Power', 'accent'), T('turnOffController')])),
    ]);
    const P = {
      lowPower: tile('lowPower', 'Leaf', T('lowPower'), false, { cls: 'wide' }),
      mouse: tile('mouse', 'Mouse', T('mouseMode'), false),
      shortcuts: tile('shortcuts', 'Shortcut', T('shortcuts'), true, { more: true }),
      speaker: tile('speaker', 'Speaker', T('speaker'), true),
      mic: tile('mic', 'Microphone', T('microphone'), true),
      micDevice: still(combo('micDevice', T('controllerMic'), { iconName: 'Microphone', label: T('microphone') })),
      micButton: seg('micButton', [T('mute'), T('turnOff')], 1, T('micButton')),
      padType: still(combo('padType', T('automatic'), { label: T('controllerType') })),
      haptics: seg('haptics', [T('stepLight'), T('stepMedium'), T('stepStrong')], 2, T('hapticsStrength')),
      trigger: seg('trigger', [T('stepLight'), T('stepMedium'), T('stepStrong')], 2, T('triggerStrength')),
      light: seg('light', [T('stepOff'), T('stepLow'), T('stepHigh')], 2, T('light')),
      profile: combo('profile', T('default'), { options: [T('default'), 'Yarış', 'Rahat'], index: 0, label: T('profile') }),
    };
    const card = h('div', 'au-panel au-quick', {}, [
      h('div', 'au-quick-top', {}, [h('span', 'au-h2', {}, T('quickSettings')), still(h('button', 'au-link', { type: 'button' }, T('advanced')))]),
      h('div', 'au-tiles', {}, [P.lowPower, P.mouse, P.shortcuts, P.speaker, P.mic]),
      h('div', 'au-qgap-l'), P.micDevice, h('div', 'au-qgap'),
      qrow('MicButton', T('micButton'), P.micButton), h('div', 'au-qgap-l'),
      qrow('Gamepad', T('controllerType'), P.padType), h('div', 'au-qgap'),
      qrow('Haptics', T('hapticsStrength'), P.haptics), h('div', 'au-qgap'),
      qrow('Trigger', T('triggerStrength'), P.trigger), h('div', 'au-qgap'),
      qrow('Light', T('light'), P.light), h('div', 'au-qgap'),
      qrow('Profile', T('profile'), P.profile),
    ]);
    const O = { head, card, back, P };
    const navKeys = [['Overview', 'navOverview'], ['SupportedGames', 'navGames'], ['Haptics', 'navHaptics'], ['Controller', 'navController'], ['Light', 'navLight'], ['Settings', 'navSettings']];
    const nav = h('div', 'au-nav', {}, navKeys.map(([ic, k], i) => still(h('div', `au-navitem${i ? '' : ' sel'}`, {}, [icon(NAV[ic] || ic), h('span', '', {}, T(k))]))));
    const side = h('aside', 'au-side', {}, [
      h('img', 'au-logo', { src: `${SITE_BASE}app-ui/img/logo.webp`, alt: '' }),
      nav,
      h('div', 'au-side-foot', {}, [
        h('div', 'au-pills', {}, [still(h('span', 'au-pill support', {}, [icon('Heart'), T('support')])), still(h('span', 'au-pill star', {}, [icon('Star'), T('star')]))]),
        h('div', 'au-panel au-dev', {}, [
          h('div', 'au-dev-top', {}, [h('img', 'au-dev-art', { src: `${SITE_BASE}app-ui/img/controller.webp`, alt: '' }),
            h('div', '', {}, [h('div', 'au-dev-name', {}, ['DS5', icon('Pencil', 'sm')]), h('div', 'au-caption', {}, T('viaBluetooth'))])]),
          h('div', 'au-divider'),
          h('div', 'au-dev-row', {}, [battery(), h('span', '', {}, '%78')]),
          h('div', 'au-dev-row sp', {}, [h('span', '', {}, T('virtualController')), h('span', 'on', {}, T('on'))]),
          h('div', 'au-dev-row b', {}, T('gameSees')),
          h('div', 'au-caption', {}, T('profileLine')),
        ]),
      ]),
    ]);
    const meter = (label, v, cls = '') => h('div', 'au-meterrow', {}, [h('span', 'au-caption', {}, label), h('span', `au-meter ${cls}`, { style: `--v:${v}%` }), h('span', 'au-mval', {}, `%${v}`)]);
    const game = h('div', 'au-panel au-game', {}, [h('img', 'au-game-art', { src: `${SITE_BASE}app-ui/img/controller.webp`, alt: '' }),
      h('div', '', {}, [h('div', 'au-caption', {}, T('gameCaption')), h('div', 'au-display', {}, T('game')), h('div', 'au-dev-row', {}, [battery(), h('span', 'au-body', {}, '%78')]), h('div', 'au-dev-row b', {}, T('gameSees'))])]);
    const live = h('div', 'au-panel au-live', {}, [
      h('div', 'au-live-top', {}, [h('span', 'au-h2', {}, T('live')), h('span', 'au-caption', {}, T('last30'))]),
      h('div', 'au-live-top', {}, [h('span', 'au-stat', {}, T('delay')), h('span', 'au-good', {}, T('good'))]),
      h('div', 'au-caption', { style: 'margin-top:-2px' }, T('delayWorst')),
      h('div', 'au-graphbox', {}, [graphSvg(), h('span', 'au-gl a', {}, T('underLimit')), h('span', 'au-gl b', {}, '10 ms'), h('span', 'au-gl c', {}, '5'), h('span', 'au-gl d', {}, '0')]),
      h('div', 'au-live-top', {}, [h('span', 'au-body', {}, T('inputRateLabel')), h('span', '', {}, [h('span', 'au-caption', {}, T('rateMin') + '  '), h('b', '', {}, T('inputRate'))])]),
      h('div', 'au-live-cols', {}, [
        h('div', '', {}, [h('div', 'au-section', {}, T('liveTriggers')), meter('L2', 27), meter('R2', 82)]),
        h('div', '', {}, [h('div', 'au-section', {}, T('liveHaptics')), meter(T('left'), 46, 'hap'), meter(T('right'), 38, 'hap')]),
      ]),
    ]);
    const content = h('div', 'au-content', {}, [O.head, h('div', 'au-cols', {}, [h('div', 'au-col', {}, [game, live]), O.card]), h('div', 'au-caption au-health', {}, T('allGood'))]);
    const el = h('div', 'au au-window au-overview', { role: 'group' }, [side, h('div', 'au-hair'), content]);
    return { el, O };
  }

  function quadPixels(quad, w, h) {
    return quad.map(([x, y]) => [x * w, y * h]);
  }
  function quadMatrix(w, h, q) {
    const src = [[0, 0], [w, 0], [w, h], [0, h]], A = [];
    for (let i = 0; i < 4; i++) {
      const [x, y] = src[i], [u, v] = q[i];
      A.push([x, y, 1, 0, 0, 0, -u * x, -u * y, u], [0, 0, 0, x, y, 1, -v * x, -v * y, v]);
    }
    for (let c = 0; c < 8; c++) {
      let best = c;
      for (let r = c + 1; r < 8; r++) if (Math.abs(A[r][c]) > Math.abs(A[best][c])) best = r;
      [A[c], A[best]] = [A[best], A[c]];
      for (let r = 0; r < 8; r++) {
        if (r === c) continue;
        const f = A[r][c] / A[c][c];
        for (let k = c; k < 9; k++) A[r][k] -= f * A[c][k];
      }
    }
    const [a, b, c, d, e, f, g, k] = A.map((row, i) => row[8] / row[i]);
    return `matrix3d(${[a, d, 0, g, b, e, 0, k, 0, 0, 1, 0, c, f, 0, 1].map(n => +n.toFixed(8)).join(',')})`;
  }

  // =========================================================================
  // 1. SLAYT 2 DEMOSU: KABLO ÇIKINCA EFEKTLER GİDİYOR, UNTETHERED İLE GELİYOR
  // =========================================================================
  function initUnplugDemo() {
    const root = document.getElementById('unplugScene');
    if (!root) return null;
    const padEl = root.querySelector('.unplug-pad');
    const cableCv = root.querySelector('.unplug-cable');
    const cards = [...root.querySelectorAll('.mode-card')];
    const badges = {
      haptics: root.querySelector('[data-badge="haptics"]'),
      triggers: root.querySelector('[data-badge="triggers"]'),
      light: root.querySelector('[data-badge="light"]'),
    };
    const autoBtn = root.querySelector('#unplugAutoBtn');

    mountPadArt(padEl);
    const ov = new Overlay(padEl, STAGE.w);
    const masks = new Masks(STAGE);

    let state = 0; // 0: usb, 1: unplugged (normal BT), 2: untethered
    let auto = true;
    let stateClock = 0;
    let pull = 0;   // 0 = takılı, 1 = çekilmiş
    let fxLevel = 1; // 1 = efektler açık, 0 = gitti

    function setState(idx, manual) {
      state = idx;
      stateClock = 0;
      if (manual) {
        auto = false;
        if (autoBtn) autoBtn.textContent = 'Otomatik döngüyü aç';
      }
      cards.forEach((c, i) => c.classList.toggle('active', i === state));
      const ok = state !== 1;
      badges.haptics.className = `fx-pill ${ok ? 'on' : 'off'}`;
      badges.haptics.textContent = ok ? 'Haptik: Açık' : 'Haptik: Gitti';
      badges.triggers.className = `fx-pill ${ok ? 'on' : 'off'}`;
      badges.triggers.textContent = ok ? 'Adaptif Tetik: Açık' : 'Adaptif Tetik: Gitti';
      badges.light.className = `fx-pill ${ok ? 'on' : 'off'}`;
      badges.light.textContent = ok ? 'Oyun Işığı: Açık' : 'Oyun Işığı: Gitti';
    }

    cards.forEach((c, i) => c.addEventListener('click', () => setState(i, true)));
    if (autoBtn) {
      autoBtn.addEventListener('click', () => {
        auto = !auto;
        stateClock = 0;
        autoBtn.textContent = auto ? 'Döngüyü duraklat' : 'Otomatik döngüyü aç';
      });
    }
    setState(0, false);

    return {
      slideIndex: 1,
      update(T, dt) {
        if (auto) {
          stateClock += dt;
          if (stateClock > 3.4) setState((state + 1) % 3, false);
        }
        const targetPull = state === 0 ? 0 : 1;
        pull = lerp(pull, targetPull, 1 - Math.exp(-dt * 6.5));
        const targetFx = state === 1 ? 0 : 1;
        fxLevel = lerp(fxLevel, targetFx, 1 - Math.exp(-dt * 8));

        // Kumanda üstündeki maskeler
        const g = ov.begin();
        if (g) {
          const px = (v) => v / ov.k;
          if (fxLevel > 0.02) {
            const a = fxLevel;
            const tone = state === 2 ? '#2FD27A' : '--powder';
            masks.draw(g, 'strip', '--powder', 0.92 * a);
            masks.draw(g, 'triggers', '--powder', 0.65 * a * (0.7 + 0.3 * Math.sin(T * 4)));
            [STAGE.gripLeft, STAGE.gripRight].forEach((p, idx) => {
              masks.draw(g, idx ? 'grip-right' : 'grip-left', '--powder', 0.48 * a);
              for (let i = 0; i < 3; i++) {
                const u = (T / 1.15 + i / 3) % 1;
                g.strokeStyle = col(tone, 0.55 * (1 - u) * a);
                g.lineWidth = px(1.5);
                g.beginPath();
                g.arc(p[0], p[1], px(8 + u * 64), 0, Math.PI * 2);
                g.stroke();
              }
            });
          }
          // Normal Bluetooth'ta cılız kırmızı motor sarsıntısı halkası
          if (state === 1 && pull > 0.55) {
            const flash = Math.max(0, Math.sin(T * 12)) * (1 - fxLevel);
            [STAGE.gripLeft, STAGE.gripRight].forEach((p) => {
              g.strokeStyle = col('--poppy', 0.45 * flash);
              g.lineWidth = px(2);
              g.beginPath();
              g.arc(p[0], p[1], px(26), 0, Math.PI * 2);
              g.stroke();
            });
          }
        }

        // Üstteki USB-C Kablosu / Kablosuz Bluetooth Dalgaları Kanvası
        if (cableCv) {
          const { ctx: c, w, h } = fit(cableCv, 2);
          c.clearRect(0, 0, w, h);
          const cx = w / 2;
          // pull=0 iken fiş tam alt kenarda (kumandanın USB-C yuvasında), pull=1 iken yukarı çekilmiş
          const seatY = h - 6;
          const plugY = seatY - pull * (h - 22);

          if (state < 2 || pull < 0.96) {
            const alpha = state === 2 ? clamp(1 - (pull - 0.5) * 2) : 1;
            c.save();
            c.globalAlpha = alpha;
            // Kablo gövdesi
            c.strokeStyle = '#6f747c';
            c.lineWidth = 7;
            c.beginPath();
            c.moveTo(cx, -10);
            c.lineTo(cx, plugY - 34);
            c.stroke();

            // USB-C başlık
            c.fillStyle = '#26292e';
            c.strokeStyle = 'rgba(244,239,233,0.35)';
            c.lineWidth = 1.5;
            c.beginPath();
            c.roundRect(cx - 13, plugY - 36, 26, 26, 5);
            c.fill();
            c.stroke();

            // Metal uç (çekilince görünür)
            if (pull > 0.08) {
              c.fillStyle = '#c8cfd8';
              c.fillRect(cx - 7, plugY - 10, 14, 9);
            }
            c.restore();
          }

          // DS5 Untethered açıkken kablosuz sinyal yayları
          if (state === 2) {
            for (let i = 0; i < 3; i++) {
              const u = (T * 0.9 + i / 3) % 1;
              const r = 14 + u * 48;
              c.strokeStyle = col('--powder', (1 - u) * 0.85);
              c.lineWidth = 2.2;
              c.beginPath();
              c.arc(cx, h - 8, r, Math.PI * 1.18, Math.PI * 1.82);
              c.stroke();
            }
          }
        }
      },
    };
  }

  // =========================================================================
  // 2. SLAYT 4 DEMOSU: KESİKLİ ÇİZGİLİ 8 BÖLMEDE EŞZAMANLI CANLI ANİMASYONLAR
  // =========================================================================
  function initFeaturesDemo() {
    const el = document.getElementById('featuresScene');
    if (!el) return null;

    const cvHaptics = document.getElementById('cvHaptics');
    const cvTrigSeq = document.getElementById('cvTrigSeq');
    const meters = [...el.querySelectorAll('.meter canvas')];
    const feels = [...el.querySelectorAll('[data-feel]')];
    const cvLight = document.getElementById('cvLight');
    const lightDots = [...el.querySelectorAll('.l-dot')];
    const cvAudio = document.getElementById('cvAudio');
    const cvTouchpad = document.getElementById('cvTouchpad');
    const cvJack = document.getElementById('cvJack');
    const cvSound = document.getElementById('cvSound');

    const artImg = new Image();
    artImg.src = SITE_BASE + STAGE.file;
    const masks = new Masks(STAGE);

    // 72 karelik gerçek Blender tetik dişli mekanizması dizisi (file:// uyumlu)
    const TRIG_COUNT = 72;
    const trigFrames = Array.from({ length: TRIG_COUNT }, (_, i) => {
      const im = new Image();
      im.decoding = 'async';
      im.src = `assets/seq/trigger/${String(i + 1).padStart(4, '0')}.webp`;
      return im;
    });

    const FEEL = [
      { amp: 0.86, hz: 1, edge: 0.32, fine: 1 },
      { amp: 0.5, hz: 0.5, edge: 0.75, fine: 0 },
      { amp: 1, hz: 0.72, edge: 0.04, fine: 0.2 },
    ];
    const ENV = [
      (t) => 0.35 + 0.5 * (0.5 + 0.5 * Math.sin(t * 0.8)),
      (t) => (((t * 0.34) % 1) < 0.34 ? 0.92 : 0.04),
      (t) => (((t * 0.34 + 0.08) % 1) < 0.26 ? (((t * 5) % 1) < 0.5 ? 1 : 0.06) : 0.03),
      (t) => { const v = Math.sin(t * 1.3) * Math.sin(t * 2.9 + 1); return v > 0.2 ? 0.45 + v * 0.55 : 0.03; },
    ];
    const curve = (x) => (x < 0.28 ? 0.08 + x * 0.1 : x < 0.5 ? lerp(0.108, 0.9, sstep(0.28, 0.5, x)) : x < 0.72 ? 0.9 - (x - 0.5) * 0.3 : lerp(0.834, 0.3, sstep(0.72, 0.84, x)));

    let feel = 0;
    const shown = { ...FEEL[0] };
    let ledIdx = 0;
    let ledManual = false;

    feels.forEach((b, i) => b.addEventListener('click', () => {
      feel = i;
      feels.forEach((o, n) => o.classList.toggle('active', n === i));
    }));

    lightDots.forEach((d, i) => d.addEventListener('click', () => {
      ledIdx = i;
      ledManual = true;
      lightDots.forEach((o, n) => o.classList.toggle('active', n === i));
    }));

    function drawFramedPad(cv, cx, cy, spanW, drawFn) {
      if (!cv || !artImg.complete || !artImg.naturalWidth) return;
      const { ctx: c, w, h, dpr } = fit(cv, 2);
      if (!w || !h) return;
      c.clearRect(0, 0, w, h);
      const k = Math.min(w / (STAGE.w * spanW), (h / STAGE.h) * (1 / spanW) * 1.35);
      c.save();
      c.setTransform(dpr * k, 0, 0, dpr * k, dpr * (w / 2 - cx * k), dpr * (h / 2 - cy * k));
      c.globalAlpha = 0.72;
      c.drawImage(artImg, 0, 0, STAGE.w, STAGE.h);
      c.globalAlpha = 1;
      drawFn(c, (v) => v / k);
      c.restore();
    }

    return {
      slideIndex: 3,
      update(T, dt) {
        // 1. Haptik Geri Bildirim (Tutamaçlar + Halkalar)
        drawFramedPad(cvHaptics, STAGE.w * 0.5, STAGE.h * 0.64, 0.94, (g, px) => {
          [STAGE.gripLeft, STAGE.gripRight].forEach((p, idx) => {
            masks.draw(g, idx ? 'grip-right' : 'grip-left', '--powder', 0.64);
            for (let i = 0; i < 3; i++) {
              const u = (T / 1.15 + i / 3) % 1;
              g.strokeStyle = col('--powder', 0.65 * (1 - u));
              g.lineWidth = px(1.7);
              g.beginPath();
              g.arc(p[0], p[1], px(6 + u * 54), 0, Math.PI * 2);
              g.stroke();
            }
          });
        });

        // 2. Adaptif Tetikler (72 Karelik Blender Dişli Mekanizması + Mini Direnç Eğrisi)
        if (cvTrigSeq) {
          const { ctx: c, w, h } = fit(cvTrigSeq, 2);
          if (w && h) {
            c.clearRect(0, 0, w, h);
            const prog = (T * 0.42) % 1; // ~2.4 sn tam döngü
            const fIdx = Math.min(TRIG_COUNT - 1, Math.floor(prog * TRIG_COUNT));
            const fr = trigFrames[fIdx];
            if (fr && fr.complete && fr.naturalWidth) {
              const iw = fr.naturalWidth, ih = fr.naturalHeight;
              const s = Math.max(w / iw, h / ih) * 1.06;
              c.drawImage(fr, (w - iw * s) / 2, (h - ih * s) / 2, iw * s, ih * s);
            }
            // Sağ altta canlı direnç eğrisi bindirmesi
            const u = 0.5 - 0.5 * Math.cos(prog * Math.PI * 2);
            const cw = w * 0.44, ch = 46, ox = w - cw - 12, oy = h - ch - 10;
            c.fillStyle = 'rgba(10,5,6,0.72)';
            c.beginPath(); c.roundRect(ox - 6, oy - 6, cw + 12, ch + 12, 8); c.fill();
            const X = (x) => ox + x * cw, Y = (v) => oy + ch - v * (ch - 6);
            c.strokeStyle = col('--paper', 0.3); c.lineWidth = 1.3; c.beginPath();
            for (let i = 0; i <= 50; i++) { const x = i / 50; i ? c.lineTo(X(x), Y(curve(x))) : c.moveTo(X(x), Y(curve(x))); }
            c.stroke();
            c.strokeStyle = col('--powder', 1); c.lineWidth = 2.2; c.beginPath();
            for (let i = 0; i <= 50; i++) { const x = (i / 50) * u; i ? c.lineTo(X(x), Y(curve(x))) : c.moveTo(X(x), Y(curve(x))); }
            c.stroke();
            c.fillStyle = col('--paper');
            c.beginPath(); c.arc(X(u), Y(curve(u)), 3.8, 0, Math.PI * 2); c.fill();
          }
        }

        // 3. Xbox Tetik Titreşimi
        const kk = 1 - Math.exp(-dt * 7), F = FEEL[feel];
        for (const n in shown) shown[n] = lerp(shown[n], F[n], kk);
        meters.forEach((cv, m) => {
          const { ctx: c, w, h } = fit(cv, 2);
          if (!w || !h) return;
          c.clearRect(0, 0, w, h);
          const mid = h / 2;
          c.strokeStyle = col('--paper', 0.14); c.lineWidth = 1;
          c.beginPath(); c.moveTo(0, mid); c.lineTo(w, mid); c.stroke();
          c.strokeStyle = col('--powder'); c.lineWidth = 1.6; c.beginPath();
          const env = [];
          for (let x = 0; x <= w; x++) {
            const at = T - ((w - x) / w) * 2.6;
            let e = 0;
            for (let i = 0; i < 6; i++) e += ENV[m](at - i * shown.edge * 0.09);
            env.push([at, e / 6]);
          }
          const peak = Math.max(0.35, ...env.map((v) => v[1])), gain = (0.8 + 0.2 * shown.amp) / peak;
          env.forEach(([at, e], x) => {
            const y = Math.sin(at * (24 + shown.fine * 54 * e) * shown.hz * 1.571) * e * gain * (mid - 3);
            x ? c.lineTo(x, mid + y) : c.moveTo(x, mid + y);
          });
          c.stroke();
        });

        // 4. Işık Çubuğu
        if (!ledManual) {
          const autoIdx = Math.floor(T / 2.2) % PRESETS.length;
          if (autoIdx !== ledIdx) {
            ledIdx = autoIdx;
            lightDots.forEach((o, n) => o.classList.toggle('active', n === ledIdx));
          }
        }
        drawFramedPad(cvLight, STAGE.w * 0.5, STAGE.h * 0.42, 0.64, (g) => {
          masks.draw(g, 'strip', PRESETS[ledIdx].rgb, 0.95);
        });

        // 5. Hoparlör ve Mikrofon (Birlikte Akustik Halkalar + Mikrofon Durumu)
        drawFramedPad(cvAudio, STAGE.w * 0.5, STAGE.h * 0.67, 0.52, (g, px) => {
          masks.draw(g, 'speaker', '--powder', 0.92);
          const muted = Math.floor(T / 3.2) % 2 === 1;
          masks.draw(g, 'mic', muted ? '#FF8A2F' : '--powder', 0.92);
          for (let i = 0; i < 2; i++) {
            const u = (T / 1.05 + i / 2) % 1;
            g.strokeStyle = col('--powder', 0.7 * (1 - u));
            g.lineWidth = px(1.7);
            g.beginPath();
            g.arc(STAGE.speaker[0], STAGE.speaker[1], px(7 + u * 44), 0, Math.PI * 2);
            g.stroke();
            if (!muted) {
              g.strokeStyle = col('#2FD27A', 0.68 * (1 - u));
              g.beginPath();
              g.arc(STAGE.mute[0], STAGE.mute[1], px(5 + u * 34), 0, Math.PI * 2);
              g.stroke();
            }
          }
        });

        // 6. Dokunmatik Yüzey (Gezen Parmak Işığı, İz ve Tıklama Halkası)
        const [tx, ty, tw, th] = STAGE.bboxes.touchpad;
        drawFramedPad(cvTouchpad, STAGE.w * 0.5, STAGE.h * 0.36, 0.62, (g, px) => {
          masks.draw(g, 'touchpad', '--powder', 0.52);
          masks.draw(g, 'strip', '--powder', 0.68);
          const fx = tx + tw * (0.5 + 0.31 * Math.cos(T * 1.45));
          const fy = ty + th * (0.52 + 0.24 * Math.sin(T * 2.1));

          // Kısa hareket izi
          g.strokeStyle = col('--powder', 0.45);
          g.lineWidth = px(2.2);
          g.beginPath();
          for (let s = 0; s <= 12; s++) {
            const ts = T - s * 0.035;
            const sx = tx + tw * (0.5 + 0.31 * Math.cos(ts * 1.45));
            const sy = ty + th * (0.52 + 0.24 * Math.sin(ts * 2.1));
            s === 0 ? g.moveTo(sx, sy) : g.lineTo(sx, sy);
          }
          g.stroke();

          // Parmak dokunuşu ve periyodik tıklama halkası
          glow(g, fx, fy, px(26), '--powder', 0.7);
          g.fillStyle = col('--powder-core');
          g.beginPath();
          g.arc(fx, fy, px(7), 0, Math.PI * 2);
          g.fill();

          const clickPhase = (T * 0.65) % 1;
          if (clickPhase < 0.35) {
            const cu = clickPhase / 0.35;
            g.strokeStyle = col('--paper', 0.85 * (1 - cu));
            g.lineWidth = px(1.8);
            g.beginPath();
            g.arc(fx, fy, px(9 + cu * 34), 0, Math.PI * 2);
            g.stroke();
          }
        });

        // 7. Kulaklık Girişi (Alt 3,5 mm Jak Girişi + Takılıp Çıkan Fiş ve Stereo Dalgalar)
        drawFramedPad(cvJack, STAGE.w * 0.5, STAGE.h * 0.82, 0.54, (g, px) => {
          const jx = STAGE.w * 0.5, jy = STAGE.h * 0.805;
          const cyc = (T * 0.35) % 1;
          // 0..0.2 takılıyor, 0.2..0.8 takılı ve stereo ses veriyor, 0.8..1.0 çıkıyor
          const ins = cyc < 0.2 ? sstep(0, 0.2, cyc) : cyc < 0.8 ? 1 : 1 - sstep(0.8, 1.0, cyc);
          const plugTop = jy + (1 - ins) * 120;

          // 3,5 mm TRRS metal uç (takılı değilken görünür kısım)
          if (ins < 0.98) {
            g.fillStyle = '#d4dce6';
            g.fillRect(jx - 6, plugTop, 12, 34 * (1 - ins));
          }
          // Jak gövdesi ve kablosu
          g.fillStyle = '#252930';
          g.strokeStyle = 'rgba(182,221,243,0.6)';
          g.lineWidth = px(1.4);
          g.beginPath();
          g.roundRect(jx - 16, plugTop + 34 * (1 - ins), 32, 54, 7);
          g.fill();
          g.stroke();

          g.strokeStyle = '#6f7680';
          g.lineWidth = px(4.5);
          g.beginPath();
          g.moveTo(jx, plugTop + 34 * (1 - ins) + 54);
          g.lineTo(jx, STAGE.h + 240);
          g.stroke();

          // Takılıyken sol/sağ kulaklık ses dalgaları
          if (ins > 0.85) {
            glow(g, jx, jy, 65, '--powder', 0.5);
            for (let i = 0; i < 3; i++) {
              const u = (T * 1.1 + i / 3) % 1;
              g.strokeStyle = col('--powder', 0.75 * (1 - u));
              g.lineWidth = px(1.8);
              g.beginPath();
              g.arc(jx - 26, jy + 18, px(8 + u * 44), Math.PI * 0.65, Math.PI * 1.35);
              g.stroke();
              g.beginPath();
              g.arc(jx + 26, jy + 18, px(8 + u * 44), -Math.PI * 0.35, Math.PI * 0.35);
              g.stroke();
            }
          }
        });
        if (cvJack) {
          const c = cvJack.getContext('2d');
          const cyc = (T * 0.35) % 1;
          const plugged = cyc >= 0.18 && cyc <= 0.82;
          c.save();
          c.font = `700 10.5px ${MONO}`;
          c.fillStyle = plugged ? '#b6ddf3' : 'rgba(178,168,166,0.7)';
          c.textAlign = 'left';
          c.fillText(plugged ? 'KUMANDA KULAKLIĞI TAKILI' : '3,5 MM JAK BEKLENİYOR', 12, cvJack.clientHeight - 11);
          c.restore();
        }

        // 8. Sesi Titreşime Çevir (Oyun Sesi -> Haptik Dalgası)
        if (cvSound) {
          const { ctx: c, w, h } = fit(cvSound, 2);
          if (w && h) {
            c.clearRect(0, 0, w, h);
            const mid = h / 2 + 8, split = w * (0.5 - 0.12 * Math.sin(T * 0.4)), bw = Math.max(4, w / 64), A = h * 0.34;
            const lvl = (x) => { const uu = (x / w) * 20; return clamp(0.18 + 0.82 * Math.abs(Math.sin(uu * 0.7 + T * 1.5) * Math.sin(uu * 1.9 - T * 2.3) + 0.3 * Math.sin(uu * 4.3 + T * 4))); };
            c.fillStyle = col('--paper', 0.82);
            for (let x = 12; x < split; x += bw * 1.7) { const v = lvl(x) * A; c.fillRect(x, mid - v, bw, v * 2); }
            c.strokeStyle = col('--powder'); c.lineWidth = 2.3; c.beginPath();
            for (let x = split; x <= w - 10; x += 1.5) {
              const y = mid + Math.sin(x * 0.18 - T * 10) * lvl(x) * A * sstep(split, split + w * 0.08, x);
              x === split ? c.moveTo(x, y) : c.lineTo(x, y);
            }
            c.stroke();
            c.font = `600 10.5px ${MONO}`;
            c.fillStyle = col('--mute');
            c.textAlign = 'left'; c.fillText('OYUN SESİ', 12, 20);
            c.textAlign = 'right'; c.fillText('HAPTİK DALGASI', w - 12, 20);
          }
        }
      },
    };
  }

  // =========================================================================
  // 3. SLAYT 5 DEMOSU: FARE MODU TV + DOKUNMATİK YÜZEY (scene-mouse.js)
  // =========================================================================
  function initMouseDemo() {
    const el = document.getElementById('mouseScene');
    if (!el) return null;

    const tv = el.querySelector('.tv');
    const mtv = el.querySelector('.m-tv');
    const screen = el.querySelector('.tv-screen');
    const over = el.querySelector('.tv-over');
    const road = el.querySelector('.tv-road').getContext('2d');
    const cur = el.querySelector('.tv-cur');
    const ring = el.querySelector('.tv-ring');
    const insetHost = el.querySelector('.m-inset-host');
    const playBtn = el.querySelector('.m-play');
    const linkPath = el.querySelector('.m-link path');
    const linkSvg = el.querySelector('.m-link');
    const btns = [...el.querySelectorAll('.m-row button')];
    const captionEl = el.querySelector('#mouseStepText');
    const padEl = el.querySelector('.m-pad');

    const stepTexts = [
      'Oyun açıkken koltukta oynuyorsun; ayar değiştirmek için klavye ve fareye kalkmaya gerek yok.',
      'Kumandadaki ø tuşuna kısaca basınca uygulama oyunun üstüne geliyor ve Fare Modu açılıyor.',
      'Parmağını dokunmatik yüzeyde gezdirdikçe ekrandaki fare imleci hareket ediyor.',
      'Dokunmatik yüzeye bastığında tıklıyor; profil menüsünü de böyle açıyorsun.',
      '“Rahat” profiline geçince ayarlar oyun açıkken anında uygulanıyor. Sağ tık için sağ kenar ya da iki parmak da seçilebiliyor.',
      '“Oyuna Dön” düğmesine basınca oyun yeniden öne geliyor ve Fare Modu kapanıyor.',
      'İstersen ø tuşunu basılı tutup Seçenekler tuşuna basarak da Fare Modu’nu açıp kapatabilirsin.',
    ];

    mountPadArt(padEl);
    const ov = new Overlay(padEl, STAGE.w);
    const masks = new Masks(STAGE);
    const [tx, ty, tw, th] = STAGE.bboxes.touchpad;

    const STRETCH = 1.25;
    const DUR = [1.0, ...[1.8, 1.8, 1.2, 1.6, 2.0, 2.9].map((d) => d * STRETCH)];
    const START = DUR.reduce((a, d, i) => [...a, a[i] + d], [0]);
    const LEN = START[DUR.length];
    const W = 800, APP_W = 1280, APP_H = 720, ZOOM = 1.8;
    const OPTIONS = [0.757, 0.319];
    const mix = (p, q, e) => p.map((v, n) => lerp(v, q[n], e));

    const quad = quadPixels(TV_CFG.screenQuad, TV_CFG.w, TV_CFG.h);
    const qw = quad[1][0] - quad[0][0];
    const H = Math.round((W * (quad[3][1] - quad[0][1])) / qw);

    const { el: app, O } = makeOverviewWindow();
    app.classList.add('tv-app');
    const toast = makeToast();
    toast.classList.add('tv-toast');
    toast.style.right = toast.style.bottom = '0px';
    over.prepend(app);
    over.append(toast);

    const rcCard = buildFeatureCard('rightClick');
    insetHost.appendChild(rcCard.el);
    const rc = rcCard.C.rc;

    for (const c of [app, rcCard.el].flatMap((e) => [...e.querySelectorAll('button, input, select')])) c.inert = true;

    const tvArt = new Image();
    tvArt.alt = '';
    tvArt.className = 'art';
    tvArt.src = SITE_BASE + TV_CFG.file;
    el.querySelector('[data-tv-art]').appendChild(tvArt);

    const tvRefl = new Image();
    tvRefl.alt = '';
    tvRefl.className = 'tv-refl';
    tvRefl.src = SITE_BASE + TV_CFG.reflection;
    tv.appendChild(tvRefl);

    for (const e of [tv, mtv]) e.style.setProperty('--ar', TV_CFG.w / TV_CFG.h);
    tv.style.setProperty('--glass-r', `${((TV_CFG.screenCornerRadius * TV_CFG.w) / qw) * W}px`);
    for (const e of [screen, over]) e.style.height = `${H}px`;

    let G = null;
    let curStep = -1;
    let clock = 0;
    let mode = 'auto';
    let hold = 0;
    let rest = 0;
    let shown = '';

    const box = (e) => {
      let x = 0, y = 0, n = e;
      while (n && n !== app) { x += n.offsetLeft; y += n.offsetTop; n = n.offsetParent; }
      return [x, y, e.offsetWidth, e.offsetHeight];
    };
    const mid = (e) => { const [x, y, w, hh] = box(e); return [x + w / 2, y + hh / 2]; };
    const zoomTo = (cx, cy, z) => {
      const fw = APP_W / z, fh = APP_H / z;
      return [clamp(cx - fw / 2, 0, APP_W - fw), clamp(cy - fh / 2, 0, APP_H - fh), fw];
    };

    function layout() {
      const k = tv.clientWidth / TV_CFG.w;
      if (!k) return;
      screen.style.transform = over.style.transform = quadMatrix(W, H, quad.map(([x, y]) => [x * k, y * k]));

      const card = box(O.card), rows = box(O.P.padType), prof = box(O.P.profile), head = box(O.head);
      G = {
        whole: [0, 0, APP_W],
        rows: zoomTo(card[0] + card[2] / 2, (rows[1] + prof[1] + prof[3]) / 2 - 10, ZOOM),
        top: zoomTo(card[0] + card[2] / 2 - 40, head[1] + head[3] / 2 + 90, ZOOM),
        A: mid(O.card.querySelectorAll('.au-qrow .au-label')[1]),
        R: (() => { const [x, y, w, hh] = box(O.P.haptics); return [x + w * 0.35, y + hh / 2]; })(),
        P: mid(O.P.profile.button),
        C: (() => { const [x, y] = box(O.P.profile), o = O.P.profile.options[2]; return [x + o.offsetLeft + o.offsetWidth * 0.3, y + O.P.profile.pop.offsetTop + o.offsetTop + o.offsetHeight / 2]; })(),
        D: mid(O.back),
      };

      // Sahne ölçeğini hesaba katarak dokunmatik yüzey -> TV bağlantı çizgisi
      const svgRect = linkSvg.getBoundingClientRect();
      const stageScale = svgRect.width / (linkSvg.clientWidth || 1) || 1;
      const pRect = padEl.getBoundingClientRect();
      const tRect = tv.getBoundingClientRect();
      const ax = (pRect.left - svgRect.left) / stageScale + (pRect.width / stageScale) * ((tx + tw / 2) / STAGE.w);
      const ay = (pRect.top - svgRect.top) / stageScale + (pRect.height / stageScale) * ((ty + th / 2) / STAGE.h);
      const led = quadPixels([TV_CFG.indicator], TV_CFG.w, TV_CFG.h)[0];
      const bx = (tRect.left - svgRect.left) / stageScale + led[0] * k;
      const by = (tRect.top - svgRect.top) / stageScale + led[1] * k;
      linkPath.setAttribute('d', `M${ax.toFixed(0)} ${ay.toFixed(0)}C${ax.toFixed(0)} ${(ay + 140).toFixed(0)} ${(bx + 110).toFixed(0)} ${(by + 45).toFixed(0)} ${bx.toFixed(0)} ${by.toFixed(0)}`);
    }

    const stateAt = (i, t) => ({
      show: (i === 1 && t >= 0.5) || (i > 1 && i < 5) || (i === 5 && t < 0.95) || (i === 6 && t >= 2.25),
      mouse: (i === 1 && t >= 0.5) || (i > 1 && i < 5) || (i === 5 && t < 0.8) || (i === 6 && t >= 2.25),
      open: (i === 3 && t >= 0.65) || (i === 4 && t < 0.75),
      profile: i === 5 || (i === 4 && t >= 0.75) ? 2 : 0,
      pressed: i === 5 && t >= 0.72 && t < 0.86,
      toast: (i === 1 && t >= 0.5) || (i === 2 && t < 1.6) || (i === 6 && t >= 2.25) ? 'on' : (i === 5 && t >= 1.0) || (i === 6 && t < 1.4) ? 'off' : '',
    });
    const frameAt = (i, t) => {
      const { whole, rows, top } = G;
      if (i === 2) return mix(whole, rows, sstep(0, 0.56, t));
      if (i === 3 || i === 4) return rows;
      if (i === 5) return t < 0.56 ? mix(rows, top, sstep(0, 0.56, t)) : top;
      return whole;
    };
    const pointerAt = (i, t) => {
      const { A, R, P, C, D } = G;
      if (i <= 1 || i === 6) return A;
      if (i === 2) { const e = sstep(0.4, 1.0, t), q = mix(A, R, e); return [q[0], q[1] + 12 * Math.sin(e * Math.PI)]; }
      if (i === 3) return mix(R, P, sstep(0, 0.5, t));
      if (i === 4) return mix(P, C, sstep(0.1, 0.6, t));
      return mix(C, D, sstep(0.1, 0.6, t));
    };
    const clickAt = (i) => (i === 3 ? 0.6 : i === 4 ? 0.7 : i === 5 ? 0.75 : -1);
    const stepOf = (c) => { let i = 0; while (i < DUR.length - 1 && c >= START[i + 1]) i++; return [i, c - START[i]]; };

    function drawRoad(t) {
      const c = road, w = 800, hh = 600, hz = 225, cx = 400 + Math.sin(t * 0.5) * 34;
      c.fillStyle = col('--raven');
      c.fillRect(0, 0, w, hh);
      c.strokeStyle = col('--powder', 0.75);
      c.lineWidth = 1.5;
      c.beginPath(); c.moveTo(0, hz); c.lineTo(w, hz); c.stroke();
      c.strokeStyle = col('--paper', 0.2);
      c.lineWidth = 1.2;
      for (let n = 0; n < 12; n++) {
        const z = (n / 12 + t * 0.22) % 1, y = hz + (hh - hz) * z * z, half = 40 + 720 * z * z, x = lerp(cx, 400, z);
        c.beginPath(); c.moveTo(x - half, y); c.lineTo(x + half, y); c.stroke();
      }
      c.lineWidth = 2;
      for (const o of [-1, -0.5, 0.5, 1]) {
        c.strokeStyle = col('--paper', Math.abs(o) === 1 ? 0.7 : 0.26);
        c.beginPath(); c.moveTo(cx + o * 40, hz); c.lineTo(400 + o * 760, hh); c.stroke();
      }
      c.strokeStyle = col('--powder');
      c.lineWidth = 4;
      c.setLineDash([26, 26]);
      c.lineDashOffset = -t * 90;
      c.beginPath(); c.moveTo(cx, hz); c.lineTo(400, hh); c.stroke();
      c.setLineDash([]);
    }

    const updatePlayLabel = () => { playBtn.textContent = mode === 'auto' ? 'Duraklat' : 'Oynat'; };
    btns.forEach((b, i) => b.addEventListener('click', () => {
      hold = i;
      mode = 'hold';
      clock = START[i];
      updatePlayLabel();
    }));
    playBtn.addEventListener('click', () => {
      mode = mode === 'auto' ? 'paused' : 'auto';
      if (mode === 'auto' && clock >= LEN) clock = 0;
      updatePlayLabel();
    });
    window.addEventListener('resize', () => { G = null; });

    return {
      slideIndex: 4,
      onEnter() { G = null; },
      update(time, dt) {
        if (!G) layout();
        if (!G) return;

        if (mode !== 'paused') {
          if (mode === 'hold') clock = Math.min(START[hold + 1] - 0.01, clock + dt);
          else if (clock < LEN) clock = Math.min(LEN, clock + dt);
          else if ((rest += dt) > 0.8) { rest = 0; clock = 0; shown = ''; }
        }

        const [i, t0] = stepOf(Math.min(clock, LEN - 0.001));
        const t = i === 0 ? t0 : t0 / STRETCH;

        if (i !== curStep) {
          curStep = i;
          btns.forEach((b, n) => b.classList.toggle('on', n === i));
          captionEl.textContent = stepTexts[i];
        }

        const st = stateAt(i, t), showApp = st.show;
        tv.classList.toggle('app', showApp);
        if (!showApp) drawRoad(time);

        const key = JSON.stringify(st);
        if (key !== shown) {
          shown = key;
          O.P.mouse.set(st.mouse);
          O.P.profile.select(st.profile);
          O.P.profile.open(st.open);
          O.back.classList.toggle('is-pressed', st.pressed);
          toast.classList.toggle('on', !!st.toast);
          if (st.toast) toast.show(st.toast === 'on');
        }

        const rcMode = i === 4 ? (t < 1.0 ? 0 : t < 1.3 ? 1 : 2) : 0;
        insetHost.classList.toggle('on', i === 4 && t > 0.85);
        if (rc && rc.value !== rcMode) rc.set(rcMode);

        const [fx0, fy0, fw0] = frameAt(i, t), k = W / fw0;
        app.style.transform = `translate3d(${(-fx0 * k).toFixed(1)}px,${(-fy0 * k).toFixed(1)}px,0) scale(${k.toFixed(4)})`;
        toast.style.transform = `translate(${(-12 * k).toFixed(1)}px,${(-12 * k).toFixed(1)}px) scale(${(k * 0.8).toFixed(4)})`;

        const [x, y] = pointerAt(i, t);
        const toScreen = (a, b) => [(a - fx0) * k, (b - fy0) * k];
        const [sx, sy] = toScreen(x, y);
        cur.style.opacity = showApp && i > 1 && i < 6 ? 1 : 0;
        cur.style.transform = `translate3d(${sx.toFixed(1)}px,${sy.toFixed(1)}px,0)`;

        const c = clickAt(i), press = c < 0 ? 0 : pulse(t, c, 0.12), ringT = c < 0 ? -1 : (t - c) / 0.35;
        ring.style.opacity = ringT > 0 && ringT < 1 ? (1 - ringT).toFixed(2) : 0;
        if (ringT > 0 && ringT < 1) ring.style.transform = `translate3d(${sx}px,${sy}px,0) scale(${(0.3 + ringT * 1.2).toFixed(2)})`;

        const g = ov.begin();
        if (!g) return;
        const px = (d) => d / ov.k;
        if ((i >= 2 && i <= 4) || (i === 5 && t < 0.7)) {
          const toTouch = (q) => {
            const [a, b] = toScreen(q[0], q[1]), u = clamp(a / W), w = clamp(b / H);
            return [tx + tw * (0.5 + (u - 0.5) * (1 - 0.22 * w)), ty + w * th];
          };
          const finger = (a, b) => {
            glow(g, a, b, px(28), '--powder', 0.65);
            g.fillStyle = col('--powder-core');
            g.beginPath(); g.arc(a, b, px(7.5), 0, Math.PI * 2); g.fill();
          };
          masks.draw(g, 'touchpad', '--powder', 0.6 - press * 0.15);
          masks.draw(g, 'strip', '--powder', 0.72);
          if (press) masks.draw(g, 'touchpad', '--raven', press * 0.22);
          if (i === 4 && rcMode === 1) {
            g.save(); g.beginPath(); g.rect(tx + tw / 2, ty, tw / 2, th); g.clip();
            masks.draw(g, 'touchpad', '--powder-deep', 0.8);
            g.restore();
          }
          if (!(i === 4 && rcMode)) finger(...toTouch([x, y]));
          else if (rcMode === 1) finger(tx + tw * 0.76, ty + th * 0.52);
          else { finger(tx + tw * 0.4, ty + th * 0.52); finger(tx + tw * 0.6, ty + th * 0.46); }
        }

        const lightPs = (kk, s) => {
          const [a, b, r] = STAGE.ps;
          if (masks.has('ps')) masks.draw(g, 'ps', '--powder', 0.9 * kk);
          for (let n = 0; n < 3; n++) {
            const u = (s * 2 + n / 3) % 1;
            g.strokeStyle = col('--powder', (1 - u) * kk);
            g.lineWidth = px(1.6);
            g.beginPath(); g.arc(a, b, r + u * STAGE.w * 0.06, 0, Math.PI * 2); g.stroke();
          }
        };
        if (i === 1 && t < 0.7) lightPs(1 - sstep(0.45, 0.7, t), t);
        if (i === 6 && t > 1.5 && t < 2.25) {
          const kk = sstep(1.5, 1.7, t) * (1 - sstep(2.0, 2.25, t)), [ox, oy] = [OPTIONS[0] * STAGE.w, OPTIONS[1] * STAGE.h];
          lightPs(kk, t);
          glow(g, ox, oy, STAGE.w * 0.035, '--powder', 0.95 * kk);
          g.strokeStyle = col('--powder', 0.8 * kk);
          g.lineWidth = px(1.5);
          g.beginPath(); g.arc(ox, oy, STAGE.w * 0.022, 0, Math.PI * 2); g.stroke();
        }
      },
    };
  }

  // ---------------- Ortak 60 FPS Döngüsü ----------------
  const demos = [initUnplugDemo(), initFeaturesDemo(), initMouseDemo()].filter(Boolean);
  let lastNow = 0;
  let totalT = 0;
  let prevSlide = -1;

  function loop(now) {
    const dt = lastNow ? Math.min(0.06, (now - lastNow) / 1000) : 0.016;
    lastNow = now;
    totalT += dt;

    const activeIdx = window.__ds5CurrentSlide ?? 0;
    if (activeIdx !== prevSlide) {
      prevSlide = activeIdx;
      for (const d of demos) if (d.slideIndex === activeIdx) d.onEnter?.();
    }
    for (const d of demos) {
      if (d.slideIndex === activeIdx) d.update(totalT, dt);
    }
    requestAnimationFrame(loop);
  }
  requestAnimationFrame(loop);
})();
