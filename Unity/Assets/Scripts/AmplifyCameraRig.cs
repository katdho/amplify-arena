using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Main Camera director for the demo. Two views of the same show:
///   BROADCAST view  what the at-home audience gets: camera cuts (auto-cut), the HUD overlay
///                   (scoreboard, clock, countdown) and the Arena Energy Cam picture-in-picture.
///   ARENA view      what a fan in a seat gets: one fixed seat, no overlay. Everything they need is
///                   on the centre-hung board (timer / overview / energy meters).
/// Keys (Game view must have focus; read through AmplifyKeys):
///   Q = switch Arena / Broadcast view
///   J = zoom into the centre screen of the board (the overview feed fills the frame and the overview
///       orbit moves in close to the ring). J again pulls back out.
///   Z = Wide   X = Ringside   C = Upper bowl   V = Broadcast angle   N = Board close-up   K = auto-cut on / off
///
/// Auto-cut (broadcast view only): steps to the next preset every cutEvery seconds during CHALLENGE (2)
/// and COUNTDOWN (4). RETURN (5) and FINALE (6) cut to Wide. Pressing a preset key restarts the timer.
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

    public enum View { Broadcast, Arena }

    [Header("Inputs (empty = found automatically)")]
    public CrowdOscReceiver rx;
    public AmplifyHud hud;

    [Header("Presets (tune in the Scene view, then copy values back)")]
    public Preset[] presets = DefaultPresets();

    /// <summary>Shots framed so the centre-hung board is either whole (top not cut off) or fully out of frame.</summary>
    public static Preset[] DefaultPresets() => new[]
    {
        new Preset { name = "Wide",       key = 'Z', position = new Vector3(0f, 11f, -29f),  lookAt = new Vector3(0f, 8.2f, 0f) },
        new Preset { name = "Ringside",   key = 'X', position = new Vector3(-4f, 5f, -14f),  lookAt = new Vector3(0f, 1.2f, 0f) },
        new Preset { name = "Upper bowl", key = 'C', position = new Vector3(0f, 8f, -40f),   lookAt = new Vector3(0f, 3f, 5f) },
        new Preset { name = "Broadcast",  key = 'V', position = new Vector3(31f, 7.5f, -21f), lookAt = new Vector3(0f, 8f, 0f) },
        new Preset { name = "Board",      key = 'N', position = new Vector3(0f, 13.5f, -22.5f), lookAt = new Vector3(0f, 15.2f, -10.8f) },   // board fills ~90% of the width
    };

    public static Preset DefaultArenaSeat() =>
        new Preset { name = "Fan seat", position = new Vector3(-12f, 5.6f, -31f), lookAt = new Vector3(0f, 8.5f, 0f) };

    [Header("Views")]
    public View view = View.Broadcast;
    public char viewKey = 'Q';
    [Tooltip("Arena view: a fan's seat in the mid bowl, looking at the ring with the board in frame.")]
    public Preset arenaSeat = DefaultArenaSeat();

    [Header("Zoom into the centre screen")]
    public char zoomKey = 'J';
    public float zoomFlyTime = 2f;
    public float zoomFadeTime = 0.4f;
    [Tooltip("Name prefix of the board's centre panels (AmplifyScreensSetup).")]
    public string centrePanelPrefix = "Panel_Overview_";

    [Header("Motion")]
    public float moveTime = 1.5f;
    public bool snapToFirstOnStart = true;

    [Header("Auto-cut")]
    public bool autoCut = true;
    public char autoCutKey = 'K';
    public float cutEvery = 11f;

    Camera cam;
    int current;
    Vector3 fromPos, toPos;
    Quaternion fromRot, toRot;
    float moveT = 1f, moveDur = 1.5f;
    float cutTimer;
    int lastStage = -1;

    // zoom
    enum Zoom { Off, FlyIn, In, FadeOut }
    Zoom zoom = Zoom.Off;
    Vector3 preZoomPos;
    Quaternion preZoomRot;
    Renderer[] centrePanels;
    OrbitCamera overviewOrbit;
    RawImage zoomImage;
    float zoomAlpha;

    void Start()
    {
        cam = GetComponent<Camera>();
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();
        if (hud == null) hud = FindAnyObjectByType<AmplifyHud>();
        if (presets == null || presets.Length == 0) { enabled = false; return; }
        if (snapToFirstOnStart)
        {
            transform.position = presets[0].position;
            transform.rotation = LookRot(presets[0]);
        }
        current = 0;
        toPos = transform.position;
        toRot = transform.rotation;
        FindCentrePanels();
        if (view == View.Arena) SetView(View.Arena);
    }

    void Update()
    {
        if (AmplifyKeys.Down(viewKey)) SetView(view == View.Arena ? View.Broadcast : View.Arena);
        if (AmplifyKeys.Down(zoomKey)) ToggleZoom();

        // manual presets
        for (int i = 0; i < presets.Length; i++)
        {
            if (AmplifyKeys.Down(presets[i].key))
            {
                if (zoom != Zoom.Off) ExitZoomImmediate();
                current = i;
                if (view == View.Arena) SetView(View.Broadcast);    // a camera preset means "broadcast"
                else GoTo(i);
                cutTimer = 0f;
            }
        }
        if (AmplifyKeys.Down(autoCutKey)) autoCut = !autoCut;

        // auto-cut follows the Commercial Sandbox (broadcast view, not while zoomed)
        int stage = AmplifyShow.Stage(rx);
        bool cutting = autoCut && view == View.Broadcast && zoom == Zoom.Off;
        if (stage != lastStage)
        {
            if (cutting && (stage == AmplifyShow.Return || stage == AmplifyShow.Finale)) GoTo(0);   // payoff on the wide shot
            cutTimer = 0f;
            lastStage = stage;
        }
        if (cutting && (stage == AmplifyShow.Challenge || stage == AmplifyShow.Countdown))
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
            moveT = Mathf.Min(1f, moveT + Time.deltaTime / Mathf.Max(0.05f, moveDur));
            float k = Mathf.SmoothStep(0f, 1f, moveT);
            transform.position = Vector3.Lerp(fromPos, toPos, k);
            transform.rotation = Quaternion.Slerp(fromRot, toRot, k);
            if (moveT >= 1f && zoom == Zoom.FlyIn) { zoom = Zoom.In; if (overviewOrbit != null) overviewOrbit.SetCloseUp(true); }
        }

        UpdateZoomOverlay();
    }

    /// <summary>Where the camera is heading (equals the current pose when it is not moving). Lets overlays
    /// place themselves for the destination shot at the moment of a cut, instead of chasing the move.</summary>
    public Vector3 TargetPosition => toPos;
    public Quaternion TargetRotation => toRot;

    // =====================================================================  views

    public void SetView(View v)
    {
        view = v;
        if (zoom != Zoom.Off) ExitZoomImmediate();
        if (hud != null) hud.SetHudVisible(v == View.Broadcast);
        if (v == View.Arena) MoveTo(arenaSeat.position, LookRot(arenaSeat), moveTime);
        else GoTo(current);
        cutTimer = 0f;
    }

    // =====================================================================  zoom into the centre screen

    void FindCentrePanels()
    {
        var list = new System.Collections.Generic.List<Renderer>();
        foreach (var r in FindObjectsByType<Renderer>())
            if (r.name.StartsWith(centrePanelPrefix)) list.Add(r);
        centrePanels = list.ToArray();

        // the overview feed = the texture on those panels; its camera is the one rendering into it
        Texture feed = centrePanels.Length > 0 && centrePanels[0].sharedMaterial != null ? centrePanels[0].sharedMaterial.mainTexture : null;
        foreach (var o in FindObjectsByType<OrbitCamera>())
        {
            var c = o.GetComponent<Camera>();
            if (c != null && feed != null && c.targetTexture == feed) { overviewOrbit = o; break; }
        }
        if (feed != null) BuildZoomOverlay(feed);
    }

    void ToggleZoom()
    {
        if (zoom == Zoom.Off) EnterZoom();
        else if (zoom == Zoom.In || zoom == Zoom.FlyIn) ExitZoom();
    }

    void EnterZoom()
    {
        if (centrePanels == null || centrePanels.Length == 0 || cam == null)
        {
            Debug.LogWarning("[AMPLIFY] No centre panels found. Run AMPLIFY > 4. Add Sandbox Screens and Ring Figures.");
            return;
        }
        // the face of the board that is turned most towards the camera
        Renderer best = null;
        float bestDot = -2f;
        foreach (var p in centrePanels)
        {
            Vector3 n = -p.transform.forward;                       // a Quad is seen from its -Z side
            float d = Vector3.Dot(n, (transform.position - p.transform.position).normalized);
            if (d > bestDot) { bestDot = d; best = p; }
        }
        Vector3 normal = -best.transform.forward;
        float h = best.transform.lossyScale.y;
        float dist = h * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.98f;   // panel fills the frame

        preZoomPos = transform.position;
        preZoomRot = transform.rotation;
        zoom = Zoom.FlyIn;
        Vector3 target = best.transform.position + normal * dist;
        MoveTo(target, Quaternion.LookRotation(-normal, Vector3.up), zoomFlyTime);
    }

    void ExitZoom()
    {
        zoom = Zoom.FadeOut;
        if (overviewOrbit != null) overviewOrbit.SetCloseUp(false);
        MoveTo(preZoomPos, preZoomRot, zoomFlyTime);
    }

    void ExitZoomImmediate()
    {
        zoom = Zoom.Off;
        zoomAlpha = 0f;
        if (overviewOrbit != null) overviewOrbit.SetCloseUp(false);
        if (zoomImage != null) zoomImage.gameObject.SetActive(false);
    }

    void UpdateZoomOverlay()
    {
        if (zoomImage == null) return;
        float target = zoom == Zoom.In ? 1f : 0f;
        zoomAlpha = Mathf.MoveTowards(zoomAlpha, target, Time.deltaTime / Mathf.Max(0.05f, zoomFadeTime));
        if (zoom == Zoom.FadeOut && zoomAlpha <= 0f && moveT >= 1f) zoom = Zoom.Off;
        zoomImage.gameObject.SetActive(zoomAlpha > 0.001f);
        zoomImage.color = new Color(1f, 1f, 1f, zoomAlpha);
    }

    // Full-screen copy of the overview feed, faded in once the camera has flown up to the panel, so the
    // hand-off from "camera looking at a screen" to "the feed itself" is seamless. Sits under the HUD.
    void BuildZoomOverlay(Texture feed)
    {
        var go = new GameObject("Amplify_ZoomOverlay");
        go.transform.SetParent(transform, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;                                   // HUD is 100
        var imgGO = new GameObject("Feed", typeof(RectTransform));
        imgGO.transform.SetParent(go.transform, false);
        var rt = imgGO.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        zoomImage = imgGO.AddComponent<RawImage>();
        zoomImage.texture = feed;
        zoomImage.raycastTarget = false;
        var fit = imgGO.AddComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fit.aspectRatio = feed.width / (float)Mathf.Max(1, feed.height);
        imgGO.SetActive(false);
    }

    // =====================================================================  motion

    public void GoTo(int index)
    {
        if (index < 0 || index >= presets.Length) return;
        current = index;
        if (view == View.Arena) return;                         // the fan stays in their seat
        MoveTo(presets[index].position, LookRot(presets[index]), moveTime);
    }

    void MoveTo(Vector3 pos, Quaternion rot, float time)
    {
        fromPos = transform.position;
        fromRot = transform.rotation;
        toPos = pos;
        toRot = rot;
        moveDur = time;
        moveT = 0f;
    }

    static Quaternion LookRot(Preset p)
    {
        Vector3 d = p.lookAt - p.position;
        return d.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(d, Vector3.up) : Quaternion.identity;
    }
}
