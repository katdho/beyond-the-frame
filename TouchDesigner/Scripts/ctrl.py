"""
ctrl  --  state machine + animation driver for the BEYOND THE FRAME installation.

Lives in a Text DAT named `ctrl` inside /project1/frame_reveal and is used as a
module:  op('ctrl').module.set_state('REVEAL')

States (match the Unity experience flow):
    PHONE_VIEW      -> side-by-side: the film on a bright phone (lights on, notifications)
                       vs. the same shot "as intended" in the dark 2.39:1 frame
    PHONES_DOWN     -> fade to black, "PHONES DOWN"
    DIRECTOR_FRAME  -> closed 2.39:1 frame, the director's composition
    REVEAL          -> frame expands to reveal the full environment
    EXPLORE         -> full environment visible, slow "breathing" drift
    NEW_PERSPECTIVE -> cross to the alternate viewpoint
    RETURN_FRAME    -> frame closes, tagline + QR fade in
"""
import os
import time
import math

# --------------------------------------------------------------------------
# CONFIG
# --------------------------------------------------------------------------
CONFIG = dict(
    out_w=1920, out_h=1080,
    frame_aspect=2.39,          # cinematic aspect of the closed frame
    frame_width_frac=0.62,      # closed frame width as a fraction of output width
    open_scale=1.06,            # mask scale when fully open (>1 so edges never show)
    env_zoom_closed=1.12,       # environment push-in while framed
    env_zoom_open=1.00,
    drift_amount=0.012,         # slow zoom "breathing" while exploring
    drift_speed=0.18,           # Hz
    attract_mode=True,          # loop automatically when idle
    idle_timeout=30.0,          # seconds without input before attract mode starts
    save_stills=True,           # save PNG stills for the shareable recap
    recap_dir='recaps',         # relative to the .toe folder
    follow_unity_reveal=True,   # Unity's /reveal (0..1) drives the mask directly -> frame-accurate sync
    notif_period=1.8,           # seconds between phone notifications in PHONE_VIEW
    persp_movies=('env_persp.mp4', 'env_persp2.mp4'),  # per Unity viewpoint 1, 2, ... (in assets/)
)

NOTIFS = ['Group chat \u00b7 14 new messages', 'Your order is out for delivery',
          'Reminder: reply to Sam', 'Battery 20% \u00b7 Low Power Mode?',
          'You were mentioned in a comment', 'Breaking news alert']

STATES = ['PHONE_VIEW', 'PHONES_DOWN', 'DIRECTOR_FRAME', 'REVEAL', 'EXPLORE', 'NEW_PERSPECTIVE', 'RETURN_FRAME']

LABELS = {
    'PHONE_VIEW': 'HOW MOST FILMS ARE WATCHED',
    'PHONES_DOWN': 'PHONES DOWN',
    'DIRECTOR_FRAME': 'DIRECTOR\u2019S FRAME',
    'REVEAL': 'THE REVEAL',
    'EXPLORE': 'BEYOND THE FRAME',
    'NEW_PERSPECTIVE': 'NEW PERSPECTIVE',
    'RETURN_FRAME': 'RETURN TO FRAME',
}
LABEL_PAD = '\n\n'   # bottom-aligned text needs padding so it doesn't hug the edge

ALIASES = {
    'PHONE': 'PHONE_VIEW', 'PHONES': 'PHONE_VIEW', 'COMPARE': 'PHONE_VIEW',
    'LIGHTS_DOWN': 'PHONES_DOWN', 'PHONESDOWN': 'PHONES_DOWN',
    'FRAME': 'DIRECTOR_FRAME', 'DIRECTOR': 'DIRECTOR_FRAME', 'DIRECTORS_FRAME': 'DIRECTOR_FRAME',
    'ORIGINAL': 'DIRECTOR_FRAME', 'ORIGINAL_FRAME': 'DIRECTOR_FRAME',
    'BEYOND': 'EXPLORE', 'BEYOND_THE_FRAME': 'EXPLORE',
    'PERSPECTIVE': 'NEW_PERSPECTIVE', 'VIEWPOINT': 'NEW_PERSPECTIVE',
    'RETURN': 'RETURN_FRAME', 'END': 'RETURN_FRAME',
}

