using UnityEngine;

/// <summary>
/// The ring's own light: the overhead "Ring Spot" plus the ring LEDs (apron strips Apron_*, skirt LEDs Skirt_*).
/// Brightness follows crowd energy AND the Commercial Sandbox phase; it pulses on a beat whose depth and
/// speed rise with the crowd, and hits hardest at peaks:
///
///   LIVE        dim, slow breathing in the mood colour (heel red / babyface gold)
///   BREAK IN    lifts, gentle pulse
///   CHALLENGE   brighter; pulse speeds up with crowd energy, colour of the LEADING section
///   AMBIENT     drops right down, slow cool breathing (the visual reset)
///   COUNTDOWN   locked to the clock: one hit per second, two per second in the last 5 s, brightening to T-0
///   RETURN      full brightness in the WINNER's colour, slow victory pulse
///   FINALE      bright gold breathing
///   Crowd peak  (/crowd/peak, i.e. every shockwave): the beat restarts on the hit and runs fast while it decays
///
/// THRESHOLD: the ring only pulses once the crowd's energy (surge above its own baseline, or a peak)
/// reaches Pulse Threshold. Below it the ring sits at steady, dim lighting: no pulse, mood colour.
/// The gate has hysteresis + a minimum hold so it does not flicker on and off. The winner flood (RETURN)
/// and the FINALE always light the ring.
///
/// Pulse rate is capped at 3 per second (photosensitivity guidance). Needs no wiring: it finds the light and
/// renderers by name. Runs after ArenaVisualDriver, so it owns the ring LEDs' emission;
/// AmplifyOscExtras leaves the Ring Spot alone when this component is in the scene.
/// </summary>
[DefaultExecutionOrder(900)]
public class RingPulse : MonoBehaviour
{
    [Header("Inputs (empty = found automatically)")]
    public CrowdOscReceiver rx;
    public ArenaVisualDriver driver;
    public Light ringSpot;
    public Renderer[] ringLeds;

    [Header("Finding by name")]
    public string ringSpotName = "Ring Spot";
    public string[] ledPrefixes = { "Apron_", "Skirt_" };

    [Header("Threshold")]
    [Tooltip("Crowd energy (0..1, /crowd/energy or /crowd/peak) needed before the ring starts pulsing.")]
    [Range(0f, 1f)] public float pulseThreshold = 0.25f;
    [Tooltip("Pulsing stops again when energy falls below threshold x this.")]
    [Range(0.1f, 1f)] public float releaseRatio = 0.6f;
    [Tooltip("Once pulsing starts it keeps going at least this long, seconds.")]
    public float minHold = 1.5f;
    [Tooltip("Seconds to fade between dim-steady and pulsing.")]
    public float gateFade = 0.3f;
    [Tooltip("Steady brightness below the threshold.")]
    [Range(0f, 1f)] public float dimBrightness = 0.18f;
    [Tooltip("Read-only: is the ring pulsing right now?")]
    public bool pulsing;

    [Header("Output")]
    [Tooltip("Spot intensity at full drive, as a multiple of the light's intensity at Start.")]
    public float spotGain = 1.6f;
    [Tooltip("LED emission at full drive.")]
    public float ledGlow = 4.5f;
    [Tooltip("Spot cone widens by this fraction on each hit.")]
    public float coneKick = 0.18f;

    [Header("Feel")]
    [Tooltip("Max hits per second (keep at or under 3 for photosensitive viewers).")]
    public float maxRate = 3f;
    [Tooltip("0..1, how much darker the gap between hits is at full depth.")]
    public float troughDepth = 0.75f;
    public float attack = 0.05f;
    public float release = 0.45f;
    [Tooltip("Seconds to blend colours between phases.")]
    public float colourTime = 0.35f;
    [Tooltip("Softer, slower pulsing for flicker-sensitive audiences.")]
    public bool safeMode = false;

    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

