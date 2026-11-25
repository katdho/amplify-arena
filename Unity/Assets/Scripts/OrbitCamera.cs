
// Slowly circles a target while looking at it. Used for the "Arena Energy Cam" whose
// picture is shown on the jumbotron.

using UnityEngine;

public class OrbitCamera : MonoBehaviour
{
    public Transform target;
    public float radius = 14f;
    public float height = 5.5f;
    public float lookHeight = 1.8f;
    public float degreesPerSecond = 8f;
    public float startAngle = 200f;

    float angle;

    void Start() { angle = startAngle; }

    void LateUpdate()
    {
        if (target == null) return;

        angle += degreesPerSecond * Time.deltaTime;
        float r = angle * Mathf.Deg2Rad;
        Vector3 c = target.position;

        transform.position = c + new Vector3(Mathf.Sin(r) * radius, height, Mathf.Cos(r) * radius);
        transform.LookAt(c + Vector3.up * lookHeight);
    }
}