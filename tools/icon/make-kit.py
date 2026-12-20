"""Builds Dungaw's app icon and its logo kit from one geometry: the faceted arched window.

The app icon is a graphite window on a near-white tile. Its shapes and sizes come from a Canva
drawing (dungaw-canva.png), its greys from the dark welcome screen. It is written as the two masters that make-icon.cs renders (dungaw.svg,
dungaw-small.svg) and the Android adaptive icon's three vector drawables. Inside the apps, light
mode shows it flipped, a near-white window on graphite: dungaw-light.svg and Android's mark_light_*.
The logo kit in kit/svg is still the earlier honey window on slate. Its PNGs, favicons and
board are rendered from those by make-kit-renders.js.

    python3 tools/icon/make-kit.py --icon     # the app icon alone; needs nothing installed
    pip install fonttools uharfbuzz
    python3 tools/icon/make-kit.py            # the app icon and the kit

The wordmark is set in Inter Display SemiBold (SIL Open Font License, which allows logo use)
and converted to outlines here, so no file needs the font.
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
KIT = os.path.join(HERE, 'kit')
RES = os.path.join(ROOT, 'android', 'app', 'src', 'main', 'res', 'drawable')
FONT = '/usr/share/fonts/opentype/inter/InterDisplay-SemiBold.otf'

# The app icon, measured from the Canva drawing (2000 px there, 256 here). Both colours run from
# the top left to the bottom right, the way light falls across the welcome screen.
APP_TILE = ('#FFFFFF', '#DADADE')
APP_WINDOW = ('#5C5C60', '#212124')
APP_HEIGHT = 204.8               # the window is 80% of the tile's height
APP_RADIUS = 44.8                # the tile's corners
ANDROID_HEIGHT = 53              # dp; the tallest whole size whose corners stay in the 66 dp circle

# The logo kit's colours
SLATE = ('#304A5A', '#1A2A35')   # tile, top to bottom
HONEY = ('#F6CF6A', '#E3A43E')   # window, top to bottom
SLATE_FLAT, HONEY_FLAT = '#24394A', '#EDB654'
INK, PAPER = '#1A2A35', '#F7F3EA'

# The window, drawn on a 256 grid. A faceted arch with an arched pane cut from it, a mullion
# and a transom that rises to meet it. Facets keep it crisp; round joins keep it soft.
FRAME = [(64, 214), (64, 120), (76, 78), (104, 50), (128, 42), (152, 50), (180, 78), (192, 120), (192, 214)]
PANE = [(86, 194), (86, 124), (96, 92), (118, 70), (128, 66), (138, 70), (160, 92), (170, 124), (170, 194)]
BARS = 'M128,66 V194 M86,132 L128,118 L170,132'
BARS_SMALL = 'M128,66 V194 M86,128 H170'          # the small cut: a level transom reads better
STROKE = 10                                         # every edge is drawn 10 units, rounded
MARK_BOX = (59, 37, 197, 219)                       # the window's extent, strokes included

poly = lambda pts: 'M' + ' L'.join(f'{x},{y}' for x, y in pts) + ' Z'
BODY = f'{poly(FRAME)} {poly(PANE)}'
TILE = 'M59 0 H197 A59 59 0 0 1 256 59 V197 A59 59 0 0 1 197 256 H59 A59 59 0 0 1 0 197 V59 A59 59 0 0 1 59 0 Z'


def fit(height, cx=128, cy=128):
    """The transform that sets the window `height` units tall, centred on (cx, cy)."""
    x0, y0, x1, y1 = MARK_BOX
    s = height / (y1 - y0)
    return s, cx - (x0 + x1) / 2 * s, cy - (y0 + y1) / 2 * s


def window(fill, body_w=STROKE, bar_w=STROKE, bars=BARS):
    return (f'<path fill="{fill}" fill-rule="evenodd" stroke="{fill}" stroke-width="{body_w}" stroke-linejoin="round" d="{BODY}"/>'
            f'<path fill="none" stroke="{fill}" stroke-width="{bar_w}" stroke-linecap="round" stroke-linejoin="round" d="{bars}"/>')


def grad(gid, colours, y0, y1):
    return (f'<linearGradient id="{gid}" x1="0" y1="{y0}" x2="0" y2="{y1}" gradientUnits="userSpaceOnUse">'
            f'<stop offset="0" stop-color="{colours[0]}"/><stop offset="1" stop-color="{colours[1]}"/></linearGradient>')


def diagonal(gid, colours, box):
    x0, y0, x1, y1 = box
    return (f'<linearGradient id="{gid}" x1="{x0}" y1="{y0}" x2="{x1}" y2="{y1}" gradientUnits="userSpaceOnUse">'
            f'<stop offset="0" stop-color="{colours[0]}"/><stop offset="1" stop-color="{colours[1]}"/></linearGradient>')


def svg(w, h, body, note):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}">\n'
            f'<!-- {note} -->\n{body}\n</svg>\n')


def icon(height=168, flat=False, small=False):
    s, tx, ty = fit(height)
    tile = SLATE_FLAT if flat else 'url(#tile)'
    win = HONEY_FLAT if flat else 'url(#honey)'
    defs = '' if flat else f'<defs>{grad("tile", SLATE, 0, 256)}{grad("honey", HONEY, 37, 219)}</defs>\n'
    w = window(win, STROKE, 16, BARS_SMALL) if small else window(win)
    return defs + f'<path fill="{tile}" d="{TILE}"/>\n<g transform="translate({tx:.2f} {ty:.2f}) scale({s:.4f})">{w}</g>'


def app_icon(small=False, flipped=False):
    tile, win = (APP_WINDOW, APP_TILE) if flipped else (APP_TILE, APP_WINDOW)
    s, tx, ty = fit(APP_HEIGHT)
    w = window('url(#window)', STROKE, 16, BARS_SMALL) if small else window('url(#window)')
    return (f'<defs>{diagonal("tile", tile, (0, 0, 256, 256))}{diagonal("window", win, MARK_BOX)}</defs>\n'
            f'<rect width="256" height="256" rx="{APP_RADIUS}" fill="url(#tile)"/>\n'
            f'<g transform="translate({tx:.2f} {ty:.2f}) scale({s:.4f})">{w}</g>')


def mark(fill, height=232):
    s, tx, ty = fit(height)
    defs = f'<defs>{grad("honey", HONEY, 37, 219)}</defs>\n' if fill.startswith('url') else ''
    return defs + f'<g transform="translate({tx:.2f} {ty:.2f}) scale({s:.4f})">{window(fill)}</g>'


# Wordmark: shaped with HarfBuzz (kerning included), outlined with fontTools.
def wordmark_paths(text, cap_px, track=0.0):
    from fontTools.ttLib import TTFont
    from fontTools.pens.svgPathPen import SVGPathPen
    from fontTools.pens.transformPen import TransformPen
    import uharfbuzz as hb
    font = TTFont(FONT)
    upem = font['head'].unitsPerEm
    cap = font['OS/2'].sCapHeight
    blob = hb.Blob.from_file_path(FONT)
    hbfont = hb.Font(hb.Face(blob))
    buf = hb.Buffer()
    buf.add_str(text)
    buf.guess_segment_properties()
    hb.shape(hbfont, buf, {'kern': True, 'liga': True})
    gs = font.getGlyphSet()
    order = font.getGlyphOrder()
    scale = cap_px / cap
    x, d = 0.0, []
    for info, pos in zip(buf.glyph_infos, buf.glyph_positions):
        pen = SVGPathPen(gs)
        gs[order[info.codepoint]].draw(TransformPen(pen, (scale, 0, 0, -scale, x + pos.x_offset * scale, 0)))
        d.append(pen.getCommands())
        x += pos.x_advance * scale + track * cap_px
    width = x - track * cap_px
    desc = -min(0, font['OS/2'].sTypoDescender) * scale
    return ' '.join(d), width, desc


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8') as f:
        f.write(text)


def write_kit():
    k = lambda n: os.path.join(KIT, 'svg', n)
    write(k('dungaw-icon.svg'), svg(256, 256, icon(168), 'Dungaw app icon.'))
    write(k('dungaw-icon-small.svg'), svg(256, 256, icon(200, small=True), 'Dungaw app icon, 16-24 px cut.'))
    write(k('dungaw-icon-flat.svg'), svg(256, 256, icon(168, flat=True), 'Dungaw app icon in two flat colours (print, embroidery, single-pass use).'))
    write(k('dungaw-mark.svg'), svg(256, 256, mark('url(#honey)'), 'Dungaw window mark, honey, no tile.'))
    write(k('dungaw-mark-black.svg'), svg(256, 256, mark('#000000'), 'Dungaw window mark, black.'))
    write(k('dungaw-mark-white.svg'), svg(256, 256, mark('#FFFFFF'), 'Dungaw window mark, white (for dark backgrounds).'))

    # Wordmark and lockups. Cap height 96 next to a 256 icon; 0.5 cap of tracking-free kerning.
    cap = 96
    d, ww, desc = wordmark_paths('Dungaw', cap)
    pad = 4
    word_h = cap + desc
    for name, col in (('ink', INK), ('white', '#FFFFFF')):
        write(k(f'dungaw-wordmark-{name}.svg'), svg(round(ww + 2 * pad), round(word_h + 2 * pad),
              f'<path fill="{col}" transform="translate({pad} {cap + pad})" d="{d}"/>', f'Dungaw wordmark ({name}), Inter Display SemiBold as outlines.'))

    gap = 60
    hw = round(256 + gap + ww + pad)
    base = 128 + cap / 2                              # cap height centred on the icon
    for name, col in (('', INK), ('-reversed', '#FFFFFF')):
        body = icon(168) + f'\n<path fill="{col}" transform="translate({256 + gap} {base:.2f})" d="{d}"/>'
        write(k(f'dungaw-lockup-horizontal{name}.svg'), svg(hw, 256, body, f'Dungaw horizontal lockup{" for dark backgrounds" if name else ""}.'))

    scap = 72
    sd, sw, sdesc = wordmark_paths('Dungaw', scap)
    sw_total = max(256, round(sw + 2 * pad))
    sh = round(256 + 48 + scap + sdesc + pad)
    ix = (sw_total - 256) / 2
    for name, col in (('', INK), ('-reversed', '#FFFFFF')):
        body = (f'<g transform="translate({ix:.2f} 0)">{icon(168)}</g>\n'
                f'<path fill="{col}" transform="translate({(sw_total - sw) / 2:.2f} {256 + 48 + scap})" d="{sd}"/>')
        write(k(f'dungaw-lockup-stacked{name}.svg'), svg(sw_total, sh, body, f'Dungaw stacked lockup{" for dark backgrounds" if name else ""}.'))
    print('wrote kit/svg; wordmark', round(ww), 'x', round(word_h))


def write_app_icon():
    # Masters for make-icon.cs (256 grid): the regular cut and the 16-24 px cut.
    write(os.path.join(HERE, 'dungaw.svg'), svg(256, 256, app_icon(), 'Dungaw: a faceted arched window, graphite on near-white. Built by make-kit.py; 32 px and up.'))
    write(os.path.join(HERE, 'dungaw-small.svg'), svg(256, 256, app_icon(small=True), 'Dungaw, the 16-24 px cut: heavier bars, a level transom. Built by make-kit.py.'))
    write(os.path.join(HERE, 'dungaw-light.svg'), svg(256, 256, app_icon(flipped=True), 'Dungaw inside the app in light mode: the icon flipped, near-white on graphite. Built by make-kit.py.'))

    # Android adaptive icon: 108 dp layers, the launcher shows the middle 72 and may cut a 66 dp circle.
    s, tx, ty = fit(ANDROID_HEIGHT * 256 / 108)       # in 256-grid units, then scaled to 108 below
    g = 108 / 256
    tx, ty, s = tx * g, ty * g, s * g
    head = ('<?xml version="1.0" encoding="utf-8"?>\n{c}\n<vector xmlns:android="http://schemas.android.com/apk/res/android"\n'
            '    xmlns:aapt="http://schemas.android.com/aapt"\n    android:width="108dp" android:height="108dp"\n'
            '    android:viewportWidth="108" android:viewportHeight="108">\n')
    argb = lambda c: '#FF' + c[1:]

    def agrad(attr, c, box):
        x0, y0, x1, y1 = box
        return (f'\n            <aapt:attr name="android:{attr}">\n                <gradient android:type="linear" android:startX="{x0}" '
                f'android:startY="{y0}" android:endX="{x1}" android:endY="{y1}"\n                    '
                f'android:startColor="{argb(c[0])}" android:endColor="{argb(c[1])}" />\n            </aapt:attr>')

    def apath(d, fill, stroke, w, cap=False, evenodd=False):
        a = f'        <path android:pathData="{d}"'
        if evenodd: a += ' android:fillType="evenOdd"'
        a += f' android:strokeWidth="{w}" android:strokeLineJoin="round"'
        if cap: a += ' android:strokeLineCap="round"'
        inner = ''
        for attr, col in (('fillColor', fill), ('strokeColor', stroke)):
            if col is None: continue
            if isinstance(col, tuple): inner += agrad(attr, col, MARK_BOX)
            else: a += f' android:{attr}="{argb(col)}"'
        return a + (f'>{inner}\n        </path>\n' if inner else ' />\n')

    grp = f'    <group android:translateX="{tx:.3f}" android:translateY="{ty:.3f}" android:scaleX="{s:.5f}" android:scaleY="{s:.5f}">\n'
    layer = lambda c: grp + apath(BODY, c, c, STROKE, evenodd=True) + apath(BARS, None, c, STROKE, cap=True) + '    </group>\n</vector>\n'
    tile = lambda c: f'    <path android:pathData="M0,0 H108 V108 H0 Z">{agrad("fillColor", c, (18, 18, 90, 90))}\n    </path>\n</vector>\n'
    write(os.path.join(RES, 'ic_launcher_background.xml'), head.format(c='<!-- Dungaw\'s tile: near-white, shaded to the bottom right of the part that shows (tools/icon/make-kit.py). -->')
          + tile(APP_TILE))
    write(os.path.join(RES, 'mark_light_background.xml'), head.format(c='<!-- The tile of the mark in light mode, inside the app: graphite (tools/icon/make-kit.py). -->')
          + tile(APP_WINDOW))
    write(os.path.join(RES, 'mark_light_foreground.xml'), head.format(c='<!-- The window of the mark in light mode, inside the app: near-white (tools/icon/make-kit.py). -->')
          + layer(APP_TILE))
    write(os.path.join(RES, 'ic_launcher_foreground.xml'), head.format(c='<!-- Dungaw\'s window in graphite: a faceted arch, its pane, mullion and transom (tools/icon/make-kit.py). -->')
          + layer(APP_WINDOW))
    write(os.path.join(RES, 'ic_launcher_monochrome.xml'), head.format(c='<!-- Themed icon: the window alone, in one colour (tools/icon/make-kit.py). -->').replace('    xmlns:aapt="http://schemas.android.com/aapt"\n', '')
          + layer('#FFFFFF'))
    print('wrote the app icon masters and Android drawables')


if __name__ == '__main__':
    write_app_icon()
    if '--icon' not in sys.argv:
        write_kit()