    float spotBase = 8f, angleBase = 45f;
    float drive, beat;              // smoothed brightness, beat phase accumulator
    float lastPeak;
    float gateAmt, gateHeld;
    Color colour = Color.white;
    MaterialPropertyBlock mpb;

    // ------------------------------------------------------------------ phase tables (index = stage id)
    //                                LIVE  BREAKIN CHALL  AMBIENT COUNTD RETURN FINALE
    static readonly float[] Bed   = { 0.22f, 0.45f, 0.70f, 0.28f, 0.65f, 1.00f, 0.90f };
    static readonly float[] Depth = { 0.12f, 0.25f, 0.40f, 0.08f, 0.70f, 0.35f, 0.25f };
    static readonly float[] Rate  = { 0.40f, 0.80f, 1.20f, 0.30f, 1.00f, 1.00f, 0.60f };

    public bool Owns(Light l) => l != null && (l == ringSpot || l.name == ringSpotName);

    void Start()
    {
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();
        if (driver == null) driver = FindAnyObjectByType<ArenaVisualDriver>();
        if (ringSpot == null)
            foreach (var l in FindObjectsByType<Light>())
                if (l.name == ringSpotName) { ringSpot = l; break; }
        if (ringLeds == null || ringLeds.Length == 0)
        {
            var list = new System.Collections.Generic.List<Renderer>();
            foreach (var r in FindObjectsByType<Renderer>())
                foreach (var p in ledPrefixes)
                    if (r.name.StartsWith(p)) { list.Add(r); break; }
            ringLeds = list.ToArray();
        }
        if (ringSpot != null) { spotBase = ringSpot.intensity; angleBase = ringSpot.spotAngle; }
        mpb = new MaterialPropertyBlock();
    }

