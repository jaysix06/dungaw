// Dungaw website: scroll-driven motion, the comparison race and the FAQ.
(() => {
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches;
  const clamp = (v, a = 0, b = 1) => Math.min(b, Math.max(a, v));
  const range = (p, from, to) => clamp((p - from) / (to - from));
  const easeOut = t => 1 - Math.pow(1 - t, 3);
  const easeInOut = t => (t < .5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2);
  const $ = (s, el = document) => el.querySelector(s);
  const $$ = (s, el = document) => [...el.querySelectorAll(s)];

  const bench = window.DUNGAW_BENCH || null;
  const us = bench && bench.browsers.find(b => b.name === 'Dungaw');

  /* ---------- Figures from the benchmark ---------- */
  // Idle CPU is shown for a browser just opened with its own new tab: what it costs
  // while you're not using it.
  const IDLE_KEY = 'blankIdleCpu';
  // Dungaw's own process, and what the pages' engine adds, with the ten sites open.
  if (us && us.appMemoryMB) {
    const count = (name, value) => $$(`[data-stat="${name}"]`).forEach(el => { el.dataset.value = value; });
    const say = (name, text) => $$(`[data-stat-text="${name}"]`).forEach(el => { el.textContent = text; });
    count('app-cpu', us.appIdleCpu);
    count('app-memory', us.appMemoryMB);
    say('pages-cpu', `${(us.idleCpu - us.appIdleCpu).toFixed(1)}%`);
    say('pages-memory', `${((us.memoryMB - us.appMemoryMB) / 1024).toFixed(1)} GB`);
  }

  /* ---------- The latest release ---------- */
  // The download links always fetch the newest release (GitHub's /releases/latest/download),
  // and its version and the sizes of its installer and update come from GitHub too, so the
  // page never names old ones. Offline or rate-limited, the figures written in the page stay.
  fetch('https://api.github.com/repos/jaysix06/dungaw/releases/latest', { headers: { Accept: 'application/vnd.github+json' } })
    .then(r => (r.ok ? r.json() : null))
    .then(release => {
      if (!release || !release.tag_name) return;
      const version = release.tag_name.replace(/^v/i, '');
      $$('[data-version]').forEach(el => { el.textContent = version; });
      const setup = (release.assets || []).find(a => a.name === 'DungawBrowser-win-Setup.exe');
      if (setup && setup.size) {
        const mb = Math.round(setup.size / (1024 * 1024));
        $$('[data-download-size]').forEach(el => { el.textContent = `${mb} MB`; });
        $$('[data-stat="download"]').forEach(el => {
          el.dataset.value = mb;
          if (statsCounted) countUp(el);   // it had already counted up to the page's own figure
        });
      }
      const update = (release.assets || []).find(a => /-delta\.nupkg$/.test(a.name));
      if (update && update.size) {
        const mb = Math.max(1, Math.round(update.size / (1024 * 1024)));
        $$('[data-stat-text="update"]').forEach(el => { el.textContent = `${mb} MB`; });
      }
    })
    .catch(() => {});

  /* ---------- The Android app ---------- */
  // Android releases are tagged android-v1.2.3 and never marked Latest (that stays the
  // Windows one), so the newest is looked for among the recent releases. The link written
  // in the page is used if GitHub can't be reached.
  const isAndroid = /Android/i.test(navigator.userAgent);
  if (isAndroid) {
    // On a phone, the hero's download is the Android one.
    $$('.ctas .btn:not(.btn-ghost), .nav-end .btn').forEach(el => {
      el.setAttribute('data-android-apk', '');
      el.href = $('.droid-copy [data-android-apk]').href;
      const note = $('[data-download-size]', el);
      if (note) { note.removeAttribute('data-download-size'); note.setAttribute('data-android-size', ''); }
      const icon = $('i', el);
      if (icon) icon.className = 'ph ph-android-logo';
      [...el.childNodes].filter(n => n.nodeType === 3 && n.textContent.trim()).forEach(n => {
        n.textContent = el.closest('.nav') ? 'Download' : ' Download for Android ';
      });
    });
    const tag = $('.s2 .pill-tag');
    if (tag) tag.innerHTML = '<i class="ph ph-android-logo"></i> Version <span data-android-version>' + ($('[data-android-version]')?.textContent || '') + '</span> for Android 10 and later';
    $$('[data-android-size]').forEach(el => { el.textContent = $('.droid-copy [data-android-size]')?.textContent || el.textContent; });
  }
  fetch('https://api.github.com/repos/jaysix06/dungaw/releases?per_page=30', { headers: { Accept: 'application/vnd.github+json' } })
    .then(r => (r.ok ? r.json() : null))
    .then(releases => {
      const release = (releases || []).find(r => !r.draft && !r.prerelease && /^android-v/i.test(r.tag_name));
      const apk = release && (release.assets || []).find(a => /\.apk$/i.test(a.name));
      if (!apk) return;
      $$('[data-android-apk]').forEach(el => { el.href = apk.browser_download_url; });
      $$('[data-android-version]').forEach(el => { el.textContent = release.tag_name.replace(/^android-v/i, ''); });
      if (apk.size) {
        const mb = (apk.size / (1024 * 1024)).toFixed(2);   // small enough that 2.44 says more than 2
        $$('[data-android-size]').forEach(el => { el.textContent = `${mb} MB`; });
      }
    })
    .catch(() => {});
  const fmt =(v, decimals = 0) => Number(v).toLocaleString('en-US', { minimumFractionDigits: decimals, maximumFractionDigits: decimals });

  function countUp(el, duration = 1200) {
    const target = parseFloat(el.dataset.value || el.textContent) || 0;
    const decimals = parseInt(el.dataset.decimals || '0', 10);
    if (reduce || target === 0) { el.textContent = fmt(target, decimals); return; }
    const t0 = performance.now();
    const tick = now => {
      const t = easeOut(clamp((now - t0) / duration));
      el.textContent = fmt(target * t, decimals);
      if (t < 1) requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  }

  /* ---------- Smooth scrolling ---------- */
  let lenis = null;
  function startLenis() {
    if (reduce || !window.Lenis) return;
    lenis = new window.Lenis({ lerp: 0.1, smoothWheel: true });
  }

  $$('a[href^="#"]').forEach(a => a.addEventListener('click', e => {
    const id = a.getAttribute('href');
    const target = id === '#top' ? document.body : $(id);
    if (!target) return;
    e.preventDefault();
    wake();
    if (lenis) lenis.scrollTo(id === '#top' ? 0 : target, { offset: -84, duration: 1.4 });
    else window.scrollTo({ top: id === '#top' ? 0 : target.getBoundingClientRect().top + scrollY - 84, behavior: reduce ? 'auto' : 'smooth' });
  }));

  /* ---------- Navbar ---------- */
  const nav = $('#nav');
  let pill = null;
  function updateNav() {
    const next = scrollY > 16;
    if (next !== pill) { pill = next; nav.classList.toggle('is-pill', next); }
  }

  /* ---------- Hero: through the window ---------- */
  const hero = $('.hero');
  const stage = $('#stage');
  const wall = $('#wall');
  const win = $('#window');
  const scene2 = $('#scene2');
  const s1 = $('#s1');
  const hint = $('#scroll-hint');
  const title = $('#s2-title');
  const reveals = $$('.reveal-s2');
  const ctas = $('.ctas');

  // One span per word, so each can arrive on its own.
  const words = title.textContent.trim().split(' ');
  title.setAttribute('aria-label', title.textContent.trim().replace(/ /g, ' '));
  title.innerHTML = words.map(w => `<span class="w" aria-hidden="true">${w}</span>`).join(' ');
  const wordEls = $$('.w', title);

  let zoomTo = 3;
  function measure() {
    // How far the camera has to travel for the window to pass the screen's edges.
    const w = win.offsetWidth, h = win.offsetHeight;
    zoomTo = clamp(Math.max(3, 1.12 * innerWidth / w, 1.12 * innerHeight / h), 3, 7);
  }

  let statsCounted = false;
  let lastP = -1;
  function updateHero() {
    const r = hero.getBoundingClientRect();
    const travel = r.height - innerHeight;
    const p = reduce ? 1 : clamp(-r.top / travel);
    if (Math.abs(p - lastP) < 0.0005) return;
    lastP = p;

    // Scene 1: the camera moves in, then the wall lets go.
    const zoom = easeInOut(range(p, 0, 0.55));
    wall.style.setProperty('--ws', (1 + (zoomTo - 1) * zoom).toFixed(4));
    wall.style.setProperty('--wo', (1 - range(p, 0.42, 0.6)).toFixed(3));
    wall.style.visibility = p >= 0.6 ? 'hidden' : 'visible';
    const s1t = range(p, 0, 0.18);
    s1.style.setProperty('--s1o', (1 - s1t).toFixed(3));
    s1.style.setProperty('--s1y', (s1t * 40).toFixed(1));
    hint.style.setProperty('--s1o', (1 - range(p, 0, 0.06)).toFixed(3));

    // Scene 2 settles from slightly near to its place.
    scene2.style.setProperty('--s2s', (1.25 - 0.25 * easeOut(range(p, 0, 0.62))).toFixed(4));

    // The headline, word by word.
    wordEls.forEach((el, i) => {
      const t = easeOut(range(p, 0.58 + i * 0.045, 0.72 + i * 0.045));
      el.style.opacity = t.toFixed(3);
      el.style.transform = `translateY(${((1 - t) * 40).toFixed(1)}%)`;
      el.style.filter = t >= 1 ? 'none' : `blur(${((1 - t) * 10).toFixed(2)}px)`;
    });

    // Then the line under it, the buttons and the four figures.
    reveals.forEach(el => {
      const at = parseFloat(el.dataset.at || '0.8');
      el.style.setProperty('--o', easeOut(range(p, at, at + 0.08)).toFixed(3));
    });
    ctas.style.pointerEvents = p > 0.86 ? 'auto' : 'none';

    if (!statsCounted && p > 0.9) {
      statsCounted = true;
      $$('#stats [data-count]').forEach((el, i) => setTimeout(() => countUp(el), i * 80));
    }
  }

  /* ---------- Showcase and footer wordmark ---------- */
  const showcase = $('#showcase');
  const markMask = $('#mark-mask');
  const mark = $('#mark');
  function updateLater() {
    if (reduce) return;
    const vh = innerHeight;
    const sr = showcase.getBoundingClientRect();
    showcase.style.setProperty('--sc', easeOut(clamp((vh - sr.top) / (vh * 0.7))).toFixed(3));
    // The glints go once and a half around the edge while the screenshot crosses the screen.
    const pass = clamp((vh - sr.top) / (vh + sr.height));
    showcase.style.setProperty('--glaze', `${(20 + pass * 540).toFixed(1)}deg`);
    const mr = markMask.getBoundingClientRect();
    mark.style.setProperty('--f', easeOut(clamp((vh - mr.top) / mr.height)).toFixed(4));
  }

  /* ---------- Frame loop ---------- */
  // Nothing runs while the page sits still: the loop starts on scroll, wheel, touch,
  // keys or resize, and stops a few frames after the scroll (smooth or not) settles.
  let running = false;
  let quietFrames = 0;
  function frame(time) {
    if (lenis) lenis.raf(time);
    updateNav();
    updateHero();
    updateLater();
    const moving = lenis ? !!lenis.isScrolling : false;
    quietFrames = moving ? 0 : quietFrames + 1;
    if (quietFrames < 12) requestAnimationFrame(frame);
    else running = false;
  }
  function kick() {
    quietFrames = 0;
    if (!running) { running = true; requestAnimationFrame(frame); }
  }

  /* ---------- Ambient motion rests when the visitor does ---------- */
  // The drifting light, the window's sheen and the scroll hint move while someone is
  // using the page, and pause after a few seconds without input, or when off screen.
  const root = document.documentElement;
  let idleTimer = 0;
  function wake() {
    kick();
    root.classList.remove('is-idle');
    clearTimeout(idleTimer);
    idleTimer = setTimeout(() => root.classList.add('is-idle'), 4000);
  }
  ['scroll', 'wheel', 'touchstart', 'touchmove', 'pointermove', 'pointerdown', 'keydown']
    .forEach(type => addEventListener(type, wake, { passive: true }));
  document.addEventListener('visibilitychange', () => { if (!document.hidden) wake(); });

  function setupFieldPausing() {
    if (!('IntersectionObserver' in window)) return;
    const io = new IntersectionObserver(entries => {
      entries.forEach(e => e.target.classList.toggle('is-off', !e.isIntersecting));
    });
    $$('.field, .window').forEach(el => io.observe(el));
  }

  /* ---------- Rise-ins ---------- */
  function setupRises() {
    // A small stagger between neighbours that arrive together.
    const groups = new Map();
    $$('.rise').forEach(el => {
      const parent = el.parentElement;
      const i = groups.get(parent) || 0;
      groups.set(parent, i + 1);
      el.style.setProperty('--d', `${Math.min(i, 6) * 60}ms`);
    });
    if (reduce || !('IntersectionObserver' in window)) { $$('.rise').forEach(el => el.classList.add('is-in')); return; }
    const io = new IntersectionObserver(entries => {
      entries.forEach(e => { if (e.isIntersecting) { e.target.classList.add('is-in'); io.unobserve(e.target); } });
    }, { rootMargin: '0px 0px -8% 0px', threshold: 0.08 });
    $$('.rise').forEach(el => io.observe(el));
  }

  /* ---------- Comparison: the bars race from zero ---------- */
  const METRICS = [
    { key: 'installedMB', title: 'App size', unit: 'MB', decimals: 0, note: 'The installed program on disk.' },
    { key: 'memoryMB', title: 'Memory', unit: 'MB', decimals: 0, note: '10 sites open, every process counted (WebView2 included for Dungaw).' },
    { key: IDLE_KEY, title: 'Idle CPU', unit: '%', decimals: 2, note: 'Just opened, its own new tab, left alone.' },
  ];

  function buildCharts() {
    const host = $('#charts');
    if (!bench || !us) {
      host.innerHTML = '<p class="method">The measurements are being taken.</p>';
      return;
    }
    const others = bench.browsers.filter(b => b !== us);
    METRICS.forEach(m => {
      const rows = [us, ...others.slice().sort((a, b) => a[m.key] - b[m.key])].filter(b => b[m.key] != null);
      const max = Math.max(...rows.map(b => b[m.key])) || 1;
      const card = document.createElement('article');
      card.className = 'chart glass rise';
      card.innerHTML = `
        <div class="chart-head"><h3>${m.title}</h3><span class="lb">Lower is better</span></div>
        <p class="chart-note">${m.note}</p>
        <div class="bars">
          ${rows.map(b => `
            <div class="bar-row${b === us ? ' is-us' : ''}" data-value="${b[m.key]}">
              <div class="bar-label">${b === us ? `<b>${b.name}</b>` : `<span>${b.name}</span>`}<span class="val"><span class="v">0</span> ${m.unit}</span></div>
              <div class="track"><span class="fill"></span></div>
            </div>`).join('')}
        </div>`;
      card.dataset.max = max;
      card.dataset.decimals = m.decimals;
      host.appendChild(card);
    });

    const missing = (bench.missing || []).filter(n => n !== 'Dungaw');
    const names = bench.browsers.map(b => `${b.name} ${b.version}`).join(', ');
    // A browser kept from an earlier run carries its own date.
    const earlier = bench.browsers.filter(b => b.measured).map(b => `${b.name}'s figures are from an earlier run of the same test on the same PC, ${b.measured}. `).join('');
    const sites = bench.sites.map(s => new URL(s).hostname.replace(/^www\./, '')).join(', ');
    $('#method').innerHTML =
      `Measured ${bench.date} on ${bench.machine.cpu}, ${bench.machine.ramGB} GB of memory, ${bench.machine.windows}: ${names}. ` +
      earlier +
      `Each browser ran in a fresh profile with its default settings (so Dungaw's blocker and Brave's Shields were on), after one warm-up launch; the figure is the median of ${bench.method.runs} runs. ` +
      `Memory is the private working set of the browser's whole process tree, averaged over a minute with ${bench.sites.length} sites open as tabs (${sites}). ` +
      `Idle CPU is the share of the whole processor the same processes used, just opened with the browser's own new tab and nobody touching it. ` +
      `App size is the installed program; Dungaw also uses the WebView2 runtime that's part of Windows. ` +
      (missing.length ? `${missing.join(' and ')} ${missing.length > 1 ? "weren't" : "wasn't"} installed on the test PC. ` : '') +
      `The script is <a href="https://github.com/jaysix06/dungaw/blob/main/tools/bench.ps1"><code>tools/bench.ps1</code></a>; run it on your own PC.`;
  }

  function race(card) {
    const max = parseFloat(card.dataset.max);
    const decimals = parseInt(card.dataset.decimals, 10);
    const rows = $$('.bar-row', card).map(r => ({ v: parseFloat(r.dataset.value), fill: $('.fill', r), text: $('.v', r) }));
    const draw = front => rows.forEach(r => {
      const v = Math.min(r.v, front);
      r.fill.style.width = `${(v / max) * 100}%`;
      r.fill.classList.toggle('is-dot', v === r.v && r.v / max < 0.03);
      r.text.textContent = fmt(v, decimals);
    });
    if (reduce) { draw(max); return; }
    // Every bar grows at the same pace; the longest takes 1.6 s, so the shortest stops first.
    const t0 = performance.now();
    const tick = now => {
      const t = clamp((now - t0) / 1600);
      draw(easeOut(t) * max);
      if (t < 1) requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  }

  function setupRace() {
    const cards = $$('#charts .chart');
    if (!('IntersectionObserver' in window)) { cards.forEach(race); return; }
    const io = new IntersectionObserver(entries => {
      entries.forEach(e => {
        if (!e.isIntersecting) return;
        io.unobserve(e.target);
        setTimeout(() => race(e.target), reduce ? 0 : 250);
      });
    }, { threshold: 0.45 });
    cards.forEach(c => io.observe(c));
  }

  /* ---------- FAQ ---------- */
  $$('.qa button').forEach(btn => btn.addEventListener('click', () => {
    const open = btn.getAttribute('aria-expanded') !== 'true';
    btn.setAttribute('aria-expanded', String(open));
    btn.closest('.qa').classList.toggle('is-open', open);
  }));
  // A link to a question opens its answer as it arrives.
  $$('a[href^="#q"]').forEach(a => a.addEventListener('click', () => {
    const btn = $(a.getAttribute('href'));
    if (btn && btn.getAttribute('aria-expanded') !== 'true') btn.click();
  }));

  /* ---------- Start ---------- */
  buildCharts();
  setupRises();
  setupRace();
  measure();
  setupFieldPausing();
  addEventListener('resize', () => { measure(); lastP = -1; kick(); });
  if (reduce) {
    $$('#stats [data-count]').forEach(el => countUp(el));
  }
  updateNav(); updateHero(); updateLater();   // first state before anything paints
  const begin = () => { startLenis(); wake(); };
  if (document.readyState === 'complete') begin(); else addEventListener('load', begin);
})();
