using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Reads the extra OSC channels from TouchDesigner (/crowd/finale, /crowd/arc, /crowd/energy)
/// and uses them, together with level/peak, to drive the things ArenaVisualDriver leaves static:
///   - the 8 fixture spot lights + the overhead ring spot (intensity, colour, cone)
///   - bloom intensity (finale / peak flash)
/// It is additive: it does not touch ArenaVisualDriver, CrowdAudience or CrowdOscReceiver.
/// </summary>
public class AmplifyOscExtras : MonoBehaviour
{
    public CrowdOscReceiver rx;

    [Header("Live values (read-only)")]
    public float arc = 1f;      // /crowd/arc    : break-arc gain, ~0.35 idle -> 1 peak -> 0.55 resolve
    public float energy;        // /crowd/energy : level relative to the crowd's own baseline
    public float finale;        // /crowd/finale : 0..1, unified closing state

    [Header("Lights (empty = all spot lights in the scene)")]
    public Light[] lights;
    public float idle = 0.25f;
    public float levelGain = 0.9f;
    public float peakGain = 0.8f;
    public float finaleBoost = 0.6f;
    public float coneBreath = 0.15f;                       // spot angle widens by this fraction at full energy
    public Color finaleColor = new Color(1f, 0.85f, 0.5f);
    [Tooltip("RETURN: lights turn to the winning section's tint and get this much brighter.")]
    public float floodBoost = 0.8f;

    [Header("Bloom")]
    public bool driveBloom = true;
    public float bloomPeak = 0.6f;
    public float bloomFinale = 1.2f;

    float[] baseIntensity, baseAngle;
    Color[] baseColor;
    Bloom bloom;
    float bloomBase;

    void Start()
    {
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();

        if (lights == null || lights.Length == 0)
        {
            var all = FindObjectsByType<Light>();
            var ring = FindAnyObjectByType<RingPulse>();          // RingPulse owns the Ring Spot
            var list = new System.Collections.Generic.List<Light>();
            foreach (var l in all) if (l.type == LightType.Spot && (ring == null || !ring.Owns(l))) list.Add(l);
            lights = list.ToArray();
        }
        baseIntensity = new float[lights.Length];
        baseAngle = new float[lights.Length];
        baseColor = new Color[lights.Length];
        for (int i = 0; i < lights.Length; i++)
        {
            baseIntensity[i] = lights[i].intensity;
            baseAngle[i] = lights[i].spotAngle;
            baseColor[i] = lights[i].color;
        }

        var vol = FindAnyObjectByType<Volume>();
        if (vol != null && vol.profile != null && vol.profile.TryGet(out bloom))
            bloomBase = bloom.intensity.value;
    }

    void Update()
    {
        if (rx == null) return;
        float k = 1f - Mathf.Exp(-Time.deltaTime / 0.08f);
        arc = Mathf.Lerp(arc, rx.Get("/crowd/arc", 1f), k);
        energy = Mathf.Lerp(energy, rx.Get("/crowd/energy", 0f), k);
        finale = Mathf.Lerp(finale, rx.Get("/crowd/finale", 0f), k);

        float level = rx.level, peak = rx.peak;
        float flood = AmplifyShow.WinnerFlood(rx, out Color winTint);
        float drive = (idle + levelGain * level + peakGain * peak) * (0.4f + 0.6f * arc) * (1f + finaleBoost * finale)
                    * (1f + floodBoost * flood);

        for (int i = 0; i < lights.Length; i++)
        {
            var l = lights[i];
            if (l == null) continue;
            l.intensity = baseIntensity[i] * drive;
            l.color = Color.Lerp(Color.Lerp(baseColor[i], finaleColor, finale), winTint, flood);
            l.spotAngle = baseAngle[i] * (1f + coneBreath * energy);
        }

        if (driveBloom && bloom != null)
            bloom.intensity.Override(bloomBase + bloomPeak * peak + bloomFinale * Mathf.Max(finale, flood));
    }
}
