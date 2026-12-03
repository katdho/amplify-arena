using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// On-screen markers for the demo video. Builds its own canvas at runtime (nothing to lay out by hand):
///   - phase label   IDLE / BUILD / PEAK / RESOLVE / FINALE   from /crowd/stage (sent by amplify_build_v3.py)
///   - mood tag      BABYFACE / HEEL / NEUTRAL                from /crowd/mood
///   - scoreboard    sections A-D as a share of the total, leader marked
///   - SHOCKWAVE callout when a peak fires, optional Energy Cam picture-in-picture, and a NO OSC warning.
/// Keys (Game view must have focus):  H = hide / show the HUD,  P = Energy Cam picture-in-picture.
/// Uses the legacy UI Text with Unity's built-in font so no TextMeshPro import is needed.
///
/// Scoreboard note: it keeps its own 8 s leaky energy per section from /sectionX/level, the same idea as
/// ArenaVisualDriver's zones, so it does not depend on the driver's fields.
/// </summary>
public class AmplifyHud : MonoBehaviour
{
    [Header("Inputs (empty = found automatically)")]
    public CrowdOscReceiver rx;
    [Tooltip("Optional. EnergyCamFeed render texture. Empty = taken from the 'Arena Energy Cam' camera.")]
    public RenderTexture energyCamFeed;

    [Header("Keys")]
    public char toggleHudKey = 'H';
    public char togglePipKey = 'P';

    [Header("Look")]
    public bool showShockwaveCallout = true;
    public bool startWithPip = false;
    [Tooltip("Bar length = share x this. 2 means a 50% share fills the bar.")]
    public float barScale = 2f;
    public float barSmoothing = 0.25f;
    [Tooltip("A section only counts as leading above this share (0.25 = perfectly even).")]
    public float leadThreshold = 0.28f;
    [Tooltip("Leaky energy time constant per section, seconds.")]
    public float energyMemory = 8f;

    static readonly string[] StageNames = { "", "IDLE", "BUILD", "PEAK", "RESOLVE", "FINALE" };
    static readonly string[] Letters = { "A", "B", "C", "D" };
    static readonly Color[] Tints =
    {
        new Color(1f, 0.3f, 0.3f), new Color(0.3f, 0.5f, 1f), new Color(0.3f, 1f, 0.5f), new Color(1f, 0.85f, 0.3f)
    };

    const float PanelW = 760f, PanelH = 260f, TrackX = 64f, TrackW = 520f, RowH = 46f;
    const int TextSize = 28;

    Font font;
    GameObject root, calloutGO, pipGO;
    Text phaseText, moodText, calloutText;
    GameObject noOscGO;
    readonly Image[] fills = new Image[4];
    readonly Outline[] outlines = new Outline[4];
    readonly Text[] pcts = new Text[4];
    readonly Text[] leads = new Text[4];

    readonly float[] energy = new float[4];
    readonly float[] shown = { 0.25f, 0.25f, 0.25f, 0.25f };
    readonly float[] raw = new float[4];

    int lastStage = -1;
    float phaseAlpha = 1f;
    float lastPeak, calloutT;
    bool hudVisible = true;

    void Start()
    {
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();
        BuildUi();
    }

