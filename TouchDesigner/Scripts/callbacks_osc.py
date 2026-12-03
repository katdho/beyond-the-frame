# OSC In DAT callbacks  (port 9000)
#
# From Unity (OscStateBroadcaster, prefix empty):
#   /state <name>       IDLE | PHONE_VIEW | PHONES_DOWN | DIRECTOR_FRAME | REVEAL | EXPLORE |
#                       NEW_PERSPECTIVE | RETURN_FRAME | END
#                       (also accepts aliases and 0-based ints, as before)
#   /reveal <float>     0..1, how open the headset frame is -> drives the mask directly
#   /session <int>      a new visitor started (names the recap stills)
#   /viewpoint <int>    picks env_persp.mp4 / env_persp2.mp4 for viewpoint 1 / 2
#   /state_index, /viewpoint_name, /poi, /head, /gaze_uv   -> ignored for now
#
# Manual / test:
#   /next               advance to the next state
#   /attract <0|1>      turn attract (auto-loop) mode off/on
#   /source <name>      placeholder | movie | live

def onReceiveOSC(dat, rowIndex, message, byteData, timeStamp, address, args, peer):
    c = op('ctrl').module
    if address == '/state' and args:
        c.unity_state(args[0])
    elif address == '/reveal' and args:
        c.set_reveal(args[0])
    elif address == '/viewpoint' and args:
        c.set_viewpoint(args[0])
    elif address == '/session':
        c.new_session(args[0] if args else None)
    elif address == '/next':
        c.next_state(source='osc')
    elif address == '/attract' and args:
        c.set_auto(bool(int(args[0])))
    elif address == '/source' and args:
        c.set_source(args[0])
    return
