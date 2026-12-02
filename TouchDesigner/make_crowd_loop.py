"""
make_crowd_loop.py  -  generate a 75 s looping stand-in "crowd" recording for AMPLIFY.

    python make_crowd_loop.py            # writes crowd_loop.wav next to this script
    python make_crowd_loop.py out.wav

The audio follows the same arc as the Break page in TouchDesigner (75 s):
  0-8 s      idle murmur
  8-14 s     a low "boo" swell (heel moment: low band dominates)
  14-34 s    build: rhythmic chant (mid band), stomps (low), claps (high)
  34-60 s    peak: cheer surges every ~7 s (high band) on top of chant
  60-75 s    resolve: fades back to murmur, so the loop is seamless

It is synthetic (shaped noise), good for testing the real audio path (filters -> RMS -> peaks).
Swap in a real crowd recording for the final demo: set CROWD_FILE in amplify_build.py.
Needs numpy only.
"""
import sys
import wave

import numpy as np

SR = 44100
DUR = 75.0
N = int(SR * DUR)
t = np.arange(N) / SR
rng = np.random.default_rng(7)

def band_noise(lo, hi):
    x = rng.standard_normal(N)
    X = np.fft.rfft(x)
    f = np.fft.rfftfreq(N, 1.0 / SR)
    m = ((f >= lo) & (f <= hi)).astype(float)
    k = np.hanning(201)
    m = np.convolve(m, k / k.sum(), mode='same')        # soft band edges
    y = np.fft.irfft(X * m, N)
    return y / y.std()

def env(points):
    ts, vs = zip(*points)
    return np.interp(t, ts, vs)

def swell(center, attack, release):
    return np.where(t < center, np.exp((t - center) / attack), np.exp(-(t - center) / release))

# overall arc (starts and ends at the same level -> loops cleanly)
arc = env([(0, 0.15), (8, 0.15), (34, 0.6), (60, 1.0), (66, 0.5), (75, 0.15)])
murmur = band_noise(150, 3000) * (0.20 + 0.45 * arc)

# boo: low-band swell with a slow wobble
boo = band_noise(100, 450) * swell(11.0, 1.5, 1.8) * (0.8 + 0.2 * np.sin(2 * np.pi * 5.0 * t)) * 1.1

# chant: mid band, rhythmic (2.2 beats/s)
chant_gate = env([(0, 0), (14, 0), (20, 1), (58, 1), (66, 0), (75, 0)])
beat = (0.5 + 0.5 * np.sin(2 * np.pi * 2.2 * t)) ** 2
chant = band_noise(300, 1800) * beat * chant_gate * 0.9

# stomps: low thumps, 2 per second
stomp_gate = env([(0, 0), (15, 0), (20, 1), (62, 1), (68, 0), (75, 0)])
tl = t % 0.5
stomp = np.sin(2 * np.pi * 65 * tl) * np.exp(-tl * 14) * stomp_gate * 2.2

# claps: short high-band bursts, 4 per second with random strength
clap_gate = env([(0, 0), (18, 0), (24, 1), (60, 1), (66, 0), (75, 0)])
tc = t % 0.25
amp = rng.uniform(0.4, 1.0, size=int(DUR * 4) + 2)[(t // 0.25).astype(int)]
clap = band_noise(1500, 6000) * np.exp(-tc * 40) * amp * clap_gate * 0.7

# cheers: bright surges
cheer = np.zeros(N)
for c in (38, 45, 52, 59):
    cheer += swell(c, 0.4, 1.6)
cheer = (band_noise(1500, 8000) * 1.0 + band_noise(500, 2500) * 0.5) * cheer * 1.2

sig = murmur + boo + chant + stomp + clap + cheer
# make the very start/end match so the loop has no click
fade = np.minimum(1.0, np.minimum(t, DUR - t) / 0.05)
sig *= fade
sig = sig / np.max(np.abs(sig)) * 0.8

out = sys.argv[1] if len(sys.argv) > 1 else 'crowd_loop.wav'
pcm = (sig * 32767).astype('<i2')
with wave.open(out, 'wb') as w:
    w.setnchannels(1)
    w.setsampwidth(2)
    w.setframerate(SR)
    w.writeframes(pcm.tobytes())
print('wrote %s  (%.0f s, %d Hz, mono)' % (out, DUR, SR))