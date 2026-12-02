using System;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Shows the TouchDesigner textures (received through Spout/Syphon into RenderTextures)
/// on the arena surfaces.
///
/// - Runs in LateUpdate with a high execution order, so its MaterialPropertyBlock lands AFTER
///   ArenaVisualDriver's. You do not need to remove anything from the driver's lists.
/// - When a stream is not live (TD closed, no receiver frame yet) the group is skipped and the
///   Unity-generated look from ArenaVisualDriver shows through again. That is your fallback.
/// - Works with any plugin that can write into a RenderTexture. KlakSpout's SpoutReceiver is
///   detected automatically via its "receivedTexture" member; for anything else tick "forceOn".
/// </summary>
[DefaultExecutionOrder(1000)]
public class AmplifyTextureBinder : MonoBehaviour
{
    [Serializable]
    public class Group
    {
        public string label = "Group";
        public RenderTexture texture;
        [Tooltip("Optional: the SpoutReceiver (or similar) feeding 'texture'. Used to detect a live stream.")]
        public Behaviour receiver;
        [Tooltip("Treat the stream as live even if the receiver cannot be queried.")]
        public bool forceOn;
        public Renderer[] renderers = new Renderer[0];
        [Tooltip("Ribbon mode: each renderer shows 1/N of the texture, ordered by angle around the arena (0 deg = +Z, towards +X).")]
        public bool sliceAroundArena;
        public bool flipU;
        public bool flipV;
        [Range(0f, 4f)] public float gain = 1.4f;

        [NonSerialized] public Vector4[] st;
        [NonSerialized] public PropertyInfo recvProp;
        [NonSerialized] public FieldInfo recvField;
    }

    public Group[] groups = new Group[0];
    public Vector3 arenaCenter = Vector3.zero;

    static readonly int EmissionMap = Shader.PropertyToID("_EmissionMap");
    static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");

    MaterialPropertyBlock mpb;
    bool[] wasLive;

    void OnEnable() { Rebuild(); }

    [ContextMenu("Rebuild UV slices")]
    public void Rebuild()
    {
        foreach (var g in groups)
        {
            if (g == null) continue;
            BuildST(g, arenaCenter);
            if (g.receiver != null)
            {
                var t = g.receiver.GetType();
                g.recvProp = t.GetProperty("receivedTexture");
                g.recvField = g.recvProp == null ? t.GetField("receivedTexture") : null;
            }
        }
    }

    static void BuildST(Group g, Vector3 center)
    {
        int n = g.renderers != null ? g.renderers.Length : 0;
        g.st = new Vector4[n];
        float sv = g.flipV ? -1f : 1f, ov = g.flipV ? 1f : 0f;

        if (!g.sliceAroundArena)
        {
            var whole = new Vector4(g.flipU ? -1f : 1f, sv, g.flipU ? 1f : 0f, ov);
            for (int i = 0; i < n; i++) g.st[i] = whole;
            return;
        }
        // rank renderers by angle so slice k always lands on the k-th segment around the ring
        // (works regardless of hierarchy order)
        var keys = new float[n];
        var idx = new int[n];
        int valid = 0;
        for (int i = 0; i < n; i++)
        {
            idx[i] = i;
            var r = g.renderers[i];
            if (r == null) { keys[i] = float.MaxValue; continue; }
            valid++;
            Vector3 d = r.bounds.center - center;
            float a = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            keys[i] = a < 0f ? a + 360f : a;
        }
        Array.Sort(keys, idx);
        float w = valid > 0 ? 1f / valid : 1f;
        for (int k = 0; k < valid; k++)
        {
            float u0 = k * w;
            g.st[idx[k]] = g.flipU ? new Vector4(-w, sv, u0 + w, ov) : new Vector4(w, sv, u0, ov);
        }
    }

    bool IsLive(Group g)
    {
        if (g == null || g.texture == null || g.renderers == null || g.renderers.Length == 0) return false;
        if (g.forceOn) return true;
        if (g.receiver == null) return false;
        object v = g.recvProp != null ? g.recvProp.GetValue(g.receiver)
                 : g.recvField != null ? g.recvField.GetValue(g.receiver) : null;
        var o = v as UnityEngine.Object;
        return o != null;
    }

    void LateUpdate()
    {
        if (mpb == null) mpb = new MaterialPropertyBlock();
        if (wasLive == null || wasLive.Length != groups.Length) wasLive = new bool[groups.Length];
        for (int gi = 0; gi < groups.Length; gi++)
        {
            var g = groups[gi];
            bool live = IsLive(g);
            if (!live)
            {
                // ArenaVisualDriver re-reads each renderer's block before writing, so our texture would
                // linger. Clear the blocks once; the driver then repaints its own emission colour.
                if (wasLive[gi] && g != null && g.renderers != null)
                    foreach (var r in g.renderers) if (r != null) r.SetPropertyBlock(null);
                wasLive[gi] = false;
                continue;
            }
            wasLive[gi] = true;
            if (g.st == null || g.st.Length != g.renderers.Length) BuildST(g, arenaCenter);
            Color emis = Color.white * g.gain;
            for (int i = 0; i < g.renderers.Length; i++)
            {
                var r = g.renderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(mpb);               // keep whatever the driver wrote, then override
                mpb.SetTexture(EmissionMap, g.texture);
                mpb.SetColor(EmissionColor, emis);
                mpb.SetColor(BaseColor, Color.black); // pure emissive screen, no lit base colour
                mpb.SetVector(BaseMapST, g.st[i]);     // URP/Lit uses _BaseMap_ST for the emission map too
                r.SetPropertyBlock(mpb);
            }
        }
    }
}
