using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Demo-video label at the BOTTOM CENTRE, lined up with the ARENA rather than the screen: it follows where the
/// ring is in the current camera shot (smoothly, clamped to stay on screen). The LIVE tag and the
/// commercial-break banner share the spot: the banner grows upward and outward from the tag. says plainly which PHASE the show is in, in BOTH views.
/// (Match status and match time are on the board's left screen, so the banner does not repeat them.)
///   LIVE
///   COMMERCIAL IN  (flash) → COMMERCIAL BREAK   + phase + time left in it, a one-line description, and a 5-step strip
///        IN · CHALLENGE · AMBIENT · COUNTDOWN · OUT  with the current step lit
///   COMMERCIAL OUT (flash) → BACK TO LIVE   + the winning section
///   FINALE
/// Builds its own overlay canvas at runtime; drawn above the HUD and the zoom overlay.
/// Key: L = hide / show (Game view needs focus).
/// </summary>
public class AmplifyPhaseBanner : MonoBehaviour
{
    public CrowdOscReceiver rx;
    public char toggleKey = 'L';
    public bool visible = true;
    [Tooltip("Seconds the COMMERCIAL IN / OUT flash stays up.")]
    public float flashTime = 2.5f;
    [Tooltip("x = extra sideways shift, y = height above the bottom edge (used when Equal Gaps is off).")]
    public Vector2 margin = new Vector2(0f, 28f);
    [Tooltip("Show the small LIVE tag during the match. Off: the banner only appears for the commercial break.")]
    public bool showLiveTag = false;
    [Tooltip("Place the banner so the gap below it (to the screen edge) equals the gap above it (to the bottom of the ring).")]
    public bool equalGaps = true;
    [Tooltip("Smallest allowed gap to the bottom edge when the ring sits very low in the shot.")]
    public float minGap = 12f;
    [Tooltip("Centre the banner under the arena (the ring) as the camera moves. Off = centre of the screen.")]
    public bool followArena = true;
    [Tooltip("What to centre under. Empty = the object named 'Ring', else the world origin.")]
    public Transform arenaCentre;
    [Tooltip("Overall size of the banner (1 = original). It shrinks towards the bottom-left corner.")]
    [Range(0.4f, 1.5f)] public float scale = 0.85f;

    const float W = 640f;
    static readonly string[] Steps = { "IN", "CHALLENGE", "AMBIENT", "COUNTDOWN", "OUT" };

    GameObject root;
    Image headBg, dot, subBg, descBg;
    Text headText, subText, descText;
    readonly Image[] stepBars = new Image[5];
    readonly Text[] stepLabels = new Text[5];
    GameObject stepRow;
    RectTransform headRT, boxRT;
    float curHeadW, curBoxH;
    CanvasGroup boxGroup;
    RectTransform rootRT;
    float followX, followY;
    Renderer[] ringRenderers;
    AmplifyCameraRig rig;
    bool atBottom;
    float cornerFade = 1f;
    const float FullH = 216f, HeadH = 72f;
    Font font;

    int lastStage = -1;
    float flashT = 99f;
    string flashMsg = "";

    void Start()
    {
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();
        font = AmplifyShow.DisplayFont();
        Build();
        root.SetActive(visible);
    }

