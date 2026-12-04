
// Turns crowd values (from CrowdOscReceiver) into emissive colour/brightness on the arena
// surfaces, runs the shockwave, and scores the four competing sections.
// RETURN (Commercial Sandbox): /break/winner + /break/flood pull every surface to the winner's tint.

using UnityEngine;

public class ArenaVisualDriver : MonoBehaviour
{
    [System.Serializable]
    public class Zone
    {
        public string name = "Section";
        public string oscAddress = "/sectionA/level";
        public Color tint = Color.white;
        public Renderer[] renderers;
        [System.NonSerialized] public float smoothed;
        [System.NonSerialized] public float energy;
    }

    [Header("Inputs")]
    public CrowdOscReceiver crowd;

    [Header("Surfaces")]
    [Tooltip("Apron, ramp, stage, entrance screen: driven by the overall crowd.")]
    public Renderer[] surfaces;
    [Tooltip("Ribbon-board quarters: each driven by its own section level (Commercial Sandbox).")]
    public Zone[] zones;

    [Header("Look")]
    public Gradient babyfacePalette;     // gold / white / blue
    public Gradient heelPalette;         // red / purple
    public float maxEmission = 4f;
    public float idleGlow = 0.15f;
    public float peakFlash = 0.6f;
    public float smoothingTime = 0.15f;  // seconds (time constant tau)
    [Range(0f, 1f)] public float tintStrength = 0.25f;
    public float energyMemory = 8f;      // seconds of "memory" for section scores

    [Header("Shockwave")]
    public Transform shockRing;
    public Transform waveOrigin;
    public float maxRadius = 40f;
    public float shockDuration = 1.2f;
    public float waveWidth = 3f;
    public float waveGain = 1.2f;
    [Range(0f, 1f)] public float peakThreshold = 0.8f;

    [Header("Winner flood (RETURN)")]
    [Range(0f, 1f)] public float floodStrength = 0.85f;
    public float floodBoost = 0.5f;          // extra emission (x maxEmission) at full flood

    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
    MaterialPropertyBlock block;
    Renderer ringRenderer;

    float sLevel, sMood = 0.5f, sHigh;
    float lastPeak;
    float waveT = -1f;   // -1 = inactive, otherwise 0..1 progress

    void Awake()
    {
        block = new MaterialPropertyBlock();
        if (shockRing != null) ringRenderer = shockRing.GetComponent<Renderer>();
        if (waveOrigin == null) waveOrigin = transform;
    }

    void Update()
    {
        if (crowd == null) return;
        float dt = Time.deltaTime;

        // Frame-rate-independent smoothing: a = 1 - exp(-dt / tau)
        float a = 1f - Mathf.Exp(-dt / Mathf.Max(0.0001f, smoothingTime));
        sLevel = Mathf.Lerp(sLevel, crowd.level, a);
        sMood = Mathf.Lerp(sMood, crowd.mood, a);
        sHigh = Mathf.Lerp(sHigh, crowd.high, a);

        // Rising-edge detection so a sustained peak fires ONE shockwave
        if (crowd.peak > peakThreshold && lastPeak <= peakThreshold) TriggerShockwave();
        lastPeak = crowd.peak;
        AdvanceWave(dt);

        // Babyface (bright) <-> heel (glitchy/red) palette blend, controlled by mood
        Color baseColor = Color.Lerp(heelPalette.Evaluate(sHigh), babyfacePalette.Evaluate(sHigh), sMood);
        float baseIntensity = idleGlow + (sLevel + crowd.peak * peakFlash) * maxEmission;

        // RETURN: the winning section's colour floods the arena
        float flood = AmplifyShow.WinnerFlood(crowd, out Color winTint);
        baseColor = Color.Lerp(baseColor, winTint, flood * floodStrength);
        baseIntensity += flood * floodBoost * maxEmission;

        if (surfaces != null)
            foreach (var r in surfaces) Apply(r, baseColor, baseIntensity);

        UpdateZones(a, dt, baseColor, flood, winTint);
    }

