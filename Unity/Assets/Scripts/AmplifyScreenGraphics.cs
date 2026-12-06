using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Draws the in-arena jumbotron graphics that fans in their seats see (no broadcast overlay):
///   LEFT panel  (infoTexture)   phase, break clock / giant countdown, host prompt as a caption, winner
///   CENTRE panel                the Arena Overview Cam (a camera feed, nothing to draw here)
///   RIGHT panel (energyTexture) the Arena Energy Cam feed with the four section meters on top
///
/// Each panel is a Screen Space - Camera canvas rendered by its own small camera straight into a
/// RenderTexture, parked far below the arena on the UI layer. Every other camera has the UI layer
/// removed from its culling mask at Start, so the rigs never show up in the arena.
/// Built at runtime (like AmplifyHud), so there is nothing to lay out by hand.
/// </summary>
public class AmplifyScreenGraphics : MonoBehaviour
{
    [Header("Inputs (empty = found automatically)")]
    public CrowdOscReceiver rx;
    public EnergyCamDirector energyCam;

    [Header("Targets (made by AMPLIFY > Add Sandbox Screens)")]
    public RenderTexture infoTexture;
    public RenderTexture energyTexture;
    [Tooltip("The Arena Energy Cam's render texture, shown under the meters.")]
    public RenderTexture energyCamFeed;

    [Header("Rig")]
    public int uiLayer = 5;                         // Unity's built-in "UI" layer
    public Vector3 rigOrigin = new Vector3(0f, -500f, 0f);

    [Header("Match clock (left panel, under MATCH IN PROGRESS)")]
    [Tooltip("Where the match clock starts, seconds. It counts up during the match and pauses for the break.")]
    public float matchClockStartsAt = 0f;

    [Header("Centre panel")]
    [Tooltip("Brightness of the overview camera feed on the centre panels (the arena is dark, so it is lifted). " +
             "Values above ~1 make bright parts glow slightly.")]
    [Range(0.5f, 3f)] public float overviewBrightness = 1.8f;
    public string overviewPanelPrefix = "Panel_Overview_";

    [Header("Meters")]
    public float barSmoothing = 0.25f;
    [Tooltip("A section only counts as leading above this share (0.25 = perfectly even).")]
    public float leadThreshold = 0.27f;

    const float W = 1280f, H = 720f;

    Font font;
    // left panel
    Text stageText, clockText, bigCountText, promptText, winText, liveText, sandboxTag, matchClockText, statusText, nextText;
    Image topBar, liveDot, countRing, captionPlate, fadeVeil;
    int lastStage = -1;
    float sinceChange = 99f;
    const float FadeOut = 0.35f, FadeIn = 0.5f;
    const float CountPop = 1.1f;
    // right panel
    Text camLabelText;
    readonly Image[] fills = new Image[4];
    readonly Image[] cells = new Image[4];
    readonly Text[] pcts = new Text[4];
    readonly Text[] tags = new Text[4];
    readonly float[] shown = { 0.25f, 0.25f, 0.25f, 0.25f };

    void Start()
    {
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();
        AmplifyShow.SetMatchSeconds(matchClockStartsAt);
        if (energyCam == null) energyCam = FindAnyObjectByType<EnergyCamDirector>();
        font = AmplifyShow.DisplayFont();

        // keep the UI rigs out of every scene camera
        foreach (var cam in FindObjectsByType<Camera>())
            cam.cullingMask &= ~(1 << uiLayer);

        BrightenOverview();
        if (infoTexture != null) BuildInfo(MakeRig("Rig_Info", infoTexture, rigOrigin));
        if (energyTexture != null) BuildEnergy(MakeRig("Rig_Energy", energyTexture, rigOrigin + new Vector3(100f, 0f, 0f)));
    }

    float appliedOverview = -1f;