    void Update()
    {
        if (AmplifyKeys.Down(toggleKey)) { visible = !visible; root.SetActive(visible); }
        if (rx == null || !visible) return;

        int stage = AmplifyShow.Stage(rx);
        int winner = AmplifyShow.Winner(rx);
        float t = Time.time;

        if (stage != lastStage)
        {
            bool wasBreak = AmplifyShow.InBreak(lastStage);
            if (stage == AmplifyShow.BreakIn && !wasBreak && lastStage != -1) Flash("COMMERCIAL IN");
            if (stage == AmplifyShow.Return) Flash("COMMERCIAL OUT");
            if (stage == AmplifyShow.Live && AmplifyShow.InBreak(lastStage)) Flash("COMMERCIAL OUT");   // break ended by override
            lastStage = stage;
        }
        flashT += Time.deltaTime;
        bool flashing = flashT < flashTime;

        // ---- headline
        string head;
        Color bg;
        bool showDot = false;
        if (flashing)
        {
            head = flashMsg;
            float f = 0.5f + 0.5f * Mathf.Cos(flashT * Mathf.PI * 4f);            // two quick flashes per second
            bg = Color.Lerp(AmplifyShow.Red, Color.white, 0.35f * f);
        }
        else if (AmplifyShow.InBreak(stage)) { head = "COMMERCIAL BREAK"; bg = AmplifyShow.Red; }
        else if (stage == AmplifyShow.Return)
        {
            head = "BACK TO LIVE";
            bg = winner >= 0 ? Color.Lerp(AmplifyShow.Tints[winner], Color.black, 0.35f) : new Color(0f, 0f, 0f, 0.8f);
        }
        else if (stage == AmplifyShow.Finale) { head = "FINALE"; bg = new Color(0.55f, 0.42f, 0.1f, 0.95f); }
        else { head = "LIVE"; bg = new Color(0f, 0f, 0f, 0.8f); showDot = true; }

        headText.text = head;
        headBg.color = bg;
        dot.gameObject.SetActive(showDot);
        dot.color = new Color(AmplifyShow.Red.r, AmplifyShow.Red.g, AmplifyShow.Red.b, 0.55f + 0.45f * Mathf.Sin(t * 4f));
        headText.rectTransform.offsetMin = new Vector2(showDot ? 62f : 22f, 0f);
        headText.rectTransform.offsetMax = new Vector2(showDot ? 0f : -22f, 0f);
        headText.alignment = showDot ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;   // centred headline
        float punch = flashing ? 1f + 0.06f * Mathf.Exp(-flashT * 3f) : 1f;      // small pop when a flash starts
        headRT.localScale = new Vector3(punch, punch, 1f);

        // ---- sub line
        string sub;
        switch (stage)
        {
            case AmplifyShow.Live:
            case AmplifyShow.Finale: sub = ""; break;              // phase only: match info is on the left screen
            case AmplifyShow.Return: sub = winner >= 0 ? "SECTION " + AmplifyShow.Letters[winner] + " WINS THE ARENA" : "MATCH RESUMES"; break;
            default: sub = AmplifyShow.StageNames[stage] + "   " + AmplifyShow.Clock(AmplifyShow.PhaseRemaining(rx)); break;
        }
        subText.text = sub;
        subBg.gameObject.SetActive(sub.Length > 0);
        string desc = sub.Length > 0 ? AmplifyShow.Describe(stage) : "";
        descText.text = desc;
        descBg.gameObject.SetActive(desc.Length > 0);
        float headW = flashing || sub.Length > 0 ? W : Mathf.Min(W, headText.preferredWidth + (showDot ? 90f : 50f));
        // ease the size changes (LIVE tag <-> full break banner) instead of snapping; the box masks its rows,
        // so the break details slide up into view from behind the headline
        // ---- visibility: during the match the banner is hidden (the board already says MATCH IN PROGRESS)
        // unless Show Live Tag is on. It fades in with COMMERCIAL IN and fades out after BACK TO LIVE.
        bool show = showLiveTag || stage != AmplifyShow.Live || flashing;
        cornerFade = Mathf.MoveTowards(cornerFade, show ? 1f : 0f, Time.deltaTime / (show ? 0.25f : 0.4f));
        boxGroup.alpha = Mathf.SmoothStep(0f, 1f, cornerFade);
        if (cornerFade <= 0f) { curBoxH = HeadH; curHeadW = headW; }        // next appearance grows from the tag

        float k = 1f - Mathf.Exp(-Time.deltaTime / 0.12f);
        float targetH = atBottom && sub.Length > 0 ? FullH : HeadH;      // the top-left tag is always one row
        curHeadW = curHeadW <= 0f ? headW : Mathf.Lerp(curHeadW, headW, k);
        curBoxH = curBoxH <= 0f ? targetH : Mathf.Lerp(curBoxH, targetH, k);
        headRT.sizeDelta = new Vector2(curHeadW, headRT.sizeDelta.y);   // LIVE / FINALE: a compact tag
        headRT.anchoredPosition = new Vector2((W - curHeadW) * 0.5f, 0f);  // ...kept centred
        FollowArena();
        boxRT.localScale = new Vector3(scale, scale, 1f);
        boxRT.sizeDelta = new Vector2(W, curBoxH);                         // only the visible rows

        // ---- break progress strip
        bool showSteps = AmplifyShow.InBreak(stage) || stage == AmplifyShow.Return;
        stepRow.SetActive(showSteps);
        if (showSteps)
        {
            int cur = stage - AmplifyShow.BreakIn;          // BREAK IN=0 .. RETURN=4
            for (int i = 0; i < 5; i++)
            {
                bool done = i < cur, now = i == cur;
                float pulse = now ? 0.75f + 0.25f * Mathf.Sin(t * 6f) : 1f;
                stepBars[i].color = now ? new Color(1f, 1f, 1f, pulse) : done ? new Color(1f, 1f, 1f, 0.55f) : new Color(1f, 1f, 1f, 0.15f);
                stepLabels[i].color = now ? Color.white : new Color(1f, 1f, 1f, done ? 0.6f : 0.35f);
            }
        }
    }

