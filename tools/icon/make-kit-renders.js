// Renders the logo kit's PNGs, web icon set and presentation board from the SVGs that
// make-kit.py writes. Needs Playwright with Chromium, and Python with Pillow for favicon.ico.
//   python3 tools/icon/make-kit.py && node tools/icon/make-kit-renders.js
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const HERE = __dirname;
const KIT = path.join(HERE, 'kit');
const SVG = (n) => fs.readFileSync(path.join(KIT, 'svg', n), 'utf8');
const RES = path.join(HERE, '..', '..', 'android', 'app', 'src', 'main', 'res', 'drawable');
const SLATE = ['#304A5A', '#1A2A35'], HONEY = ['#F6CF6A', '#E3A43E'];
const mk = (d) => fs.mkdirSync(d, { recursive: true });

// Give every gradient id in an inline SVG a unique suffix, so many can share one page.
let uid = 0;
const inline = (s, w, h) => {
  const n = ++uid;
  s = s.replace(/<\?xml[^>]*>/, '').replace(/id="([^"]+)"/g, `id="$1-${n}"`).replace(/url\(#([^)]+)\)/g, `url(#$1-${n})`);
  return s.replace(/width="[\d.]+" height="[\d.]+"/, `width="${w}" height="${h ?? w}"`);
};
const size = (s) => s.match(/viewBox="0 0 ([\d.]+) ([\d.]+)"/).slice(1).map(Number);