    // Lifts the centre panels without touching the shared material (works on an already-built scene).
    void BrightenOverview()
    {
        appliedOverview = overviewBrightness;
        var mpb = new MaterialPropertyBlock();
        int id = Shader.PropertyToID("_BaseColor");
        foreach (var r in FindObjectsByType<Renderer>())
        {
            if (!r.name.StartsWith(overviewPanelPrefix)) continue;
            r.GetPropertyBlock(mpb);
            mpb.SetColor(id, new Color(overviewBrightness, overviewBrightness, overviewBrightness, 1f));
            r.SetPropertyBlock(mpb);
        }
    }

    void Update()
    {
        if (!Mathf.Approximately(appliedOverview, overviewBrightness)) BrightenOverview();   // live tweak in the Inspector
        if (rx == null) return;
        int stage = AmplifyShow.Stage(rx);
        int winner = AmplifyShow.Winner(rx);
        float flood = AmplifyShow.WinnerFlood(rx, out Color winTint);
        if (stageText != null) UpdateInfo(stage, winner, flood, winTint);
        if (fills[0] != null) UpdateEnergy(stage, winner);
    }

    // =====================================================================  left: phase + clock
    // Designed to be read from the far seats and on a wide shot: few elements, very large type.
    // Every text is auto-fitted (SetText) so it always stays inside its box, e.g. inside the red top bar.

