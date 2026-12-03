using UnityEngine;

/// <summary>
/// Four camera presets for the filming run. Put this on the Main Camera.
///   Z = Wide   X = Front row   C = Upper bowl   V = Broadcast angle   K = auto-cut on / off
/// Moves take moveTime seconds (smooth in and out). Keys are read through AmplifyKeys, so the Game view
/// needs focus. TouchDesigner's own keys (1-4, B, F, ...) only work in its window, so they are not reused.
///
/// Auto-cut: while /crowd/stage is BUILD (2) or PEAK (3) it steps to the next preset every cutEvery seconds.
/// When the FINALE (5) starts it returns to Wide. Pressing a preset key by hand restarts the cut timer.
/// The Arena Energy Cam (jumbotron feed) orbits on its own and is not touched.
/// </summary>
public class AmplifyCameraRig : MonoBehaviour
{
    [System.Serializable]
    public class Preset
    {
        public string name;
        public char key;
        public Vector3 position;
        public Vector3 lookAt;
    }

    [Header("Inputs (empty = found automatically)")]
    public CrowdOscReceiver rx;

    [Header("Presets (tune in the Scene view, then copy values back)")]
    public Preset[] presets =
    {
        new Preset { name = "Wide",      key = 'Z', position = new Vector3(0f, 14f, -24f), lookAt = new Vector3(0f, 2f, 8f) },
        new Preset { name = "Front row", key = 'X', position = new Vector3(-4f, 3f, -27f), lookAt = new Vector3(0f, 2.5f, 0f) },
        new Preset { name = "Upper bowl",key = 'C', position = new Vector3(0f, 8f, -40f),  lookAt = new Vector3(0f, 3f, 5f) },
        new Preset { name = "Broadcast", key = 'V', position = new Vector3(22f, 6f, -12f), lookAt = new Vector3(0f, 2f, 4f) },
    };

    [Header("Motion")]
    public float moveTime = 1.5f;
    public bool snapToFirstOnStart = true;

    [Header("Auto-cut")]
    public bool autoCut = true;
    public char autoCutKey = 'K';
    public float cutEvery = 11f;

    int current;
    Vector3 fromPos, toPos;
    Quaternion fromRot, toRot;
    float moveT = 1f;
    float cutTimer;
    int lastStage = -1;

    void Start()
    {
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();
        if (presets == null || presets.Length == 0) { enabled = false; return; }
        if (snapToFirstOnStart)
        {
            transform.position = presets[0].position;
            transform.rotation = LookRot(presets[0]);
        }
        current = 0;
        toPos = transform.position;
        toRot = transform.rotation;
    }

    void Update()
    {
        // manual presets
        for (int i = 0; i < presets.Length; i++)
        {
            if (AmplifyKeys.Down(presets[i].key))
            {
                GoTo(i);
                cutTimer = 0f;
            }
        }
        if (AmplifyKeys.Down(autoCutKey)) autoCut = !autoCut;

        // auto-cut follows the break stage
        int stage = rx != null ? Mathf.RoundToInt(rx.Get("/crowd/stage", 0f)) : 0;
        if (stage != lastStage)
        {
            if (stage == 5 && autoCut) GoTo(0);          // finale opens on the wide shot
            cutTimer = 0f;
            lastStage = stage;
        }
        if (autoCut && (stage == 2 || stage == 3))
        {
            cutTimer += Time.deltaTime;
            if (cutTimer >= cutEvery)
            {
                cutTimer = 0f;
                GoTo((current + 1) % presets.Length);
            }
        }

        // smooth move
        if (moveT < 1f)
        {
            moveT = Mathf.Min(1f, moveT + Time.deltaTime / Mathf.Max(0.05f, moveTime));
            float k = Mathf.SmoothStep(0f, 1f, moveT);
            transform.position = Vector3.Lerp(fromPos, toPos, k);
            transform.rotation = Quaternion.Slerp(fromRot, toRot, k);
        }
    }

    public void GoTo(int index)
    {
        if (index < 0 || index >= presets.Length) return;
        current = index;
        fromPos = transform.position;
        fromRot = transform.rotation;
        toPos = presets[index].position;
        toRot = LookRot(presets[index]);
        moveT = 0f;
    }

    static Quaternion LookRot(Preset p)
    {
        Vector3 d = p.lookAt - p.position;
        return d.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(d, Vector3.up) : Quaternion.identity;
    }
}
