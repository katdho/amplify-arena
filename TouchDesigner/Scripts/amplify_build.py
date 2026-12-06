"""
AMPLIFY  -  TouchDesigner network builder
=========================================

HOW TO RUN (pick one)
  A) In TouchDesigner create a Text DAT, paste this whole file in, right-click > Run Script.
  B) Open the Textport (Alt+T) and run:
         exec(open(r'C:/path/to/amplify_build.py').read())
  Then SAVE the .toe file - the network only lives in memory until you save.

Edit the CONFIG block below first (optional). Re-running rebuilds the network from scratch.

WHAT IT BUILDS  (/project1/amplify)
  audio_file / audio_mic / audio_sel   audio sources + switch
  flt_* + rms_*                        filter-bank analysis: overall / low / mid / high RMS (primary)
  spectrum                             Audio Spectrum CHOP (FFT fallback + something to look at)
  sec_file_a..d + sec_rms_a..d         optional: one recording per crowd section (Section Source = Files)
  engine                               Execute DAT: adaptive baseline, peak detector, babyface/heel mood,
                                       Commercial Sandbox (LIVE > BREAK IN > CHALLENGE > AMBIENT > COUNTDOWN
                                       > RETURN), section scores + winner, finale, OSC out (every frame)
  parexec                              pulse buttons on the control panel -> engine
  keys                                 keyboard shortcuts for live demos (see README DAT)
  out_vals                             Constant CHOP holding every value that is sent / drives visuals
  oscout, oscout_mir                   OSC Out DATs  (Unity on :7000, optional mirror on :7001)
  glsl_main (+feedback)  -> out_main   crowd light show for apron / stage / screen   (RES_MAIN)
  glsl_ramp              -> out_ramp   chase lights + travelling shockwave for ramp  (RES_RAMP)
  glsl_ribbon            -> out_ribbon 4-section equaliser for the ribbon boards     (RES_RIBBON)
  custom parameters on the 'amplify' COMP = your control panel

OSC CONTRACT (matches CrowdOscReceiver.cs in the Unity project, UDP 127.0.0.1:7000)
  /crowd/level /crowd/low /crowd/mid /crowd/high /crowd/peak /crowd/mood
  /sectionA/level /sectionB/level /sectionC/level /sectionD/level
  /crowd/arc /crowd/energy /crowd/finale
  /crowd/stage   0 LIVE, 1 BREAK IN, 2 CHALLENGE, 3 AMBIENT, 4 COUNTDOWN, 5 RETURN, 6 FINALE
  /break/remaining   seconds to the commercial-out cue (0 outside the break)
  /break/winner      -1 none, 0..3 = section A..D (locked at the commercial-out cue)
  /break/flood       0..1 winner-colour flood during RETURN
  /sectionA/score .. /sectionD/score   share of crowd energy 0..1 (break total in the break, last 8 s otherwise)
  /crowd/db          crowd loudness in dBFS (before automatic gain; about -15 on average for the crowd loop)
  /match/time        match clock, seconds (runs in LIVE, paused during the break)
  /phase/remaining   seconds left in the current phase (LIVE: until the next automatic break)
  /phase/length      length of the current phase, seconds
  (Renaming the Unity project or its C# classes does not change these addresses.)
"""
import os

ROOT_PATH    = '/project1'
COMP_NAME    = 'amplify'
OSC_HOST     = '127.0.0.1'
OSC_PORT     = 7000
CROWD_FILE = os.path.join(project.folder, "actual_crowd_loop.wav")
SECTION_FILES = ['', '', '', '']     
RES_MAIN     = (1280, 720)
RES_RAMP     = (160, 1280)
RES_RIBBON   = (1280, 64)
ENABLE_SPOUT = True                 
WARN = []


def warn(msg):
    WARN.append(msg)
    print('[AMPLIFY][warn] ' + msg)


def setp(o, name, value=None, expr=None, quiet=False):
    """Set a parameter defensively (param names differ slightly between TD builds)."""
    p = getattr(o.par, name, None)
    if p is None:
        if not quiet:
            warn('%s has no parameter "%s"' % (o.name, name))
        return False
    try:
        if expr is not None:
            p.expr = expr
        else:
            p.val = value
        return True
    except Exception as e:
        warn('could not set %s.%s: %s' % (o.name, name, e))
        return False


def setp_any(o, names, value=None, expr=None):
    """Try several candidate parameter names; set the first one that exists."""
    for n in names:
        if setp(o, n, value, expr, quiet=True):
            return True
    warn('%s has none of the parameters %s' % (o.name, names))
    return False


def setmenu(o, name, *needles):
    """Pick the first menu entry whose token/label contains one of the needles."""
    p = getattr(o.par, name, None)
    if p is None:
        warn('%s has no parameter "%s"' % (o.name, name))
        return False
    try:
        names = [str(n).lower() for n in p.menuNames]
        labels = [str(n).lower() for n in p.menuLabels]
        for nd in needles:
            nd = nd.lower()
            for i in range(len(names)):
                if nd in names[i] or nd in labels[i]:
                    p.menuIndex = i
                    return True
    except Exception as e:
        warn('menu %s.%s failed: %s' % (o.name, name, e))
        return False
    warn('no menu match for %s.%s %s' % (o.name, name, needles))
    return False


def set_blocks(o, seqname, n):
    """Newer TD builds store lists of parameters as 'sequences' that start with 1 block.
    Grow the sequence so blocks 0..n-1 exist. Harmless on older builds."""
    try:
        seq = getattr(o.seq, seqname)
        if seq.numBlocks < n:
            seq.numBlocks = n
        return True
    except Exception:
        return False


def const_pars(c, n):
    """Return [(namePar, valuePar)] for a Constant CHOP on old (name0/value0) or new (const0name) builds."""
    set_blocks(c, 'const', n)
    out = []
    for i in range(n):
        nm = getattr(c.par, 'const%dname' % i, None) or getattr(c.par, 'name%d' % i, None)
        vl = getattr(c.par, 'const%dvalue' % i, None) or getattr(c.par, 'value%d' % i, None)
        out.append((nm, vl))
    return out


# ---------------------------------------------------------------- scripts embedded in the network