# channel: (target, duration_seconds, delay_seconds)
PRESETS = {
    'PHONE_VIEW':      dict(expand=(0, 1.0, 0), persp=(0, 1.0, 0), title=(0, 0.5, 0), qr=(0, 0.5, 0),
                            compare=(1, 1.2, 0), dip=(0, 0.8, 0)),
    'PHONES_DOWN':     dict(expand=(0, 0.5, 0), persp=(0, 0.5, 0), title=(0, 0.5, 0), qr=(0, 0.5, 0),
                            compare=(1, 0.5, 0), dip=(1, 1.6, 0.3)),
    'DIRECTOR_FRAME':  dict(expand=(0, 1.2, 0), persp=(0, 1.0, 0), title=(0, 0.6, 0), qr=(0, 0.6, 0)),
    'REVEAL':          dict(expand=(1, 3.5, 0), persp=(0, 0.5, 0), title=(0, 0.5, 0), qr=(0, 0.5, 0)),
    'EXPLORE':         dict(expand=(1, 0.5, 0), persp=(0, 1.5, 0), title=(0, 0.5, 0), qr=(0, 0.5, 0)),
    'NEW_PERSPECTIVE': dict(expand=(1, 0.5, 0), persp=(1, 2.5, 0), title=(0, 0.5, 0), qr=(0, 0.5, 0)),
    'RETURN_FRAME':    dict(expand=(0, 3.0, 0), persp=(0, 2.0, 0), title=(1, 1.5, 2.5), qr=(1, 1.0, 3.0)),
}
# Leaving the comparison: under black (after PHONES_DOWN) the switch is instant and the frame
# fades up out of the dark; from any other state it's a normal crossfade.
PRESETS['DIRECTOR_FRAME'].update(compare=(0, 0.6, 0), dip=(0, 2.0, 0.2))
for _name in ('REVEAL', 'EXPLORE', 'NEW_PERSPECTIVE', 'RETURN_FRAME'):
    PRESETS[_name].setdefault('compare', (0, 0.6, 0))
    PRESETS[_name].setdefault('dip', (0, 0.6, 0))

# seconds each state is held in attract / auto mode
HOLD = {'PHONE_VIEW': 7.0, 'PHONES_DOWN': 3.0, 'DIRECTOR_FRAME': 4.0, 'REVEAL': 4.5, 'EXPLORE': 6.0,
        'NEW_PERSPECTIVE': 6.0, 'RETURN_FRAME': 9.0}

# state -> (seconds after entering, tag) for recap stills
STILL_AT = {'PHONE_VIEW': (3.0, 'phone'),          # before / after pair for the recap
            'DIRECTOR_FRAME': (2.6, 'frame'),
            'EXPLORE': (1.0, 'expanded'),
            'NEW_PERSPECTIVE': (3.0, 'perspective')}

SOURCES = {'placeholder': 0, 'movie': 1, 'live': 2}


# --------------------------------------------------------------------------
# helpers
# --------------------------------------------------------------------------
def _now():
    return time.monotonic()


def _ease(k):
    k = max(0.0, min(1.0, k))
    return k * k * k * (k * (6 * k - 15) + 10)   # smootherstep


def _lerp(a, b, k):
    return a + (b - a) * k


class Chan:
    """One animated 0..1 value."""
    def __init__(self, v=0.0):
        self.a = self.b = v
        self.t0 = 0.0
        self.d = 1.0

    def value(self, t):
        if t <= self.t0:
            return self.a
        return _lerp(self.a, self.b, _ease((t - self.t0) / self.d))

    def go(self, target, dur, delay=0.0):
        t = _now()
        self.a = self.value(t)
        self.b = float(target)
        self.t0 = t + delay
        self.d = max(dur, 1e-3)

    def reset(self, v):
        self.a = self.b = float(v)
        self.t0 = 0.0


CH = {n: Chan() for n in ('expand', 'persp', 'title', 'qr', 'label', 'compare', 'dip')}
S = dict(state=None, entered=0.0, auto=False, last_input=_now(),
         session=time.strftime('%Y%m%d_%H%M%S'), pending=[],
         timers=[], viewpoint=0, persp_movie=0, notif_k=-1)


def _set(opname, par, val):
    o = op(opname)
    if o is None:
        return
    p = getattr(o.par, par, None)
    if p is not None:
        p.val = val