    void Flash(string msg) { flashMsg = msg; flashT = 0f; }

    // Placement is computed for the shot the camera is HEADING TO (AmplifyCameraRig's target pose), so at each
    // cut / camera move the banner snaps straight to its final spot and then stays still: no visible nudging.
    // Horizontal: centred under the arena centre. Vertical: the gap below the full banner (to the screen's bottom
    // edge) equals the gap above it (to the lowest point of the ring). The full banner height is used even while
    // it is growing, so the bottom edge never moves; the banner simply grows upward into its slot.
    void FollowArena()
    {
        float bannerH = FullH * scale;
        float yTarget = margin.y;
        float target = 0f;
        var cam = Camera.main;
        if (cam != null)
        {
            // temporarily pose the camera at its destination for the projections, then put it back (same frame)
            var t = cam.transform;
            Vector3 p0 = t.position; Quaternion r0 = t.rotation;
            if (rig != null) { t.position = rig.TargetPosition; t.rotation = rig.TargetRotation; }

            // the ring as it APPEARS on screen: its lowest point and the middle of its visible left/right extent.
            // (In angled close shots the ring's centre point is not the middle of what you see, so we use the
            // visible extent; that is what reads as "centred under the arena".)
            float ringBottom = 0f, ringMidX = 0f;
            bool haveRing = false;
            if (ringRenderers != null && ringRenderers.Length > 0)
                haveRing = RingOnCanvas(cam, out ringBottom, out ringMidX);
            if (equalGaps && haveRing)
                yTarget = Mathf.Max(minGap, (ringBottom - bannerH) * 0.5f);   // ringBottom: canvas units up from the bottom edge
            if (followArena)
            {
                if (haveRing) target = ringMidX;
                else
                {
                    Vector3 world = arenaCentre != null ? arenaCentre.position : Vector3.zero;
                    Vector3 sp = cam.WorldToScreenPoint(world);
                    if (sp.z > 0f && RectTransformUtility.ScreenPointToLocalPointInRectangle(rootRT, new Vector2(sp.x, sp.y), null, out Vector2 local))
                        target = local.x;
                }
            }

            if (rig != null) { t.position = p0; t.rotation = r0; }
        }
        followY = yTarget;

        float half = W * scale * 0.5f, room = rootRT.rect.width * 0.5f - half - 20f;
        target = Mathf.Clamp(target, -room, room);                            // always fully on screen
        followX = target;                                                     // snap: no gliding
        boxRT.anchoredPosition = new Vector2(margin.x + followX, followY);
    }

