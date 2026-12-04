using UnityEngine;

/// <summary>
/// Placeholder people in the ring that make the Commercial Sandbox read at a glance:
///   LIVE        the two wrestlers circle each other (a match is on); the host is below the ring
///   BREAK IN    the host rises into the ring on a lift; wrestlers walk to neutral corners and wait (dead time)
///   CHALLENGE / COUNTDOWN   the host turns to whichever section is leading; wrestlers watch the crowd
///   RETURN      everyone turns to the winning section, then the host sinks away and the match resumes
/// Simple capsule stand-ins on purpose: the crowd is the subject, not the figures.
/// </summary>
public class RingFigures : MonoBehaviour
{
    public CrowdOscReceiver rx;
    public Transform host;
    public Transform wrestlerA;
    public Transform wrestlerB;

    [Header("Ring")]
    public float canvasHeight = 1.3f;                 // top of the ring canvas (AmplifyBuilder)
    public Vector3 hostSpot = new Vector3(0f, 0f, -0.6f);
    public float hostHiddenDepth = 2.2f;              // how far below the canvas the host waits (inside the platform)
    public Vector3 cornerA = new Vector3(-2.3f, 0f, -2.3f);
    public Vector3 cornerB = new Vector3(2.3f, 0f, 2.3f);
    public float circleRadius = 1.1f;
    public float circleSpeed = 25f;                   // degrees per second while the match is live

    [Header("Motion")]
    public float walkSpeed = 1.6f;                    // m/s
    public float turnTime = 0.35f;
    public float liftTime = 1.6f;

    float circleAngle;
    float hostUp;                                     // 0 hidden .. 1 in the ring

    void Start()
    {
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();
        if (host != null) hostUp = 0f;
    }

    static float SectionYaw(int i) => (i + 0.5f) * 90f;   // matches CrowdAudience / EnergyCamDirector

    int Leader()
    {
        int best = 0;
        float bestV = -1f;
        for (int i = 0; i < 4; i++)
        {
            float v = rx != null ? rx.Get(AmplifyShow.ScoreAddr[i], 0.25f) : 0.25f;
            if (v > bestV) { bestV = v; best = i; }
        }
        return best;
    }

    void Update()
    {
        if (rx == null) return;
        float dt = Time.deltaTime;
        int stage = AmplifyShow.Stage(rx);
        int winner = AmplifyShow.Winner(rx);
        float flood = AmplifyShow.Flood(rx);
        bool matchOn = stage == AmplifyShow.Live || stage == AmplifyShow.Finale || (stage == AmplifyShow.Return && flood < 0.3f);
        bool hostOn = AmplifyShow.InBreak(stage) || (stage == AmplifyShow.Return && flood > 0.3f);

        // ---- host on the lift
        hostUp = Mathf.MoveTowards(hostUp, hostOn ? 1f : 0f, dt / Mathf.Max(0.1f, liftTime));
        if (host != null)
        {
            float k = Mathf.SmoothStep(0f, 1f, hostUp);
            host.localPosition = hostSpot + Vector3.up * (canvasHeight - (1f - k) * hostHiddenDepth);
            if (stage == AmplifyShow.Return && winner >= 0) Turn(host, SectionYaw(winner), dt);
            else if (stage == AmplifyShow.Challenge || stage == AmplifyShow.Countdown) Turn(host, SectionYaw(Leader()), dt);
            else host.localRotation = Quaternion.Euler(0f, host.localEulerAngles.y + 20f * dt, 0f);   // slow sweep across the bowl
        }

        // ---- wrestlers
        if (matchOn)
        {
            circleAngle += circleSpeed * dt;
            float a = circleAngle * Mathf.Deg2Rad;
            Vector3 off = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * circleRadius;
            Walk(wrestlerA, off, -off, dt);
            Walk(wrestlerB, -off, off, dt);
        }
        else
        {
            int look = stage == AmplifyShow.Return && winner >= 0 ? winner : Leader();
            Vector3 toCrowd = Quaternion.Euler(0f, SectionYaw(look), 0f) * Vector3.forward * 30f;
            Walk(wrestlerA, cornerA, toCrowd, dt);
            Walk(wrestlerB, cornerB, toCrowd, dt);
        }
    }

    void Walk(Transform t, Vector3 target, Vector3 lookAt, float dt)
    {
        if (t == null) return;
        Vector3 p = t.localPosition;
        Vector3 goal = new Vector3(target.x, canvasHeight, target.z);
        Vector3 np = Vector3.MoveTowards(p, goal, walkSpeed * dt);
        float bob = (np - p).sqrMagnitude > 1e-8f ? Mathf.Abs(Mathf.Sin(Time.time * 9f)) * 0.04f : 0f;
        t.localPosition = new Vector3(np.x, canvasHeight + bob, np.z);
        Vector3 d = lookAt - new Vector3(np.x, 0f, np.z);
        if (d.sqrMagnitude > 1e-4f) Turn(t, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, dt);
    }

    void Turn(Transform t, float yaw, float dt)
    {
        float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, turnTime));
        float y = Mathf.LerpAngle(t.localEulerAngles.y, yaw, k);
        t.localRotation = Quaternion.Euler(0f, y, 0f);
    }
}
