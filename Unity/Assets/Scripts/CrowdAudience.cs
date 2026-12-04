
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(ParticleSystem))]
public class CrowdAudience : MonoBehaviour
{
    [Header("Inputs")]
    public CrowdOscReceiver crowd;

    [Header("Seating layout (matches AmplifyBuilder)")]
    public int tiers = 5;
    public float firstRadius = 28f;
    public float tierStep = 3f;
    public float tierHeight = 1.2f;
    public int rowsPerTier = 2;
    public float rowSpacing = 1.2f;
    public float seatSpacing = 0.9f;
    public int seed = 7;

    [Header("Look")]
    [Tooltip("Mesh scale of one person. The capsule mesh is 1 wide x 2 tall, so height = 2 * Y.")]
    public Vector3 personSize = new Vector3(0.5f, 0.45f, 0.5f);
    [Range(0f, 1f)] public float glowFraction = 0.18f;
    public Color[] sectionTints =
    {
        new Color(1f, 0.3f, 0.3f), new Color(0.3f, 0.5f, 1f),
        new Color(0.3f, 1f, 0.5f), new Color(1f, 0.85f, 0.3f)
    };

    [Header("Motion")]
    public float bobSpeed = 6f;
    public float baseBob = 0.04f;
    public float levelBob = 0.45f;
    public float peakBob = 0.5f;
    public float lowBob = 0.3f;      // /crowd/low (stomps) adds to the hop height
    public float smoothingTime = 0.15f;

    ParticleSystem ps;
    ParticleSystem.Particle[] parts;
    Vector3[] basePos;
    float[] phase, speed;
    byte[] sector;
    bool[] glow;
    Color[] baseCol;
    int total;

    readonly float[] secLevel = new float[4];
    readonly string[] secAddr =
        { "/sectionA/level", "/sectionB/level", "/sectionC/level", "/sectionD/level" };

    void Start()
    {
        if (crowd == null) crowd = FindAnyObjectByType<CrowdOscReceiver>();

        ps = GetComponent<ParticleSystem>();
        var rend = GetComponent<ParticleSystemRenderer>();

        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = 1000000f;            // effectively "never die"
        main.startSize3D = true;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        var em = ps.emission; em.enabled = false;   // we place every particle ourselves
        var sh = ps.shape; sh.enabled = false;

        rend.renderMode = ParticleSystemRenderMode.Mesh;
        rend.alignment = ParticleSystemRenderSpace.World;   // keep people upright
        if (rend.mesh == null) rend.mesh = Resources.GetBuiltinResource<Mesh>("Capsule.fbx");

        BuildSeats();

        main.maxParticles = Mathf.Max(1, total);
        ps.Play();
        ps.SetParticles(parts, total);
    }

    void BuildSeats()
    {
        var pos = new List<Vector3>();
        var ph = new List<float>();
        var sp = new List<float>();
        var sc = new List<byte>();
        var gl = new List<bool>();
        var col = new List<Color>();
        var sizes = new List<Vector3>();
        var rng = new System.Random(seed);

        for (int t = 0; t < tiers; t++)
        {
            float r0 = firstRadius + tierStep * t;
            float top = (t + 1) * tierHeight;

            for (int row = 0; row < rowsPerTier; row++)
            {
                float r = r0 + (row - (rowsPerTier - 1) * 0.5f) * rowSpacing;
                int n = Mathf.Max(1, Mathf.FloorToInt(2f * Mathf.PI * r / seatSpacing));
                float stagger = (row % 2) * 0.5f;

                for (int i = 0; i < n; i++)
                {
                    float u = (i + stagger) / n;                 // 0..1 around the bowl
                    float ang = u * 2f * Mathf.PI;
                    var p = new Vector3(Mathf.Sin(ang) * r, top + personSize.y, Mathf.Cos(ang) * r);
                    p.x += ((float)rng.NextDouble() - 0.5f) * 0.15f;
                    p.z += ((float)rng.NextDouble() - 0.5f) * 0.15f;

                    pos.Add(p);
                    ph.Add((float)rng.NextDouble() * Mathf.PI * 2f);
                    sp.Add(0.8f + 0.5f * (float)rng.NextDouble());
                    // same quarter-of-the-circle mapping as the ribbon boards: sections A..D
                    sc.Add((byte)Mathf.Min(3, Mathf.FloorToInt(u * 4f)));
                    gl.Add(rng.NextDouble() < glowFraction);
                    col.Add(Color.HSVToRGB((float)rng.NextDouble(),
                                           0.25f + 0.35f * (float)rng.NextDouble(),
                                           0.12f + 0.18f * (float)rng.NextDouble()));
                    float s = 0.9f + 0.2f * (float)rng.NextDouble();
                    sizes.Add(new Vector3(personSize.x * s, personSize.y * (0.9f + 0.2f * (float)rng.NextDouble()), personSize.z * s));
                }
            }
        }

        total = pos.Count;
        basePos = pos.ToArray(); phase = ph.ToArray(); speed = sp.ToArray();
        sector = sc.ToArray(); glow = gl.ToArray(); baseCol = col.ToArray();

        parts = new ParticleSystem.Particle[total];
        for (int i = 0; i < total; i++)
        {
            parts[i].position = basePos[i];
            parts[i].startColor = (Color32)baseCol[i];
            parts[i].startSize3D = sizes[i];
            parts[i].startLifetime = 1000000f;
            parts[i].remainingLifetime = 1000000f;
        }
    }

    void LateUpdate()
    {
        if (parts == null || total == 0) return;

        float dt = Time.deltaTime;
        float a = 1f - Mathf.Exp(-dt / Mathf.Max(0.0001f, smoothingTime));
        for (int s = 0; s < 4; s++)
        {
            float lv = crowd != null ? crowd.Get(secAddr[s], crowd.level) : 0.3f;
            secLevel[s] = Mathf.Lerp(secLevel[s], lv, a);
        }
        float peak = crowd != null ? crowd.peak : 0f;
        float low = crowd != null ? crowd.low : 0f;
        float t = Time.time;
        int winner = AmplifyShow.Winner(crowd);
        float flood = AmplifyShow.WinnerFlood(crowd, out Color winTint);

        for (int i = 0; i < total; i++)
        {
            int s = sector[i];
            float lvl = secLevel[s];

            float amp = baseBob + levelBob * lvl + peakBob * peak + lowBob * low;
            if (s == winner) amp += flood * 0.5f;                                    // the winners celebrate
            float hop = Mathf.Abs(Mathf.Sin(t * bobSpeed * speed[i] + phase[i]));   // |sin| = repeated hops
            parts[i].position = basePos[i] + new Vector3(0f, hop * amp, 0f);

            if (glow[i])
            {
                float g = Mathf.Clamp01(0.1f + lvl * 1.1f + peak * 0.8f);
                Color tint = sectionTints[Mathf.Min(s, sectionTints.Length - 1)];
                tint = Color.Lerp(tint, winTint, flood);
                parts[i].startColor = (Color32)Color.Lerp(baseCol[i], Color.Lerp(tint, Color.white, 0.2f), Mathf.Max(g, flood));
            }
            else
            {
                float f = s == winner ? flood * 0.6f : 0f;                           // winners light up
                parts[i].startColor = (Color32)Color.Lerp(baseCol[i], winTint * 0.8f, f);
            }
        }

        ps.SetParticles(parts, total);
    }
}