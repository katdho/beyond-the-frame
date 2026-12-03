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

Paths default to the folder layout from the TD kit README (run from td_scripts/).
"""
import argparse
import os
import re
import sys
import time
from datetime import datetime

try:
    from PIL import Image, ImageDraw, ImageFont, ImageOps
except ImportError:
    sys.exit('Needs Pillow:  pip install pillow "qrcode[pil]"')

try:
    import qrcode
except ImportError:
    qrcode = None

BG = (10, 10, 11)
INK = (239, 232, 218)       # ivory
MUTE = (165, 159, 148)
RED = (215, 38, 61)
TAGLINE = 'The movie doesn\u2019t end at the frame.'
TAGS = ('phone', 'frame', 'expanded', 'perspective')
NAME_RE = re.compile(r'^(?P<session>.+)_(?P<tag>%s)\.png$' % '|'.join(TAGS))

FONT_CANDIDATES = {
    'bold': ['C:/Windows/Fonts/segoeuib.ttf', 'C:/Windows/Fonts/arialbd.ttf',
             '/System/Library/Fonts/Supplemental/Arial Bold.ttf', '/Library/Fonts/Arial Bold.ttf',
             '/usr/share/fonts/opentype/inter/Inter-Bold.otf',
             '/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf'],
    'regular': ['C:/Windows/Fonts/segoeui.ttf', 'C:/Windows/Fonts/arial.ttf',
                '/System/Library/Fonts/Supplemental/Arial.ttf', '/Library/Fonts/Arial.ttf',
                '/usr/share/fonts/opentype/inter/Inter-Regular.otf',
                '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf'],
}


def font(kind, size, override=None):
    for path in ([override] if override else []) + FONT_CANDIDATES[kind]:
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


def panel(canvas, img, box, label, f_label, ticks=False):
    x, y, w, h = box
    canvas.paste(fit(img, w, h), (x, y))
    d = ImageDraw.Draw(canvas)
    d.rectangle([x, y, x + w - 1, y + h - 1], outline=(60, 57, 53), width=2)
    if ticks:                                   # cinematic frame corners, under the label
        corner_ticks(d, (x + 12, y + 12, w - 24, h - 24))
    if label:
        tw = d.textlength(label, font=f_label)
        pad = 12
        d.rectangle([x + 14, y + h - 14 - f_label.size - 2 * pad + 4, x + 14 + tw + 2 * pad, y + h - 14], fill=BG)
        d.text((x + 14 + pad, y + h - 14 - pad - f_label.size), label, font=f_label, fill=INK)


def corner_ticks(d, box, color=INK, n=22, w=3):
    x, y, bw, bh = box
    for cx, cy, sx, sy in ((x, y, 1, 1), (x + bw, y, -1, 1), (x, y + bh, 1, -1), (x + bw, y + bh, -1, -1)):
        d.line([(cx, cy), (cx + sx * n, cy)], fill=color, width=w)
        d.line([(cx, cy), (cx, cy + sy * n)], fill=color, width=w)


def make_qr(url, size, dark=BG, light=INK):
    if not qrcode:
        return None
    q = qrcode.QRCode(error_correction=qrcode.constants.ERROR_CORRECT_M, border=2, box_size=10)
    q.add_data(url)
    q.make(fit=True)
    img = q.make_image(fill_color=dark, back_color=light).convert('RGB')
    return img.resize((size, size), Image.NEAREST)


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
    M = 54
    pw = W - 2 * M
    c = Image.new('RGB', (W, H), BG)
    d = ImageDraw.Draw(c)
    f_title = font('bold', 76 if story else 64, fonts)
    f_label = font('regular', 26, fonts)
    f_tag = font('bold', 34, fonts)
    f_small = font('regular', 24, fonts)

    y = M + 6
    d.text((M, y), 'Phones down.', font=f_title, fill=INK)
    y += f_title.size + (34 if story else 26)

    first = stills.get('phone') or stills.get('frame')
    first_label = 'On a phone  vs.  as intended' if 'phone' in stills else 'As intended'
    ph = round(pw * 9 / 16)
    panel(c, first, (M, y, pw, ph), first_label, f_label)
    y += ph + 24

    rest = []
    if story and 'phone' in stills and 'frame' in stills:
        rest.append(('frame', 'The director\u2019s frame'))
    rest.append(('expanded' if 'expanded' in stills else 'frame',
                 'Beyond the frame' if 'expanded' in stills else 'The director\u2019s frame'))
    sh = 420 if story else 380
    for tag, label in rest:
        panel(c, stills[tag], (M, y, pw, sh), label, f_label, ticks=True)
        y += sh + 24

    # footer, below the panels: red rule, tagline, date, trust line; QR at right with caption under it
    qs = 170 if story else 140
    fy = y + 10
    qr = make_qr(url, qs) if url else None
    d.rectangle([M, fy, M + 64, fy + 4], fill=RED)
    ty = fy + 22
    d.text((M, ty), TAGLINE, font=f_tag, fill=INK)
    date = session_date(session)
    ty += f_tag.size + 14
    d.text((M, ty), 'Beyond the Frame LA' + (f'  \u00b7  {date}' if date else ''), font=f_small, fill=MUTE)
    ty += f_small.size + 10
    d.text((M, ty), 'Made from the projection. No photos of you.', font=f_small, fill=MUTE)
    if qr:
        qx = W - M - qs
        c.paste(qr, (qx, fy))
        cap = 'Reserve or gift'
        tw = d.textlength(cap, font=f_small)
        d.text((min(qx + (qs - tw) / 2, W - M - tw), fy + qs + 8), cap, font=f_small, fill=MUTE)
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
    project = os.path.dirname(here)                     # td_scripts/.. = the .toe folder
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--recaps', default=os.path.join(project, 'recaps'))
    ap.add_argument('--out', default=None, help='default: <recaps>/cards')
    ap.add_argument('--url', default='', help='public link to the reserve / gift page (QR target)')
    ap.add_argument('--watch', action='store_true', help='keep running and make cards as visits finish')
    ap.add_argument('--settle', type=float, default=20.0,
                    help='seconds without new stills before a partial visit counts as finished')
    ap.add_argument('--force', action='store_true', help='rebuild cards that already exist')
    ap.add_argument('--font', default=None, help='path to a .ttf/.otf to use for all text')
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
        q = qrcode.QRCode(error_correction=qrcode.constants.ERROR_CORRECT_M, border=4, box_size=20)
        q.add_data(a.url); q.make(fit=True)
        os.makedirs(os.path.dirname(os.path.abspath(a.make_qr)), exist_ok=True)
        q.make_image(fill_color='black', back_color='white').save(a.make_qr)
        print('[recap] wrote', a.make_qr)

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
