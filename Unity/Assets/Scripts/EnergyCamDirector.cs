using UnityEngine;

/// <summary>
/// Arena Energy Cam: instead of circling the ring, it looks out from the ring at the crowd section that
/// is currently leading (from /sectionX/score), so the right-hand jumbotron panel always shows the people
/// making the noise. During RETURN it holds on the winning section. A slow pan keeps the shot alive.
/// Sections follow CrowdAudience's layout: section i covers 90 degrees centred on (i + 0.5) * 90,
/// measured from +Z towards +X.
/// </summary>
public class EnergyCamDirector : MonoBehaviour
{
    public CrowdOscReceiver rx;

    [Header("Shot")]
    public Vector3 arenaCentre = Vector3.zero;
    public float camRadius = 9f;
    public float camHeight = 3.5f;
    public float lookRadius = 32f;
    public float lookHeight = 4.5f;
    [Tooltip("Pan left/right around the section centre, degrees.")]
    public float panDegrees = 22f;
    public float panSpeed = 0.18f;

    [Header("Cutting")]
    [Tooltip("Minimum seconds on one section before switching to a new leader.")]
    public float holdTime = 4f;
    [Tooltip("Seconds to swing to a new section.")]
    public float moveTime = 1.2f;

    /// <summary>Section currently in shot (0..3).</summary>
    public int CurrentSection { get; private set; }

    float angle, fromAngle, toAngle, moveT = 1f, held;

    void Start()
    {
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();
        var orbit = GetComponent<OrbitCamera>();
        if (orbit != null) orbit.enabled = false;           // this component owns the camera now
        CurrentSection = 0;
        angle = toAngle = SectionAngle(0);
    }

    static float SectionAngle(int i) => (i + 0.5f) * 90f;

    int Leader()
    {
        int w = AmplifyShow.Winner(rx);
        int st = AmplifyShow.Stage(rx);
        if (w >= 0 && st == AmplifyShow.Return) return w;
        int best = CurrentSection;
        float bestV = -1f;
        for (int i = 0; i < 4; i++)
        {
            float v = rx != null ? rx.Get(AmplifyShow.ScoreAddr[i], rx.Get(AmplifyShow.LevelAddr[i], 0f)) : 0f;
            if (v > bestV + 0.01f) { bestV = v; best = i; }
        }
        return best;
    }

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        held += dt;

        int lead = Leader();
        bool force = AmplifyShow.Stage(rx) == AmplifyShow.Return && lead != CurrentSection;
        if (lead != CurrentSection && (held >= holdTime || force))
        {
            CurrentSection = lead;
            fromAngle = angle;
            toAngle = fromAngle + Mathf.DeltaAngle(fromAngle, SectionAngle(lead));
            moveT = 0f;
            held = 0f;
        }
        if (moveT < 1f)
        {
            moveT = Mathf.Min(1f, moveT + dt / Mathf.Max(0.05f, moveTime));
            angle = Mathf.Lerp(fromAngle, toAngle, Mathf.SmoothStep(0f, 1f, moveT));
        }

        float pan = Mathf.Sin(Time.time * panSpeed * 2f * Mathf.PI) * panDegrees;
        float camA = (angle + pan * 0.4f) * Mathf.Deg2Rad;
        float lookA = (angle + pan) * Mathf.Deg2Rad;
        transform.position = arenaCentre + new Vector3(Mathf.Sin(camA) * camRadius, camHeight, Mathf.Cos(camA) * camRadius);
        transform.LookAt(arenaCentre + new Vector3(Mathf.Sin(lookA) * lookRadius, lookHeight, Mathf.Cos(lookA) * lookRadius));
    }
}