ENGINE_SRC = r'''
# ===========================================================================
# AMPLIFY engine  (Execute DAT, runs on every frame end)
#   audio -> bands -> adaptive baseline -> peak/shockwave -> mood
#         -> Commercial Sandbox state machine -> 4 competing sections + scores -> winner
#         -> out_vals CHOP -> OSC
#
# Commercial Sandbox (slide 29). Stage ids sent on /crowd/stage:
#   0 LIVE       match mode: subdued, only peaks/approved effects       (before and after the break)
#   1 BREAK IN   T-3:00  commercial-in cue, host introduces the challenge, lights shift to reactive mode
#   2 CHALLENGE  T-2:00  sections compete, scores accumulate, auto shockwaves
#   3 AMBIENT    T-0:30  visual reset: lower amplitude, sections drift together
#   4 COUNTDOWN  T-0:20  big countdown, visuals accelerate, waves on 3-2-1
#   5 RETURN     T-0:00  commercial-out cue: winning colour floods, then fades back to LIVE
#   6 FINALE             main-event close (F key / Finale toggle), overrides everything
# Timings come from the Break page. "Slide timing" = 3:00 exactly as on slide 29;
# "Demo timing" = 1:30 with a short intro, for presenting.
# ===========================================================================

import math
import time
from collections import deque

COMP_PATH = '__COMP_PATH__'

CHANNELS = ['level', 'low', 'mid', 'high', 'peak', 'mood', 'energy', 'phase', 'arc',
            'secA', 'secB', 'secC', 'secD', 'time', 'finale', 'stage',
            'remaining', 'winner', 'flood', 'accel', 'scoreA', 'scoreB', 'scoreC', 'scoreD', 'db',
            'matchtime', 'phrem', 'phlen', 'monfade']

OSC_MAP = {
    'level': '/crowd/level', 'low': '/crowd/low', 'mid': '/crowd/mid', 'high': '/crowd/high',
    'peak': '/crowd/peak', 'mood': '/crowd/mood',
    'secA': '/sectionA/level', 'secB': '/sectionB/level',
    'secC': '/sectionC/level', 'secD': '/sectionD/level',
    'finale': '/crowd/finale', 'arc': '/crowd/arc', 'energy': '/crowd/energy',
    'stage': '/crowd/stage',
    'remaining': '/break/remaining', 'winner': '/break/winner', 'flood': '/break/flood',
    'scoreA': '/sectionA/score', 'scoreB': '/sectionB/score',
    'scoreC': '/sectionC/score', 'scoreD': '/sectionD/score',
    'db': '/crowd/db',
    'matchtime': '/match/time', 'phrem': '/phase/remaining', 'phlen': '/phase/length',
}

STAGE_IDS = {'off': 0, 'armed': 0, 'live': 0, 'intro': 1, 'challenge': 2, 'ambient': 3,
             'countdown': 4, 'return': 5}
STAGE_NAMES = ['LIVE', 'BREAK IN', 'CHALLENGE', 'AMBIENT', 'COUNTDOWN', 'RETURN', 'FINALE']
SCORING = ('challenge', 'ambient', 'countdown')          # phases whose crowd energy counts for the win

BAND_OPS = (('level', 'rms_level'), ('low', 'rms_low'), ('mid', 'rms_mid'), ('high', 'rms_high'))
SEC_OPS = ('sec_rms_a', 'sec_rms_b', 'sec_rms_c', 'sec_rms_d')

# "Derived" section mode: one crowd recording, each section listens to a different slice of it:
#   A = stompers (low), B = chanters (mid), C = whistlers/cheerers (high), D = balanced
SEC_MIX    = [(0.70, 0.20, 0.10), (0.15, 0.70, 0.15), (0.10, 0.25, 0.65), (0.34, 0.33, 0.33)]
SEC_DELAY  = [0.0, 1.3, 2.7, 4.1]          # seconds: sections react slightly out of sync (crowd wave feel)
SEC_PERIOD = [23.0, 31.0, 41.0, 53.0]      # slow "who is leading" drift per section (scaled by Competition Spread)
SEC_PHASE  = [0.0, 1.6, 3.1, 4.7]
AUTO_BOOST_EVERY = 4.5                     # seconds between automatic section boosts during the challenge
LIVE_MEMORY = 8.0                          # seconds: leaky section share shown on the meters outside the break

S = {}


def clamp01(x):
    return 0.0 if x < 0.0 else (1.0 if x > 1.0 else x)


def lerp(a, b, t):
    return a + (b - a) * t


def smooth(t):
    t = clamp01(t)
    return t * t * (3.0 - 2.0 * t)


def reset():
    S.clear()
    S.update(dict(
        t0=None, t_last=None,
        ref={'level': 1e-6, 'low': 1e-6, 'mid': 1e-6, 'high': 1e-6},
        sm={'level': 0.0, 'low': 0.0, 'mid': 0.0, 'high': 0.0},
        sref=[1e-6] * 4, ssm=[0.0] * 4,
        baseline=None, energy=0.0,
        peak=0.0, armed=True, last_fire=-999.0,
        hist=deque(),
        arc_t0=None, arc_phase='off', next_wave=0.0, last_count=99,
        remaining=0.0, flood=0.0, accel=1.0,
        live_e=[0.0] * 4, brk_e=[0.0] * 4, winner=-1,
        rms_sm=0.0, db=-100.0,
        match_t=None, live_since=0.0, breaks_done=0, prev_ph='', ph_rem=0.0, ph_len=0.0,
        fade_t=-999.0, monfade=1.0,
        boost=[0.0, 0.0, 0.0, 0.0], next_boost=0.0, boost_idx=0,
        mood=0.5, phase=0.0,
        fin=0.0, fin_prev=False,
        vpars=None,
        last_send=-1.0, last_status=-1.0, last_err=-1.0,
        out={}, info='',
    ))


reset()


def now_t():
    if S['t0'] is None:
        return 0.0
    return time.perf_counter() - S['t0']


# ------------------------------------------------------------------ public actions (parexec + keys DATs call these)

def fire():
    # manual / scheduled shockwave
    S['peak'] = 1.0
    S['last_fire'] = now_t()
    S['armed'] = False


def startbreak():
    # COMMERCIAL IN cue: starts the Commercial Sandbox (Break in > Challenge > Ambient > Countdown > Return)
    comp = op(COMP_PATH)
    if comp is not None:
        comp.par.Arcenable = True
        comp.par.Moodmode = 'arc'          # heel early in the challenge, babyface from mid-challenge. H/G/M/N override
    S['arc_t0'] = now_t()
    S['arc_phase'] = 'intro'
    S['next_wave'] = 0.0
    S['next_boost'] = 0.0
    S['boost_idx'] = 0
    S['last_count'] = 99
    S['brk_e'] = [0.0] * 4
    S['winner'] = -1
    S['breaks_done'] += 1
    S['fade_t'] = now_t()                            # the restarted crowd loop fades back in (no hard audio cut)
    try:
        comp.op('audio_file').par.cuepulse.pulse()   # restart the crowd loop in sync with the break
    except Exception as e:
        print('[AMPLIFY] audio cue skipped: ' + repr(e))


def tocountdown():
    # demo shortcut: jump straight to T-0:20 (scores so far are kept)
    comp = op(COMP_PATH)
    if comp is None:
        return
    if S['arc_t0'] is None or S['arc_phase'] not in ('intro', 'challenge', 'ambient'):
        startbreak()
    d = timings(comp)
    S['arc_t0'] = now_t() - d['cd_start']


def endbreak():
    # emergency COMMERCIAL OUT: production override straight back to LIVE (no winner)
    S['arc_t0'] = None
    S['arc_phase'] = 'live'
    S['flood'] = 0.0


def restartmatch():
    # new match: match clock back to Match Start Time, back to LIVE, next auto break after First Break After
    comp = op(COMP_PATH)
    endbreak()
    S['match_t'] = float(comp.par.Matchstart.eval()) if comp is not None else 0.0
    S['breaks_done'] = 0
    S['live_since'] = now_t()
    S['prev_ph'] = 'live'


def boost(i):
    # makes one section scream: used to demo the section competition
    S['boost'][int(i)] = 0.6


def demotiming():
    comp = op(COMP_PATH)
    comp.par.Breakdur = 90.0
    comp.par.Introlen = 12.0


def slidetiming():
    comp = op(COMP_PATH)
    comp.par.Breakdur = 180.0
    comp.par.Introlen = 60.0


# ------------------------------------------------------------------ analysis helpers

def synth(T):
    # procedural crowd (already normalised 0-1) so the whole system runs with no audio at all
    surge = max(0.0, math.sin(T * 2.0 * math.pi / 11.0 - 1.0)) ** 5
    chant = 0.5 + 0.5 * math.sin(T * 2.0 * math.pi * 0.45)
    stomp = max(0.0, math.sin(T * 2.0 * math.pi * 1.9)) ** 4
    low = clamp01(0.22 + 0.35 * stomp + 0.35 * surge)
    mid = clamp01(0.20 + 0.40 * chant * (0.5 + 0.5 * math.sin(T * 0.31)) + 0.30 * surge)
    high = clamp01(0.15 + 0.25 * (0.5 + 0.5 * math.sin(T * 1.7 + 1.0)) + 0.45 * surge)
    lvl = clamp01(0.10 + 0.45 * low + 0.30 * mid + 0.25 * high)
    return lvl, low, mid, high


def chop_mean(o):
    # average |value| over all channels of a 1-sample CHOP (e.g. Analyze CHOP, stereo -> mono)
    if o is None:
        return None
    try:
        ch = o.chans()
        if not ch:
            return None
        return sum(abs(float(c.eval())) for c in ch) / len(ch)
    except Exception:
        return None


def read_bands(comp):
    # primary path: Audio Filter -> Analyze (RMS) chains built by the script
    vals = [chop_mean(comp.op(n)) for _, n in BAND_OPS]
    if any(v is None for v in vals):
        return None
    S['info'] = 'filter bands'
    return tuple(vals)


def read_spectrum(comp):
    # fallback path: raw (level, low, mid, high) magnitudes from the Audio Spectrum CHOP
    import numpy as np
    sp = comp.op('spectrum')
    sw = comp.op('audio_sel')
    if sp is None:
        return None
    try:
        arr = sp.numpyArray()
    except Exception:
        return None
    if arr is None or arr.size == 0:
        return None
    mag = np.abs(arr).mean(axis=0)
    n = int(mag.shape[0])
    sr = float(sw.rate) if sw is not None else 44100.0
    nyq = sr * 0.5

    def band(f0, f1):
        i0 = max(0, int(f0 / nyq * n))
        i1 = max(i0 + 1, min(n, int(f1 / nyq * n)))
        seg = mag[i0:i1]
        return float(np.sqrt(np.mean(seg * seg))) if seg.size else 0.0

    S['info'] = 'fft fallback bins=%d' % n
    return band(40.0, 8000.0), band(40.0, 200.0), band(250.0, 2000.0), band(2500.0, 8000.0)


def agc(ref, key, x, dt):
    # automatic gain: divide by a slowly-decaying running maximum so any recording lands in 0..1
    r = max(x, ref[key] * math.exp(-dt * 0.0578))      # ln(2)/0.0578 = 12 s half-life
    ref[key] = max(r, 1e-6)
    return x / ref[key]


def attack_release(prev, x, dt, att, rel):
    tau = att if x > prev else rel
    return prev + (x - prev) * (1.0 - math.exp(-dt / max(1e-4, tau)))


def delayed(tq):
    h = S['hist']
    if not h:
        return (0.0, 0.0, 0.0)
    for k in range(len(h) - 1, -1, -1):
        if h[k][0] <= tq:
            return (h[k][2], h[k][3], h[k][4])
    return (h[0][2], h[0][3], h[0][4])


# ------------------------------------------------------------------ Commercial Sandbox

def timings(comp):
    # phase boundaries in seconds from the commercial-in cue. Fixed-length tail (ambient + countdown)
    # so "T-0:20" is always a real 20 s countdown; the intro shrinks/grows with the Intro Length.
    P = comp.par
    dur = max(30.0, float(P.Breakdur.eval()))
    cd = min(float(P.Countdownlen.eval()), 0.3 * dur)
    amb = min(float(P.Ambientlen.eval()), 0.15 * dur)
    intro = min(max(0.0, float(P.Introlen.eval())), 0.4 * dur)
    flood = max(0.5, float(P.Floodlen.eval()))
    fade = max(0.5, float(P.Fadelen.eval()))
    return dict(dur=dur, intro_end=intro, amb_start=dur - cd - amb, cd_start=dur - cd,
                flood=flood, fade=fade, ret_end=dur + flood + fade, gap=max(0.0, float(P.Loopgap.eval())))


def lock_winner():
    e = S['brk_e']
    if sum(e) <= 1e-6:
        S['winner'] = -1
        return
    S['winner'] = max(range(4), key=lambda i: e[i])


def arc_state(comp, T):
    # returns (gain, unify). gain scales the whole look; unify pulls the sections together.
    # also sets S['remaining'], S['flood'], S['accel'] and fires the scheduled shockwaves.
    P = comp.par
    S['accel'] = 1.0
    S['remaining'] = 0.0
    if not bool(P.Arcenable.eval()):
        S['arc_phase'] = 'off'
        S['flood'] = 0.0
        return 1.0, 0.0                   # free-run: full strength, no sandbox
    g0 = float(P.Idlegain.eval())
    if S['arc_t0'] is None:
        if S['arc_phase'] not in ('live',):
            S['arc_phase'] = 'live'
        S['flood'] = 0.0
        return g0, 0.0
    d = timings(comp)
    e = T - S['arc_t0']
    if e >= d['ret_end']:
        if bool(P.Arcloop.eval()) and not bool(P.Autobreak.eval()) and e >= d['ret_end'] + d['gap']:
            prev_t0 = S['arc_t0']
            startbreak()                  # next commercial break (demo loop)
            S['arc_t0'] = prev_t0 + d['ret_end'] + d['gap']
            e = T - S['arc_t0']
        else:
            S['arc_phase'] = 'live'
            S['flood'] = 0.0
            return g0, 0.0

    flood, unify = 0.0, 0.0
    if e < d['intro_end']:
        ph = 'intro'
        g = lerp(g0, 0.6, smooth(e / max(0.01, d['intro_end'])))
    elif e < d['amb_start']:
        ph = 'challenge'
        f = (e - d['intro_end']) / max(0.01, d['amb_start'] - d['intro_end'])
        g = lerp(0.6, 1.0, smooth(f / 0.4))
    elif e < d['cd_start']:
        ph = 'ambient'
        f = (e - d['amb_start']) / max(0.01, d['cd_start'] - d['amb_start'])
        k = smooth(f / 0.3)
        g = lerp(1.0, 0.5, k)
        unify = 0.35 * k
    elif e < d['dur']:
        ph = 'countdown'
        f = (e - d['cd_start']) / max(0.01, d['dur'] - d['cd_start'])
        g = lerp(0.6, 1.0, f)
        S['accel'] = 1.0 + 1.5 * f
    else:
        ph = 'return'
        r = e - d['dur']
        if r < d['flood']:
            flood = smooth(r / 0.4)
            g, unify = 1.0, 1.0
        else:
            k = smooth((r - d['flood']) / d['fade'])
            flood = 1.0 - k
            g, unify = lerp(1.0, g0, k), 1.0 - k
    if ph in ('intro', 'challenge', 'ambient', 'countdown'):
        S['remaining'] = max(0.0, d['dur'] - e)
    bounds = {'intro': (0.0, d['intro_end']), 'challenge': (d['intro_end'], d['amb_start']),
              'ambient': (d['amb_start'], d['cd_start']), 'countdown': (d['cd_start'], d['dur']),
              'return': (d['dur'], d['ret_end'])}[ph]
    S['ph_len'] = bounds[1] - bounds[0]
    S['ph_rem'] = max(0.0, bounds[1] - e)

    waves = bool(P.Arcwaves.eval())
    if ph != S['arc_phase']:
        if ph == 'return':
            lock_winner()                         # COMMERCIAL OUT: the winner is decided here
        if waves and ph in ('challenge', 'return'):
            fire()
        S['next_wave'] = T + 7.0
    elif ph == 'challenge' and waves and T >= S['next_wave']:
        f = (e - d['intro_end']) / max(0.01, d['amb_start'] - d['intro_end'])
        if f > 0.5:
            fire()                                # second half of the challenge: regular waves
        S['next_wave'] = T + 7.0
    if ph == 'countdown' and waves:
        n = int(math.ceil(S['remaining']))
        if n <= 3 and n < S['last_count']:
            fire()                                # 3 - 2 - 1
        S['last_count'] = n
    S['arc_phase'] = ph
    S['flood'] = flood
    return g, unify


def value_pars(comp):
    # cached list of the out_vals value parameters (handles old and new Constant CHOP layouts)
    if S['vpars'] is None:
        c = comp.op('out_vals')
        if c is None:
            return None
        vp = []
        for i in range(len(CHANNELS)):
            p = getattr(c.par, 'const%dvalue' % i, None) or getattr(c.par, 'value%d' % i, None)
            vp.append(p)
        S['vpars'] = vp
    return S['vpars']


# ------------------------------------------------------------------ main per-frame step

def step():
    comp = op(COMP_PATH)
    if comp is None:
        return
    P = comp.par
    now = time.perf_counter()
    if S['t0'] is None:
        S['t0'] = now
        S['t_last'] = now
    dt = min(max(now - S['t_last'], 1e-4), 0.1)
    S['t_last'] = now
    T = now - S['t0']

    src = str(P.Source.eval())
    sens = float(P.Sensitivity.eval())
    master = float(P.Mastergain.eval())

    # ---- 1. bands (0..1) -------------------------------------------------
    raw_rms = 0.0
    if src == 'synth':
        norm = [clamp01(v) for v in synth(T)]
        S['info'] = 'synthetic crowd'
        raw_rms = 0.03 + 0.25 * norm[0]                     # stand-in loudness so /crowd/db still moves
    else:
        raw = read_bands(comp)
        if raw is None:
            raw = read_spectrum(comp)
        if raw is None:
            norm = [0.0, 0.0, 0.0, 0.0]
            S['info'] = 'no audio data (is audio playing?)'
        else:
            norm = [agc(S['ref'], k, x, dt) for k, x in zip(('level', 'low', 'mid', 'high'), raw)]
            raw_rms = raw[0]

    # ---- 1b. absolute loudness in dBFS (before automatic gain, so it is a real level).
    # Same smoothing as the analysis that set Unity's RingPulse threshold (crowd loop average = -15 dBFS).
    tau_db = 0.05 if raw_rms > S['rms_sm'] else 0.5
    S['rms_sm'] += (raw_rms - S['rms_sm']) * (1.0 - math.exp(-dt / tau_db))
    S['db'] = 20.0 * math.log10(max(S['rms_sm'], 1e-5))
    keys = ('level', 'low', 'mid', 'high')
    for k, x in zip(keys, norm):
        S['sm'][k] = attack_release(S['sm'][k], clamp01(x * sens), dt, 0.04, 0.35)
    lvl, low, mid, high = [S['sm'][k] for k in keys]

    S['hist'].append((T, lvl, low, mid, high))
    while S['hist'] and T - S['hist'][0][0] > 10.0:
        S['hist'].popleft()

    # ---- 2. adaptive baseline -> energy (reactions are relative to the crowd's own level) ----
    if S['baseline'] is None:
        S['baseline'] = lvl
    tau = max(0.5, float(P.Baselinetau.eval()))
    S['baseline'] += (lvl - S['baseline']) * (1.0 - math.exp(-dt / tau))
    energy = clamp01((lvl - S['baseline']) * float(P.Energygain.eval()))
    S['energy'] = energy

    # ---- 3. peak detector (hysteresis + cooldown) -> decaying 0..1 envelope ----
    thr = float(P.Peakthreshold.eval())
    cool = float(P.Peakcooldown.eval())
    if energy < thr * 0.5:
        S['armed'] = True
    if S['armed'] and energy >= thr and (T - S['last_fire']) >= cool:
        fire()
    S['peak'] = max(0.0, S['peak'] - dt / max(0.1, float(P.Peakdecay.eval())))

    # ---- 4. Commercial Sandbox (before mood: arc mood follows the phase) ----
    gain, unify = arc_state(comp, T)
    ph = S['arc_phase']

    # ---- 4b. match clock + automatic breaks ----
    # The match clock runs during LIVE and pauses for the break. With Auto Breaks on, the show runs itself:
    #   match (First Break After s) > commercial break > rest of the match (Rest Of Match s) > new match ...
    if S['match_t'] is None:
        S['match_t'] = float(P.Matchstart.eval())
        S['live_since'] = T
    if ph in ('live', 'off') and S['prev_ph'] not in ('live', 'off'):
        S['live_since'] = T                          # the break just ended: the rest of the match starts now
    S['prev_ph'] = ph
    fin_now = bool(P.Finale.eval())
    if ph in ('live', 'off') and not fin_now:
        S['match_t'] += dt
    if ph in ('live', 'off'):
        S['ph_len'], S['ph_rem'] = 0.0, 0.0
        if bool(P.Autobreak.eval()) and ph == 'live' and not fin_now:
            wait = float(P.Firstbreak.eval()) if S['breaks_done'] == 0 else float(P.Restlen.eval())
            left = wait - (T - S['live_since'])
            S['ph_len'], S['ph_rem'] = wait, max(0.0, left)
            if left <= 0.0:
                if S['breaks_done'] == 0 or not bool(P.Loopmatch.eval()):
                    startbreak()                     # COMMERCIAL IN, on schedule
                else:
                    restartmatch()                   # demo loop: the next match starts from Match Start Time

    # ---- 4c. smooth audio hand-off into the break ----
    # The crowd loop restarts at the commercial-in cue. Fade the speakers out over the last PRE_FADE s of the
    # match (we know when the automatic break comes) and back in over POST_FADE s, instead of a hard cut.
    PRE_FADE, POST_FADE = 0.8, 1.6
    pre = 1.0
    next_is_break = S['breaks_done'] == 0 or not bool(P.Loopmatch.eval())   # (otherwise the match just restarts)
    if ph == 'live' and S['ph_len'] > 0.0 and next_is_break:
        pre = clamp01(S['ph_rem'] / PRE_FADE)
    post = clamp01((T - S['fade_t']) / POST_FADE)
    S['monfade'] = 0.15 + 0.85 * smooth(min(pre, post))      # never fully silent: a dip, not a gap

    # ---- 5. mood: 1 = babyface (bright)  0 = heel (red/glitch) ----
    mode = str(P.Moodmode.eval())
    if mode == 'manual':
        tgt, mtau = float(P.Mood.eval()), 0.3
    elif mode == 'audio':
        bright = high + 0.5 * mid       # cheers/whistles are bright
        heavy = low + 0.5 * mid         # boos are low and dull
        ratio = bright / (bright + heavy + 1e-4)
        tgt, mtau = clamp01(0.5 + (ratio - 0.5) * 3.0), 1.2
    elif mode == 'arc':
        # heel for the first part of the challenge (the boo), babyface from mid-challenge to the return.
        # LIVE and BREAK IN hold the Mood slider value.
        if ph == 'challenge':
            d = timings(comp)
            f = (T - S['arc_t0'] - d['intro_end']) / max(0.01, d['amb_start'] - d['intro_end'])
            tgt = 0.0 if f < 0.45 else 1.0
        elif ph in ('ambient', 'countdown', 'return'):
            tgt = 1.0
        else:
            tgt = float(P.Mood.eval())
        mtau = 0.8
    else:
        per = max(4.0, float(P.Moodperiod.eval()))
        tgt, mtau = (1.0 if (T % per) < per * 0.5 else 0.0), 1.0
    S['mood'] += (tgt - S['mood']) * (1.0 - math.exp(-dt / mtau))

    # ---- 5b. auto-competition: during the challenge and countdown, rotate a boost through the sections ----
    if bool(P.Autocompete.eval()) and ph in ('challenge', 'countdown') and T >= S['next_boost']:
        boost(S['boost_idx'] % 4)
        S['boost_idx'] += 1
        S['next_boost'] = T + AUTO_BOOST_EVERY

    # ---- 5c. rigged winner (for filming): keeps the chosen section boosted through the scoring phases,
    # so every take ends with the same winner colour. No key tapping needed.
    rig = str(P.Rigwinner.eval())
    if rig in ('A', 'B', 'C', 'D') and ph in SCORING:
        ri = 'ABCD'.index(rig)
        S['boost'][ri] = max(S['boost'][ri], 0.5)

    # ---- 6. finale: everything converges to one shared, bright state ----
    fin_on = bool(P.Finale.eval())
    if fin_on and not S['fin_prev']:
        fire()                                         # the finale opens with a shockwave
    S['fin_prev'] = fin_on
    S['fin'] += ((1.0 if fin_on else 0.0) - S['fin']) * (1.0 - math.exp(-dt / 1.5))
    fin = S['fin']
    unify = max(unify, fin)
    gain = lerp(gain, 1.0, fin)
    mood_out = lerp(S['mood'], 1.0, fin)

    # ---- 7. four competing sections ----
    secsrc = str(P.Sectionsource.eval())
    secs = []
    if secsrc == 'files':
        for i, name in enumerate(SEC_OPS):
            x = chop_mean(comp.op(name))
            x = 0.0 if x is None else agc(S['sref'], i, x, dt)
            S['ssm'][i] = attack_release(S['ssm'][i], clamp01(x * sens), dt, 0.04, 0.35)
            secs.append(clamp01(S['ssm'][i] + S['boost'][i]))
    else:
        spread = float(P.Sectionspread.eval())
        for i in range(4):
            d0 = delayed(T - SEC_DELAY[i])
            m = SEC_MIX[i][0] * d0[0] + SEC_MIX[i][1] * d0[1] + SEC_MIX[i][2] * d0[2]
            lead = 0.65 + 0.35 * math.sin(2.0 * math.pi * T / SEC_PERIOD[i] + SEC_PHASE[i])
            wob = 0.5 + 0.5 * math.sin(T * (1.3 + 0.37 * i) + i * 2.1)
            secs.append(clamp01(m * (1.0 - spread + spread * lead) * (0.9 + 0.1 * wob) + S['boost'][i]))
    for i in range(4):
        S['boost'][i] = max(0.0, S['boost'][i] - dt / 3.0)

    # ---- 7b. scores: the crowd's own energy (before any show gain) decides the winner ----
    kl = math.exp(-dt / LIVE_MEMORY)
    for i in range(4):
        S['live_e'][i] = S['live_e'][i] * kl + secs[i] * dt
        if ph in SCORING:
            S['brk_e'][i] += secs[i] * dt
    use = S['brk_e'] if (ph in SCORING or ph == 'return') and sum(S['brk_e']) > 1e-6 else S['live_e']
    tot = sum(use)
    scores = [(u / tot) if tot > 1e-6 else 0.25 for u in use]

    mean = sum(secs) / 4.0
    secs = [clamp01(lerp(v, mean, unify) * gain * master) for v in secs]      # ambient/return/finale: converge

    # ---- 8. outputs ----
    S['phase'] = (S['phase'] + dt * (0.15 + 0.9 * high + 0.3 * lvl) * float(P.Speed.eval()) * S['accel']) % 10000.0
    stage = 6.0 if fin > 0.5 else float(STAGE_IDS.get(ph, 0))
    out = {
        'level': clamp01(lvl * gain * master), 'low': low, 'mid': mid, 'high': high,
        'peak': S['peak'], 'mood': mood_out, 'energy': energy, 'phase': S['phase'], 'arc': gain,
        'secA': secs[0], 'secB': secs[1], 'secC': secs[2], 'secD': secs[3], 'time': T, 'finale': fin, 'stage': stage,
        'remaining': S['remaining'], 'winner': float(S['winner']), 'flood': S['flood'], 'accel': S['accel'],
        'scoreA': scores[0], 'scoreB': scores[1], 'scoreC': scores[2], 'scoreD': scores[3],
        'db': S['db'],
        'matchtime': S['match_t'], 'phrem': S['ph_rem'], 'phlen': S['ph_len'],
        'monfade': S['monfade'],
    }
    S['out'] = out

    vp = value_pars(comp)
    if vp is not None:
        for p, name in zip(vp, CHANNELS):
            if p is not None:
                p.val = float(out[name])

    # ---- 9. OSC out (throttled) ----
    hz = max(1.0, float(P.Oschz.eval()))
    if bool(P.Oscactive.eval()) and (T - S['last_send']) >= 0.9 / hz:
        S['last_send'] = T
        targets = [comp.op('oscout')]
        if bool(P.Oscmirror.eval()):
            targets.append(comp.op('oscout_mir'))
        for o in targets:
            if o is None:
                continue
            for key, addr in OSC_MAP.items():
                o.sendOSC(addr, [float(out[key])])

    # ---- 10. status text (4 Hz) ----
    if T - S['last_status'] >= 0.25:
        S['last_status'] = T
        st = comp.op('status')
        if st is not None:
            rem = int(math.ceil(S['remaining']))
            st.text = (
                'source   : %s   (%s)\n'
                'level    : %.2f   low %.2f  mid %.2f  high %.2f   loudness %.1f dBFS\n'
                'energy   : %.2f   baseline %.2f   (peak fires at %.2f)\n'
                'peak     : %.2f   mood %.2f\n'
                'sandbox  : %-9s  T-%d:%02d   phase left %4.1f s   match %d:%02d   gain %.2f   flood %.2f   finale %.2f\n'
                'scores   : A %2d%%  B %2d%%  C %2d%%  D %2d%%   winner %s\n'
                'sections : [%s]  A %.2f  B %.2f  C %.2f  D %.2f\n'
                'osc      : %s -> %s:%s'
            ) % (src, S['info'], out['level'], low, mid, high, S['db'], energy, S['baseline'], thr,
                 out['peak'], out['mood'], STAGE_NAMES[int(stage)], rem // 60, rem % 60,
                 S['ph_rem'], int(S['match_t']) // 60, int(S['match_t']) % 60,
                 gain, S['flood'], fin,
                 round(scores[0] * 100), round(scores[1] * 100), round(scores[2] * 100), round(scores[3] * 100),
                 'ABCD'[S['winner']] if S['winner'] >= 0 else '-',
                 secsrc, secs[0], secs[1], secs[2], secs[3],
                 'ON' if bool(P.Oscactive.eval()) else 'off', P.Oscaddress.eval(), P.Oscport.eval())


def onStart():
    reset()
    return


def onCreate():
    reset()
    return


def onFrameEnd(frame):
    try:
        step()
    except Exception as e:
        t = time.perf_counter()
        if t - S.get('last_err', -1.0) > 2.0:
            S['last_err'] = t
            print('[AMPLIFY engine] ' + repr(e))
    return
'''