    // The ring on screen (all its renderers' bounds, 8 corners projected): lowest point in canvas units up from
    // the bottom edge, and the middle of its visible horizontal extent (clipped to the screen) relative to centre.
    bool RingOnCanvas(Camera cam, out float bottom, out float midX)
    {
        bottom = 0f; midX = 0f;
        bool any = false;
        Bounds b = default;
        foreach (var r in ringRenderers)
        {
            if (r == null) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        if (!any) return false;
        float minY = float.MaxValue, minX = float.MaxValue, maxX = float.MinValue;
        float halfW = rootRT.rect.width * 0.5f, halfH = rootRT.rect.height * 0.5f;
        Vector3 c = b.center, e = b.extents;
        for (int i = 0; i < 8; i++)
        {
            var corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            Vector3 sp = cam.WorldToScreenPoint(corner);
            if (sp.z <= 0f) continue;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rootRT, new Vector2(sp.x, sp.y), null, out Vector2 local)) continue;
            minY = Mathf.Min(minY, local.y + halfH);
            minX = Mathf.Min(minX, local.x);
            maxX = Mathf.Max(maxX, local.x);
        }
        if (minY == float.MaxValue) return false;
        bottom = minY;
        midX = (Mathf.Clamp(minX, -halfW, halfW) + Mathf.Clamp(maxX, -halfW, halfW)) * 0.5f;   // visible part only
        return true;
    }

    void PlaceCorner()
    {
        if (atBottom)
        {
            boxRT.anchorMin = boxRT.anchorMax = new Vector2(0.5f, 0f);   // bottom centre, grows upward
            boxRT.pivot = new Vector2(0.5f, 0f);
            boxRT.anchoredPosition = new Vector2(margin.x + followX, followY > 0f ? followY : margin.y);
        }
        else
        {
            boxRT.anchorMin = boxRT.anchorMax = new Vector2(0f, 1f);     // top-left
            boxRT.pivot = new Vector2(0f, 1f);
            boxRT.anchoredPosition = new Vector2(margin.x, -margin.y);
        }
    }

    // ------------------------------------------------------------------ construction

    void Build()
    {
        root = new GameObject("Amplify_PhaseBanner");
        root.transform.SetParent(transform, false);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 150;                       // above the HUD (100) and the zoom overlay (50)
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        rootRT = root.GetComponent<RectTransform>();
        if (arenaCentre == null) { var ring = GameObject.Find("Ring"); if (ring != null) arenaCentre = ring.transform; }
        if (arenaCentre != null) ringRenderers = arenaCentre.GetComponentsInChildren<Renderer>(true);
        rig = FindAnyObjectByType<AmplifyCameraRig>();

        // rows are laid out from the box's top, and Update sizes the box to the visible rows; PlaceCorner()
        // pins it to the top-left (LIVE tag) or bottom-left (break banner)
        var box = Rect("Banner", rootRT, margin.x, margin.y, W, HeadH);
        boxRT = box;
        box.gameObject.AddComponent<RectMask2D>();                        // rows outside the box are hidden
        boxGroup = box.gameObject.AddComponent<CanvasGroup>();
        atBottom = true;
        PlaceCorner();

        headBg = Img("Head", box, 0f, 0f, W, 72f, AmplifyShow.Red);
        headRT = headBg.rectTransform;
        headRT.pivot = new Vector2(0f, 1f);
        dot = Img("Dot", headRT, 20f, 18f, 34f, 34f, AmplifyShow.Red);
        dot.sprite = Disc();
        headText = Txt("Text", headRT, 22f, 0f, W - 30f, 72f, 50);

        subBg = Img("Sub", box, 0f, 72f, W, 50f, new Color(0f, 0f, 0f, 0.8f));
        subText = Txt("Text", subBg.rectTransform, 22f, 0f, W - 30f, 50f, 34);
        subText.alignment = TextAnchor.MiddleCenter;
        subText.rectTransform.offsetMax = new Vector2(-22f, 0f);
        descBg = Img("Desc", box, 0f, 122f, W, 40f, new Color(0f, 0f, 0f, 0.65f));
        descText = Txt("Text", descBg.rectTransform, 22f, 0f, W - 30f, 40f, 22);
        descText.alignment = TextAnchor.MiddleCenter;
        descText.rectTransform.offsetMax = new Vector2(-22f, 0f);
        descText.fontStyle = FontStyle.Normal;

        stepRow = new GameObject("Steps", typeof(RectTransform));
        var stepsRT = stepRow.GetComponent<RectTransform>();
        Place(stepsRT, box, 0f, 166f, W, 50f);
        var stepsBg = stepRow.AddComponent<Image>();
        stepsBg.color = new Color(0f, 0f, 0f, 0.6f);
        stepsBg.raycastTarget = false;
        float cellW = (W - 12f) / 5f;
        for (int i = 0; i < 5; i++)
        {
            float x = 6f + i * cellW;
            stepBars[i] = Img("Bar" + i, stepsRT, x + 3f, 6f, cellW - 6f, 8f, Color.white);
            stepLabels[i] = Txt("Label" + i, stepsRT, x, 14f, cellW, 34f, 22);
            stepLabels[i].alignment = TextAnchor.MiddleCenter;
            stepLabels[i].text = Steps[i];
        }
        stepRow.SetActive(false);
    }

    static void Place(RectTransform rt, RectTransform parent, float x, float y, float w, float h)
    {
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
    }

    static RectTransform Rect(string name, RectTransform parent, float x, float y, float w, float h)
    {
        var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        Place(rt, parent, x, y, w, h);
        return rt;
    }

    static Image Img(string name, RectTransform parent, float x, float y, float w, float h, Color c)
    {
        var img = new GameObject(name, typeof(RectTransform)).AddComponent<Image>();
        Place(img.rectTransform, parent, x, y, w, h);
        img.color = c;
        img.raycastTarget = false;
        return img;
    }

    Text Txt(string name, RectTransform parent, float x, float y, float w, float h, int size)
    {
        var t = new GameObject(name, typeof(RectTransform)).AddComponent<Text>();
        var rt = t.rectTransform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero;                     // stretch over the parent, inset from the left
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(x, 0f);
        rt.offsetMax = new Vector2(0f, 0f);
        t.font = font;
        t.fontSize = size;
        t.alignment = TextAnchor.MiddleLeft;
        t.color = Color.white;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        if (h > 0f && parent != null && y > 0f)
        {
            // step labels: a fixed box instead of stretching
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }
        return t;
    }

    static Sprite disc;
    static Sprite Disc()
    {
        if (disc != null) return disc;
        const int N = 128;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float a = Mathf.Clamp01((1f - Mathf.Sqrt(dx * dx + dy * dy)) * N * 0.5f);
                px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        tex.SetPixels32(px);
        tex.Apply();
        disc = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f));
        return disc;
    }
}