    void Update()
    {
        if (rx == null || root == null) return;

        if (AmplifyKeys.Down(toggleHudKey)) SetHudVisible(!hudVisible);
        if (AmplifyKeys.Down(togglePipKey) && pipGO != null) pipGO.SetActive(!pipGO.activeSelf);

        float dt = Time.unscaledDeltaTime;

        noOscGO.SetActive(!rx.receivingOsc);

        // ---- phase label (fades in whenever the stage changes)
        int stage = Mathf.Clamp(Mathf.RoundToInt(rx.Get("/crowd/stage", 0f)), 0, 5);
        if (stage != lastStage)
        {
            lastStage = stage;
            phaseText.text = StageNames[stage];
            phaseAlpha = 0f;
        }
        phaseAlpha = Mathf.MoveTowards(phaseAlpha, 1f, dt / 0.3f);
        SetAlpha(phaseText, phaseAlpha);

        // ---- mood tag (the word carries the meaning, colour is only a hint)
        float mood = rx.Get("/crowd/mood", 0.5f);
        if (mood > 0.65f) { moodText.text = "BABYFACE"; moodText.color = new Color(1f, 0.85f, 0.35f); }
        else if (mood < 0.35f) { moodText.text = "HEEL"; moodText.color = new Color(1f, 0.35f, 0.35f); }
        else { moodText.text = "NEUTRAL"; moodText.color = new Color(0.85f, 0.85f, 0.85f); }

        // ---- scoreboard
        string[] addr = { "/sectionA/level", "/sectionB/level", "/sectionC/level", "/sectionD/level" };
        float total = 0f;
        float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.1f, energyMemory));
        for (int i = 0; i < 4; i++)
        {
            energy[i] += (Mathf.Clamp01(rx.Get(addr[i], 0f)) - energy[i]) * k;
            total += energy[i];
        }
        int leader = -1;
        float best = 0f;
        for (int i = 0; i < 4; i++)
        {
            raw[i] = total > 0.01f ? energy[i] / total : 0.25f;
            if (raw[i] > best) { best = raw[i]; leader = i; }
        }
        if (best < leadThreshold) leader = -1;

        float s = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, barSmoothing));
        for (int i = 0; i < 4; i++)
        {
            shown[i] += (raw[i] - shown[i]) * s;
            float w = Mathf.Clamp01(shown[i] * barScale) * TrackW;
            fills[i].rectTransform.sizeDelta = new Vector2(Mathf.Max(4f, w), 30f);
            pcts[i].text = Mathf.RoundToInt(shown[i] * 100f) + "%";
            bool lead = i == leader;
            leads[i].enabled = lead;
            outlines[i].effectDistance = lead ? new Vector2(4f, 4f) : new Vector2(1f, 1f);
            outlines[i].effectColor = lead ? Color.white : new Color(0f, 0f, 0f, 0.5f);
        }

        // ---- shockwave callout (rising edge of peak through 0.8)
        float peak = rx.Get("/crowd/peak", 0f);
        if (showShockwaveCallout && peak >= 0.8f && lastPeak < 0.8f) calloutT = 1f;
        lastPeak = peak;
        calloutT = Mathf.Max(0f, calloutT - dt);
        calloutGO.SetActive(calloutT > 0f);
        if (calloutT > 0f) SetAlpha(calloutText, Mathf.Clamp01(calloutT * 3f));
    }

    void SetHudVisible(bool v)
    {
        hudVisible = v;
        root.SetActive(v);
    }

    // =====================================================================  UI construction

    void BuildUi()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        root = new GameObject("Amplify_HUD");
        root.transform.SetParent(transform, false);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // lower-third plate, bottom left
        var panel = NewRect("Panel", root.transform, new Vector2(0f, 0f), new Vector2(40f, 40f), new Vector2(PanelW, PanelH));
        var plate = panel.gameObject.AddComponent<Image>();
        plate.color = new Color(0f, 0f, 0f, 0.55f);
        plate.raycastTarget = false;

        phaseText = NewText("Phase", panel, 20f, 6f, 420f, 56f, 48, TextAnchor.MiddleLeft, Color.white);
        phaseText.fontStyle = FontStyle.Bold;
        phaseText.text = "";
        moodText = NewText("Mood", panel, 460f, 10f, 280f, 48f, 32, TextAnchor.MiddleRight, Color.white);
        moodText.fontStyle = FontStyle.Bold;

        for (int i = 0; i < 4; i++)
        {
            float y = 66f + i * RowH;
            NewText("Label" + Letters[i], panel, 20f, y, 40f, 40f, TextSize, TextAnchor.MiddleLeft, Tints[i]).text = Letters[i];

            var track = NewRect("Track" + Letters[i], panel, new Vector2(TrackX, -(y + 5f)), new Vector2(TrackX, -(y + 5f)), new Vector2(TrackW, 30f), true);
            var tImg = track.gameObject.AddComponent<Image>();
            tImg.color = new Color(1f, 1f, 1f, 0.10f);
            tImg.raycastTarget = false;

            var fill = NewRect("Fill" + Letters[i], panel, new Vector2(TrackX, -(y + 5f)), new Vector2(TrackX, -(y + 5f)), new Vector2(100f, 30f), true);
            fills[i] = fill.gameObject.AddComponent<Image>();
            fills[i].color = Tints[i];
            fills[i].raycastTarget = false;
            outlines[i] = fill.gameObject.AddComponent<Outline>();

            pcts[i] = NewText("Pct" + Letters[i], panel, TrackX + TrackW + 12f, y, 80f, 40f, TextSize, TextAnchor.MiddleLeft, Color.white);
            leads[i] = NewText("Lead" + Letters[i], panel, TrackX + TrackW + 92f, y, 100f, 40f, TextSize, TextAnchor.MiddleLeft, Color.white);
            leads[i].text = "LEAD";
            leads[i].fontStyle = FontStyle.Bold;
            leads[i].enabled = false;
        }

        // SHOCKWAVE callout, top centre
        var co = NewRect("Callout", root.transform, new Vector2(0.5f, 1f), new Vector2(0f, -80f), new Vector2(700f, 70f), false, new Vector2(0.5f, 1f));
        calloutGO = co.gameObject;
        calloutText = calloutGO.AddComponent<Text>();
        ConfigText(calloutText, 56, TextAnchor.MiddleCenter, Color.white);
        calloutText.fontStyle = FontStyle.Bold;
        calloutText.text = "SHOCKWAVE";
        calloutGO.SetActive(false);

        // NO OSC warning, top left
        var no = NewRect("NoOsc", root.transform, new Vector2(0f, 1f), new Vector2(40f, -40f), new Vector2(240f, 40f), false, new Vector2(0f, 1f));
        noOscGO = no.gameObject;
        var dot = NewRect("Dot", no, new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(22f, 22f), false, new Vector2(0f, 0.5f));
        var dotImg = dot.gameObject.AddComponent<Image>();
        dotImg.color = new Color(1f, 0.15f, 0.15f);
        dotImg.raycastTarget = false;
        var noT = NewRect("Text", no, new Vector2(0f, 0.5f), new Vector2(32f, 0f), new Vector2(200f, 40f), false, new Vector2(0f, 0.5f));
        var nt = noT.gameObject.AddComponent<Text>();
        ConfigText(nt, TextSize, TextAnchor.MiddleLeft, new Color(1f, 0.4f, 0.4f));
        nt.text = "NO OSC";

        // Energy Cam picture-in-picture, top right
        if (energyCamFeed == null)
        {
            foreach (var cam in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                if (cam.name == "Arena Energy Cam" && cam.targetTexture != null) { energyCamFeed = cam.targetTexture; break; }
        }
        if (energyCamFeed != null)
        {
            var pip = NewRect("Pip", root.transform, new Vector2(1f, 1f), new Vector2(-40f, -40f), new Vector2(480f, 270f), false, new Vector2(1f, 1f));
            pipGO = pip.gameObject;
            var pipImg = pipGO.AddComponent<RawImage>();
            pipImg.texture = energyCamFeed;
            pipImg.raycastTarget = false;
            pipGO.SetActive(startWithPip);
        }
    }

    // anchor/pivot helpers. Panel children use top-left anchoring; root children pass explicit anchors.

    // Panel itself: anchored bottom-left.
    RectTransform NewRect(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = anchor;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }

    // General: topLeftOfParent = true anchors to the parent's top-left with pivot top-left (pos is x, -y).
    RectTransform NewRect(string name, Transform parent, Vector2 anchorOrPos, Vector2 posOrSize, Vector2 size, bool topLeftOfParent, Vector2? pivot = null)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = go.GetComponent<RectTransform>();
        rt.SetParent(parent, false);
        if (topLeftOfParent)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = anchorOrPos;
            rt.sizeDelta = size;
        }
        else
        {
            rt.anchorMin = rt.anchorMax = anchorOrPos;
            rt.pivot = pivot ?? anchorOrPos;
            rt.anchoredPosition = posOrSize;
            rt.sizeDelta = size;
        }
        return rt;
    }

    // Text placed inside the panel by top-left offset (x right, y down).
    Text NewText(string name, RectTransform parent, float x, float y, float w, float h, int size, TextAnchor align, Color col)
    {
        var rt = NewRect(name, parent, new Vector2(x, -y), Vector2.zero, new Vector2(w, h), true);
        var t = rt.gameObject.AddComponent<Text>();
        ConfigText(t, size, align, col);
        return t;
    }

    void ConfigText(Text t, int size, TextAnchor align, Color col)
    {
        t.font = font;
        t.fontSize = size;
        t.alignment = align;
        t.color = col;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
    }

    static void SetAlpha(Graphic g, float a)
    {
        var c = g.color;
        c.a = a;
        g.color = c;
    }
}
