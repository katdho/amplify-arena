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

    [Header("Meters")]
    public float barSmoothing = 0.25f;
    [Tooltip("A section only counts as leading above this share (0.25 = perfectly even).")]
    public float leadThreshold = 0.27f;

    const float W = 1280f, H = 720f;

    Font font;
    // left panel
    Text stageText, clockText, bigCountText, promptText, winText, liveText, sandboxTag, matchClockText;
    Image topBar, liveDot, countRing, captionPlate;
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

        if (infoTexture != null) BuildInfo(MakeRig("Rig_Info", infoTexture, rigOrigin));
        if (energyTexture != null) BuildEnergy(MakeRig("Rig_Energy", energyTexture, rigOrigin + new Vector3(100f, 0f, 0f)));
    }

    void Update()
    {
        if (rx == null) return;
        int stage = AmplifyShow.Stage(rx);
        int winner = AmplifyShow.Winner(rx);
        float flood = AmplifyShow.WinnerFlood(rx, out Color winTint);
        if (stageText != null) UpdateInfo(stage, winner, flood, winTint);
        if (fills[0] != null) UpdateEnergy(stage, winner);
    }

    // =====================================================================  left: phase + clock

    void UpdateInfo(int stage, int winner, float flood, Color winTint)
    {
        float rem = AmplifyShow.Remaining(rx);
        float t = Time.time;

        stageText.text = AmplifyShow.StageNames[stage];
        promptText.text = stage == AmplifyShow.Finale ? "" : AmplifyShow.Prompt(stage, winner);   // finale: MAIN EVENT + match clock
        sandboxTag.text = AmplifyShow.InBreak(stage) || stage == AmplifyShow.Return ? "COMMERCIAL SANDBOX" : "";

        bool live = stage == AmplifyShow.Live;
        bool countdown = stage == AmplifyShow.Countdown;
        bool ret = stage == AmplifyShow.Return && winner >= 0;

        liveText.gameObject.SetActive(live);
        liveDot.gameObject.SetActive(live || stage == AmplifyShow.Finale);
        liveDot.color = new Color(AmplifyShow.Red.r, AmplifyShow.Red.g, AmplifyShow.Red.b, 0.55f + 0.45f * Mathf.Sin(t * 4f));
        if (live) liveText.text = "MATCH IN PROGRESS";
        if (stage == AmplifyShow.Finale) { liveText.gameObject.SetActive(true); liveText.text = "MAIN EVENT"; }

        float matchT = AmplifyShow.MatchSeconds(rx);
        matchClockText.gameObject.SetActive(live || stage == AmplifyShow.Finale);
        matchClockText.text = AmplifyShow.ClockUp(matchT);

        // centre "MATCH IN PROGRESS" with its dot as one group
        if (liveText.gameObject.activeSelf)
        {
            float tw = liveText.preferredWidth, dotW = 64f, gap = 26f;
            float x0 = (W - (dotW + gap + tw)) * 0.5f;
            liveDot.rectTransform.anchoredPosition = new Vector2(x0, liveDot.rectTransform.anchoredPosition.y);
            liveText.rectTransform.anchoredPosition = new Vector2(x0 + dotW + gap, liveText.rectTransform.anchoredPosition.y);
        }
        captionPlate.gameObject.SetActive(promptText.text.Length > 0);      // no empty black strip under the match clock

        clockText.gameObject.SetActive(AmplifyShow.InBreak(stage) && !countdown);
        clockText.text = AmplifyShow.Clock(rem);

        bigCountText.gameObject.SetActive(countdown);
        countRing.gameObject.SetActive(countdown);
        if (countdown)
        {
            int n = Mathf.CeilToInt(rem);
            float frac = rem - Mathf.Floor(rem);                 // 1 -> 0 within each second
            bigCountText.text = n.ToString();
            float pop = 1f + 0.25f * Mathf.Pow(frac, 3f);         // each number punches in
            bigCountText.rectTransform.localScale = new Vector3(pop, pop, 1f);
            bigCountText.color = n <= 5 ? AmplifyShow.Red : Color.white;
            countRing.fillAmount = frac;
            countRing.color = n <= 5 ? AmplifyShow.Red : new Color(1f, 1f, 1f, 0.35f);
        }

        winText.gameObject.SetActive(ret);
        if (ret)
        {
            winText.text = "SECTION " + AmplifyShow.Letters[winner];
            winText.color = Color.Lerp(Color.white, winTint, 0.85f);
            float s = 1f + 0.06f * Mathf.Sin(t * 6f);
            winText.rectTransform.localScale = new Vector3(s, s, 1f);
        }

        // the top bar takes the winner's colour during the flood, red otherwise
        topBar.color = Color.Lerp(AmplifyShow.Red, winTint, flood);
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
            pcts[i].text = Mathf.RoundToInt(shown[i] * 100f) + "%";
            bool lead = ret ? i == winner : i == leader;
            tags[i].text = ret ? (i == winner ? "WINNER" : "") : (lead ? "LEAD" : "");
            Color c = AmplifyShow.Tints[i];
            cells[i].color = lead ? new Color(c.r, c.g, c.b, 0.45f) : new Color(0f, 0f, 0f, 0.55f);
        }

        int inShot = energyCam != null ? energyCam.CurrentSection : (leader >= 0 ? leader : 0);
        camLabelText.text = "SECTION " + AmplifyShow.Letters[inShot];
        camLabelText.color = AmplifyShow.Tints[inShot];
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
        scaler.referenceResolution = new Vector2(W, H);
        scaler.matchWidthOrHeight = 0.5f;
        return cgo.GetComponent<RectTransform>();
    }

    void BuildInfo(RectTransform root)
    {
        Img(root, "Bg", 0, 0, W, H, new Color(0.02f, 0.02f, 0.03f));
        // diagonal accent stripe (WWE-style hard angle)
        var stripe = Img(root, "Stripe", -200, 380, 1700, 26, new Color(1f, 1f, 1f, 0.05f));
        stripe.rectTransform.localRotation = Quaternion.Euler(0, 0, 12f);

        topBar = Img(root, "TopBar", 0, 0, W, 86, AmplifyShow.Red);
        Txt(root, "Brand", 28, 4, 500, 80, 64, TextAnchor.MiddleLeft, Color.white).text = "AMPLIFY";
        sandboxTag = Txt(root, "Tag", W - 628, 4, 600, 80, 38, TextAnchor.MiddleRight, Color.white);

        stageText = Txt(root, "Stage", 0, 104, W, 100, 92, TextAnchor.MiddleCenter, Color.white);

        clockText = Txt(root, "Clock", 0, 196, W, 300, 280, TextAnchor.MiddleCenter, Color.white);

        countRing = Img(root, "CountRing", W * 0.5f - 160, 200, 320, 320, Color.white);
        countRing.type = Image.Type.Filled;
        countRing.fillMethod = Image.FillMethod.Radial360;
        countRing.fillOrigin = (int)Image.Origin360.Top;
        countRing.sprite = RingSprite();
        bigCountText = Txt(root, "BigCount", 0, 200, W, 320, 300, TextAnchor.MiddleCenter, Color.white);
        bigCountText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        bigCountText.rectTransform.anchoredPosition = new Vector2(W * 0.5f, -360f);

        winText = Txt(root, "Win", 0, 220, W, 260, 210, TextAnchor.MiddleCenter, Color.white);
        winText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        winText.rectTransform.anchoredPosition = new Vector2(W * 0.5f, -350f);

        // LIVE: "MATCH IN PROGRESS" + match clock, centred (x is re-centred every frame from the text width)
        liveDot = Img(root, "LiveDot", 330, 263, 64, 64, AmplifyShow.Red);
        liveDot.sprite = RingSprite(true);
        liveText = Txt(root, "Live", 410, 235, 900, 120, 76, TextAnchor.MiddleLeft, Color.white);
        matchClockText = Txt(root, "MatchClock", 0, 370, W, 230, 210, TextAnchor.MiddleCenter, Color.white);

        captionPlate = Img(root, "CaptionPlate", 0, H - 170, W, 170, new Color(0f, 0f, 0f, 0.85f));
        promptText = Txt(root, "Prompt", 30, H - 165, W - 60, 160, 58, TextAnchor.MiddleCenter, Color.white);
    }

    void BuildEnergy(RectTransform root)
    {
        var feed = new GameObject("Feed", typeof(RectTransform)).AddComponent<RawImage>();
        Place(feed.rectTransform, root, 0, 0, W, H);
        feed.texture = energyCamFeed;
        feed.raycastTarget = false;
        if (energyCamFeed == null) feed.color = new Color(0.05f, 0.05f, 0.07f);

        // label: red tag + section in shot
        Img(root, "TagPlate", 24, 22, 470, 64, AmplifyShow.Red);
        Txt(root, "Tag", 40, 22, 450, 64, 44, TextAnchor.MiddleLeft, Color.white).text = "ARENA ENERGY CAM";
        Img(root, "ShotPlate", 500, 22, 260, 64, new Color(0f, 0f, 0f, 0.75f));
        camLabelText = Txt(root, "Shot", 516, 22, 240, 64, 44, TextAnchor.MiddleLeft, Color.white);

        // four meters along the bottom
        const float cellW = 304f, cellH = 190f, gap = 8f, y0 = H - cellH - 14f;
        float x0 = (W - (4 * cellW + 3 * gap)) * 0.5f;
        for (int i = 0; i < 4; i++)
        {
            float x = x0 + i * (cellW + gap);
            cells[i] = Img(root, "Cell" + i, x, y0, cellW, cellH, new Color(0f, 0f, 0f, 0.55f));
            Color c = AmplifyShow.Tints[i];
            Txt(root, "Letter" + i, x + 12, y0 + 4, 90, 90, 84, TextAnchor.MiddleLeft, c).text = AmplifyShow.Letters[i];
            pcts[i] = Txt(root, "Pct" + i, x + 100, y0 + 6, cellW - 112, 90, 80, TextAnchor.MiddleRight, Color.white);
            Img(root, "Track" + i, x + 14, y0 + 104, cellW - 28, 34, new Color(1f, 1f, 1f, 0.12f));
            fills[i] = Img(root, "Fill" + i, x + 14, y0 + 104, cellW - 28, 34, c);
            fills[i].type = Image.Type.Filled;
            fills[i].fillMethod = Image.FillMethod.Horizontal;
            fills[i].sprite = WhiteSprite();
            tags[i] = Txt(root, "Tag" + i, x + 14, y0 + 140, cellW - 28, 46, 46, TextAnchor.MiddleLeft, Color.white);
        }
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