# --------------------------------------------------------------------------
# public API
# --------------------------------------------------------------------------
def normalize(x):
    """Accepts a state name, alias, or 0-based index. Returns a state name or None."""
    if isinstance(x, (int, float)):
        i = int(x)
        return STATES[i] if 0 <= i < len(STATES) else None
    s = str(x).strip().upper()
    for ch in ('\u2019', "'"):
        s = s.replace(ch, '')
    s = s.replace('-', '_').replace(' ', '_')
    if s.lstrip('-').isdigit():
        return normalize(int(s))
    s = ALIASES.get(s, s)
    return s if s in STATES else None


def set_state(x, source='manual'):
    name = normalize(x)
    if name is None:
        print('[ctrl] unknown state:', x)
        return False

    # Unity re-sends its state every second (heartbeat). A repeat of the current state must not
    # restart the animations, re-queue stills or rename the session -- just count it as activity.
    if source in ('osc', 'udp') and name == S['state'] and not S['auto']:
        S['last_input'] = _now()
        return True

    if source in ('osc', 'udp', 'key'):
        S['auto'] = False
        S['last_input'] = _now()

    t = _now()
    S['state'] = name
    S['entered'] = t
    # Unity sends /session at the start of each visit; otherwise (keys / attract) start one here.
    if name == STATES[0] and source not in ('osc', 'udp'):
        new_session()

    for chan, (target, dur, delay) in PRESETS[name].items():
        CH[chan].go(target, dur, delay)

    CH['label'].reset(0)
    CH['label'].go(1, 0.9)
    _set('state_txt', 'text', LABELS[name] + LABEL_PAD)

    if CONFIG['save_stills'] and name in STILL_AT:
        delay, tag = STILL_AT[name]
        S['pending'].append((t + delay, name, tag))

    print('[ctrl] state ->', name, '(%s)' % source)
    return True


def unity_state(x):
    """/state from the Unity OscStateBroadcaster. Adds IDLE (-> attract loop) on top of set_state.
    END is already an alias of RETURN_FRAME, so the ending keeps the tagline up."""
    if str(x).strip().upper() == 'IDLE':
        S['last_input'] = _now()
        if CONFIG['attract_mode'] and not S['auto']:
            set_auto(True)          # nobody in the headset: loop the reveal for passers-by
        return True
    return set_state(x, source='osc')


def set_reveal(p):
    """/reveal from Unity: how far the headset's frame is open (0..1)."""
    if S['auto'] or not CONFIG['follow_unity_reveal']:
        return                      # attract loop animates itself
    CH['expand'].reset(_ease(float(p)))


def after(seconds, fn):
    """Run fn() from tick() after a delay."""
    S['timers'].append((_now() + seconds, fn))


def _persp_movie_index(vp):
    """Unity viewpoint 1 -> env_persp.mp4, 2 -> env_persp2.mp4 ... (only if that file exists)."""
    if vp <= 0:
        return S['persp_movie']          # back at the Director's viewpoint: keep the last one
    files = CONFIG['persp_movies']
    idx = min(vp - 1, len(files) - 1)
    while idx > 0 and not os.path.exists(os.path.join(project.folder, 'assets', files[idx])):
        idx -= 1
    return idx


def set_viewpoint(vp):
    """/viewpoint from Unity. Picks the perspective movie; dips to black if it changes on screen."""
    vp = int(vp)
    S['viewpoint'] = vp
    idx = _persp_movie_index(vp)
    if idx == S['persp_movie']:
        return
    S['persp_movie'] = idx
    if S['state'] == 'NEW_PERSPECTIVE' and CH['persp'].value(_now()) > 0.5:
        CH['dip'].go(1, 0.35)            # hide the cut, like Unity's own fade

        def _swap():
            _set('sw_persp_mov', 'index', idx)
            CH['dip'].go(0, 0.5)
        after(0.4, _swap)
    else:
        _set('sw_persp_mov', 'index', idx)
    print('[ctrl] viewpoint', vp, '-> persp movie', idx)


def new_session(n=None):
    S['session'] = time.strftime('%Y%m%d_%H%M%S') + ('_v%s' % n if n is not None else '')


def next_state(source='manual'):
    i = STATES.index(S['state']) if S['state'] in STATES else -1
    return set_state(STATES[(i + 1) % len(STATES)], source)


