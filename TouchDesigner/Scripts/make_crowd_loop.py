"""
make_crowd_loop.py  -  renders the crowd loop shaped to the AMPLIFY Commercial Sandbox (demo timing).

The loop restarts on every Start Break (commercial-in cue), so t = 0 is the start of the break.
Timeline (Break page 'Demo Timing (1:30)': Break 90 s, Break In 12 s, Ambient 10 s, Countdown 20 s):
    BREAK IN    0 - 12 s    murmur, host introduces the challenge
    CHALLENGE  12 - 60 s    boo from 13 s (heel half), cheering takes over from ~34 s (babyface half), stomps
    AMBIENT    60 - 70 s    cheers decay to the bed: the visual reset
    COUNTDOWN  70 - 90 s    chant/cheer swell and faster stomps, loudest at T-0
    RETURN     90 - 96 s    eruption for the winner, then decays
    LIVE       96 - 110 s   back to the arena bed (the loop then repeats)

Layers
    bed     fight-arena recording, kept low the whole way
    boo     to_be_booed recording
    cheer1  strong cheering, its rise lands mid-challenge
    cheer2  same clip again, for the countdown and the return
    stomps  synthetic low thumps (the real clips have almost no energy below 200 Hz, and the low band
            drives crowd hop height and section A), optional

All levels are in dB RELATIVE TO each clip's normalised level (0 dB = about -12 dBFS RMS).
Edit the ENV_* tables to change the shape. Keep BREAK_LEN equal to the TouchDesigner 'Break Length'.
Reads the three clips from TouchDesigner/Assets, writes TouchDesigner/actual_crowd_loop.wav
(mono, 44.1 kHz, 16 bit). Requires: numpy, scipy.
"""
import wave
import numpy as np
from scipy.signal import resample_poly
from math import gcd

import os

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS_DIR = os.path.join(HERE, "Assets")

BED_FILE   = os.path.join(ASSETS_DIR, "497700__syntaxseed__fight-arena-5.wav")
BOO_FILE   = os.path.join(ASSETS_DIR, "25270__freesound__to_be_booed2_ses1.wav")
CHEER_FILE = os.path.join(ASSETS_DIR, "481782__gregorquendel__crowd-cheering-strong-cheering-and-strong-rhythmic-cheering.wav")

OUT_FILE   = os.path.join(HERE, "actual_crowd_loop.wav")

SR        = 44100
BREAK_LEN = 90.0          # commercial-in to commercial-out (TouchDesigner 'Break Length')
LOOP_LEN  = 110.0         # break + return + some LIVE bed before the file loops
NORM_RMS  = 0.25         
STOMPS    = True
SEED      = 7

# ---- timing (seconds from the commercial-in cue) ---------------------------------------------------
BOO_START      = 13.0     # boo enters with the challenge (heel half)
CHEER1_START   = 28.0     # cheer clip rises for ~6 s, so it takes over near t = 34 (babyface half)
CHEER2_START   = 68.0     # second pass for the countdown and the return
CHEER2_OFFSET  = 0.0

# ---- level tables: (time, dB). Linear in dB between points --------------------------------------
ENV_BED = [(0, -8), (12, -10), (14, -12), (60, -12), (62, -9), (70, -10), (96, -12), (100, -8), (110, -8)]
ENV_BOO = [(13, -60), (15.5, -12), (24, -4), (31, -3), (35, -30)]
ENV_CH1 = [(28, -6), (34, 0), (56, 0), (60, -6), (64, -14), (68, -40)]
ENV_CH2 = [(68, -30), (72, -10), (86, -3), (90, 0), (92, 2), (96, -4), (100, -20), (104, -60)]
ENV_STOMP = [(14, -16), (33.6, -7), (40, -10), (58, -10), (62, -40), (72, -20), (88, -6), (90, -4), (93, -40)]
STOMP_EVERY = [(14, 0.60), (33.6, 0.40), (34, 0.45), (58, 0.45), (70, 0.60), (88, 0.30), (90, 0.30)]   # (time, seconds between stomps)

ENV_MASTER = [(0, 0), (LOOP_LEN, 0)]
CHEER_LEVELLING = 0.5     # 0 = keep the clip's own ups and downs, 1 = flatten completely