PAREXEC_SRC = r'''
def onPulse(par):
    eng = op('__COMP_PATH__/engine').module
    n = par.name
    if n == 'Firewave':
        eng.fire()
    elif n == 'Startbreak':
        eng.startbreak()
    elif n == 'Tocountdown':
        eng.tocountdown()
    elif n == 'Restartmatch':
        eng.restartmatch()
    elif n == 'Endbreak':
        eng.endbreak()
    elif n == 'Demotiming':
        eng.demotiming()
    elif n == 'Slidetiming':
        eng.slidetiming()
    elif n.startswith('Boost'):
        eng.boost('abcd'.index(n[-1].lower()))
    return
'''

KEYS_SRC = r'''
# Keyboard shortcuts (TouchDesigner window must have focus)
#   SPACE fire shockwave   B start break (commercial in)   C jump to countdown   X end break (override)
#   R restart the match (clock back to Match Start Time, auto schedule starts over)
#   F toggle finale        (section boosts: Sections page buttons, or Rig Winner for filming)
#   Unity uses different keys (1-5, Q, J, K, O, P, L), so a key pressed in the wrong window does nothing.
#   H heel (mood 0)        G babyface (mood 1)                 M back to mood-from-audio
#   N mood follows the break arc (Start Break also sets this)
#   T toggle file / live mic (speakers muted while mic is live)
def onKey(dat, key, character, *args, **kwargs):
    state = kwargs.get('state', args[9] if len(args) > 9 else True)
    if not state:
        return
    comp = op('__COMP_PATH__')
    eng = comp.op('engine').module
    k = str(key).lower()
    if k in ('space', ' '):
        eng.fire()
    elif k == 'b':
        eng.startbreak()
    elif k == 'c':
        eng.tocountdown()
    elif k == 'r':
        eng.restartmatch()
    elif k == 'x':
        eng.endbreak()
    elif k == 'f':
        comp.par.Finale = not bool(comp.par.Finale.eval())
    elif k == 'h':
        comp.par.Moodmode = 'manual'
        comp.par.Mood = 0.0
    elif k == 'g':
        comp.par.Moodmode = 'manual'
        comp.par.Mood = 1.0
    elif k == 'm':
        comp.par.Moodmode = 'audio'
    elif k == 'n':
        comp.par.Moodmode = 'arc'
    elif k == 't':
        mic = str(comp.par.Source.eval()) != 'mic'
        comp.par.Source = 'mic' if mic else 'file'
        comp.par.Monitor = not mic      # mute speakers while the mic is live, or it feeds back
    return
'''

