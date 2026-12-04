// Slowly circles a target while looking at it. Used for the "Arena Overview Cam" (bird's-eye view of the
// whole bowl, shown on the centre panel of every jumbotron face).
// SetCloseUp(true) eases the orbit down to a closer ring-level circle; AmplifyCameraRig uses it when it
// zooms into the centre screen.

using UnityEngine;

public class OrbitCamera : MonoBehaviour
{
    public Transform target;
    public float radius = 14f;
    public float height = 5.5f;
    public float lookHeight = 1.8f;
    public float degreesPerSecond = 8f;
    public float startAngle = 200f;

    [Header("Close-up orbit (zoom into the centre screen)")]
    public float closeRadius = 12f;
    public float closeHeight = 6f;
    public float closeLookHeight = 1.8f;
    public float closeDegreesPerSecond = 12f;
    [Tooltip("Seconds to ease between the normal and the close-up orbit.")]
    public float closeTime = 2f;

    float angle;
    float closeBlend, closeTarget;

    public bool IsCloseUp => closeTarget > 0.5f;

    public void SetCloseUp(bool on) { closeTarget = on ? 1f : 0f; }

    void Start() { angle = startAngle; }

    void LateUpdate()
    {
        if (target == null) return;

        closeBlend = Mathf.MoveTowards(closeBlend, closeTarget, Time.deltaTime / Mathf.Max(0.05f, closeTime));
        float k = Mathf.SmoothStep(0f, 1f, closeBlend);
        float r = Mathf.Lerp(radius, closeRadius, k);
        float h = Mathf.Lerp(height, closeHeight, k);
        float lh = Mathf.Lerp(lookHeight, closeLookHeight, k);

        angle += Mathf.Lerp(degreesPerSecond, closeDegreesPerSecond, k) * Time.deltaTime;
        float a = angle * Mathf.Deg2Rad;
        Vector3 c = target.position;

        transform.position = c + new Vector3(Mathf.Sin(a) * r, h, Mathf.Cos(a) * r);
        transform.LookAt(c + Vector3.up * lh);
    }
}