# ---------------------------------------------------------------------------------------------------
def load_mono(path, sr_out):
    with wave.open(path) as w:
        sr, ch, sw, n = w.getframerate(), w.getnchannels(), w.getsampwidth(), w.getnframes()
        raw = w.readframes(n)
    if sw == 3:
        b = np.frombuffer(raw, dtype=np.uint8).reshape(-1, 3)
        x = (b[:, 0].astype(np.int32) | (b[:, 1].astype(np.int32) << 8) | (b[:, 2].astype(np.int32) << 16))
        x = np.where(x >= 2 ** 23, x - 2 ** 24, x).astype(np.float64) / 2 ** 23
    else:
        dt = {1: np.uint8, 2: np.int16, 4: np.int32}[sw]
        x = np.frombuffer(raw, dtype=dt).astype(np.float64)
        if sw == 1:
            x -= 128.0
        x /= float(2 ** (8 * sw - 1))
    if ch > 1:
        x = x.reshape(-1, ch).mean(axis=1)
    x -= x.mean()
    if sr != sr_out:
        g = gcd(sr, sr_out)
        x = resample_poly(x, sr_out // g, sr // g)
    return x


def normalise(x, rms=NORM_RMS):
    return x * (rms / (np.sqrt(np.mean(x ** 2)) + 1e-12))


def env_db(points, t):
    ts = [p[0] for p in points]
    ds = [p[1] for p in points]
    return np.interp(t, ts, ds, left=ds[0], right=ds[-1])


def db2lin(d):
    return 10.0 ** (d / 20.0)


def level_clip(x, amount, sr):
    """Gently even out a clip: gain follows (target / local RMS) ** amount, clamped to +6 / -6 dB."""
    if amount <= 0:
        return x
    win = int(sr * 2.0)
    kernel = np.ones(win) / win
    env = np.sqrt(np.convolve(x ** 2, kernel, mode='same') + 1e-9)
    g = (NORM_RMS / env) ** amount
    return x * np.clip(g, 0.5, 2.0)


def place(total, clip, start_t, env_pts, sr, clip_offset=0.0):
    """Add clip onto the timeline at start_t (clip begins clip_offset seconds in), shaped by env_pts."""
    out = np.zeros(total)
    i0 = int(start_t * sr)
    c0 = int(clip_offset * sr)
    seg = clip[c0:]
    n = min(len(seg), total - i0)
    if n <= 0:
        return out
    t = (np.arange(n) + i0) / sr
    out[i0:i0 + n] = seg[:n] * db2lin(env_db(env_pts, t))
    return out


def loop_to(x, n, sr, xfade=2.0):
    """Repeat x to length n with equal-power crossfades at each seam."""
    xf = int(sr * xfade)
    out = x.copy()
    fade = np.linspace(0, np.pi / 2, xf)
    while len(out) < n:
        tail, head = out[-xf:], x[:xf]
        out = np.concatenate([out[:-xf], tail * np.cos(fade) + head * np.sin(fade), x[xf:]])
    return out[:n]


def make_stomp(sr):
    t = np.arange(int(0.35 * sr)) / sr
    f = 55.0 + 70.0 * np.exp(-t * 28.0)                     # 125 Hz -> 55 Hz sweep
    phase = 2 * np.pi * np.cumsum(f) / sr
    body = np.sin(phase) * np.exp(-t * 11.0)
    thump = np.sin(2 * np.pi * 38.0 * t) * np.exp(-t * 7.0) * 0.5
    return body + thump


def stomp_track(total, sr, rng):
    s = make_stomp(sr)
    out = np.zeros(total)
    times, t = [], STOMP_EVERY[0][0]
    while t < LOOP_LEN:
        times.append(t)
        every = np.interp(t, [p[0] for p in STOMP_EVERY], [p[1] for p in STOMP_EVERY])
        t += every * (1.0 + rng.uniform(-0.04, 0.04))
    for t in times:
        i = int(t * sr)
        n = min(len(s), total - i)
        if n <= 0:
            break
        gain = db2lin(env_db(ENV_STOMP, t) + rng.uniform(-1.5, 1.5))
        out[i:i + n] += s[:n] * gain * 0.6
    return out


def band_report(x, sr):
    from numpy.fft import rfft, rfftfreq
    phases = [('BREAK IN', 0.0, 12.0), ('CHALLENGE', 12.0, 60.0), ('AMBIENT', 60.0, 70.0),
              ('COUNTDOWN', 70.0, 90.0), ('RETURN', 90.0, 96.0), ('LIVE', 96.0, LOOP_LEN)]
    print('\nphase      level dBFS (rms)   low<200  mid  high>2.5k')
    for name, a, b in phases:
        seg = x[int(a * sr):int(b * sr)]
        lvl = 20 * np.log10(np.sqrt(np.mean(seg ** 2)) + 1e-9)
        S = np.abs(rfft(seg * np.hanning(len(seg)))) ** 2
        f = rfftfreq(len(seg), 1 / sr)
        tot = S.sum() + 1e-12
        print('%-9s  %8.1f            %.2f    %.2f  %.2f' % (
            name, lvl, S[f < 200].sum() / tot, S[(f >= 250) & (f < 2000)].sum() / tot, S[f >= 2500].sum() / tot))


def main():
    rng = np.random.default_rng(SEED)
    total = int(LOOP_LEN * SR)

    bed = normalise(load_mono(os.path.join(HERE, BED_FILE), SR))
    boo = normalise(load_mono(os.path.join(HERE, BOO_FILE), SR))
    cheer = normalise(level_clip(load_mono(os.path.join(HERE, CHEER_FILE), SR), CHEER_LEVELLING, SR))

    bed = loop_to(bed, total, SR)
    t_all = np.arange(total) / SR
    mix = bed * db2lin(env_db(ENV_BED, t_all))
    mix += place(total, boo, BOO_START, ENV_BOO, SR)
    mix += place(total, cheer, CHEER1_START, ENV_CH1, SR)
    mix += place(total, cheer, CHEER2_START, ENV_CH2, SR, clip_offset=CHEER2_OFFSET)
    if STOMPS:
        mix += stomp_track(total, SR, rng)

    mix *= db2lin(env_db(ENV_MASTER, t_all))

    fade = int(0.3 * SR)
    mix[:fade] *= np.linspace(0, 1, fade)
    mix[-fade:] *= np.linspace(1, 0, fade)
    mix = np.tanh(mix * 1.1) / np.tanh(1.1)
    mix *= 0.89 / (np.abs(mix).max() + 1e-12)

    pcm = (np.clip(mix, -1, 1) * 32767).astype('<i2')
    with wave.open(os.path.join(HERE, OUT_FILE), 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())
    print('wrote %s  (%.1f s, mono, %d Hz, 16 bit)' % (OUT_FILE, len(pcm) / SR, SR))
    band_report(mix, SR)


if __name__ == '__main__':
    main()