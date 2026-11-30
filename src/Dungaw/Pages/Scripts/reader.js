// Reading mode: the article alone, in an overlay over the page (Esc or the same
// shortcut leaves it, and the page underneath is untouched). Readability.js is
// prepended by Dungaw, which also fills in the settings and the token below
// (the placeholders are only named in code, never in comments, as they're replaced).
(() => {
  const open = window.__dungawReader;
  if (open) { open.close(); return 'closed'; }

  let article;
  try { article = new Readability(document.cloneNode(true), { charThreshold: 400 }).parse(); } catch { }
  if (!article || !article.content || (article.textContent || '').trim().length < 400) return 'none';

  const TOKEN = '__TOKEN__';
  const prefs = __PREFS__;   // { font: 'serif'|'sans', size: number, width: 'narrow'|'medium'|'wide' }
  const widths = { narrow: 600, medium: 720, wide: 880 };
  const fonts = {
    serif: 'Georgia, "Iowan Old Style", "Palatino Linotype", serif',
    sans: '"Segoe UI Variable Text", "Segoe UI", system-ui, sans-serif',
  };

  const host = document.createElement('div');
  host.style.cssText = 'all:initial;position:fixed;inset:0;z-index:2147483646';
  const root = host.attachShadow({ mode: 'closed' });
  // A constructed stylesheet, not a <style> tag: pages whose security policy
  // forbids inline styles (Wikipedia, GitHub, ...) would drop the tag.
  const sheet = new CSSStyleSheet();
  sheet.replaceSync(`
    :host{all:initial}
    .dg-page{position:fixed;inset:0;overflow:auto;background:#fbfbf8;color:#1b1b1b;
          color-scheme:light dark;-webkit-font-smoothing:antialiased}
    @media (prefers-color-scheme: dark){ .dg-page{background:#1c1c1e;color:#e6e6e6} a{color:#8ab4ff} }
    .dg-bar{position:sticky;top:0;display:flex;justify-content:flex-end;gap:4px;padding:10px 14px;
         background:inherit;font:13px "Segoe UI Variable Text","Segoe UI",system-ui}
    .dg-bar button{font:inherit;color:inherit;background:transparent;border:0;border-radius:6px;
                padding:6px 10px;cursor:pointer;opacity:.7}
    .dg-bar button:hover{opacity:1;background:rgba(127,127,127,.15)}
    .dg-article{margin:0 auto;padding:8px 24px 120px;line-height:1.65}
    .dg-title{font-size:1.9em;line-height:1.2;margin:.4em 0 .2em}
    .dg-meta{opacity:.6;font-size:.85em;margin-bottom:2em}
    img,video,figure,iframe{max-width:100%;height:auto}
    figure{margin:1.5em 0} figcaption{font-size:.85em;opacity:.7}
    pre,code{font-family:"Cascadia Mono",Consolas,monospace;font-size:.88em}
    pre{overflow:auto;padding:12px;border-radius:8px;background:rgba(127,127,127,.12)}
    blockquote{margin:1.2em 0;padding-left:1em;border-left:3px solid rgba(127,127,127,.4);opacity:.9}
    a{color:#2958c4}
    table{border-collapse:collapse;max-width:100%;display:block;overflow:auto}
    td,th{border:1px solid rgba(127,127,127,.3);padding:4px 8px}
  `);
  root.adoptedStyleSheets = [sheet];
  root.innerHTML = `
  <div class="dg-page">
    <div class="dg-bar">
      <button data-a="smaller" title="Smaller text">A&minus;</button>
      <button data-a="bigger" title="Bigger text">A+</button>
      <button data-a="font" title="Serif or sans-serif">Font</button>
      <button data-a="width" title="Narrower or wider">Width</button>
      <button data-a="close" title="Leave reading mode (Esc)">&#x2715;</button>
    </div>
    <div class="dg-article"><h1 class="dg-title"></h1><div class="dg-meta"></div><div class="dg-body"></div></div>
  </div>`;

  const page = root.querySelector('.dg-page');
  const art = root.querySelector('.dg-article');
  root.querySelector('.dg-title').textContent = article.title || document.title;
  root.querySelector('.dg-meta').textContent =
    [article.byline, article.siteName || location.hostname].filter(Boolean).join(' · ');
  // Readability returns cleaned HTML; inside a shadow root, any script in it stays inert.
  root.querySelector('.dg-body').innerHTML = article.content;

  function apply() {
    art.style.maxWidth = widths[prefs.width] + 'px';
    art.style.fontFamily = fonts[prefs.font];
    art.style.fontSize = prefs.size + 'px';
  }
  apply();

  const save = () => { try { chrome.webview.postMessage({ dungaw: TOKEN, reader: prefs }); } catch { } };
  root.querySelector('.dg-bar').addEventListener('click', e => {
    const a = e.target.closest('button')?.dataset.a;
    if (a === 'close') return close();
    if (a === 'smaller') prefs.size = Math.max(14, prefs.size - 1);
    if (a === 'bigger') prefs.size = Math.min(30, prefs.size + 1);
    if (a === 'font') prefs.font = prefs.font === 'serif' ? 'sans' : 'serif';
    if (a === 'width') prefs.width = { narrow: 'medium', medium: 'wide', wide: 'narrow' }[prefs.width];
    apply(); save();
  });

  const overflow = document.documentElement.style.overflow;
  document.documentElement.style.overflow = 'hidden';
  const onKey = e => { if (e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); close(); } };
  window.addEventListener('keydown', onKey, true);
  (document.body || document.documentElement).appendChild(host);
  page.tabIndex = -1; page.focus();

  function close() {
    window.removeEventListener('keydown', onKey, true);
    document.documentElement.style.overflow = overflow;
    host.remove();
    delete window.__dungawReader;
  }
  Object.defineProperty(window, '__dungawReader', { value: { close }, configurable: true });
  return 'open';
})();
