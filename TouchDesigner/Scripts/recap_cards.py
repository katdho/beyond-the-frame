"""
recap_cards.py -- turn each visit's Frame Reveal stills into a shareable before/after card.

TouchDesigner saves stills per visit into  recaps/<session>_<tag>.png  with tags
    phone       PHONE_VIEW split (the film on a phone vs. as intended)
    frame       the closed Director's Frame
    expanded    the world beyond the frame
    perspective the new viewpoint
This script groups them by session and writes
    recaps/cards/<session>_card.png    1080x1350  (feed post)
    recaps/cards/<session>_story.png   1080x1920  (story / vertical)
Each card carries the tagline, the date and a QR code to the reserve / gift page.
It only ever uses projection stills, never camera images of visitors.

Runs outside TouchDesigner, with any Python 3.9+:
    pip install pillow "qrcode[pil]"

    python recap_cards.py --url https://YOUR-PUBLIC-LINK#gift              # process what's there, then exit
    python recap_cards.py --url https://YOUR-PUBLIC-LINK#gift --watch      # keep watching during the exhibition
    python recap_cards.py --url https://YOUR-PUBLIC-LINK#gift --make-qr ../assets/qr.png   # QR for TD's end card
    python recap_cards.py --demo                                           # fake stills -> sample cards

Paths default to the folder layout from the TD kit README (run from Scripts/).
Fonts: Cormorant Garamond and DM Sans ship in Scripts/fonts (SIL Open Font License); system fonts are the fallback.
"""
import argparse
import os
import re
import sys
import time
from datetime import datetime

try:
    from PIL import Image, ImageChops, ImageDraw, ImageEnhance, ImageFilter, ImageFont, ImageOps
except ImportError:
    sys.exit('Needs Pillow:  pip install pillow "qrcode[pil]"')

try:
    import qrcode
except ImportError:
    qrcode = None

# Beyond the Frame look (matches the deck and the gift page): jungle-night ground, bone ink, amber and gold,
# hazard stripes, Cinzel for display, Oswald spaced capitals for labels, DM Sans for text, frame corners.
BG = (10, 12, 8)            # jungle night
PANEL = (20, 26, 15)
LINE = (47, 53, 36)
INK = (239, 230, 207)       # bone
MUTE = (166, 158, 134)
HAZARD = (232, 163, 61)     # amber
AMBER = (242, 193, 78)      # gold
MOSS = (93, 122, 50)
TAGLINE = 'The movie doesn\u2019t end at the frame.'
TAGS = ('phone', 'frame', 'expanded', 'perspective')
NAME_RE = re.compile(r'^(?P<session>.+)_(?P<tag>%s)\.png$' % '|'.join(TAGS))

FONT_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'fonts')   # Scripts/fonts (SIL OFL)
FONT_CANDIDATES = {
    'display': [os.path.join(FONT_DIR, 'Cinzel-Black.ttf'), os.path.join(FONT_DIR, 'CormorantGaramond-SemiBold.ttf'), 'C:/Windows/Fonts/georgiab.ttf',
                '/System/Library/Fonts/Supplemental/Georgia Bold.ttf', '/usr/share/fonts/truetype/dejavu/DejaVuSerif-Bold.ttf'],
    'italic': [os.path.join(FONT_DIR, 'Cinzel-Bold.ttf'), os.path.join(FONT_DIR, 'CormorantGaramond-SemiBoldItalic.ttf'), 'C:/Windows/Fonts/georgiai.ttf',
               '/System/Library/Fonts/Supplemental/Georgia Italic.ttf', '/usr/share/fonts/truetype/dejavu/DejaVuSerif-Italic.ttf'],
    'bold': [os.path.join(FONT_DIR, 'Oswald-SemiBold.ttf'), os.path.join(FONT_DIR, 'DMSans-Bold.ttf'), 'C:/Windows/Fonts/segoeuib.ttf', 'C:/Windows/Fonts/arialbd.ttf',
             '/System/Library/Fonts/Supplemental/Arial Bold.ttf', '/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf'],
    'regular': [os.path.join(FONT_DIR, 'DMSans-Regular.ttf'), 'C:/Windows/Fonts/segoeui.ttf', 'C:/Windows/Fonts/arial.ttf',
                '/System/Library/Fonts/Supplemental/Arial.ttf', '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf'],
}


