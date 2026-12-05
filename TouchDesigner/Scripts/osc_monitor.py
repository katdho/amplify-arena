"""
AMPLIFY OSC monitor  -  check what TouchDesigner is sending, without Unity.
Usage:
    python osc_monitor.py         # listens on UDP 7001 (TD 'Mirror OSC to Port+1')
    python osc_monitor.py 7000       # listen on Unity's port instead (close Unity first)
No libraries needed. Prints one live line per address, refreshed ~10x per second.
"""
import socket
import struct
import sys
import time
PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 7001
EXPECTED = ['/crowd/level', '/crowd/low', '/crowd/mid', '/crowd/high', '/crowd/peak', '/crowd/mood',
            '/sectionA/level', '/sectionB/level', '/sectionC/level', '/sectionD/level',
            '/crowd/finale', '/crowd/arc', '/crowd/energy', '/crowd/stage',
            '/break/remaining', '/break/winner', '/break/flood',
            '/sectionA/score', '/sectionB/score', '/sectionC/score', '/sectionD/score', '/crowd/db',
            '/match/time', '/phase/remaining', '/phase/length']
STAGE_NAMES = ['LIVE', 'BREAK IN', 'CHALLENGE', 'AMBIENT', 'COUNTDOWN', 'RETURN', 'FINALE']
def read_str(data, i):
    end = data.index(b'\0', i)
    s = data[i:end].decode('utf-8', 'replace')
    i = end + 1
    i += (-i) % 4                      # OSC strings are padded to a multiple of 4 bytes
    return s, i
def parse(data, out):
    if data.startswith(b'#bundle'):
        i = 16                         # '#bundle\0' (8) + timetag (8)
        while i + 4 <= len(data):
            (size,) = struct.unpack('>i', data[i:i + 4])
            parse(data[i + 4:i + 4 + size], out)
            i += 4 + size
        return
    addr, i = read_str(data, 0)
    tags, i = read_str(data, i)
    for t in tags[1:2]:                # first argument only, like the Unity receiver
        if t == 'f':
            out[addr] = struct.unpack('>f', data[i:i + 4])[0]
        elif t == 'i':
            out[addr] = float(struct.unpack('>i', data[i:i + 4])[0])
        elif t == 'd':
            out[addr] = struct.unpack('>d', data[i:i + 8])[0]
def bar(v, width=30):
    v = max(0.0, min(1.0, v))
    n = int(round(v * width))
    return '#' * n + '.' * (width - n)
def main():
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    sock.bind(('0.0.0.0', PORT))
    sock.settimeout(0.1)
    print('listening on UDP %d  (Ctrl+C to stop)' % PORT)
    vals, packets, t0, last_draw = {}, 0, time.time(), 0.0
    while True:
        try:
            data, _ = sock.recvfrom(65535)
            parse(data, vals)
            packets += 1
        except socket.timeout:
            pass
        except Exception as e:
            print('bad packet:', e)
        now = time.time()
        if now - last_draw > 0.1:
            last_draw = now
            rate = packets / max(1e-6, now - t0)
            lines = ['packets/s %.0f' % rate]
            for a in EXPECTED:
                v = vals.get(a)
                if v is None:
                    lines.append('%-17s MISSING' % a)
                elif a == '/crowd/stage':
                    k = max(0, min(6, int(round(v))))
                    lines.append('%-17s %5d %s  %s' % (a, k, bar(k / 6.0), STAGE_NAMES[k]))
                elif a in ('/match/time', '/phase/remaining', '/phase/length'):
                    r = int(max(0.0, v))
                    lines.append('%-17s %5.1f %s  %d:%02d' % (a, v, bar(min(1.0, v / 600.0)), r // 60, r % 60))
                elif a == '/crowd/db':
                    lines.append('%-17s %5.1f %s  dBFS' % (a, v, bar((v + 60.0) / 60.0)))
                elif a == '/break/remaining':
                    r = int(max(0.0, v) + 0.999)
                    lines.append('%-17s %5.1f %s  T-%d:%02d' % (a, v, bar(v / 180.0), r // 60, r % 60))
                elif a == '/break/winner':
                    lines.append('%-17s %5d %s' % (a, int(round(v)), 'ABCD'[int(round(v))] if v > -0.5 else 'none yet'))
                else:
                    lines.append('%-17s %5.2f %s' % (a, v, bar(v)))
            extra = sorted(set(vals) - set(EXPECTED))
            if extra:
                lines.append('unexpected: ' + ', '.join(extra))
            sys.stdout.write('\x1b[H\x1b[2J' + '\n'.join(lines) + '\n')
            sys.stdout.flush()
            if now - t0 > 5:
                packets, t0 = 0, now
if __name__ == '__main__':
    try:
        main()
    except KeyboardInterrupt:
        pass