// Ctrl+Shift+H: pick something on the page to hide for good.
// Hover to outline, Up/Down to take the bigger or smaller element, click to hide,
// Esc to stop. The chosen selector goes to Dungaw, which keeps it for the site.
// Dungaw fills in the token below; it only lets this script report a pick.
(() => {
  if (window.__dungawPicker) { window.__dungawPicker.stop(); return 'stopped'; }
  const TOKEN = '__TOKEN__';
  const post = m => chrome.webview.postMessage(Object.assign({ dungaw: TOKEN }, m));

  const host = document.createElement('div');
  host.style.cssText = 'all:initial;position:fixed;inset:0;pointer-events:none;z-index:2147483647';
  const root = host.attachShadow({ mode: 'closed' });
  // Constructed, not a <style> tag, which pages with a strict security policy drop.
  const sheet = new CSSStyleSheet();
  sheet.replaceSync(`
    .box{position:fixed;border:2px solid #e5484d;background:rgba(229,72,77,.14);border-radius:4px;
         pointer-events:none;transition:left 60ms,top 60ms,width 60ms,height 60ms;box-sizing:border-box}
    .tip{position:fixed;left:50%;bottom:18px;transform:translateX(-50%);max-width:80vw;
         font:13px "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;color:#fff;background:#1b1b1b;
         padding:8px 12px;border-radius:8px;box-shadow:0 6px 24px rgba(0,0,0,.35);pointer-events:none;
         white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
    .tip b{font-weight:600}
    .sel{opacity:.65;margin-left:10px;font-family:"Cascadia Mono",Consolas,monospace;font-size:12px}
  `);
  root.adoptedStyleSheets = [sheet];
  root.innerHTML = '<div class="box"></div><div class="tip"></div>';
  const box = root.querySelector('.box');
  const tip = root.querySelector('.tip');
  (document.body || document.documentElement).appendChild(host);

  // Ids a site chose (cookie-banner, newsletterModal) rather than generated ones
  // (Wikipedia's mwCQ, React's :r1:, hashes), which change between visits.
  const stableId = id => /^[A-Za-z][\w-]*$/.test(id) && id.length >= 3
    && !/\d{3,}|[a-f0-9]{8,}/i.test(id)
    && !(id.length < 8 && /[a-z][A-Z]|[A-Z]{2}/.test(id));
  const stableClass = c => /^[A-Za-z_-][\w-]*$/.test(c) && c.length < 32
    && !/\d{3,}|[a-f0-9]{6,}|__[a-z0-9]{4,}|--[a-z0-9]{5,}/i.test(c);

  function part(el) {
    if (el.id && stableId(el.id)) return '#' + CSS.escape(el.id);
    let s = el.tagName.toLowerCase();
    const cls = [...el.classList].filter(stableClass).slice(0, 3);
    if (cls.length) s += '.' + cls.map(c => CSS.escape(c)).join('.');
    const parent = el.parentElement;
    if (parent && [...parent.children].filter(c => c !== el && c.matches(s)).length) {
      const sameTag = [...parent.children].filter(c => c.tagName === el.tagName);
      s += ':nth-of-type(' + (sameTag.indexOf(el) + 1) + ')';
    }
    return s;
  }

  // The shortest chain of parts, from the element up, that matches only it.
  function selectorFor(el) {
    const parts = [];
    for (let cur = el; cur && cur !== document.documentElement && parts.length < 8; cur = cur.parentElement) {
      const p = part(cur);
      parts.unshift(p);
      const s = parts.join(' > ');
      try { if (document.querySelectorAll(s).length === 1) return s; } catch { }
      if (p.startsWith('#')) break;
    }
    return parts.join(' > ');
  }

  let target = null;
  const smaller = [];
  function show(el) {
    target = el;
    const r = el.getBoundingClientRect();
    box.style.left = r.left + 'px'; box.style.top = r.top + 'px';
    box.style.width = r.width + 'px'; box.style.height = r.height + 'px';
    tip.innerHTML = '<b>Click to hide</b> &nbsp;Up/Down: bigger or smaller &nbsp;Esc: stop<span class="sel"></span>';
    tip.querySelector('.sel').textContent = selectorFor(el);
  }

  function pickAt(x, y) {
    const el = document.elementFromPoint(x, y);
    if (!el || el === document.documentElement || el === document.body || el === host) return;
    if (el !== target) { smaller.length = 0; show(el); }
  }

  const swallow = e => { e.preventDefault(); e.stopImmediatePropagation(); };
  const onMove = e => pickAt(e.clientX, e.clientY);
  const onClick = e => {
    swallow(e);
    if (!target) return;
    const selector = selectorFor(target);
    // Gone now, not only next time.
    const sheet = window.__dungawUserSheet || new CSSStyleSheet();
    if (!window.__dungawUserSheet) {
      Object.defineProperty(window, '__dungawUserSheet', { value: sheet, configurable: true });
      document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];
    }
    try { sheet.insertRule(selector + '{display:none!important}', sheet.cssRules.length); } catch { }
    post({ hide: selector });
    stop();
  };
  const onKey = e => {
    if (e.key === 'Escape') { swallow(e); stop(); }
    else if (e.key === 'ArrowUp' && target && target.parentElement && target.parentElement !== document.body
             && target.parentElement !== document.documentElement) {
      swallow(e); smaller.push(target); show(target.parentElement);
    } else if (e.key === 'ArrowDown' && smaller.length) { swallow(e); show(smaller.pop()); }
  };
  const onScroll = () => { if (target) show(target); };

  const events = [['mousemove', onMove], ['click', onClick], ['mousedown', swallow], ['mouseup', swallow],
                  ['pointerdown', swallow], ['pointerup', swallow], ['contextmenu', swallow], ['keydown', onKey]];
  for (const [name, fn] of events) window.addEventListener(name, fn, true);
  window.addEventListener('scroll', onScroll, true);

  function stop() {
    for (const [name, fn] of events) window.removeEventListener(name, fn, true);
    window.removeEventListener('scroll', onScroll, true);
    host.remove();
    delete window.__dungawPicker;
  }
  Object.defineProperty(window, '__dungawPicker', { value: { stop }, configurable: true });
  return 'started';
})();
