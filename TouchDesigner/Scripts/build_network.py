"""
build_network.py  --  builds the whole Frame Reveal network inside TouchDesigner.

Folder layout (next to your .toe):
    Scripts/ctrl.py  callbacks_osc.py  callbacks_udp.py  callbacks_keys.py  build_network.py
    assets/env_main.mp4  env_persp.mp4  env_persp2.mp4  qr.png   (all optional)

Run once in the Textport (Alt+T):
    exec(open(project.folder + '/Scripts/build_network.py').read())

Re-running rebuilds /project1/frame_reveal from scratch.

Signal flow
-----------
 sw_main  (placeholder | movie | Spout) --\
                                           env_mix (Cross, 'persp') -> env_xf (push-in zoom)
 sw_persp (placeholder | movie | Spout) --/                              |
                                                                        v
 mask_src (white) -> mask_xf (animated frame rect, extend=zero) ---> env_masked (multiply)
                         |                                              |
                         +-> border_edge -> border_blur -> border_lvl ---+--> comp_border (add)
                                                                        |
 PHONE_VIEW comparison (cmp):  room | phone(film, washed, notifications) | "as intended" frame
 comp_border --\
                compare_mix (Cross, 'compare') -> dip_mix (Cross to black, 'dip') --\
 cmp ---------/                                                                   |
 tagline_lvl / state_lvl / qr_lvl ------------------------------------> comp_over -> out -> win
"""
import os

SCRIPT_DIR = os.path.join(project.folder, 'Scripts')
ASSET_DIR = os.path.join(project.folder, 'assets')
W, H = 1920, 1080