    void UpdateInfo(int stage, int winner, float flood, Color winTint)
    {
        float rem = AmplifyShow.Remaining(rx);
        float t = Time.time;

        bool live = stage == AmplifyShow.Live;
        bool finale = stage == AmplifyShow.Finale;
        bool countdown = stage == AmplifyShow.Countdown;
        bool ret = stage == AmplifyShow.Return && winner >= 0;
        bool matchShown = live || finale;

        // LIVE / FINALE: "MATCH IN PROGRESS" + big match clock take the whole panel (no phase line, no caption)
        stageText.gameObject.SetActive(!matchShown);
        SetText(stageText, AmplifyShow.StageNames[stage]);
        SetText(sandboxTag, AmplifyShow.InBreak(stage) || stage == AmplifyShow.Return ? "COMMERCIAL BREAK" : "");

        // one-line description of the phase in the caption strip (also the accessibility caption)
        string prompt = matchShown ? "" : AmplifyShow.Describe(stage);
        SetText(promptText, prompt);
        captionPlate.gameObject.SetActive(prompt.Length > 0);

        float phaseLeft = AmplifyShow.PhaseRemaining(rx);
        string matchClock = AmplifyShow.ClockUp(AmplifyShow.MatchSeconds(rx));
        // under the big phase timer: the paused match clock and when the whole break ends
        statusText.gameObject.SetActive(!matchShown);
        if (stage == AmplifyShow.Return)
            SetText(statusText, "MATCH RESUMES IN " + AmplifyShow.Clock(phaseLeft) + "   |   PAUSED AT " + matchClock);
        else if (!matchShown)
            SetText(statusText, "MATCH PAUSED " + matchClock + "   |   BREAK ENDS IN " + AmplifyShow.Clock(rem));
        // LIVE: when the next automatic break comes; FINALE: its description
        nextText.gameObject.SetActive(matchShown);
        if (live) SetText(nextText, phaseLeft > 0.05f ? "COMMERCIAL BREAK IN " + AmplifyShow.Clock(phaseLeft) : "");
        else if (finale) SetText(nextText, AmplifyShow.Describe(stage));

        liveText.gameObject.SetActive(matchShown);
        liveDot.gameObject.SetActive(matchShown);
        liveDot.color = new Color(AmplifyShow.Red.r, AmplifyShow.Red.g, AmplifyShow.Red.b, 0.55f + 0.45f * Mathf.Sin(t * 4f));
        if (matchShown)
        {
            SetText(liveText, finale ? "MAIN EVENT" : "MATCH IN PROGRESS");
            // centre dot + text as one group
            float dotW = liveDot.rectTransform.sizeDelta.x, gap = 24f;
            float tw = Mathf.Min(liveText.preferredWidth, liveText.rectTransform.sizeDelta.x);
            float x0 = (W - (dotW + gap + tw)) * 0.5f;
            liveDot.rectTransform.anchoredPosition = new Vector2(x0, liveDot.rectTransform.anchoredPosition.y);
            liveText.rectTransform.anchoredPosition = new Vector2(x0 + dotW + gap, liveText.rectTransform.anchoredPosition.y);
        }
        matchClockText.gameObject.SetActive(matchShown);
        SetText(matchClockText, AmplifyShow.ClockUp(AmplifyShow.MatchSeconds(rx)));

        // big timer = time left in THIS phase, e.g. CHALLENGE 0:48 -> 0:00, then AMBIENT starts
        clockText.gameObject.SetActive(AmplifyShow.InBreak(stage) && !countdown);
        SetText(clockText, AmplifyShow.Clock(phaseLeft));

        bigCountText.gameObject.SetActive(countdown);
        countRing.gameObject.SetActive(countdown);
        if (countdown)
        {
            float cd = phaseLeft > 0f ? phaseLeft : rem;
            int n = Mathf.CeilToInt(cd);
            float frac = cd - Mathf.Floor(cd);                   // 1 -> 0 within each second
            SetText(bigCountText, n.ToString());
            float pop = 1f + (CountPop - 1f) * Mathf.Pow(frac, 3f);   // each number punches in (stays inside the ring)
            bigCountText.rectTransform.localScale = new Vector3(pop, pop, 1f);
            bigCountText.color = n <= 5 ? AmplifyShow.Red : Color.white;
            countRing.fillAmount = frac;
            countRing.color = n <= 5 ? AmplifyShow.Red : new Color(1f, 1f, 1f, 0.45f);
        }

        winText.gameObject.SetActive(ret);
        if (ret)
        {
            SetText(winText, "SECTION " + AmplifyShow.Letters[winner]);
            winText.color = Color.Lerp(Color.white, winTint, 0.85f);
            float s = 1f + 0.04f * Mathf.Sin(t * 6f);
            winText.rectTransform.localScale = new Vector3(s, s, 1f);
        }

        // the top bar takes the winner's colour during the flood, red otherwise
        topBar.color = Color.Lerp(AmplifyShow.Red, winTint, flood);

        // ---- smooth hand-off between phases: the content dips out over the last moments of a timed phase
        // (we know when it ends) and fades back in after the change, so the layout never switches in one frame
        if (stage != lastStage) { lastStage = stage; sinceChange = 0f; }
        sinceChange += Time.deltaTime;
        float pre = 0f;
        if (AmplifyShow.PhaseLength(rx) > 0f && phaseLeft < FadeOut) pre = 1f - phaseLeft / FadeOut;
        float post = 1f - Mathf.Clamp01(sinceChange / FadeIn);
        float dip = Mathf.SmoothStep(0f, 1f, Mathf.Max(pre, post));
        fadeVeil.color = new Color(0.02f, 0.02f, 0.03f, dip);
    }

    // =====================================================================  right: energy cam + meters

