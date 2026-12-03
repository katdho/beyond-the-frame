"""
send_test_states.py -- drive the TouchDesigner installation without Unity.

Standard library only. Run with any Python 3 outside TouchDesigner:

    python send_test_states.py                 # interactive, UDP text -> 127.0.0.1:9001
    python send_test_states.py --osc           # interactive, OSC     -> 127.0.0.1:9000
    python send_test_states.py --demo          # plays the full 6-scene sequence once
    python send_test_states.py --host 192.168.1.50 --demo
    python send_test_states.py --unity         # imitates Unity's OscStateBroadcaster exactly:
                                               # /session, /state + 1 s heartbeat, /reveal ramps (OSC :9000)

Interactive commands: 0-6 (index into STATES) | state name | next | attract on/off | source live | q
"""
import argparse
import socket
import struct
import threading
import time

STATES = ['PHONE_VIEW', 'PHONES_DOWN', 'DIRECTOR_FRAME', 'REVEAL', 'EXPLORE',
          'NEW_PERSPECTIVE', 'RETURN_FRAME']
DEMO = [('PHONE_VIEW', 7), ('PHONES_DOWN', 3), ('DIRECTOR_FRAME', 4), ('REVEAL', 5),
        ('EXPLORE', 6), ('NEW_PERSPECTIVE', 6), ('RETURN_FRAME', 8)]


def _pad(b):
    return b + b'\0' * (4 - len(b) % 4)


def osc_message(address, *args):
    tags, data = ',', b''
    for a in args:
        if isinstance(a, str):
            tags += 's'
            data += _pad(a.encode() )
        elif isinstance(a, int):
            tags += 'i'
            data += struct.pack('>i', a)
        else:
            tags += 'f'
            data += struct.pack('>f', float(a))
    return _pad(address.encode()) + _pad(tags.encode()) + data


class Sender:
    def __init__(self, host, osc):
        self.sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.osc = osc
        self.addr = (host, 9000 if osc else 9001)

    def state(self, name):
        self._send(osc_message('/state', name) if self.osc else name.encode())

    def next(self):
        self._send(osc_message('/next') if self.osc else b'NEXT')

    def attract(self, on):
        self._send(osc_message('/attract', int(on)) if self.osc else b'ATTRACT:%d' % int(on))

    def source(self, mode):
        self._send(osc_message('/source', mode) if self.osc else ('SOURCE:' + mode).encode())

    def _send(self, payload):
        self.sock.sendto(payload, self.addr)
        print('->', self.addr, payload)


def unity_demo(host, port=9000, fps=60):
    """Replays one visit with the same messages and default timings as the Unity ExperienceDirector."""
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    cur = {'state': 'IDLE', 'reveal': 0.0}
    stop = threading.Event()

    def send(addr, *args):
        sock.sendto(osc_message(addr, *args), (host, port))

    def state(name):
        cur['state'] = name
        send('/state', name)
        print('-> /state', name)

    def reveal(v):
        cur['reveal'] = v
        send('/reveal', float(v))

    def ramp(a, b, secs):
        n = max(1, int(secs * fps))
        for i in range(n + 1):
            reveal(a + (b - a) * i / n)
            time.sleep(secs / n)

    def heartbeat():                    # Unity re-sends state + reveal every second
        while not stop.wait(1.0):
            send('/state', cur['state'])
            send('/reveal', float(cur['reveal']))

    threading.Thread(target=heartbeat, daemon=True).start()
    try:
        state('IDLE'); time.sleep(5)                       # TD should start its attract loop
        reveal(0.0); send('/session', 1); print('-> /session 1')
        state('PHONE_VIEW'); time.sleep(8)                 # TD: phone vs. as-intended split
        state('PHONES_DOWN'); time.sleep(4.4)              # TD: fade to black, "PHONES DOWN" (Unity: drop+lights 2 s, caption 2.4 s)
        state('DIRECTOR_FRAME'); time.sleep(6)             # TD: frame fades up out of the dark
        state('REVEAL'); ramp(0, 1, 5.0)
        state('EXPLORE'); time.sleep(8)
        send('/viewpoint', 1); print('-> /viewpoint 1')
        state('NEW_PERSPECTIVE'); time.sleep(6)
        send('/viewpoint', 2); print('-> /viewpoint 2')   # TD: dip + switch to env_persp2
        time.sleep(6)
        send('/viewpoint', 0); print('-> /viewpoint 0')
        state('RETURN_FRAME'); ramp(1, 0, 3.5); time.sleep(2.0)
        state('END'); time.sleep(7.2)                      # fade + end card
        state('IDLE'); time.sleep(5)
    finally:
        stop.set()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--host', default='127.0.0.1')
    ap.add_argument('--osc', action='store_true', help='send OSC to 9000 instead of UDP text to 9001')
    ap.add_argument('--demo', action='store_true')
    ap.add_argument('--unity', action='store_true', help='simulate the Unity OscStateBroadcaster')
    a = ap.parse_args()
    if a.unity:
        unity_demo(a.host)
        return
    s = Sender(a.host, a.osc)

    if a.demo:
        for name, hold in DEMO:
            s.state(name)
            time.sleep(hold)
        return

    while True:
        cmd = input('state> ').strip()
        low = cmd.lower()
        if low in ('q', 'quit', 'exit'):
            break
        if low.isdigit() and int(low) < len(STATES):
            s.state(STATES[int(low)])
        elif low == 'next':
            s.next()
        elif low.startswith('attract'):
            s.attract(not low.endswith('off'))
        elif low.startswith('source '):
            s.source(low.split(None, 1)[1])
        elif cmd:
            s.state(cmd)


if __name__ == '__main__':
    main()