def build(source='placeholder'):
    def rd(name):
        with open(os.path.join(SCRIPT_DIR, name), encoding='utf-8') as f:
            return f.read()

    parent_comp = op('/project1')
    old = parent_comp.op('frame_reveal')
    if old is not None:
        old.destroy()
    root = parent_comp.create(baseCOMP, 'frame_reveal')

    def setp(o, **kw):
        for k, v in kw.items():
            p = getattr(o.par, k, None)
            if p is None:
                print('[build] %s: no parameter %r (name may differ in your TD build)' % (o.name, k))
                continue
            try:
                p.val = v
            except Exception as e:
                print('[build] %s.%s = %r failed: %s' % (o.name, k, v, e))

    def mk(cls, name, x, y, **kw):
        o = root.create(cls, name)
        o.nodeX, o.nodeY = x * 220, -y * 160
        setp(o, **kw)
        return o

    def wire(dst, *srcs):
        """Connect sources to dst's next free inputs, in order.
        Multi-input TOPs (Composite, Switch) grow a new empty connector each time one is used;
        connecting everything to input 0 would just replace the previous source."""
        for s in srcs:
            dst.inputConnectors[len(dst.inputs)].connect(s)

    custom = dict(outputresolution='custom', resolutionw=W, resolutionh=H)

    # ---- environment sources ---------------------------------------------
    ph_main = mk(rampTOP, 'ph_main', 0, 0, type='vertical', **custom)
    ph_persp = mk(rampTOP, 'ph_persp', 0, 1, type='radial', **custom)

    mov_main = mk(moviefileinTOP, 'mov_main', 1, 0,
                  file=os.path.join(ASSET_DIR, 'env_main.mp4'), play=1, extend='loop')
    mov_persp = mk(moviefileinTOP, 'mov_persp', 1, 1,
                   file=os.path.join(ASSET_DIR, 'env_persp.mp4'), play=1, extend='loop')
    mov_persp2 = mk(moviefileinTOP, 'mov_persp2', 1, 1.5,
                    file=os.path.join(ASSET_DIR, 'env_persp2.mp4'), play=1, extend='loop')
    # which perspective movie: driven by Unity's /viewpoint (ctrl.set_viewpoint)
    sw_persp_mov = mk(switchTOP, 'sw_persp_mov', 1.6, 1.25, index=0)
    wire(sw_persp_mov, mov_persp, mov_persp2)

    spout = None
    try:
        spout = mk(syphonspoutinTOP, 'spout_in', 1, 2)   # set sendername to Unity's sender
    except Exception as e:
        print('[build] Syphon/Spout In TOP unavailable on this machine:', e)

    sw_main = mk(switchTOP, 'sw_main', 2, 0, index=0)
    sw_persp = mk(switchTOP, 'sw_persp', 2, 1, index=0)
    wire(sw_main, ph_main, mov_main)
    wire(sw_persp, ph_persp, sw_persp_mov)
    if spout is not None:
        wire(sw_main, spout)
        wire(sw_persp, spout)

    env_mix = mk(crossTOP, 'env_mix', 3, 0, cross=0)
    env_mix.inputConnectors[0].connect(sw_main)
    env_mix.inputConnectors[1].connect(sw_persp)

    env_xf = mk(transformTOP, 'env_xf', 4, 0, sx=1.12, sy=1.12, extend='hold')
    wire(env_xf, env_mix)

    # ---- animated frame mask ---------------------------------------------
    mask_src = mk(constantTOP, 'mask_src', 4, 1, colorr=1, colorg=1, colorb=1, alpha=1, **custom)
    mask_xf = mk(transformTOP, 'mask_xf', 5, 1, sx=0.62, sy=0.46, extend='zero')
    wire(mask_xf, mask_src)

    env_masked = mk(compositeTOP, 'env_masked', 6, 0, operand='multiply')
    wire(env_masked, env_xf, mask_xf)

    # ---- glowing frame border --------------------------------------------
    border_edge = mk(edgeTOP, 'border_edge', 6, 1)
    wire(border_edge, mask_xf)
    border_blur = mk(blurTOP, 'border_blur', 7, 1, size=6)
    wire(border_blur, border_edge)
    border_lvl = mk(levelTOP, 'border_lvl', 8, 1, opacity=1)
    wire(border_lvl, border_blur)

    comp_border = mk(compositeTOP, 'comp_border', 9, 0, operand='add')
    wire(comp_border, env_masked, border_lvl)

    # ---- PHONE_VIEW: "on a phone" vs. "as intended" -------------------------
    # Left half: a dim, lit room with a small phone playing the film letterboxed and washed out,
    # with notifications. Right half: the same shot in the dark 2.39:1 frame (comp_border, closed).
    # Translate units are fractions of the output (tunit='fraction'); nudge if your build differs.
    xf_frac = dict(tunit='fraction', extend='zero')
    cmp_bg = mk(constantTOP, 'cmp_bg', 9, 6, colorr=0.035, colorg=0.045, colorb=0.03, alpha=1, **custom)
    room_src = mk(constantTOP, 'room_src', 9, 7, colorr=0.25, colorg=0.23, colorb=0.19, alpha=1, **custom)
    room_xf = mk(transformTOP, 'room_xf', 10, 7, sx=0.5, sy=1.0, tx=-0.25, ty=0, **xf_frac)
    wire(room_xf, room_src)

    phone_scale, phone_x = 0.38, -0.25
    bezel_src = mk(constantTOP, 'bezel_src', 9, 8, colorr=0.04, colorg=0.04, colorb=0.05, alpha=1, **custom)
    bezel_xf = mk(transformTOP, 'bezel_xf', 10, 8, sx=phone_scale * 1.08, sy=phone_scale * 1.14,
                  tx=phone_x, ty=0, **xf_frac)
    wire(bezel_xf, bezel_src)

    # the film as it'd be framed: zoom so the closed frame fills the width, then letterbox 2.39 in 16:9
    film_zoom = 1.12 / 0.62          # env_zoom_closed / frame_width_frac (keep in step with ctrl CONFIG)
    phone_film = mk(transformTOP, 'phone_film', 9, 9, sx=film_zoom, sy=film_zoom, extend='hold')
    wire(phone_film, env_mix)
    lb_src = mk(constantTOP, 'lb_src', 9, 10, colorr=1, colorg=1, colorb=1, alpha=1, **custom)
    lb_xf = mk(transformTOP, 'lb_xf', 10, 10, sx=1.0, sy=(W / H) / 2.39, extend='zero')
    wire(lb_xf, lb_src)
    phone_lb = mk(compositeTOP, 'phone_lb', 10, 9, operand='multiply')
    wire(phone_lb, phone_film, lb_xf)
    # washed out: a bright screen in a lit room (lifted blacks, lower contrast)
    phone_wash = mk(levelTOP, 'phone_wash', 11, 9, brightness1=1.15, contrast=0.75, blacklevel=0.0)
    wire(phone_wash, phone_lb)
    phone_scr = mk(transformTOP, 'phone_scr', 12, 9, sx=phone_scale, sy=phone_scale, tx=phone_x, ty=0, **xf_frac)
    wire(phone_scr, phone_wash)

    notif_bg_src = mk(constantTOP, 'notif_bg_src', 9, 11, colorr=0.11, colorg=0.12, colorb=0.10, alpha=1, **custom)
    notif_bg = mk(transformTOP, 'notif_bg', 10, 11, sx=phone_scale * 0.92, sy=phone_scale * 0.2,
                  tx=phone_x, ty=phone_scale * 0.33, **xf_frac)
    wire(notif_bg, notif_bg_src)
    notif_txt = mk(textTOP, 'notif_txt', 9, 12, text='Group chat \u00b7 14 new messages',
                   font='Helvetica', fontsizex=22, alignx='center', aligny='center',
                   fontcolorr=0.94, fontcolorg=0.90, fontcolorb=0.81, bgalpha=0, **custom)
    notif_txt_xf = mk(transformTOP, 'notif_txt_xf', 10, 12, tx=phone_x, ty=phone_scale * 0.33, **xf_frac)
    wire(notif_txt_xf, notif_txt)
    notif_comp = mk(compositeTOP, 'notif_comp', 11, 11, operand='over')
    wire(notif_comp, notif_bg, notif_txt_xf)
    notif_lvl = mk(levelTOP, 'notif_lvl', 12, 11, opacity=0)
    wire(notif_lvl, notif_comp)

    # zoom so the 2.39 frame (0.62 of the width when closed) fills ~92% of the right half
    cine_xf = mk(transformTOP, 'cine_xf', 10, 13, sx=0.74, sy=0.74, tx=0.25, ty=0, **xf_frac)
    wire(cine_xf, comp_border)

    lbl_phone = mk(textTOP, 'lbl_phone', 9, 14, text='ON A PHONE \u00b7 LIGHTS ON',
                   font='Oswald', fontsizex=24, alignx='center', aligny='center',
                   fontcolorr=0.91, fontcolorg=0.64, fontcolorb=0.24, bgalpha=0, **custom)
    lbl_phone_xf = mk(transformTOP, 'lbl_phone_xf', 10, 14, tx=-0.25, ty=-0.36, **xf_frac)
    wire(lbl_phone_xf, lbl_phone)
    lbl_cine = mk(textTOP, 'lbl_cine', 9, 15, text='AS INTENDED \u00b7 PHONES DOWN',
                  font='Oswald', fontsizex=24, alignx='center', aligny='center',
                  fontcolorr=0.91, fontcolorg=0.64, fontcolorb=0.24, bgalpha=0, **custom)
    lbl_cine_xf = mk(transformTOP, 'lbl_cine_xf', 10, 15, tx=0.25, ty=-0.36, **xf_frac)
    wire(lbl_cine_xf, lbl_cine)

    cmp = mk(compositeTOP, 'cmp', 13, 7, operand='over')
    # cine first: its black surround spills left and is covered by the room half
    wire(cmp, cmp_bg, cine_xf, room_xf, bezel_xf, phone_scr, notif_lvl, lbl_phone_xf, lbl_cine_xf)

    compare_mix = mk(crossTOP, 'compare_mix', 13, 0, cross=0)
    compare_mix.inputConnectors[0].connect(comp_border)
    compare_mix.inputConnectors[1].connect(cmp)

    dip_black = mk(constantTOP, 'dip_black', 13, 1, colorr=0, colorg=0, colorb=0, alpha=1, **custom)
    dip_mix = mk(crossTOP, 'dip_mix', 14, 0, cross=0)
    dip_mix.inputConnectors[0].connect(compare_mix)
    dip_mix.inputConnectors[1].connect(dip_black)

    # ---- overlays: tagline, state label, QR ------------------------------
    tagline_txt = mk(textTOP, 'tagline_txt', 7, 3,
                     text="The movie doesn\u2019t end at the frame.",
                     font='Cinzel', fontsizex=64, alignx='center', aligny='center',
                     fontcolorr=0.95, fontcolorg=0.76, fontcolorb=0.31, bgalpha=0, **custom)
    tagline_lvl = mk(levelTOP, 'tagline_lvl', 8, 3, opacity=0)
    wire(tagline_lvl, tagline_txt)

    state_txt = mk(textTOP, 'state_txt', 7, 4,
                   text='DIRECTOR\u2019S FRAME\n\n',
                   font='Helvetica', fontsizex=26, alignx='center', aligny='bottom',
                   fontcolorr=1, fontcolorg=1, fontcolorb=1, bgalpha=0, **custom)
    state_lvl = mk(levelTOP, 'state_lvl', 8, 4, opacity=0)
    wire(state_lvl, state_txt)

    qr_in = mk(moviefileinTOP, 'qr_in', 6, 5, file=os.path.join(ASSET_DIR, 'qr.png'))
    # translate units differ between builds: tweak tx/ty if the QR isn't bottom-right
    qr_xf = mk(transformTOP, 'qr_xf', 7, 5, sx=0.16, sy=0.16, tx=0.38, ty=-0.36, extend='zero')
    wire(qr_xf, qr_in)
    qr_lvl = mk(levelTOP, 'qr_lvl', 8, 5, opacity=0)
    wire(qr_lvl, qr_xf)

    comp_over = mk(compositeTOP, 'comp_over', 15, 0, operand='over')
    # 'over' stacks inputs in order: later inputs sit on top of earlier ones
    wire(comp_over, dip_mix, tagline_lvl, state_lvl, qr_lvl)

    out = mk(nullTOP, 'out', 16, 0)
    wire(out, comp_over)

    try:
        win = mk(windowCOMP, 'win', 17, 0, winw=W, winh=H, borders=0)
        win.par.winop = out.path
    except Exception as e:
        print('[build] Window COMP failed:', e)

    # ---- control DATs ----------------------------------------------------
    ctrl_dat = mk(textDAT, 'ctrl', 0, 4)
    ctrl_dat.text = rd('ctrl.py')

    osc_cb = mk(textDAT, 'osc_cb', 1, 5)
    osc_cb.text = rd('callbacks_osc.py')
    mk(oscinDAT, 'osc_in', 2, 5, port=9000, callbacks=osc_cb.path)

    udp_cb = mk(textDAT, 'udp_cb', 1, 6)
    udp_cb.text = rd('callbacks_udp.py')
    mk(udpinDAT, 'udp_in', 2, 6, port=9001, format='ascii', callbacks=udp_cb.path)

    key_cb = mk(textDAT, 'key_cb', 1, 7)
    key_cb.text = rd('callbacks_keys.py')
    mk(keyboardinDAT, 'key_in', 2, 7, callbacks=key_cb.path)

    exec_cb = mk(textDAT, 'exec_cb', 3, 4)
    exec_cb.text = (
        "def onFrameStart(frame):\n"
        "    op('ctrl').module.tick()\n"
        "    return\n"
    )
    mk(executeDAT, 'exec_tick', 4, 4, framestart=1, active=1, **{'dat': exec_cb.path})

    # ---- go --------------------------------------------------------------
    root.op('ctrl').module.init(source)
    print('[build] done. Click the TD window, press 0-5 or d to test states, w = output window.')
    return root


build()