def set_auto(on):
    on = bool(on)
    if on:
        S['auto'] = True
        set_state(STATES[0], 'auto')
    else:
        S['auto'] = False
        S['last_input'] = _now()
    print('[ctrl] attract mode:', on)


def set_source(mode):
    """'placeholder' | 'movie' | 'live' (Spout/Syphon from Unity)."""
    idx = SOURCES.get(str(mode).lower())
    if idx is None:
        print('[ctrl] unknown source:', mode)
        return
    _set('sw_main', 'index', idx)
    _set('sw_persp', 'index', idx)
    print('[ctrl] environment source ->', mode)


def save_still(tag):
    d = os.path.join(project.folder, CONFIG['recap_dir'])
    os.makedirs(d, exist_ok=True)
    path = os.path.join(d, '%s_%s.png' % (S['session'], tag))
    op('out').save(path)
    print('[ctrl] saved', path)
    return path


def init(source='placeholder'):
    for c in CH.values():
        c.reset(0)
    S['pending'] = []
    S['timers'] = []
    S['auto'] = False
    S['last_input'] = _now()
    set_source(source)
    set_state('DIRECTOR_FRAME', 'init')
    apply(_now())


def status():
    print('[ctrl] state=%s auto=%s expand=%.2f persp=%.2f title=%.2f qr=%.2f' % (
        S['state'], S['auto'], *(CH[k].value(_now()) for k in ('expand', 'persp', 'title', 'qr'))))


# --------------------------------------------------------------------------
# per-frame
# --------------------------------------------------------------------------
def tick():
    t = _now()

    # delayed stills
    keep = []
    for due, st, tag in S['pending']:
        if t >= due:
            if S['state'] == st:
                try:
                    save_still(tag)
                except Exception as e:
                    print('[ctrl] still failed:', e)
        else:
            keep.append((due, st, tag))
    S['pending'] = keep

    # one-shot timers
    due_now = [f for d, f in S['timers'] if t >= d]
    S['timers'] = [(d, f) for d, f in S['timers'] if t < d]
    for f in due_now:
        try:
            f()
        except Exception as e:
            print('[ctrl] timer failed:', e)

    # attract / auto mode
    if CONFIG['attract_mode'] and S['state']:
        if not S['auto']:
            if t - S['last_input'] > CONFIG['idle_timeout']:
                set_auto(True)
        elif t - S['entered'] > HOLD[S['state']]:
            next_state('auto')

    apply(t)


def apply(t):
    c = CONFIG
    e = CH['expand'].value(t)
    p = CH['persp'].value(t)

    fw = c['frame_width_frac']
    fh = fw * c['out_w'] / c['frame_aspect'] / c['out_h']
    sx = _lerp(fw, c['open_scale'], e)
    sy = _lerp(fh, c['open_scale'], e)
    _set('mask_xf', 'sx', sx)
    _set('mask_xf', 'sy', sy)

    drift = c['drift_amount'] * math.sin(t * c['drift_speed'] * 2 * math.pi) * e
    zoom = _lerp(c['env_zoom_closed'], c['env_zoom_open'], e) + drift
    _set('env_xf', 'sx', zoom)
    _set('env_xf', 'sy', zoom)

    _set('env_mix', 'cross', p)
    _set('border_lvl', 'opacity', 0.15 + 0.85 * (1 - e))
    _set('tagline_lvl', 'opacity', CH['title'].value(t))
    _set('qr_lvl', 'opacity', CH['qr'].value(t))
    _set('state_lvl', 'opacity', 0.85 * CH['label'].value(t))

    # phone vs. as-intended comparison + dip to black
    cmp = CH['compare'].value(t)
    _set('compare_mix', 'cross', cmp)
    _set('dip_mix', 'cross', CH['dip'].value(t))

    # notifications pop on the phone, only while it is actually "in use"
    notif = 0.0
    if cmp > 0.001 and S['state'] == 'PHONE_VIEW':
        period = CONFIG['notif_period']
        k = int(t / period)
        ph = (t % period) / period
        if k != S['notif_k']:
            S['notif_k'] = k
            _set('notif_txt', 'text', NOTIFS[k % len(NOTIFS)])
        notif = min(1.0, ph / 0.08) if ph < 0.72 else max(0.0, 1.0 - (ph - 0.72) / 0.12)
    _set('notif_lvl', 'opacity', cmp * notif)