README_SRC = r'''AMPLIFY - quick start
=====================
1. Press play on the timeline (engine runs on every frame). Save the .toe.
2. Parameters live on the amplify COMP (Amplify / Events / Break / Sections / OSC pages).
3. Audio Source: Synthetic works with no audio. For a recording, set 'Crowd File' and Source = File.
4. Watch the 'status' DAT while tuning Sensitivity, Energy Gain and Peak Threshold.
5. Unity: press Play. Inspector shows receivingOsc = true when this network is sending.
6. The arena idles in LIVE (match mode, subdued). Pulse 'Start Break' (or press B) = COMMERCIAL IN:
     BREAK IN  > CHALLENGE (sections compete) > AMBIENT (reset) > COUNTDOWN (T-0:20, 3-2-1 waves)
     > RETURN (winning section's colour floods, then fades back to LIVE)
   Break page: 'Demo Timing (1:30)' or 'Slide Timing (3:00)'. C = jump to countdown, X = end break now.
   AUTO BREAKS (on by default) run the show by themselves:
     match from 5:00 for 15 s > commercial break > 45 s rest of the match > new match from 5:00 > ...
   (First Break After / Rest Of Match / Match Start Time / Restart Match After Rest). R = restart the match.
   Toggle 'Finale' (or press F) for the main-event closing state.
7. Section competition: 'Auto Compete in Break' rotates a boost through A..D. For filming, set
   Sections page > 'Rig Winner' to a section and it wins every break. 'Boost A..D' buttons give a
   one-off boost. Real per-section audio: Section Source = Files.
8. Debug: enable 'Mirror OSC to Port+1' and run  python osc_monitor.py  (listens on 7001).
Keys: SPACE wave  B break  C countdown  X end break  R restart match  F finale  H heel  G babyface
      M mood-from-audio  N mood-follows-break  T file/mic
Views: out_main / out_ramp / out_ribbon are the finished textures.
'''

