#!/usr/bin/env python3
"""
patch_unity_v2.py - two small edits to YOUR existing Unity scripts (written against the project you uploaded).

    python patch_unity_v2.py path/to/Unity/Assets/Scripts

Creates a .bak copy of each file, then:
  CrowdAudience.cs     stomps (/crowd/low) now make the crowd hop higher            (new field: lowBob)
  ArenaVisualDriver.cs the shockwave fades as sqrt(1-t) instead of (1-t)^2, so it still has ~35% strength
                       when it reaches the ribbons (it was 1.3%)
Line endings (CRLF) are preserved. Each edit prints ok / SKIP; running it twice is harmless.
"""
import pathlib
import shutil
import sys

folder = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else '.')


def patch(name, edits):
    p = folder / name
    if not p.exists():
        print('  SKIP  %s not found' % name)
        return
    raw = p.read_bytes().decode('utf-8')
    crlf = '\r\n' in raw
    t = raw.replace('\r\n', '\n')
    changed = False
    for label, old, new in edits:
        if new in t:
            print('  skip  %s (already applied)' % label)
        elif t.count(old) == 1:
            t = t.replace(old, new)
            changed = True
            print('  ok    ' + label)
        else:
            print('  SKIP  %s: expected 1 match, found %d' % (label, t.count(old)))
    if changed:
        shutil.copyfile(p, str(p) + '.bak')
        p.write_bytes((t.replace('\n', '\r\n') if crlf else t).encode('utf-8'))


print('CrowdAudience.cs')
patch('CrowdAudience.cs', [
    ('lowBob field',
     '    public float peakBob = 0.5f;\n',
     '    public float peakBob = 0.5f;\n    public float lowBob = 0.3f;      // /crowd/low (stomps) adds to the hop height\n'),
    ('amplitude uses low',
     'float amp = baseBob + levelBob * lvl + peakBob * peak;',
     'float amp = baseBob + levelBob * lvl + peakBob * peak + lowBob * low;'),
    ('read low once per frame',
     '        float peak = crowd != null ? crowd.peak : 0f;\n',
     '        float peak = crowd != null ? crowd.peak : 0f;\n        float low = crowd != null ? crowd.low : 0f;\n'),
])

print('ArenaVisualDriver.cs')
patch('ArenaVisualDriver.cs', [
    ('gentler wave fade',
     '        float fade = (1f - waveT);\n        return Mathf.Exp(-0.5f * x * x) * fade * fade;',
     '        float fade = Mathf.Sqrt(1f - waveT);          // was (1-t)^2: only 1.3% left at the ribbons\n        return Mathf.Exp(-0.5f * x * x) * fade;'),
])
