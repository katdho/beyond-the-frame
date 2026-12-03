# Keyboard In DAT callbacks  (click the TouchDesigner window first so it has focus)
#
#   0     PHONE_VIEW (phone vs. as intended)    d   PHONES_DOWN
#   1-5   DIRECTOR_FRAME / REVEAL / EXPLORE / NEW_PERSPECTIVE / RETURN_FRAME
#   v     cycle perspective movie (as if Unity sent /viewpoint 1, 2, 1 ...)
#   n     next state            a   toggle attract mode
#   p/m/l environment source: placeholder / movie / live (Spout from Unity)
#   s     save a still now      w   open / close the output window
#   i     print status

KEYMAP = {'0': 'PHONE_VIEW', 'd': 'PHONES_DOWN', '1': 'DIRECTOR_FRAME', '2': 'REVEAL', '3': 'EXPLORE',
          '4': 'NEW_PERSPECTIVE', '5': 'RETURN_FRAME'}


def onKey(dat, key, character, alt, lAlt, rAlt, ctrlKey, lCtrl, rCtrl,
          shift, lShift, rShift, state, time, cmd, lCmd, rCmd):
    if not state:          # key release
        return
    c = op('ctrl').module
    ch = (character or key or '').lower()

    if ch in KEYMAP:
        c.set_state(KEYMAP[ch], source='key')
    elif ch == 'v':
        c.set_viewpoint(1 if c.S['viewpoint'] != 1 else 2)
    elif ch == 'n':
        c.next_state(source='key')
    elif ch == 'a':
        c.set_auto(not c.S['auto'])
    elif ch == 'p':
        c.set_source('placeholder')
    elif ch == 'm':
        c.set_source('movie')
    elif ch == 'l':
        c.set_source('live')
    elif ch == 's':
        c.save_still('manual')
    elif ch == 'i':
        c.status()
    elif ch == 'w':
        w = op('win')
        if w is not None:
            if w.isOpen:
                w.par.winclose.pulse()
            else:
                w.par.winopen.pulse()
    return