GLSL_COMMON = r'''
float hash21(vec2 p){
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}
float vnoise(vec2 p){
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}
float fbm(vec2 p){
    float v = 0.0;
    float a = 0.5;
    for (int i = 0; i < 5; i++){
        v += a * vnoise(p);
        p = p * 2.02 + vec2(17.3, 9.1);
        a *= 0.5;
    }
    return v;
}
vec3 pal3(vec3 a, vec3 b, vec3 c, float t){
    t = clamp(t, 0.0, 1.0);
    return t < 0.5 ? mix(a, b, t * 2.0) : mix(b, c, (t - 0.5) * 2.0);
}
// section tints A..D, same as Unity (ArenaVisualDriver zones / AmplifyShow.Tints)
vec3 secTint(float i){
    if (i < 0.5) return vec3(1.0, 0.3, 0.3);
    if (i < 1.5) return vec3(0.3, 0.5, 1.0);
    if (i < 2.5) return vec3(0.3, 1.0, 0.5);
    return vec3(1.0, 0.85, 0.3);
}
// same colours as the Unity driver: babyface = gold/white/blue, heel = red/purple/pink
vec3 palette(float mood, float t){
    vec3 bf = pal3(vec3(1.0, 0.8, 0.25), vec3(1.0), vec3(0.3, 0.6, 1.0), t);
    vec3 hl = pal3(vec3(0.7, 0.0, 0.05), vec3(0.5, 0.1, 0.8), vec3(1.0, 0.2, 0.5), t);
    return mix(hl, bf, mood);
}
'''

GLSL_UNIFORMS = r'''
uniform vec4 uCrowd;   // level, low, mid, high
uniform vec4 uState;   // peak, mood, energy, phase
uniform vec4 uTime;    // time, arc, trails, safe (1 = flicker safe mode)
uniform vec4 uWin;     // winner (-1 none, 0..3), flood 0..1, accel, stage
out vec4 fragColor;
'''