    void LateUpdate()
    {
        if (rx == null) return;
        float dt = Time.deltaTime;
        int stage = AmplifyShow.Stage(rx);

        float level = Mathf.Clamp01(rx.Get("/crowd/level", 0f));
        float energy = Mathf.Clamp01(rx.Get("/crowd/energy", 0f));
        float peak = Mathf.Clamp01(rx.Get("/crowd/peak", 0f));
        float rem = AmplifyShow.Remaining(rx);
        float flood = AmplifyShow.WinnerFlood(rx, out Color winTint);

        // ---- how bright, how deep, how fast
        float bed = Bed[stage];
        float depth = Depth[stage] + 0.9f * energy + 0.6f * peak;
        float rate = Rate[stage];
        if (stage == AmplifyShow.Challenge) rate += 1.4f * energy;                  // crowd drives the tempo
        if (stage == AmplifyShow.Countdown)
        {
            float cdFrac = Mathf.Clamp01(1f - rem / 20f);
            bed = Mathf.Lerp(0.65f, 1f, cdFrac);                                     // brightens to T-0
            rate = rem <= 5f ? 2f : 1f;                                              // 1 hit/s, 2 hits/s in the last 5 s
        }
        if (peak > 0.25f) rate = Mathf.Max(rate, maxRate * peak);                    // peaks pulse fast while they decay
        if (safeMode) { rate *= 0.5f; depth *= 0.5f; }
        rate = Mathf.Min(rate, maxRate);
        depth = Mathf.Clamp01(depth);

        // ---- threshold gate (hysteresis + minimum hold)
        float signal = Mathf.Max(energy, peak);
        gateHeld += dt;
        if (!pulsing && signal >= pulseThreshold) { pulsing = true; gateHeld = 0f; beat = 0f; }   // first hit lands now
        else if (pulsing && signal < pulseThreshold * releaseRatio && gateHeld >= minHold) pulsing = false;
        gateAmt = Mathf.MoveTowards(gateAmt, pulsing ? 1f : 0f, dt / Mathf.Max(0.01f, gateFade));
        float open = gateAmt;
        if (stage == AmplifyShow.Finale) open = 1f;              // main-event close always lights the ring
        open = Mathf.Max(open, flood);                            // so does the winner flood
        depth *= open;

        // ---- beat: sharp hit, exponential fall. Restarts on every crowd peak; locked to the clock in the countdown.
        if (peak > 0.9f && lastPeak <= 0.9f) beat = 0f;
        lastPeak = peak;
        float k;
        if (stage == AmplifyShow.Countdown && peak < 0.25f)
            k = Mathf.Repeat(-rem * rate, 1f);                                       // hit exactly as each second ticks over
        else
        {
            beat += rate * dt;
            k = Mathf.Repeat(beat, 1f);
        }
        float hit = Mathf.Exp(-k * 5f);                                              // 1 on the beat, falls towards 0

        // ---- overall drive (fast up, slower down)
        float full = bed * (0.55f + 0.45f * level) + 0.45f * energy + 0.6f * peak + 0.5f * flood;
        float target = Mathf.Lerp(dimBrightness, full, open);     // below the threshold: steady and dim
        float tau = target > drive ? attack : release;
        drive += (target - drive) * (1f - Mathf.Exp(-dt / Mathf.Max(0.01f, tau)));
        float pulse = (1f - troughDepth * depth) + troughDepth * depth * 1.6f * hit;
        float outLevel = Mathf.Max(0f, drive * pulse);

        // ---- colour: base mood palette in the troughs, phase colour on the hits
        Color baseCol = MoodColour();
        Color hitCol = PhaseColour(stage, baseCol, winTint, flood);
        hitCol = Color.Lerp(hitCol, Color.white, 0.5f * peak);                       // peaks flash hot
        Color want = Color.Lerp(baseCol, hitCol, Mathf.Clamp01(0.35f + 0.65f * hit) * open);
        colour = Color.Lerp(colour, want, 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, colourTime * (1f - 0.8f * hit))));

        // ---- apply
        if (ringSpot != null)
        {
            ringSpot.intensity = spotBase * spotGain * outLevel;
            ringSpot.color = Color.Lerp(Color.white, colour, 0.6f);
            ringSpot.spotAngle = angleBase * (1f + coneKick * depth * hit);
        }
        Color em = colour * (ledGlow * outLevel);
        foreach (var r in ringLeds)
        {
            if (r == null) continue;
            r.GetPropertyBlock(mpb);
            mpb.SetColor(EmissionId, em);
            r.SetPropertyBlock(mpb);
        }
    }

    Color MoodColour()
    {
        float mood = rx.Get("/crowd/mood", 0.5f);
        float high = Mathf.Clamp01(rx.Get("/crowd/high", 0.5f));
        if (driver != null && driver.heelPalette != null && driver.babyfacePalette != null)
            return Color.Lerp(driver.heelPalette.Evaluate(high), driver.babyfacePalette.Evaluate(high), mood);
        return Color.Lerp(new Color(1f, 0.15f, 0.2f), new Color(1f, 0.85f, 0.45f), mood);
    }

    Color PhaseColour(int stage, Color baseCol, Color winTint, float flood)
    {
        switch (stage)
        {
            case AmplifyShow.BreakIn: return Color.Lerp(baseCol, AmplifyShow.Red, 0.5f);            // the "commercial in" hit
            case AmplifyShow.Challenge:
            case AmplifyShow.Countdown: return Color.Lerp(baseCol, AmplifyShow.Tints[Leader()], 0.7f);
            case AmplifyShow.Ambient: return Color.Lerp(baseCol, new Color(0.3f, 0.5f, 1f), 0.5f);    // cool reset
            case AmplifyShow.Return: return flood > 0f ? winTint : baseCol;
            case AmplifyShow.Finale: return new Color(1f, 0.85f, 0.5f);
            default: return baseCol;
        }
    }

    int Leader()
    {
        int best = 0;
        float bestV = -1f;
        for (int i = 0; i < 4; i++)
        {
            float v = rx.Get(AmplifyShow.ScoreAddr[i], rx.Get(AmplifyShow.LevelAddr[i], 0f));
            if (v > bestV) { bestV = v; best = i; }
        }
        return best;
    }
}