def font(kind, size, override=None):
    for path in ([override] if override and kind in ('bold', 'regular') else []) + FONT_CANDIDATES[kind]:
        if path and os.path.exists(path):
            try:
                return ImageFont.truetype(path, size)
            except OSError:
                pass
    try:
        return ImageFont.load_default(size)      # Pillow >= 10.1
    except TypeError:
        return ImageFont.load_default()


# --------------------------------------------------------------------------- helpers

def fit(img, w, h):
    """Cover-crop an image to exactly w x h (centre)."""
    return ImageOps.fit(img.convert('RGB'), (w, h), Image.LANCZOS, centering=(0.5, 0.5))


def tracked(d, xy, text, f, fill, spacing):
    """Text with letter spacing (Pillow has none), for the uppercase eyebrows. Returns the width."""
    x, y = xy
    for ch in text:
        d.text((x, y), ch, font=f, fill=fill)
        x += d.textlength(ch, font=f) + spacing
    return x - xy[0] - spacing


def tracked_width(d, text, f, spacing):
    return sum(d.textlength(ch, font=f) for ch in text) + spacing * (len(text) - 1)


def hazard(d, box, stripe=None):
    """Amber/black diagonal hazard stripes filling box (x, y, w, h), clipped to the box."""
    x, y, w, h = (int(v) for v in box)
    stripe = stripe or max(6, h)
    tile = Image.new('RGB', (w, h), BG)
    td = ImageDraw.Draw(tile)
    i = -h
    while i < w:
        td.polygon([(i, h), (i + h, 0), (i + h + stripe, 0), (i + stripe, h)], fill=HAZARD)
        i += stripe * 2
    d._image.paste(tile, (x, y))


def corner_ticks(d, box, color=INK, n=26, w=3):
    x, y, bw, bh = box
    for cx, cy, sx, sy in ((x, y, 1, 1), (x + bw, y, -1, 1), (x, y + bh, 1, -1), (x + bw, y + bh, -1, -1)):
        d.line([(cx, cy), (cx + sx * n, cy)], fill=color, width=w)
        d.line([(cx, cy), (cx, cy + sy * n)], fill=color, width=w)


def content_box(img, thresh=22, ignore_bottom=0.0):
    """Bounding box of everything that differs from the image's corner colour (the empty surround).
    ignore_bottom: fraction of the height at the bottom to skip (e.g. TouchDesigner's own labels)."""
    rgb = img.convert('RGB')
    if ignore_bottom:
        rgb = rgb.crop((0, 0, rgb.width, int(rgb.height * (1 - ignore_bottom))))
    bg = Image.new('RGB', rgb.size, rgb.getpixel((2, 2)))
    diff = ImageChops.difference(rgb, bg).convert('L').point(lambda v: 255 if v > thresh else 0)
    diff = diff.filter(ImageFilter.MinFilter(5))          # ignore hairlines and stray pixels
    return diff.getbbox() or (0, 0) + rgb.size


def crop_to_aspect(img, box, aspect, pad=0.06):
    """Crop around box (padded), grown to the target aspect and kept inside the image."""
    W, H = img.size
    x0, y0, x1, y1 = box
    bw, bh = x1 - x0, y1 - y0
    bw, bh = bw * (1 + 2 * pad), bh * (1 + 2 * pad)
    if bw / bh < aspect: bw = bh * aspect
    else: bh = bw / aspect
    bw, bh = min(bw, W), min(bh, H)
    if bw / bh > aspect: bw = bh * aspect
    else: bh = bw / aspect
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    left = min(max(0, cx - bw / 2), W - bw)
    top = min(max(0, cy - bh / 2), H - bh)
    return img.crop((int(left), int(top), int(left + bw), int(top + bh)))