GLSL_MAIN = GLSL_UNIFORMS + GLSL_COMMON + r'''
void main(){
    vec2 res = uTDOutputInfo.res.zw;
    float aspect = res.x / res.y;
    vec2 uv = vUV.st;
    float lvl = uCrowd.x, low = uCrowd.y, mid = uCrowd.z, high = uCrowd.w;
    float peak = uState.x, mood = uState.y, energy = uState.z, ph = uState.w;
    float T = uTime.x, trails = uTime.z;
    float safe = uTime.w;
    float glitch = (1.0 - mood) * (1.0 - 0.5 * safe);

    // heel glitch: row tearing
    float row = floor(uv.y * 48.0);
    float tick = floor(T * mix(14.0, 6.0, safe));
    float rh = hash21(vec2(row, tick));
    float gate = step(0.93 - 0.30 * glitch * (0.3 + lvl), rh) * glitch;
    vec2 guv = uv;
    guv.x += gate * (hash21(vec2(row + 7.0, tick)) - 0.5) * 0.18;

    vec2 c = (guv - 0.5) * vec2(aspect, 1.0);
    float r = length((uv - 0.5) * vec2(aspect, 1.0));
    vec2 p = c * (2.0 + 3.0 * low);                                   // stomps change pattern scale
    vec2 q = vec2(fbm(p + vec2(0.0, ph * 0.6)), fbm(p + vec2(5.2, 1.3) - vec2(ph * 0.4, 0.0)));
    float n = fbm(p + 2.5 * q + vec2(ph * 0.25, 0.0));
    float rings = 0.5 + 0.5 * sin(r * 16.0 - ph * 3.0);
    float stripes = smoothstep(0.7, 1.0, sin(c.x * 26.0 + ph * 2.0)) * mid;   // chants = stripes
    float field = n * 0.85 + 0.30 * rings * low + 0.35 * stripes;
    float lit = smoothstep(0.22, 0.95, field + 0.40 * lvl + 0.25 * energy);
    vec3 base = palette(mood, clamp(field + 0.35 * high, 0.0, 1.0));
    vec3 col = base * lit * (0.25 + 2.4 * lvl);

    // shockwave from the ring: peak envelope runs 1 -> 0, so (1 - peak) is wave progress
    float prog = 1.0 - peak;
    float R = prog * 1.5;
    float w = 0.04 + 0.06 * prog;
    float d = (r - R) / w;
    float ring = exp(-d * d) * peak * peak;
    col += (vec3(0.8) + base) * ring * 2.5;
    col += base * peak * 0.20;

    // heel look: channel swaps + scanline flicker
    col = mix(col, col.gbr, gate * 0.7);
    col *= 1.0 - glitch * 0.18 * step(0.5, fract(uv.y * 160.0 + T * mix(25.0, 8.0, safe)));

    // RETURN: the winning section's colour floods the picture
    if (uWin.x > -0.5) {
        float lum = dot(col, vec3(0.299, 0.587, 0.114));
        col = mix(col, secTint(uWin.x) * (0.6 + 1.6 * lum + 0.5 * lit), uWin.y * 0.85);
    }

    // light trails (feedback loop in input 0)
    vec2 fuv = (uv - 0.5) * 0.996 + 0.5;
    vec3 prev = texture(sTD2DInputs[0], fuv).rgb * trails;
    col = max(col, prev);

    fragColor = TDOutputSwizzle(vec4(col, 1.0));
}
'''

GLSL_RAMP = GLSL_UNIFORMS + GLSL_COMMON + r'''
void main(){
    // portrait texture: v runs along the ramp, u across it
    vec2 uv = vec2(vUV.t, vUV.s);
    float lvl = uCrowd.x, low = uCrowd.y, mid = uCrowd.z, high = uCrowd.w;
    float peak = uState.x, mood = uState.y, energy = uState.z, ph = uState.w;
    float T = uTime.x;
    float safe = uTime.w;
    float glitch = (1.0 - mood) * (1.0 - 0.5 * safe);

    float tick = floor(T * mix(14.0, 6.0, safe));
    float gate = step(0.90 - 0.25 * glitch * (0.3 + lvl), hash21(vec2(floor(uv.x * 30.0), tick))) * glitch;
    float x = uv.x + gate * 0.06;

    float cells = 48.0;
    float chase = smoothstep(0.55, 1.0, 0.5 + 0.5 * sin((x * cells - ph * 4.0) * 1.5707963));
    float rail = (1.0 - smoothstep(0.0, 0.14, min(uv.y, 1.0 - uv.y)));
    float nz = fbm(vec2(x * 12.0 - ph * 0.8, uv.y * 3.0));
    vec3 base = palette(mood, clamp(nz + 0.35 * high, 0.0, 1.0));

    vec3 col = base * (0.25 * nz + chase * (0.35 + 1.7 * lvl) * (0.5 + 0.5 * mid) + rail * (0.5 + lvl) + energy * 0.2 * nz);

    // shockwave travelling along the ramp
    float prog = 1.0 - peak;
    float fx = prog * 1.6 - 0.2;
    float dd = (x - fx) / 0.05;
    float ring = exp(-dd * dd) * peak;
    col += (vec3(0.8) + base) * ring * 2.5;
    col += base * peak * 0.15;

    // RETURN: winner colour runs up the ramp
    if (uWin.x > -0.5) {
        float sweep = step(x, uWin.y * 1.2);
        col = mix(col, secTint(uWin.x) * (0.8 + 1.2 * chase + rail), uWin.y * sweep * 0.9);
    }

    fragColor = TDOutputSwizzle(vec4(col, 1.0));
}
'''

GLSL_RIBBON = r'''
uniform vec4 uCrowd;
uniform vec4 uState;
uniform vec4 uTime;
uniform vec4 uSec;     // section levels A, B, C, D
uniform vec4 uWin;     // winner (-1 none, 0..3), flood 0..1, accel, stage
out vec4 fragColor;
''' + GLSL_COMMON + r'''

void main(){
    // x wraps around the arena (4 quarters = sections A..D), y: bottom to top of the board
    vec2 uv = vUV.st;
    float peak = uState.x, mood = uState.y, ph = uState.w;
    float T = uTime.x;
    float high = uCrowd.w;

    int s = int(min(3.0, floor(uv.x * 4.0)));
    float sl = uSec[s];
    float lx = fract(uv.x * 4.0);

    float colsN = 36.0;
    float cid = floor(lx * colsN);
    float cx = fract(lx * colsN);
    float hn = vnoise(vec2(cid * 0.7 + float(s) * 13.0, ph * 1.5 + float(s)));
    float colH = clamp(sl * (0.55 + 0.9 * hn), 0.0, 1.0);
    float fl = (uWin.x > -0.5) ? uWin.y : 0.0;
    colH = mix(colH, 0.85 + 0.15 * hn, fl);                          // RETURN: every quarter maxes out
    float bar = step(uv.y, colH) * step(0.12, cx) * step(cx, 0.88);

    float mx = max(max(uSec.x, uSec.y), max(uSec.z, uSec.w));
    float isLead = step(mx - 1e-4, sl);

    vec3 tint = mix(palette(mood, clamp(hn + 0.3 * high, 0.0, 1.0)), secTint(float(s)), 0.55);
    if (uWin.x > -0.5) tint = mix(tint, secTint(uWin.x), fl);       // ...in the winner's colour
    vec3 col = tint * bar * (0.6 + 1.8 * sl) + tint * 0.05;

    float divider = (1.0 - smoothstep(0.0, 0.004, min(lx, 1.0 - lx)));
    col += vec3(0.4) * divider;
    col *= 1.0 + isLead * (1.0 - fl) * 0.35 * (0.5 + 0.5 * sin(T * 6.0));   // leading section pulses
    col += tint * pow(peak, 3.0) * 0.4;                              // shockwave flash

    fragColor = TDOutputSwizzle(vec4(col, 1.0));
}
'''


# ---------------------------------------------------------------- build