    void UpdateZones(float a, float dt, Color baseColor, float flood, Color winTint)
    {
        if (zones == null || zones.Length == 0) return;

        // 1) smooth each section and accumulate leaky "energy"
        float total = 0f;
        foreach (var z in zones)
        {
            float lv = crowd.Has(z.oscAddress) ? crowd.Get(z.oscAddress) : crowd.level;
            z.smoothed = Mathf.Lerp(z.smoothed, lv, a);
            z.energy = z.energy * Mathf.Exp(-dt / Mathf.Max(0.01f, energyMemory)) + z.smoothed * dt;
            total += z.energy;
        }

        // 2) share_i = E_i / sum(E); the leader glows a bit brighter
        foreach (var z in zones)
        {
            float share = total > 1e-5f ? z.energy / total : 1f / zones.Length;
            float rel = share * zones.Length;                       // 1.0 = exactly average
            float mul = Mathf.Clamp(0.6f + 0.4f * rel, 0.6f, 1.6f);

            Color c = Color.Lerp(Color.Lerp(baseColor, z.tint, tintStrength), winTint, flood);
            float inten = idleGlow + (z.smoothed + crowd.peak * peakFlash) * maxEmission * Mathf.Lerp(mul, 1.4f, flood)
                        + flood * floodBoost * maxEmission;

            if (z.renderers != null)
                foreach (var r in z.renderers) Apply(r, c, inten);
        }
    }

    // ------------------------------------------------------------ shockwave

    [ContextMenu("Trigger Shockwave")]
    public void TriggerShockwave() { waveT = 0f; }

    void AdvanceWave(float dt)
    {
        if (waveT >= 0f)
        {
            waveT += dt / Mathf.Max(0.05f, shockDuration);
            if (waveT > 1f) waveT = -1f;
        }

        if (shockRing == null) return;
        bool active = waveT >= 0f;
        if (shockRing.gameObject.activeSelf != active) shockRing.gameObject.SetActive(active);
        if (!active) return;

        float R = waveT * maxRadius;
        float fade = (1f - waveT) * (1f - waveT);
        shockRing.localScale = new Vector3(R, 1f, R);
        shockRing.position = new Vector3(waveOrigin.position.x, shockRing.position.y, waveOrigin.position.z);

        if (ringRenderer != null)
        {
            ringRenderer.GetPropertyBlock(block);
            block.SetColor(EmissionId, Color.white * (fade * maxEmission * 1.5f));
            ringRenderer.SetPropertyBlock(block);
        }
    }

    // Gaussian band around the wavefront: exp(-(d-R)^2 / (2 w^2)), faded over time
    float WaveAt(Renderer r)
    {
        if (waveT < 0f) return 0f;
        Vector3 p = r.bounds.center - waveOrigin.position;
        p.y = 0f;
        float d = p.magnitude;
        float R = waveT * maxRadius;
        float x = (d - R) / Mathf.Max(0.01f, waveWidth);
        float fade = Mathf.Sqrt(1f - waveT);          // was (1-t)^2: only 1.3% left at the ribbons
        return Mathf.Exp(-0.5f * x * x) * fade;
    }

    void Apply(Renderer r, Color c, float intensity)
    {
        if (r == null) return;
        float wave = WaveAt(r);
        Color col = Color.Lerp(c, Color.white, wave * 0.6f);
        float inten = intensity + wave * maxEmission * waveGain;

        r.GetPropertyBlock(block);
        block.SetColor(EmissionId, col * inten);
        r.SetPropertyBlock(block);
    }

    // ------------------------------------------------------------ helper used by the builder

    // Flat ring in the XZ plane, outer radius 1 (scale it to grow the wave).
    public static Mesh CreateRingMesh(float innerRadius, float outerRadius, int segments)
    {
        var verts = new Vector3[(segments + 1) * 2];
        var uvs = new Vector2[verts.Length];
        var norms = new Vector3[verts.Length];
        var tris = new int[segments * 6];

        for (int i = 0; i <= segments; i++)
        {
            float ang = (float)i / segments * Mathf.PI * 2f;
            float s = Mathf.Sin(ang), c = Mathf.Cos(ang);
            verts[i * 2] = new Vector3(s * innerRadius, 0f, c * innerRadius);
            verts[i * 2 + 1] = new Vector3(s * outerRadius, 0f, c * outerRadius);
            uvs[i * 2] = new Vector2((float)i / segments, 0f);
            uvs[i * 2 + 1] = new Vector2((float)i / segments, 1f);
            norms[i * 2] = norms[i * 2 + 1] = Vector3.up;
        }

        int t = 0;
        for (int i = 0; i < segments; i++)
        {
            int i0 = i * 2, o0 = i * 2 + 1, i1 = (i + 1) * 2, o1 = (i + 1) * 2 + 1;
            tris[t++] = i0; tris[t++] = o0; tris[t++] = o1;
            tris[t++] = i0; tris[t++] = o1; tris[t++] = i1;
        }

        var m = new Mesh { name = "ShockRing" };
        m.vertices = verts; m.normals = norms; m.uv = uvs; m.triangles = tris;
        m.RecalculateBounds();
        return m;
    }
}