def tight(img, aspect, pad=0.06, ignore_bottom=0.0):
    """Drop the empty grey/black around a still's content, at the panel's aspect."""
    return crop_to_aspect(img, content_box(img, ignore_bottom=ignore_bottom), aspect, pad)


def phone_tile(film, w, h, fonts=None):
    """'On a phone': the film small, letterboxed and washed out inside a drawn phone wireframe,
    with a notification on top, on a warm lit-room ground."""
    tile = Image.new('RGB', (w, h), (52, 47, 38))
    d = ImageDraw.Draw(tile)
    # phone body (landscape), sized to the tile
    bw = int(w * 0.70)
    bh = int(bw * 0.50)
    if bh > h * 0.60:
        bh = int(h * 0.60); bw = int(bh / 0.50)
    bx, by = (w - bw) // 2, int(h * 0.40 - bh / 2)
    r = int(bh * 0.14)
    d.rounded_rectangle([bx, by, bx + bw, by + bh], radius=r, fill=(14, 14, 13), outline=INK, width=3)
    # side buttons (wireframe ticks on the top edge)
    for ox, ln in ((0.22, 0.10), (0.36, 0.06)):
        x0 = bx + int(bw * ox)
        d.line([(x0, by - 2), (x0 + int(bw * ln), by - 2)], fill=INK, width=4)
    # screen
    m = int(bh * 0.09)
    sx0, sy0, sx1, sy1 = bx + m * 2, by + m, bx + bw - m * 2, by + bh - m
    d.ellipse([bx + m - 5, by + bh // 2 - 5, bx + m + 5, by + bh // 2 + 5], fill=(40, 42, 46), outline=(90, 86, 74))
    # the film fills the whole screen, washed out like a bright phone in a lit room
    swid, shei = sx1 - sx0, sy1 - sy0
    shot = ImageOps.fit(film.convert('RGB'), (swid, shei), Image.LANCZOS)
    shot = ImageEnhance.Contrast(ImageEnhance.Brightness(shot).enhance(1.12)).enhance(0.72)
    mask = Image.new('L', (swid, shei), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, swid - 1, shei - 1], radius=int(r * 0.45), fill=255)
    tile.paste(shot, (sx0, sy0), mask)
    # notification banner
    nb_h = int(shei * 0.26)
    nx0, ny0, nx1, ny1 = sx0 + int(swid * 0.05), sy0 + int(shei * 0.06), sx1 - int(swid * 0.05), sy0 + int(shei * 0.06) + nb_h
    d.rounded_rectangle([nx0, ny0, nx1, ny1], radius=max(4, nb_h // 4), fill=(28, 30, 25))
    ic = int(nb_h * 0.56)
    d.rounded_rectangle([nx0 + 10, ny0 + (nb_h - ic) // 2, nx0 + 10 + ic, ny0 + (nb_h + ic) // 2], radius=max(2, ic // 4), fill=(77, 199, 97))
    ft = font('regular', max(10, int(nb_h * 0.36)), fonts)
    d.text((nx0 + 20 + ic, ny0 + nb_h / 2), 'Group chat \u00b7 14 new messages', font=ft, fill=INK, anchor='lm')
    return tile


def compare_tiles(c, film, box, f_label, fonts=None):
    """'On a phone' (the film inside a phone wireframe) beside 'As intended' (the film, full tile)."""
    x, y, w, h = box
    gap = 14
    tw = (w - gap) // 2
    c.paste(phone_tile(film, tw, h, fonts), (x, y))
    d = ImageDraw.Draw(c)
    d.rectangle([x, y, x + tw - 1, y + h - 1], outline=LINE, width=2)
    panel(c, None, (x, y, tw, h), 'ON A PHONE', f_label)
    panel(c, film, (x + tw + gap, y, tw, h), 'AS INTENDED', f_label, ticks=True)


def panel(canvas, img, box, label, f_label, ticks=False):
    x, y, w, h = box
    d = ImageDraw.Draw(canvas)
    if img is not None:
        canvas.paste(fit(img, w, h), (x, y))
        d.rectangle([x, y, x + w - 1, y + h - 1], outline=LINE, width=2)
    if ticks:                                   # cinematic frame corners
        corner_ticks(d, (x + 14, y + 14, w - 28, h - 28))
    if label:                                   # an uppercase pill, bottom-left
        sp = 2
        tw = tracked_width(d, label, f_label, sp)
        px, py = 16, 10
        bx, by = x + 26, y + h - 26 - f_label.size - 2 * py
        d.rectangle([bx, by, bx + tw + 2 * px, by + f_label.size + 2 * py + 4], fill=BG)
        d.rectangle([bx, by, bx + 4, by + f_label.size + 2 * py + 4], fill=HAZARD)
        tracked(d, (bx + px + 4, by + py - 4), label, f_label, INK, sp)


def make_qr(url, size, dark=BG, light=INK):
    """Ink modules on ivory (dark on light scans on every phone)."""
    if not qrcode:
        return None
    q = qrcode.QRCode(error_correction=qrcode.constants.ERROR_CORRECT_M, border=2, box_size=10)
    q.add_data(url)
    q.make(fit=True)
    img = q.make_image(fill_color=dark, back_color=light).convert('RGB')
    return img.resize((size, size), Image.NEAREST)


def qr_block(c, url, x, y, qs, fonts=None):
    """The QR on an ivory tile inside frame corners, with 'RESERVE OR GIFT' and 'Spring 2027' under it."""
    d = ImageDraw.Draw(c)
    qr = make_qr(url, qs)
    if not qr:
        return
    pad = 14
    d.rectangle([x - pad, y - pad, x + qs + pad, y + qs + pad], fill=INK)
    c.paste(qr, (x, y))
    corner_ticks(d, (x - pad - 12, y - pad - 12, qs + 2 * pad + 24, qs + 2 * pad + 24), color=AMBER, n=22, w=3)
    f1, f2 = font('bold', 22, fonts), font('regular', 22, fonts)
    cap = 'RESERVE OR GIFT'
    tw = tracked_width(d, cap, f1, 2)
    tracked(d, (x + (qs - tw) / 2, y + qs + pad + 22), cap, f1, AMBER, 2)
    sub = 'Spring 2027'
    d.text((x + (qs - d.textlength(sub, font=f2)) / 2, y + qs + pad + 52), sub, font=f2, fill=MUTE)


def qr_badge(url, path, size=1000):
    """Standalone square QR for TouchDesigner's end card, in the same look."""
    c = Image.new('RGB', (size, size), BG)
    d = ImageDraw.Draw(c)
    qs = int(size * 0.62)
    x = (size - qs) // 2
    y = int(size * 0.12)
    qr = make_qr(url, qs)
    pad = int(size * 0.025)
    d.rectangle([x - pad, y - pad, x + qs + pad, y + qs + pad], fill=INK)
    c.paste(qr, (x, y))
    corner_ticks(d, (x - pad - 22, y - pad - 22, qs + 2 * pad + 44, qs + 2 * pad + 44), color=AMBER, n=46, w=6)
    f1, f2 = font('bold', int(size * 0.05)), font('italic', int(size * 0.055))
    cap = 'RESERVE OR GIFT'
    tw = tracked_width(d, cap, f1, 6)
    tracked(d, ((size - tw) / 2, y + qs + pad + int(size * 0.07)), cap, f1, AMBER, 6)
    sub = 'BEYOND THE FRAME'
    d.text(((size - d.textlength(sub, font=f2)) / 2, y + qs + pad + int(size * 0.14)), sub, font=f2, fill=INK)
    hazard(d, (0, size - int(size * 0.03), size, int(size * 0.03)))
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    c.save(path)


def session_date(session):
    m = re.match(r'(\d{8})', session)
    if not m:
        return ''
    try:
        d = datetime.strptime(m.group(1), '%Y%m%d')
        return f'{d:%a}, {d:%b} {d.day}, {d.year}'
    except ValueError:
        return ''


# --------------------------------------------------------------------------- card layouts

def build_card(stills, session, url, story=False, fonts=None):
    W = 1080
    H = 1920 if story else 1350
    M = 60
    pw = W - 2 * M
    c = Image.new('RGB', (W, H), BG)
    d = ImageDraw.Draw(c)
    hazard(d, (0, 0, W, 14))
    hazard(d, (0, H - 14, W, 14))
    f_eye = font('bold', 24, fonts)
    f_title = font('display', 96 if story else 80)
    f_label = font('bold', 22, fonts)
    f_tag = font('italic', 40 if story else 34)
    f_small = font('regular', 24, fonts)

    # header: wordmark eyebrow + place/date, then the title
    y = M + 6
    tracked(d, (M, y), 'BEYOND THE FRAME', f_eye, AMBER, 5)
    date = session_date(session)
    right = ('LOS ANGELES' + (f'  \u00b7  {date.upper()}' if date else ''))
    rw = tracked_width(d, right, f_eye, 2)
    tracked(d, (W - M - rw, y), right, f_eye, MUTE, 2)
    y += f_eye.size + (40 if story else 26)
    d.text((M, y), 'PHONES DOWN.', font=f_title, fill=HAZARD)
    y += int(f_title.size * 1.05) + (36 if story else 24)

    first = stills.get('phone') or stills.get('frame')
    first_label = 'ON A PHONE  VS.  AS INTENDED' if 'phone' in stills else 'AS INTENDED'

    rest = []
    if story and 'phone' in stills and 'frame' in stills:
        rest.append(('frame', 'THE DIRECTOR\u2019S FRAME'))
    rest.append(('expanded' if 'expanded' in stills else 'frame',
                 'BEYOND THE FRAME' if 'expanded' in stills else 'THE DIRECTOR\u2019S FRAME'))
    if story and 'perspective' in stills:
        rest.append(('perspective', 'A NEW PERSPECTIVE'))

    # share the height that's left above the footer (QR tile + captions)
    qs = 170 if story else 150
    footer_h = qs + 150
    if story:
        ph = 340
        space = H - M - footer_h - y - ph - 22
        sh = int(space / len(rest)) - 22
        if sh < 240 and rest[-1][0] == 'perspective':      # too tight: leave the extra viewpoint out
            rest.pop()
            sh = min(420, int(space / len(rest)) - 22)
    else:
        ph, sh = 300, 480
    if 'phone' in stills:
        film = stills.get('frame')
        film = film.crop(content_box(film)) if film is not None else tight(first, 2.39)
        compare_tiles(c, film, (M, y, pw, ph), f_label, fonts)
    else:
        panel(c, tight(first, pw / ph), (M, y, pw, ph), first_label, f_label)
    y += ph + 22
    for tag, label in rest:
        img = stills[tag].crop(content_box(stills[tag])) if tag == 'frame' else stills[tag]
        panel(c, img, (M, y, pw, sh), label, f_label, ticks=True)
        y += sh + 22

    # footer: hazard rule, tagline (carved serif capitals), trust line; QR tile at the right
    fy = y + 22
    hazard(d, (M, fy, 120, 10))
    ty = fy + 26
    tag_w = W - 2 * M - (qs + 70 if url else 0)
    words, lines, line = TAGLINE.upper().split(), [], ''
    for w_ in words:                                   # wrap the tagline to the space left of the QR
        test = (line + ' ' + w_).strip()
        if d.textlength(test, font=f_tag) <= tag_w: line = test
        else: lines.append(line); line = w_
    lines.append(line)
    for ln in lines:
        d.text((M, ty), ln, font=f_tag, fill=AMBER)
        ty += int(f_tag.size * 1.1)
    ty += 10
    d.text((M, ty), 'Made from the projection. No photos of you.', font=f_small, fill=MUTE)
    if url:
        qr_block(c, url, W - M - qs - 14, fy + 14, qs, fonts)
    return c


# --------------------------------------------------------------------------- session scanning

def scan(recap_dir):
    sessions = {}
    for name in os.listdir(recap_dir):
        m = NAME_RE.match(name)
        if not m:
            continue
        path = os.path.join(recap_dir, name)
        s = sessions.setdefault(m['session'], {'files': {}, 'mtime': 0.0})
        s['files'][m['tag']] = path
        s['mtime'] = max(s['mtime'], os.path.getmtime(path))
    return sessions


def ready(s, settle):
    f = s['files']
    if not ('frame' in f or 'phone' in f):
        return False
    if 'perspective' in f:                       # the visit got all the way through
        return True
    return time.time() - s['mtime'] > settle    # or nothing new for a while


def process(recap_dir, out_dir, url, settle, force, fonts):
    os.makedirs(out_dir, exist_ok=True)
    made = []
    for session, s in sorted(scan(recap_dir).items()):
        card = os.path.join(out_dir, f'{session}_card.png')
        story = os.path.join(out_dir, f'{session}_story.png')
        if not force and os.path.exists(card):
            continue
        if not ready(s, settle):
            continue
        try:
            stills = {k: Image.open(v) for k, v in s['files'].items()}
            build_card(stills, session, url, story=False, fonts=fonts).save(card, optimize=True)
            build_card(stills, session, url, story=True, fonts=fonts).save(story, optimize=True)
            made.append(session)
            print('[recap] made', os.path.relpath(card), '+ story')
        except Exception as e:                   # a half-written PNG: try again next pass
            print('[recap] skipped', session, '-', e)
    return made


# --------------------------------------------------------------------------- demo stills

def demo_stills(recap_dir):
    """Paint stand-in stills (sky, valley, spire) so the layout can be checked without TD."""
    os.makedirs(recap_dir, exist_ok=True)
    session = time.strftime('%Y%m%d_%H%M%S') + '_v1'
    W, H = 1920, 1080

    def valley(img, box, dim=1.0):
        x0, y0, x1, y1 = box
        d = ImageDraw.Draw(img)
        for i in range(y1 - y0):
            t = i / (y1 - y0)
            col = tuple(int((a + (b - a) * t) * dim) for a, b in zip((26, 34, 50), (201, 138, 92)))
            d.line([(x0, y0 + i), (x1, y0 + i)], fill=col)
        w, h = x1 - x0, y1 - y0
        d.polygon([(x0, y0 + h * .62), (x0 + w * .3, y0 + h * .5), (x0 + w * .6, y0 + h * .55),
                   (x1, y0 + h * .45), (x1, y1), (x0, y1)], fill=tuple(int(c * dim) for c in (60, 57, 67)))
        d.polygon([(x0 + w * .63, y0 + h * .74), (x0 + w * .645, y0 + h * .36), (x0 + w * .69, y0 + h * .36),
                   (x0 + w * .705, y0 + h * .74)], fill=tuple(int(c * dim) for c in (38, 36, 43)))
        d.rectangle([x0, y0 + h * .78, x1, y1], fill=tuple(int(c * dim) for c in (29, 28, 33)))

    def frame_mask(img, frac):
        d = ImageDraw.Draw(img)
        fw, fh = W * frac, W * frac / 2.39
        x0, y0 = (W - fw) / 2, (H - fh) / 2
        d.rectangle([0, 0, W, y0], fill=0); d.rectangle([0, y0 + fh, W, H], fill=0)
        d.rectangle([0, 0, x0, H], fill=0); d.rectangle([x0 + fw, 0, W, H], fill=0)
        d.rectangle([x0, y0, x0 + fw, y0 + fh], outline=(200, 195, 185), width=2)

    frame = Image.new('RGB', (W, H)); valley(frame, (0, 0, W, H)); frame_mask(frame, .62)
    expanded = Image.new('RGB', (W, H)); valley(expanded, (0, 0, W, H))
    persp = Image.new('RGB', (W, H)); valley(persp, (0, 0, W, H), dim=.8)
    phone = Image.new('RGB', (W, H), (0, 0, 0))
    d = ImageDraw.Draw(phone)
    d.rectangle([0, 0, W // 2, H], fill=(77, 74, 69))
    d.rounded_rectangle([W * .25 - 310, H / 2 - 185, W * .25 + 310, H / 2 + 185], 26, fill=(10, 10, 12))
    valley(phone, (int(W * .25 - 288), int(H / 2 - 120), int(W * .25 + 288), int(H / 2 + 120)), dim=1.25)
    d.rounded_rectangle([W * .25 - 260, H / 2 - 150, W * .25 + 260, H / 2 - 95], 10, fill=(236, 236, 240))
    right = expanded.copy(); frame_mask(right, .62)
    phone.paste(right.resize((W // 2, H // 2)), (W // 2, H // 4))
    for tag, img in (('phone', phone), ('frame', frame), ('expanded', expanded), ('perspective', persp)):
        img.save(os.path.join(recap_dir, f'{session}_{tag}.png'))
    print('[recap] demo stills written for', session)


# --------------------------------------------------------------------------- main

def main():
    here = os.path.dirname(os.path.abspath(__file__))
    project = os.path.dirname(here)                     # Scripts/.. = the .toe folder
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--recaps', default=os.path.join(project, 'recaps'))
    ap.add_argument('--out', default=None, help='default: <recaps>/cards')
    ap.add_argument('--url', default='', help='public link to the reserve / gift page (QR target)')
    ap.add_argument('--watch', action='store_true', help='keep running and make cards as visits finish')
    ap.add_argument('--settle', type=float, default=20.0,
                    help='seconds without new stills before a partial visit counts as finished')
    ap.add_argument('--force', action='store_true', help='rebuild cards that already exist')
    ap.add_argument('--font', default=None, help='path to a .ttf/.otf for the sans text (titles use Scripts/fonts)')
    ap.add_argument('--make-qr', metavar='PNG', help='also write a standalone QR (e.g. ../assets/qr.png for TD)')
    ap.add_argument('--demo', action='store_true', help='write fake stills first, then build their cards')
    a = ap.parse_args()
    out = a.out or os.path.join(a.recaps, 'cards')

    if not a.url:
        print('[recap] no --url given: cards will have no QR code')
    elif not qrcode:
        print('[recap] qrcode not installed (pip install "qrcode[pil]"): cards will have no QR code')

    if a.make_qr:
        if not (a.url and qrcode):
            sys.exit('--make-qr needs --url and the qrcode package')
        qr_badge(a.url, a.make_qr)
        print('[recap] wrote', a.make_qr, '(square, Beyond the Frame look)')

    if a.demo:
        demo_stills(a.recaps)
        a.settle = 0

    if not os.path.isdir(a.recaps):
        sys.exit(f'No recaps folder at {a.recaps} (TD creates it on the first saved still).')

    process(a.recaps, out, a.url, a.settle, a.force, a.font)
    while a.watch:
        time.sleep(2.0)
        process(a.recaps, out, a.url, a.settle, False, a.font)


if __name__ == '__main__':
    main()