// The Android layers, read back from the vector drawables so the preview shows what ships.
function androidLayer(file, fills) {
  const x = fs.readFileSync(path.join(RES, file), 'utf8');
  const g = x.match(/translateX="([\d.]+)" android:translateY="([\d.]+)" android:scaleX="([\d.]+)"/);
  const paths = [...x.matchAll(/<path android:pathData="([^"]+)"([^>]*)>/g)].map(([, d, rest]) => {
    const evenodd = rest.includes('evenOdd'), cap = rest.includes('strokeLineCap'), w = (rest.match(/strokeWidth="([\d.]+)"/) || [])[1];
    const isBars = !d.includes('Z');
    return `<path d="${d}" fill="${isBars ? 'none' : fills}" ${evenodd ? 'fill-rule="evenodd"' : ''} ${w ? `stroke="${fills}" stroke-width="${w}" stroke-linejoin="round"` : ''} ${cap ? 'stroke-linecap="round"' : ''}/>`;
  });
  return g ? `<g transform="translate(${g[1]} ${g[2]}) scale(${g[3]})">${paths.join('')}</g>` : paths.join('');
}
const androidIcon = (mask, mono = false) => {
  const defs = `<defs><linearGradient id="abg" x1="0" y1="18" x2="0" y2="90" gradientUnits="userSpaceOnUse"><stop offset="0" stop-color="${SLATE[0]}"/><stop offset="1" stop-color="${SLATE[1]}"/></linearGradient>
  <linearGradient id="afg" x1="0" y1="37" x2="0" y2="219" gradientUnits="userSpaceOnUse"><stop offset="0" stop-color="${HONEY[0]}"/><stop offset="1" stop-color="${HONEY[1]}"/></linearGradient>
  <clipPath id="am">${mask}</clipPath></defs>`;
  const bg = mono ? '<rect x="0" y="0" width="108" height="108" fill="#DCE6D8"/>' : '<rect x="0" y="0" width="108" height="108" fill="url(#abg)"/>';
  const fg = androidLayer(mono ? 'ic_launcher_monochrome.xml' : 'ic_launcher_foreground.xml', mono ? '#2E4A2C' : 'url(#afg)');
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="18 18 72 72" width="72" height="72">${defs}<g clip-path="url(#am)">${bg}${fg}</g></svg>`;
};
const CIRCLE = '<circle cx="54" cy="54" r="36"/>';
const SQUIRCLE = '<rect x="18" y="18" width="72" height="72" rx="20"/>';

(async () => {
  const b = await chromium.launch();
  const page = await b.newPage();
  const shot = async (html, w, h, out, scale = 1, transparent = true) => {
    await page.setViewportSize({ width: Math.ceil(w), height: Math.ceil(h) });
    await page.setContent(`<html><body style="margin:0;background:transparent">${html}</body></html>`);
    const p = await b.newPage({ deviceScaleFactor: scale, viewport: { width: Math.ceil(w), height: Math.ceil(h) } });
    await p.setContent(`<html><body style="margin:0;background:transparent;overflow:hidden">${html}</body></html>`);
    mk(path.dirname(out));
    await p.screenshot({ path: out, omitBackground: transparent, clip: { x: 0, y: 0, width: Math.ceil(w), height: Math.ceil(h) } });
    await p.close();
  };

  // App icon PNGs: the small cut up to 24 px, the regular one from 32.
  for (const n of [16, 24, 32, 48, 64, 128, 256, 512, 1024]) {
    const s = SVG(n <= 24 ? 'dungaw-icon-small.svg' : 'dungaw-icon.svg');
    await shot(inline(s, n), n, n, path.join(KIT, 'png', `dungaw-icon-${n}.png`));
  }
  await shot(inline(SVG('dungaw-icon-flat.svg'), 512), 512, 512, path.join(KIT, 'png', 'dungaw-icon-flat-512.png'));
  for (const m of ['dungaw-mark', 'dungaw-mark-black', 'dungaw-mark-white'])
    await shot(inline(SVG(`${m}.svg`), 512), 512, 512, path.join(KIT, 'png', `${m}-512.png`));
  for (const l of ['dungaw-lockup-horizontal', 'dungaw-lockup-horizontal-reversed', 'dungaw-lockup-stacked', 'dungaw-lockup-stacked-reversed', 'dungaw-wordmark-ink', 'dungaw-wordmark-white']) {
    const s = SVG(`${l}.svg`), [w, h] = size(s);
    await shot(inline(s, w, h), w, h, path.join(KIT, 'png', `${l}@2x.png`), 2);
  }

  // Web: favicon.svg (the small cut, which is what a tab shows), PNG icons, a full-bleed
  // apple-touch icon (iOS rounds its own corners) and a maskable icon for installed web apps.
  const web = path.join(KIT, 'web'); mk(web);
  fs.writeFileSync(path.join(web, 'favicon.svg'), SVG('dungaw-icon-small.svg'));
  for (const n of [16, 32, 48]) {
    const s = SVG(n <= 24 ? 'dungaw-icon-small.svg' : 'dungaw-icon.svg');
    await shot(inline(s, n), n, n, path.join(web, `favicon-${n}.png`));
  }
  for (const n of [192, 512]) await shot(inline(SVG('dungaw-icon.svg'), n), n, n, path.join(web, `icon-${n}.png`));
  const bleed = (n, h) => {
    const mark = SVG('dungaw-mark.svg').replace(/<\?xml[^>]*>/, '').replace(/<!--[^>]*-->/, '');
    return `<div style="width:${n}px;height:${n}px;background:linear-gradient(${SLATE[0]},${SLATE[1]});display:flex;align-items:center;justify-content:center">${inline(mark, h)}</div>`;
  };
  await shot(bleed(180, 132), 180, 180, path.join(web, 'apple-touch-icon.png'), 1, false);
  await shot(bleed(512, 300), 512, 512, path.join(web, 'icon-maskable-512.png'), 1, false);
  execFileSync('python3', ['-I', '-c', `
from PIL import Image
w='${web}'
ims=[Image.open(f'{w}/favicon-{n}.png').convert('RGBA') for n in (16,32,48)]
ims[2].save(f'{w}/favicon.ico', sizes=[(16,16),(32,32),(48,48)], append_images=ims[:2])
`]);
  fs.writeFileSync(path.join(web, 'site.webmanifest'), JSON.stringify({
    name: 'Dungaw', short_name: 'Dungaw', theme_color: SLATE[1], background_color: SLATE[1], display: 'standalone',
    icons: [
      { src: 'icon-192.png', sizes: '192x192', type: 'image/png' },
      { src: 'icon-512.png', sizes: '512x512', type: 'image/png' },
      { src: 'icon-maskable-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' },
    ],
  }, null, 2) + '\n');
  fs.writeFileSync(path.join(web, 'head.html'), `<!-- Dungaw's icons, for a page's <head>. Paths are relative to where these files are served. -->
<link rel="icon" href="favicon.ico" sizes="48x48">
<link rel="icon" href="favicon.svg" type="image/svg+xml">
<link rel="apple-touch-icon" href="apple-touch-icon.png">
<link rel="manifest" href="site.webmanifest">
<meta name="theme-color" content="${SLATE[1]}">
`);

  // Android preview, drawn from the shipped vector drawables.
  await shot(`<div style="display:flex;gap:16px">${[androidIcon(CIRCLE), androidIcon(SQUIRCLE), androidIcon(CIRCLE, true)].map((s) => inline(s, 192)).join('')}</div>`,
    192 * 3 + 32, 192, path.join(KIT, 'png', 'android-preview@1x.png'));

  // Presentation board.
  const icon = SVG('dungaw-icon.svg'), small = SVG('dungaw-icon-small.svg');
  const sw = (name, hex, rgb, note) => `<div class="sw"><i style="background:${hex}"></i><b>${name}</b><span>${hex}<br>RGB ${rgb}</span><em>${note}</em></div>`;
  const board = `<style>
  *{box-sizing:border-box}body{margin:0;font:15px Inter,system-ui;color:#1A2A35;background:#F7F3EA}
  .b{width:1600px;padding:56px;display:grid;grid-template-columns:repeat(6,1fr);gap:20px}
  .c{background:#fff;border-radius:22px;padding:56px 28px 28px;display:flex;align-items:center;justify-content:center;flex-direction:column;gap:14px;position:relative;overflow:hidden}
  .c h3{position:absolute;top:18px;left:22px;margin:0;font:600 12px Inter;letter-spacing:.08em;text-transform:uppercase;color:#8A949B}
  .dark{background:linear-gradient(${SLATE[0]},${SLATE[1]})}.dark h3{color:#9FB1BC}
  .s2{grid-column:span 2}.s3{grid-column:span 3}.s4{grid-column:span 4}.s6{grid-column:span 6}.r2{grid-row:span 2}
  .title{grid-column:span 6;display:flex;justify-content:space-between;align-items:end;padding:0 4px 8px}
  .title h1{margin:0;font:700 40px Inter;letter-spacing:-.02em}.title p{margin:0;color:#5D6B74;max-width:620px;line-height:1.5}
  .task{background:#202020;border-radius:14px;height:64px;width:100%;display:flex;align-items:center;justify-content:center;gap:10px}
  .task i{width:40px;height:40px;border-radius:8px;display:flex;align-items:center;justify-content:center}.task i.on{background:#3A3A3A;box-shadow:inset 0 -3px 0 -1px #6FB2E8}
  .task i.g{background:#4A4A4A;width:28px;height:28px}
  .win{width:100%;border-radius:12px;overflow:hidden;box-shadow:0 10px 30px rgba(26,42,53,.18);background:#fff}
  .bar{height:44px;background:#EEF0F1;display:flex;align-items:end;padding:0 10px;gap:6px}
  .tab{background:#fff;border-radius:9px 9px 0 0;padding:9px 12px;display:flex;align-items:center;gap:8px;font-size:13px;min-width:180px}
  .tab.off{background:transparent;color:#6b7680}
  .addr{height:38px;margin:10px;border-radius:19px;background:#F1F2F3;display:flex;align-items:center;padding:0 14px;color:#6b7680;font-size:13px}
  .page{height:120px;margin:0 10px 10px;border-radius:8px;background:linear-gradient(#F7F3EA,#fff)}
  .phone{width:250px;height:420px;border-radius:38px;background:linear-gradient(160deg,#6C7F8E,#2A3842);padding:46px 24px;display:grid;grid-template-columns:repeat(3,1fr);gap:22px 18px;align-content:start}
  .app{display:flex;flex-direction:column;align-items:center;gap:6px;color:#fff;font-size:11px}.app i{width:56px;height:56px;border-radius:50%;background:rgba(255,255,255,.18);display:block}
  .sws{display:flex;gap:14px;width:100%}.sw{flex:1;display:flex;flex-direction:column;gap:4px;font-size:12px;color:#5D6B74}
  .sw i{height:70px;border-radius:12px;display:block;margin-bottom:6px;border:1px solid rgba(0,0,0,.06)}.sw b{color:#1A2A35;font-size:14px}.sw em{font-style:normal;color:#8A949B}
  .sizes{display:flex;align-items:end;gap:22px}.sizes div{display:flex;flex-direction:column;align-items:center;gap:8px;font-size:11px;color:#8A949B}
  .lab{font-size:12px;color:#8A949B}
  </style><div class="b">
  <div class="title"><div><h1>Dungaw</h1><p>A window, faceted and warm: honey light in a slate frame. Looking out is what a browser is for, so the mark is the window you look out of.</p></div><p class="lab">Logo kit · v1</p></div>
  <div class="c dark s2 r2" style="min-height:520px"><h3>App icon</h3>${inline(icon, 300)}</div>
  <div class="c s4"><h3>Horizontal lockup</h3>${inline(SVG('dungaw-lockup-horizontal.svg'), 560, 560 * 256 / size(SVG('dungaw-lockup-horizontal.svg'))[0])}</div>
  <div class="c dark s2"><h3>Reversed</h3>${inline(SVG('dungaw-lockup-stacked-reversed.svg'), 150, 150 * size(SVG('dungaw-lockup-stacked-reversed.svg'))[1] / size(SVG('dungaw-lockup-stacked-reversed.svg'))[0])}</div>
  <div class="c s2"><h3>Mark</h3><div style="display:flex;gap:26px;align-items:center">${inline(SVG('dungaw-mark.svg'), 96)}${inline(SVG('dungaw-mark-black.svg'), 96)}<div style="background:#1A2A35;border-radius:14px;padding:10px">${inline(SVG('dungaw-mark-white.svg'), 76)}</div></div></div>
  <div class="c s3"><h3>Sizes</h3><div class="sizes">${[128, 64, 48, 32, 24, 16].map((n) => `<div>${inline(n <= 24 ? small : icon, n)}<span>${n}</span></div>`).join('')}</div><p class="lab" style="margin:0">16 and 24 px use the small cut: a larger window, heavier bars.</p></div>
  <div class="c s3"><h3>Windows</h3>
    <div class="task"><i class="g"></i><i class="g"></i><i class="on">${inline(icon, 26)}</i><i class="g"></i><i class="g"></i></div>
    <div class="win"><div class="bar"><div class="tab">${inline(small, 16)}<span>Dungaw · New tab</span></div><div class="tab off">Quiet reading</div></div><div class="addr">Search or type a web address</div><div class="page"></div></div></div>
  <div class="c s2"><h3>Android</h3><div class="phone">${['', '', '', '', 'Dungaw', '', '', '', ''].map((l, i) => `<div class="app">${i === 4 ? inline(androidIcon(CIRCLE), 56) : '<i></i>'}<span>${l || '&nbsp;'}</span></div>`).join('')}</div></div>
  <div class="c s2"><h3>Launcher masks</h3><div style="display:flex;gap:18px">${inline(androidIcon(CIRCLE), 84)}${inline(androidIcon(SQUIRCLE), 84)}${inline(androidIcon(CIRCLE, true), 84)}</div><p class="lab" style="margin:0">Circle · rounded square · themed (Android 13+)</p></div>
  <div class="c s2"><h3>Flat, two colours</h3>${inline(SVG('dungaw-icon-flat.svg'), 150)}</div>
  <div class="c s6" style="align-items:stretch"><h3>Colour</h3><div class="sws" style="margin-top:24px">
    ${sw('Honey', HONEY[0], '246 207 106', 'Window, top')}${sw('Amber', HONEY[1], '227 164 62', 'Window, foot')}${sw('Slate', SLATE[0], '48 74 90', 'Tile, top')}${sw('Deep slate', SLATE[1], '26 42 53', 'Tile, foot · type on light')}${sw('Paper', '#F7F3EA', '247 243 234', 'Light ground')}${sw('Flat honey / slate', '#EDB654', '237 182 84 · #24394A', 'One-pass print')}
  </div></div></div>`;
  const p = await b.newPage({ deviceScaleFactor: 1, viewport: { width: 1600, height: 1000 } });
  await p.setContent(board);
  await p.screenshot({ path: path.join(KIT, 'dungaw-logo-board.png'), fullPage: true });
  await b.close();
  console.log('rendered kit/png, kit/web and kit/dungaw-logo-board.png');
})();
