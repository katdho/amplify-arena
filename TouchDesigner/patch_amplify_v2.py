#!/usr/bin/env python3
"""
patch_amplify_v2.py - upgrades your existing TouchDesigner files without hand-editing.

    python patch_amplify_v2.py amplify_build.py [--noncommercial] [--ramp-portrait]

Writes  amplify_build_v2.py  (and osc_monitor_v2.py if osc_monitor.py sits next to it).
Your originals are not modified. Each edit prints "ok" or "SKIP" (pattern not found / already applied).

What it changes
  1. Adds /crowd/finale, /crowd/arc, /crowd/energy to the OSC output (and to the monitor's EXPECTED list)
  2. ENABLE_SPOUT = True  (Spout Out TOPs: AMPLIFY_Main / AMPLIFY_Ramp / AMPLIFY_Ribbon)
  3. Fixes the reversed smoothstep edges in the ramp and ribbon shaders
  4. Start Break also re-cues the crowd audio loop so boo / chant / cheer land on the right arc phases
  --noncommercial   caps texture resolutions at 1280 px (TouchDesigner free licence)
  --ramp-portrait   renders the ramp texture rotated (portrait) - use it if, in Unity, the ramp chase
                    lights run ACROSS the ramp instead of ALONG it
"""
import pathlib
import re
import sys

flags = {a for a in sys.argv[1:] if a.startswith('--')}
args = [a for a in sys.argv[1:] if not a.startswith('--')]
src = pathlib.Path(args[0] if args else 'amplify_build.py')
if not src.exists():
    sys.exit('cannot find ' + str(src))


def read(p):
    return p.read_text(encoding='utf-8').replace('\r\n', '\n')


def sub(text, old, new, label, count=1):
    n = text.count(old)
    if n != count:
        print('  SKIP  %-34s expected %d match(es), found %d' % (label, count, n))
        return text
    print('  ok    ' + label)
    return text.replace(old, new)


def sub_re(text, pattern, new, label):
    out, n = re.subn(pattern, new, text, count=1, flags=re.M)
    print(('  ok    ' if n else '  SKIP  ') + label)
    return out


# ------------------------------------------------------------------ amplify_build.py
t = read(src)
print('patching ' + src.name)

# 1. extra OSC channels (the channel list exists twice: engine script + out_vals builder)
t = sub(t, "'secA', 'secB', 'secC', 'secD', 'time']", "'secA', 'secB', 'secC', 'secD', 'time', 'finale']",
        'channel lists (+finale)', count=2)
t = sub(t, "'secC': '/sectionC/level', 'secD': '/sectionD/level',",
        "'secC': '/sectionC/level', 'secD': '/sectionD/level',\n"
        "    'finale': '/crowd/finale', 'arc': '/crowd/arc', 'energy': '/crowd/energy',",
        'OSC_MAP (+finale/arc/energy)')
t = sub(t, "'secD': secs[3], 'time': T,", "'secD': secs[3], 'time': T, 'finale': fin,", 'out dict (+finale)')

# 2. Spout
t = sub(t, 'ENABLE_SPOUT = False', 'ENABLE_SPOUT = True', 'ENABLE_SPOUT = True')

# 3. shader edge order
t = sub(t, 'smoothstep(0.14, 0.0, min(uv.y, 1.0 - uv.y))',
        '(1.0 - smoothstep(0.0, 0.14, min(uv.y, 1.0 - uv.y)))', 'ramp rail smoothstep')
t = sub(t, 'smoothstep(0.004, 0.0, min(lx, 1.0 - lx))',
        '(1.0 - smoothstep(0.0, 0.004, min(lx, 1.0 - lx)))', 'ribbon divider smoothstep')

# 4. cue the audio loop when the break starts
t = sub(t, "    S['boost_idx'] = 0\n",
        "    S['boost_idx'] = 0\n"
        "    try:\n"
        "        comp.op('audio_file').par.cuepulse.pulse()   # restart the 75 s crowd loop in sync with the arc\n"
        "    except Exception as e:\n"
        "        print('[AMPLIFY] audio cue skipped: ' + repr(e))\n",
        'Start Break re-cues audio')

# resolutions
portrait = '--ramp-portrait' in flags
if '--noncommercial' in flags:
    main_res, ramp_res, rib_res = (1280, 720), ((160, 1280) if portrait else (1280, 160)), (1280, 64)
else:
    main_res, ramp_res, rib_res = (1920, 1080), ((256, 2048) if portrait else (2048, 256)), (4096, 128)
if '--noncommercial' in flags or portrait:
    t = sub_re(t, r'^RES_MAIN\s*=.*$', 'RES_MAIN     = %r' % (main_res,), 'RES_MAIN')
    t = sub_re(t, r'^RES_RAMP\s*=.*$', 'RES_RAMP     = %r' % (ramp_res,), 'RES_RAMP')
    t = sub_re(t, r'^RES_RIBBON\s*=.*$', 'RES_RIBBON   = %r' % (rib_res,), 'RES_RIBBON')
if portrait:
    t = sub(t, "// x: 0 = ring end of the ramp, 1 = stage end.   y: across the ramp\n    vec2 uv = vUV.st;",
            "// portrait texture: v runs along the ramp, u across it\n    vec2 uv = vec2(vUV.t, vUV.s);",
            'ramp shader: swap u/v')

dst = src.with_name(src.stem + '_v2.py')
dst.write_text(t, encoding='utf-8')
print('wrote ' + dst.name)

# ------------------------------------------------------------------ osc_monitor.py (optional)
mon = src.with_name('osc_monitor.py')
if mon.exists():
    print('patching osc_monitor.py')
    m = read(mon)
    m = sub(m, "'/sectionD/level']", "'/sectionD/level',\n            '/crowd/finale', '/crowd/arc', '/crowd/energy']",
            'monitor EXPECTED (+3 addresses)')
    out = mon.with_name('osc_monitor_v2.py')
    out.write_text(m, encoding='utf-8')
    print('wrote ' + out.name)

print('\nNext: paste the *_v2.py build script into a Text DAT in TouchDesigner, run it, press play, save the .toe.')
