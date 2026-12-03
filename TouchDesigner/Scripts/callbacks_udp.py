# UDP In DAT callbacks  (port 9001, plain ASCII)
#
# Messages (one per packet):
#   REVEAL            any state name / alias, or a 0-based index
#   NEXT
#   ATTRACT:1 / ATTRACT:0
#   SOURCE:live       placeholder | movie | live
#
# Easiest thing to send from Unity (see UnityTdStateSender.cs).

def onReceive(dat, rowIndex, message, byteData, peer):
    c = op('ctrl').module
    msg = message.strip() if isinstance(message, str) else byteData.decode('ascii', 'ignore').strip()
    if not msg:
        return
    up = msg.upper()
    if up == 'NEXT':
        c.next_state(source='udp')
    elif up.startswith('ATTRACT'):
        on = up.split(':', 1)[1].strip() if ':' in up else '1'
        c.set_auto(on not in ('0', 'OFF', 'FALSE'))
    elif up.startswith('SOURCE'):
        c.set_source(msg.split(':', 1)[1].strip() if ':' in msg else 'placeholder')
    else:
        c.set_state(msg, source='udp')
    return