    void UpdateEnergy(int stage, int winner)
    {
        float dt = Time.unscaledDeltaTime;
        float s = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, barSmoothing));
        int leader = -1;
        float best = 0f;
        for (int i = 0; i < 4; i++)
        {
            float v = rx.Has(AmplifyShow.ScoreAddr[i]) ? rx.Get(AmplifyShow.ScoreAddr[i]) : rx.Get(AmplifyShow.LevelAddr[i]) * 0.25f;
            shown[i] += (v - shown[i]) * s;
            if (shown[i] > best) { best = shown[i]; leader = i; }
        }
        if (best < leadThreshold) leader = -1;

        bool ret = stage == AmplifyShow.Return && winner >= 0;
        for (int i = 0; i < 4; i++)
        {
            fills[i].fillAmount = Mathf.Clamp01(shown[i] * 2f);          // 50% share fills the bar
            SetText(pcts[i], Mathf.RoundToInt(shown[i] * 100f) + "%");
            bool lead = ret ? i == winner : i == leader;
            SetText(tags[i], ret ? (i == winner ? "WINNER" : "") : (lead ? "LEAD" : ""));
            Color c = AmplifyShow.Tints[i];
            cells[i].color = lead ? new Color(c.r * 0.6f, c.g * 0.6f, c.b * 0.6f, 0.85f) : new Color(0f, 0f, 0f, 0.7f);
        }

        int inShot = energyCam != null ? energyCam.CurrentSection : (leader >= 0 ? leader : 0);
        SetText(camLabelText, "SECTION " + AmplifyShow.Letters[inShot]);
        camLabelText.color = AmplifyShow.Tints[inShot];
        // the plate behind the section name grows/shrinks with the text so it is always fully inside
        var pr = shotPlate.rectTransform;
        pr.sizeDelta = new Vector2(camLabelText.preferredWidth + 2f * PlatePad, pr.sizeDelta.y);
    }

    // =====================================================================  construction

    RectTransform MakeRig(string name, RenderTexture rt, Vector3 at)
    {
        var rig = new GameObject(name);
        rig.transform.SetParent(transform, false);
        rig.transform.position = at;
        rig.layer = uiLayer;

        var cam = new GameObject("Camera").AddComponent<Camera>();
        cam.transform.SetParent(rig.transform, false);
        cam.orthographic = true;
        cam.orthographicSize = 5f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 20f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.cullingMask = 1 << uiLayer;
        cam.targetTexture = rt;
        cam.depth = -50;

        var cgo = new GameObject("Canvas");
        cgo.layer = uiLayer;
        cgo.transform.SetParent(rig.transform, false);
        var canvas = cgo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = cam;
        canvas.planeDistance = 5f;
        var scaler = cgo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(W, H);              // layout in 1280x720 units, drawn at the RT's full resolution
        scaler.matchWidthOrHeight = 0.5f;
        return cgo.GetComponent<RectTransform>();
    }

    const float TopBarH = 120f, PlatePad = 22f;

    void BuildInfo(RectTransform root)
    {
        Img(root, "Bg", 0, 0, W, H, new Color(0.02f, 0.02f, 0.03f));
        var stripe = Img(root, "Stripe", -200, 400, 1700, 30, new Color(1f, 1f, 1f, 0.05f));   // WWE-style hard angle
        stripe.rectTransform.localRotation = Quaternion.Euler(0, 0, 12f);

        // red top bar: both texts are fitted inside it with padding
        topBar = Img(root, "TopBar", 0, 0, W, TopBarH, AmplifyShow.Red);
        var brand = Txt(root, "Brand", 34, 12, 470, TopBarH - 24, 90, TextAnchor.MiddleLeft, Color.white);
        SetText(brand, "AMPLIFY");
        sandboxTag = Txt(root, "Tag", 520, 12, W - 520 - 34, TopBarH - 24, 62, TextAnchor.MiddleRight, Color.white);

        // break layout:  phase name / big phase timer / paused match + break end / description strip
        stageText = Txt(root, "Stage", 30, 128, W - 60, 112, 110, TextAnchor.MiddleCenter, Color.white);
        clockText = Txt(root, "Clock", 30, 238, W - 60, 268, 260, TextAnchor.MiddleCenter, Color.white);
        statusText = Txt(root, "Status", 30, 506, W - 60, 60, 54, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.9f));

        countRing = Img(root, "CountRing", W * 0.5f - 125, 255, 250, 250, Color.white);
        countRing.type = Image.Type.Filled;
        countRing.fillMethod = Image.FillMethod.Radial360;
        countRing.fillOrigin = (int)Image.Origin360.Top;
        countRing.sprite = RingSprite();
        // the number lives in the square that fits INSIDE the ring's inner circle (ring stroke starts at 86% of
        // the radius), so even "20" at its biggest pop never touches or crosses the ring
        const float ringR = 125f, inner = ringR * 0.86f;
        float side = inner * 2f / Mathf.Sqrt(2f) * 0.94f / CountPop;           // ~142 / pop
        bigCountText = Txt(root, "BigCount", W * 0.5f - side * 0.5f, 380f - side * 0.5f, side, side, 140, TextAnchor.MiddleCenter, Color.white);
        CentrePivot(bigCountText);

        winText = Txt(root, "Win", 30, 250, W - 60, 250, 220, TextAnchor.MiddleCenter, Color.white);
        CentrePivot(winText);

        // LIVE: dot + MATCH IN PROGRESS, then the match clock, both centred
        liveDot = Img(root, "LiveDot", 300, 172, 76, 76, AmplifyShow.Red);
        liveDot.sprite = RingSprite(true);
        liveText = Txt(root, "Live", 400, 145, W - 160, 130, 104, TextAnchor.MiddleLeft, Color.white);
        matchClockText = Txt(root, "MatchClock", 30, 282, W - 60, 296, 300, TextAnchor.MiddleCenter, Color.white);
        nextText = Txt(root, "Next", 30, 592, W - 60, 82, 70, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.85f));

        captionPlate = Img(root, "CaptionPlate", 0, H - 148, W, 148, new Color(0f, 0f, 0f, 0.9f));
        promptText = Txt(root, "Prompt", 30, H - 140, W - 60, 132, 66, TextAnchor.MiddleCenter, Color.white);

        // transition veil over everything below the red bar (the bar itself stays, so the panel never goes blank)
        fadeVeil = Img(root, "FadeVeil", 0, TopBarH, W, H - TopBarH, new Color(0.02f, 0.02f, 0.03f, 0f));
    }

    void BuildEnergy(RectTransform root)
    {
        var feed = new GameObject("Feed", typeof(RectTransform)).AddComponent<RawImage>();
        Place(feed.rectTransform, root, 0, 0, W, H);
        feed.texture = energyCamFeed;
        feed.raycastTarget = false;
        if (energyCamFeed == null) feed.color = new Color(0.05f, 0.05f, 0.07f);

        // label: red tag + section in shot. Plates are sized from the text, so the text is always inside.
        const float plateH = 100f, y = 22f;
        var tagPlate = Img(root, "TagPlate", 24, y, 100, plateH, AmplifyShow.Red);
        var tag = Txt(root, "Tag", 24 + PlatePad, y + 10, 560, plateH - 20, 80, TextAnchor.MiddleLeft, Color.white);
        SetText(tag, "ENERGY CAM");
        float tagW = Mathf.Min(tag.preferredWidth, 560f) + 2f * PlatePad;
        tagPlate.rectTransform.sizeDelta = new Vector2(tagW, plateH);
        float sx = 24 + tagW + 12;
        shotPlate = Img(root, "ShotPlate", sx, y, 100, plateH, new Color(0f, 0f, 0f, 0.8f));
        camLabelText = Txt(root, "Shot", sx + PlatePad, y + 10, W - sx - 2f * PlatePad - 24, plateH - 20, 80, TextAnchor.MiddleLeft, Color.white);

        // four big meters along the bottom: letter, percentage, bar, LEAD / WINNER
        const float cellW = 306f, cellH = 262f, gap = 8f, y0 = H - cellH - 10f;
        float x0 = (W - (4 * cellW + 3 * gap)) * 0.5f;
        for (int i = 0; i < 4; i++)
        {
            float x = x0 + i * (cellW + gap);
            cells[i] = Img(root, "Cell" + i, x, y0, cellW, cellH, new Color(0f, 0f, 0f, 0.7f));
            Color c = AmplifyShow.Tints[i];
            var letter = Txt(root, "Letter" + i, x + 12, y0 + 8, 110, 130, 130, TextAnchor.MiddleLeft, c);
            SetText(letter, AmplifyShow.Letters[i]);
            pcts[i] = Txt(root, "Pct" + i, x + 118, y0 + 8, cellW - 130, 130, 112, TextAnchor.MiddleRight, Color.white);
            Img(root, "Track" + i, x + 14, y0 + 146, cellW - 28, 46, new Color(1f, 1f, 1f, 0.15f));
            fills[i] = Img(root, "Fill" + i, x + 14, y0 + 146, cellW - 28, 46, c);
            fills[i].type = Image.Type.Filled;
            fills[i].fillMethod = Image.FillMethod.Horizontal;
            fills[i].sprite = WhiteSprite();
            tags[i] = Txt(root, "Tag" + i, x + 14, y0 + 196, cellW - 28, 60, 58, TextAnchor.MiddleCenter, Color.white);
        }
    }

    // ---- auto-fitting text: shrinks the font until the text fits its box (width and height)

    readonly System.Collections.Generic.Dictionary<Text, int> maxSize = new System.Collections.Generic.Dictionary<Text, int>();
    Image shotPlate;

    void SetText(Text t, string s)
    {
        if (t == null || t.text == s) return;
        t.text = s;
        if (!maxSize.TryGetValue(t, out int max)) { max = t.fontSize; maxSize[t] = max; }
        Vector2 box = t.rectTransform.sizeDelta;
        int lines = 1;
        foreach (char ch in s) if (ch == '\n') lines++;
        int size = Mathf.Min(max, Mathf.FloorToInt(box.y / (lines * 1.12f)));
        t.fontSize = size;
        float pw = t.preferredWidth;
        if (pw > box.x && pw > 0f) t.fontSize = Mathf.Max(8, Mathf.FloorToInt(size * box.x / pw * 0.98f));
    }

    static void CentrePivot(Text t)
    {
        var rt = t.rectTransform;
        Vector2 size = rt.sizeDelta, pos = rt.anchoredPosition;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(pos.x + size.x * 0.5f, pos.y - size.y * 0.5f);   // same box, scales about its centre
    }

    // ---- helpers (top-left coordinates in a 1280x720 canvas, y down)

    static void Place(RectTransform rt, RectTransform parent, float x, float y, float w, float h)
    {
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
        rt.gameObject.layer = parent.gameObject.layer;
    }

    Image Img(RectTransform parent, string name, float x, float y, float w, float h, Color c)
    {
        var img = new GameObject(name, typeof(RectTransform)).AddComponent<Image>();
        Place(img.rectTransform, parent, x, y, w, h);
        img.color = c;
        img.raycastTarget = false;
        return img;
    }

    Text Txt(RectTransform parent, string name, float x, float y, float w, float h, int size, TextAnchor align, Color c)
    {
        var t = new GameObject(name, typeof(RectTransform)).AddComponent<Text>();
        Place(t.rectTransform, parent, x, y, w, h);
        t.font = font;
        t.fontSize = size;
        t.alignment = align;
        t.color = c;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    static Sprite white, ring, disc;

    static Sprite WhiteSprite()
    {
        if (white == null)
        {
            var tex = Texture2D.whiteTexture;
            white = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }
        return white;
    }

    // procedural ring (or filled disc) so radial fills look round without importing a sprite
    static Sprite RingSprite(bool filled = false)
    {
        if (filled && disc != null) return disc;
        if (!filled && ring != null) return ring;
        const int N = 256;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = filled ? Mathf.Clamp01((1f - r) * N * 0.5f)
                                 : Mathf.Clamp01((1f - r) * N * 0.5f) * Mathf.Clamp01((r - 0.86f) * N * 0.5f);
                px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        tex.SetPixels32(px);
        tex.Apply();
        var sp = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f));
        if (filled) disc = sp; else ring = sp;
        return sp;
    }
}