def build():
    root = op(ROOT_PATH)
    if root is None:
        raise Exception('Root path %s not found' % ROOT_PATH)
    old = root.op(COMP_NAME)
    if old is not None:
        old.destroy()
    comp = root.create(baseCOMP, COMP_NAME)
    comp.nodeX, comp.nodeY = 0, 0

    def mk(optype, name, x, y):
        o = comp.create(optype, name)
        o.nodeX, o.nodeY = x, y
        return o

    # ------------------------------------------------ custom parameters (control panel)
    def pfloat(pg, name, label, default, lo, hi):
        p = pg.appendFloat(name, label=label)[0]
        p.min, p.max, p.normMin, p.normMax = lo, hi, lo, hi
        p.clampMin, p.clampMax = True, True
        p.default = default
        p.val = default
        return p

    def pmenu(pg, name, label, names, labels, default):
        p = pg.appendMenu(name, label=label)[0]
        p.menuNames = names
        p.menuLabels = labels
        p.default = default
        p.val = default
        return p

    def ptoggle(pg, name, label, default):
        p = pg.appendToggle(name, label=label)[0]
        p.default = default
        p.val = default
        return p

    pg = comp.appendCustomPage('Amplify')
    pmenu(pg, 'Source', 'Audio Source', ['file', 'mic', 'synth'],
          ['Crowd File (loop)', 'Live Microphone', 'Synthetic (no audio)'], 'file' if CROWD_FILE else 'synth')
    f = pg.appendFile('Crowdfile', label='Crowd File')[0]
    f.val = CROWD_FILE
    ptoggle(pg, 'Monitor', 'Hear Audio', True)
    pfloat(pg, 'Monitorvol', 'Monitor Volume', 0.8, 0.0, 1.0)
    pfloat(pg, 'Sensitivity', 'Sensitivity', 1.0, 0.1, 3.0)
    pfloat(pg, 'Mastergain', 'Master Gain', 1.0, 0.0, 1.5)      # the quiet match look now comes from LIVE (Break page)
    pfloat(pg, 'Speed', 'Animation Speed', 1.0, 0.0, 4.0)
    pfloat(pg, 'Trails', 'Light Trails', 0.90, 0.0, 0.98)
    ptoggle(pg, 'Safemode', 'Flicker Safe Mode', False)

    pe = comp.appendCustomPage('Events')
    pfloat(pe, 'Energygain', 'Energy Gain', 2.5, 0.5, 8.0)
    pfloat(pe, 'Baselinetau', 'Baseline Time (s)', 8.0, 1.0, 30.0)
    pfloat(pe, 'Peakthreshold', 'Peak Threshold', 0.30, 0.05, 1.0)
    pfloat(pe, 'Peakcooldown', 'Peak Cooldown (s)', 3.0, 0.5, 15.0)
    pfloat(pe, 'Peakdecay', 'Shockwave Length (s)', 1.2, 0.3, 4.0)     # 1.2 s = Unity's shockwave duration
    pe.appendPulse('Firewave', label='Fire Shockwave')
    pmenu(pe, 'Moodmode', 'Mood Mode', ['manual', 'audio', 'cycle', 'arc'],
          ['Manual slider', 'From audio (cheer vs boo)', 'Cycle babyface/heel',
           'Follow break (heel in build, babyface in peak)'], 'manual')
    pfloat(pe, 'Mood', 'Mood (0 heel - 1 babyface)', 1.0, 0.0, 1.0)
    pfloat(pe, 'Moodperiod', 'Cycle Period (s)', 20.0, 4.0, 120.0)

    pb = comp.appendCustomPage('Break')
    ptoggle(pb, 'Arcenable', 'Commercial Sandbox (off = free run)', True)
    pb.appendPulse('Startbreak', label='Start Break (Commercial In)')
    pb.appendPulse('Tocountdown', label='Jump to Countdown')
    pb.appendPulse('Endbreak', label='End Break (override to LIVE)')
    pb.appendPulse('Demotiming', label='Demo Timing (1:30)')
    pb.appendPulse('Slidetiming', label='Slide Timing (3:00)')
    pfloat(pb, 'Breakdur', 'Break Length (s)', 90.0, 30.0, 240.0)
    pfloat(pb, 'Introlen', 'Break In Length (s)', 12.0, 0.0, 90.0)
    pfloat(pb, 'Ambientlen', 'Ambient Length (s)', 10.0, 2.0, 30.0)
    pfloat(pb, 'Countdownlen', 'Countdown Length (s)', 20.0, 5.0, 30.0)
    pfloat(pb, 'Floodlen', 'Winner Flood (s)', 3.0, 0.5, 10.0)
    pfloat(pb, 'Fadelen', 'Fade to Match (s)', 3.0, 0.5, 10.0)
    pfloat(pb, 'Idlegain', 'LIVE Gain (match mode)', 0.35, 0.0, 1.0)
    ptoggle(pb, 'Arcwaves', 'Auto Shockwaves', True)
    ptoggle(pb, 'Autobreak', 'Auto Breaks (runs the show)', True)
    pfloat(pb, 'Firstbreak', 'First Break After (s of match)', 15.0, 3.0, 600.0)
    pfloat(pb, 'Restlen', 'Rest Of Match After Break (s)', 45.0, 3.0, 600.0)
    ptoggle(pb, 'Loopmatch', 'Restart Match After Rest (demo loop)', True)
    pfloat(pb, 'Matchstart', 'Match Start Time (s)', 300.0, 0.0, 3600.0)
    pb.appendPulse('Restartmatch', label='Restart Match')
    ptoggle(pb, 'Arcloop', 'Loop Breaks (manual mode only)', False)
    pfloat(pb, 'Loopgap', 'LIVE Between Loops (s)', 10.0, 0.0, 60.0)
    ptoggle(pb, 'Finale', 'Finale (unify arena)', False)

    ps = comp.appendCustomPage('Sections')
    pmenu(ps, 'Sectionsource', 'Section Source', ['derived', 'files'],
          ['Derived from crowd mix', 'One file per section'], 'files' if all(SECTION_FILES) else 'derived')
    pfloat(ps, 'Sectionspread', 'Competition Spread (derived)', 0.5, 0.0, 1.0)
    ptoggle(ps, 'Autocompete', 'Auto Compete in Break', True)
    pmenu(ps, 'Rigwinner', 'Rig Winner (filming)', ['none', 'A', 'B', 'C', 'D'], ['None (fair)', 'Section A', 'Section B', 'Section C', 'Section D'], 'none')
    for i, L in enumerate('abcd'):
        fp = ps.appendFile('Secfile' + L, label='Section %s File' % L.upper())[0]
        fp.val = SECTION_FILES[i]
    for L in 'abcd':
        ps.appendPulse('Boost' + L, label='Boost Section ' + L.upper())

    po = comp.appendCustomPage('OSC')
    ptoggle(po, 'Oscactive', 'Send OSC', True)
    a = po.appendStr('Oscaddress', label='Unity Address')[0]
    a.default = OSC_HOST
    a.val = OSC_HOST
    p = po.appendInt('Oscport', label='Unity Port')[0]
    p.default = OSC_PORT
    p.val = OSC_PORT
    pfloat(po, 'Oschz', 'Send Rate (Hz)', 60.0, 5.0, 120.0)
    ptoggle(po, 'Oscmirror', 'Mirror OSC to Port+1', False)

    # ------------------------------------------------ audio sources
    a_file = mk(audiofileinCHOP, 'audio_file', -900, 300)
    setp(a_file, 'file', expr="parent().par.Crowdfile")
    setp(a_file, 'play', 1)
    setmenu(a_file, 'repeat', 'repeat', 'on', 'loop')
    setmenu(a_file, 'playmode', 'sequential')           # loop independently of the timeline

    a_mic = mk(audiodeviceinCHOP, 'audio_mic', -900, 150)
    setp(a_mic, 'active', expr="parent().par.Source == 'mic'")   # only hold the mic when it is used

    a_sel = mk(switchCHOP, 'audio_sel', -700, 225)
    a_file.outputConnectors[0].connect(a_sel)
    a_mic.outputConnectors[0].connect(a_sel)
    if len(a_sel.inputs) < 2:
        warn('audio_sel did not get both inputs - connect audio_file and audio_mic to it manually')
    setp(a_sel, 'index', expr="1 if parent().par.Source == 'mic' else 0")

    a_out = mk(audiodeviceoutCHOP, 'audio_monitor', -500, 450)
    a_sel.outputConnectors[0].connect(a_out)
    # speaker volume x the engine's fade (soft audio hand-off at the commercial-in cue)
    setp(a_out, 'volume', expr="parent().par.Monitorvol * (op('out_vals')['monfade'].eval() if op('out_vals') is not None and op('out_vals')['monfade'] is not None else 1.0)")
    setp(a_out, 'active', expr="parent().par.Monitor")

    # ------------------------------------------------ filter-bank analysis (primary)
    CUTOFF = ['cutoff', 'cutofffreq', 'cutofffrequency', 'freq']

    def mk_filter(name, kind, hz, x, y, src):
        flt = mk(audiofilterCHOP, name, x, y)
        src.outputConnectors[0].connect(flt)
        setmenu(flt, 'filter', kind)
        setmenu(flt, 'units', 'hz', 'freq')
        setp_any(flt, CUTOFF, hz)
        return flt

    def mk_rms(name, x, y, src):
        an = mk(analyzeCHOP, name, x, y)
        src.outputConnectors[0].connect(an)
        setmenu(an, 'function', 'rms')
        return an

    mk_rms('rms_level', -300, 375, a_sel)
    f_low = mk_filter('flt_low', 'low', 200.0, -500, 300, a_sel)
    mk_rms('rms_low', -300, 300, f_low)
    f_mid_hp = mk_filter('flt_mid_hp', 'high', 250.0, -500, 225, a_sel)    # band-pass = high-pass then low-pass
    f_mid = mk_filter('flt_mid', 'low', 2000.0, -400, 225, f_mid_hp)
    mk_rms('rms_mid', -300, 225, f_mid)
    f_high = mk_filter('flt_high', 'high', 2500.0, -500, 150, a_sel)
    mk_rms('rms_high', -300, 150, f_high)

    spec = mk(audiospectrumCHOP, 'spectrum', -300, 50)                    # fallback + visual check
    a_sel.outputConnectors[0].connect(spec)
    setmenu(spec, 'outlength', '1024', '2048')

    # ------------------------------------------------ optional per-section recordings
    for i, L in enumerate('abcd'):
        sf = mk(audiofileinCHOP, 'sec_file_' + L, -900, -100 - 100 * i)
        setp(sf, 'file', expr="parent().par.Secfile%s" % L)
        setp(sf, 'play', expr="parent().par.Sectionsource == 'files'")
        setmenu(sf, 'repeat', 'repeat', 'on', 'loop')
        setmenu(sf, 'playmode', 'sequential')
        mk_rms('sec_rms_' + L, -700, -100 - 100 * i, sf)

    # ------------------------------------------------ values CHOP
    vals = mk(constantCHOP, 'out_vals', 200, 225)
    chans = ['level', 'low', 'mid', 'high', 'peak', 'mood', 'energy', 'phase', 'arc',
             'secA', 'secB', 'secC', 'secD', 'time', 'finale', 'stage',
             'remaining', 'winner', 'flood', 'accel', 'scoreA', 'scoreB', 'scoreC', 'scoreD', 'db',
             'matchtime', 'phrem', 'phlen', 'monfade']
    for (pn, pv), n in zip(const_pars(vals, len(chans)), chans):
        if pn is None or pv is None:
            warn('out_vals: could not find name/value parameters for channel "%s"' % n)
            continue
        pn.val = n
        pv.val = 0.0
    vals.viewer = True

    # ------------------------------------------------ OSC out
    o1 = mk(oscoutDAT, 'oscout', 200, 50)
    setp(o1, 'address', expr="parent().par.Oscaddress")
    setp(o1, 'port', expr="parent().par.Oscport")
    o2 = mk(oscoutDAT, 'oscout_mir', 350, 50)
    setp(o2, 'address', expr="parent().par.Oscaddress")
    setp(o2, 'port', expr="parent().par.Oscport + 1")

    # ------------------------------------------------ engine + callbacks
    eng = mk(executeDAT, 'engine', 0, 225)
    eng.text = ENGINE_SRC.replace('__COMP_PATH__', comp.path)
    setp(eng, 'frameend', 1)
    setp(eng, 'active', 1)

    px = mk(parameterexecuteDAT, 'parexec', 0, 100)
    px.text = PAREXEC_SRC.replace('__COMP_PATH__', comp.path)
    setp(px, 'op', comp.path)
    setp(px, 'pars', '*')
    setp(px, 'custom', 1)
    setp(px, 'builtin', 0)
    setp(px, 'valuechange', 0)
    setp(px, 'onpulse', 1)
    setp(px, 'active', 1)

    kb = mk(keyboardinDAT, 'keys', 0, -25)
    setp(kb, 'active', 1)
    # The Keyboard In DAT keeps a key log as its own text; the script goes into its callbacks DAT.
    cb = comp.op('keys_callbacks')
    if cb is None:
        cb = mk(textDAT, 'keys_callbacks', 0, -150)
    cb.text = KEYS_SRC.replace('__COMP_PATH__', comp.path)
    setp(kb, 'callbacks', cb.path)

    st = mk(textDAT, 'status', 0, 375)
    st.text = 'engine not started yet - press play on the timeline'
    st.viewer = True
    rd = mk(textDAT, 'README', 0, 500)
    rd.text = README_SRC

    # ------------------------------------------------ visuals
    CH = "parent().op('out_vals')['%s']"

    def set_uniform(g, i, name, exprs):
        comps = 'xyzw'
        set_blocks(g, 'vec', i + 1)
        pn = getattr(g.par, 'vec%dname' % i, None)
        style = 'new'
        if pn is None:
            pn = getattr(g.par, 'uniname%d' % i, None)
            style = 'old'
        if pn is None:
            warn('%s: cannot find uniform parameters (vec%dname / uniname%d)' % (g.name, i, i))
            return
        pn.val = name
        for k, e in enumerate(exprs):
            q = getattr(g.par, ('vec%dvalue%s' if style == 'new' else 'value%d%s') % (i, comps[k]), None)
            if q is not None:
                q.expr = e
            else:
                warn('%s: no value parameter for %s.%s' % (g.name, name, comps[k]))

    def make_glsl(name, src, x, y, res, with_sections=False):
        g = mk(glslTOP, name, x, y)
        pxd = comp.op(name + '_pixel')
        if pxd is None:
            pxd = mk(textDAT, name + '_pixel', x, y - 150)
        setp(g, 'pixeldat', pxd.path)
        pxd.text = src
        setmenu(g, 'outputresolution', 'custom')
        setp(g, 'resolutionw', res[0])
        setp(g, 'resolutionh', res[1])
        setmenu(g, 'format', 'rgba16float', '16float', '16')
        set_uniform(g, 0, 'uCrowd', [CH % 'level', CH % 'low', CH % 'mid', CH % 'high'])
        set_uniform(g, 1, 'uState', [CH % 'peak', CH % 'mood', CH % 'energy', CH % 'phase'])
        set_uniform(g, 2, 'uTime', ['absTime.seconds', CH % 'arc', "parent().par.Trails", "1 if parent().par.Safemode else 0"])
        nxt = 3
        if with_sections:
            set_uniform(g, 3, 'uSec', [CH % 'secA', CH % 'secB', CH % 'secC', CH % 'secD'])
            nxt = 4
        set_uniform(g, nxt, 'uWin', [CH % 'winner', CH % 'flood', CH % 'accel', CH % 'stage'])
        return g

    # main light show with feedback trails
    init = mk(constantTOP, 'fb_init', 600, 400)
    setmenu(init, 'outputresolution', 'custom')
    setp(init, 'resolutionw', RES_MAIN[0])
    setp(init, 'resolutionh', RES_MAIN[1])
    setp(init, 'colorr', 0)
    setp(init, 'colorg', 0)
    setp(init, 'colorb', 0)
    fb = mk(feedbackTOP, 'feedback', 800, 400)
    init.outputConnectors[0].connect(fb)
    g_main = make_glsl('glsl_main', GLSL_MAIN, 1000, 400, RES_MAIN)
    g_main.inputConnectors[0].connect(fb)
    out_main = mk(nullTOP, 'out_main', 1250, 400)
    g_main.outputConnectors[0].connect(out_main)
    setp(fb, 'top', out_main.path)
    out_main.viewer = True

    g_ramp = make_glsl('glsl_ramp', GLSL_RAMP, 1000, 100, RES_RAMP)
    out_ramp = mk(nullTOP, 'out_ramp', 1250, 100)
    g_ramp.outputConnectors[0].connect(out_ramp)
    out_ramp.viewer = True

    g_rib = make_glsl('glsl_ribbon', GLSL_RIBBON, 1000, -200, RES_RIBBON, with_sections=True)
    out_rib = mk(nullTOP, 'out_ribbon', 1250, -200)
    g_rib.outputConnectors[0].connect(out_rib)
    out_rib.viewer = True

    if ENABLE_SPOUT:
        for src, nm in ((out_main, 'AMPLIFY_Main'), (out_ramp, 'AMPLIFY_Ramp'), (out_rib, 'AMPLIFY_Ribbon')):
            try:
                sp = mk(syphonspoutoutTOP, 'send_' + src.name, src.nodeX + 250, src.nodeY)
                src.outputConnectors[0].connect(sp)
                setp(sp, 'sendername', nm)
            except Exception as e:
                warn('Syphon/Spout Out not created: %s' % e)

    print('')
    print('[AMPLIFY] Built %s. Press PLAY on the timeline, then save the .toe.' % comp.path)
    if WARN:
        print('[AMPLIFY] %d warning(s) - see lines above. Parameter names vary by TD build; fix those by hand.' % len(WARN))
    else:
        print('[AMPLIFY] No warnings.')
    return comp


build()