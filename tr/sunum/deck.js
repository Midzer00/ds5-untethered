(function () {
  'use strict';

  const stage = document.getElementById('stage');
  const slides = Array.from(document.querySelectorAll('.slide'));
  const total = slides.length;

  const slideCounter = document.getElementById('slideCounter');
  const progressFill = document.getElementById('progressFill');

  const overviewModal = document.getElementById('overviewModal');
  const overviewGrid = document.getElementById('overviewGrid');

  const heroVideo = document.getElementById('heroVideo');
  const promoVideo = document.getElementById('promoVideo');

  let current = 0;
  let overviewOpen = false;
  window.__ds5CurrentSlide = 0;

  // Kapak videosunu 0.75x hızda akıcı döngüde oynat
  const HERO_SPEED = 0.75;
  if (heroVideo) {
    const applySpeed = () => { heroVideo.playbackRate = HERO_SPEED; };
    heroVideo.addEventListener('loadedmetadata', applySpeed);
    heroVideo.addEventListener('play', applySpeed);
    applySpeed();
  }

  function fitStage() {
    const vv = window.visualViewport;
    const vw = (vv ? vv.width : window.innerWidth) || document.documentElement.clientWidth || 1920;
    const vh = (vv ? vv.height : window.innerHeight) || document.documentElement.clientHeight || 1080;
    document.body.classList.toggle('is-fullscreen', !!document.fullscreenElement);

    // Tüm ekran oranlarına (16:9, MacBook 16:10, geniş tarayıcı, 4:3) sıfır boşlukla adapte ol:
    // Temel ölçek en az 1920x1080 sanal alan garantiler, fazladan genişlik/yükseklik esnek yayılır.
    const scale = Math.max(0.15, Math.min(vw / 1920, vh / 1080));
    const stageW = Math.ceil(vw / scale);
    const stageH = Math.ceil(vh / scale);

    stage.style.width = `${stageW}px`;
    stage.style.height = `${stageH}px`;
    stage.style.left = '0px';
    stage.style.top = '0px';
    stage.style.transformOrigin = '0 0';
    stage.style.transform = `scale(${scale})`;
  }
  window.addEventListener('resize', fitStage);
  window.visualViewport?.addEventListener('resize', fitStage);
  document.addEventListener('fullscreenchange', fitStage);
  fitStage();

  slides.forEach((sl, idx) => {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = 'ov-item';
    btn.innerHTML = `
      <div class="ov-num">SLAYT ${String(idx + 1).padStart(2, '0')}</div>
      <div class="ov-title">${sl.dataset.title || ''}</div>
    `;
    btn.addEventListener('click', () => {
      toggleOverview(false);
      goTo(idx);
    });
    overviewGrid.appendChild(btn);
  });

  function goTo(index) {
    const target = Math.max(0, Math.min(total - 1, index));
    slides.forEach((sl, i) => {
      sl.classList.toggle('active', i === target);
      sl.classList.toggle('prev', i < target);
    });

    // Tanıtım videosu Slayt 8'de (index === 7)
    if (target !== 7 && promoVideo && !promoVideo.paused) {
      promoVideo.pause();
    }
    if (target === 0 && heroVideo) {
      heroVideo.playbackRate = HERO_SPEED;
      if (heroVideo.paused) heroVideo.play().catch(() => {});
    }

    current = target;
    window.__ds5CurrentSlide = current;
    slideCounter.textContent = `${String(current + 1).padStart(2, '0')} / ${String(total).padStart(2, '0')}`;
    progressFill.style.width = `${((current + 1) / total) * 100}%`;

    Array.from(overviewGrid.children).forEach((el, i) => {
      el.classList.toggle('current', i === current);
    });

    try {
      history.replaceState(null, '', `#${current + 1}`);
    } catch (_) {}
  }

  function applyHash() {
    const h = parseInt(location.hash.replace('#', ''), 10);
    if (!isNaN(h) && h >= 1 && h <= total && h - 1 !== current) {
      goTo(h - 1);
    }
  }
  const initialHash = parseInt(location.hash.replace('#', ''), 10);
  if (!isNaN(initialHash) && initialHash >= 1 && initialHash <= total) {
    goTo(initialHash - 1);
  } else {
    goTo(0);
  }
  window.addEventListener('hashchange', applyHash);

  document.getElementById('prevBtn').addEventListener('click', () => goTo(current - 1));
  document.getElementById('nextBtn').addEventListener('click', () => goTo(current + 1));

  function toggleOverview(force) {
    overviewOpen = typeof force === 'boolean' ? force : !overviewOpen;
    overviewModal.classList.toggle('open', overviewOpen);
    document.getElementById('btnOverview').classList.toggle('active', overviewOpen);
  }

  function toggleFullscreen() {
    if (!document.fullscreenElement) {
      document.documentElement.requestFullscreen().catch(() => {});
    } else {
      document.exitFullscreen().catch(() => {});
    }
  }

  function replayActiveMedia() {
    if (current === 0 && heroVideo) {
      heroVideo.currentTime = 0;
      heroVideo.playbackRate = HERO_SPEED;
      heroVideo.play().catch(() => {});
    } else if (current === 7 && promoVideo) {
      promoVideo.currentTime = 0;
      promoVideo.play().catch(() => {});
    } else {
      const sl = slides[current];
      sl.classList.remove('active');
      void sl.offsetWidth;
      sl.classList.add('active');
    }
  }

  document.getElementById('btnOverview').addEventListener('click', () => toggleOverview());
  document.getElementById('closeOverviewBtn').addEventListener('click', () => toggleOverview(false));
  document.getElementById('btnFullscreen').addEventListener('click', toggleFullscreen);

  document.addEventListener('keydown', (e) => {
    if (e.target && (e.target.tagName === 'INPUT' || e.target.tagName === 'TEXTAREA')) return;

    if (e.key === 'Escape') {
      const fm = document.getElementById('featModal');
      if (fm && fm.classList.contains('open')) { fm.classList.remove('open'); return; }
      if (overviewOpen) toggleOverview(false);
      return;
    }
    if (e.key === 'g' || e.key === 'G') { e.preventDefault(); toggleOverview(); return; }
    if (e.key === 'f' || e.key === 'F') { e.preventDefault(); toggleFullscreen(); return; }
    if (e.key === 'r' || e.key === 'R') { e.preventDefault(); replayActiveMedia(); return; }

    if (overviewOpen) return;

    if (['ArrowRight', 'ArrowDown', 'PageDown', ' '].includes(e.key)) {
      e.preventDefault();
      goTo(current + 1);
    } else if (['ArrowLeft', 'ArrowUp', 'PageUp', 'Backspace'].includes(e.key)) {
      e.preventDefault();
      goTo(current - 1);
    } else if (e.key === 'Home') {
      e.preventDefault();
      goTo(0);
    } else if (e.key === 'End') {
      e.preventDefault();
      goTo(total - 1);
    }
  });

  // Slayt 3: Mimari Düğüm İnceleyici
  const archDetailText = document.getElementById('archDetailText');
  document.querySelectorAll('.arch-node').forEach((node) => {
    node.addEventListener('click', () => {
      archDetailText.textContent = node.dataset.detail;
    });
  });

  // Slayt 8: Tanıtım Videosu Düğmesi
  const playPromoBtn = document.getElementById('playPromoBtn');
  if (playPromoBtn && promoVideo) {
    playPromoBtn.addEventListener('click', () => {
      if (promoVideo.paused) promoVideo.play();
      else promoVideo.pause();
    });
  }

  // Slayt 10: Çeviri Arayüzü Sekmeleri
  const translateShot = document.getElementById('translateShot');
  document.querySelectorAll('#translateTabs .seg-btn').forEach((btn) => {
    btn.addEventListener('click', () => {
      document.querySelectorAll('#translateTabs .seg-btn').forEach((b) => b.classList.remove('active'));
      btn.classList.add('active');
      translateShot.src = btn.dataset.tshot;
    });
  });
})();
