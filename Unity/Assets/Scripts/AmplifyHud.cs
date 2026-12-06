using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// BROADCAST view graphics (what the at-home / streaming audience sees on top of the camera cut).
/// Fans in the arena never see this: their version is on the jumbotron (AmplifyScreenGraphics).
/// Builds its own canvas at runtime (nothing to lay out by hand):
///   - phase label   LIVE / BREAK IN / CHALLENGE / AMBIENT / COUNTDOWN / RETURN / FINALE + break clock
///   - mood tag      BABYFACE / HEEL / NEUTRAL                from /crowd/mood
///   - scoreboard    sections A-D share of crowd energy (/sectionX/score), leader / winner marked
///   - countdown     big T-0:20 number, top centre;  winner banner during RETURN
///   - SHOCKWAVE callout, Arena Energy Cam picture-in-picture (alternate view), NO OSC warning.
/// Keys (Game view must have focus):  O = hide / show the HUD (overlay),  P = Energy Cam picture-in-picture.
/// AmplifyCameraRig hides the HUD in Arena view (Q).
/// Uses legacy UI Text, so no TextMeshPro import is needed.
///
/// Scoreboard: uses /sectionX/score from TouchDesigner (break total during the break, last 8 s otherwise).
/// If an older TouchDesigner network does not send scores, it falls back to its own 8 s leaky energy.
/// </summary>
public class AmplifyHud : MonoBehaviour
{
    [Header("Inputs (empty = found automatically)")]
    public CrowdOscReceiver rx;
    [Tooltip("Optional. EnergyCamFeed render texture. Empty = taken from the 'Arena Energy Cam' camera.")]
    public RenderTexture energyCamFeed;

    [Header("Keys")]
    public char toggleHudKey = 'O';
    public char togglePipKey = 'P';

    [Header("Look")]
    public bool showShockwaveCallout = true;

    [Header("What the overlay shows (the board already shows scores, timers, countdown and winner)")]
    [Tooltip("Section scoreboard + phase label, bottom right.")]
    public bool showScoreboard = false;
    [Tooltip("Arena Energy Cam picture-in-picture, top right.")]
    public bool showEnergyCamPip = false;
    [Tooltip("SHOCKWAVE text when a wave fires (the ring of light already shows it).")]
    public bool showShockwaveText = false;
    [Tooltip("Big floating countdown number.")]
    public bool showCountdownNumber = false;
    [Tooltip("SECTION X WINS banner.")]
    public bool showWinnerBanner = false;
    public bool startWithPip = false;
    [Tooltip("Bar length = share x this. 2 means a 50% share fills the bar.")]
    public float barScale = 2f;
    public float barSmoothing = 0.25f;
    [Tooltip("A section only counts as leading above this share (0.25 = perfectly even).")]
    public float leadThreshold = 0.28f;
    [Tooltip("Leaky energy time constant per section, seconds (fallback when no scores are sent).")]
    public float energyMemory = 8f;
    [Tooltip("Show the Arena Energy Cam picture-in-picture automatically during the break.")]
    public bool autoPipInBreak = true;

    static readonly string[] Letters = AmplifyShow.Letters;
    static readonly Color[] Tints = AmplifyShow.Tints;

    const float PanelW = 760f, PanelH = 260f, TrackX = 64f, TrackW = 520f, RowH = 46f;
    const int TextSize = 28;

    Font font;
    GameObject root, calloutGO, pipGO, countGO, winGO;
    Text phaseText, moodText, calloutText, clockText, countText, winText;
    bool pipManual;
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
    CanvasGroup pipGroup;
    GameObject panelGO;
    RectTransform pipRT;
    bool pipWanted;
    float pipAlpha;
    float lastPeak, calloutT;
    bool hudVisible = true;

    void Start()
    {
        if (rx == null) rx = FindAnyObjectByType<CrowdOscReceiver>();
        BuildUi();
    }

    public bool HudVisible => hudVisible;

    void Update()
    {
        if (rx == null || root == null) return;

        if (char.ToUpperInvariant(toggleHudKey) == 'H') toggleHudKey = 'O';   // old scenes: H clashed with TouchDesigner
        if (AmplifyKeys.Down(toggleHudKey)) SetHudVisible(!hudVisible);
        if (AmplifyKeys.Down(togglePipKey) && pipGO != null) { pipManual = true; pipWanted = !pipWanted; }
        if (panelGO != null && panelGO.activeSelf != showScoreboard) panelGO.SetActive(showScoreboard);

        float dt = Time.unscaledDeltaTime;

        noOscGO.SetActive(!rx.receivingOsc);

        // ---- phase label (fades in whenever the stage changes)
        int stage = AmplifyShow.Stage(rx);
        int winner = AmplifyShow.Winner(rx);
        if (stage != lastStage)
        {
            if (autoPipInBreak && !pipManual && pipGO != null)
                pipWanted = showEnergyCamPip && (AmplifyShow.InBreak(stage) || stage == AmplifyShow.Return);
            lastStage = stage;
            phaseText.text = AmplifyShow.StageNames[stage];
            phaseAlpha = 0f;
        }
        float rem = AmplifyShow.Remaining(rx);
        clockText.text = AmplifyShow.InBreak(stage) ? AmplifyShow.Clock(AmplifyShow.PhaseRemaining(rx)) : "";   // time left in this phase
        countGO.SetActive(showCountdownNumber && stage == AmplifyShow.Countdown);
        if (stage == AmplifyShow.Countdown)
        {
            int n = Mathf.CeilToInt(rem);
            countText.text = n.ToString();
            countText.color = n <= 5 ? AmplifyShow.Red : Color.white;
            float pop = 1f + 0.3f * Mathf.Pow(rem - Mathf.Floor(rem), 3f);
            countText.rectTransform.localScale = new Vector3(pop, pop, 1f);
        }
        winGO.SetActive(showWinnerBanner && stage == AmplifyShow.Return && winner >= 0);
        if (winner >= 0)
        {
            winText.text = "SECTION " + Letters[winner] + " WINS THE ARENA";
            winText.color = Color.Lerp(Color.white, Tints[winner], 0.7f);
        }
        // picture-in-picture eases in / out (fade + short slide) instead of popping
        if (pipGroup != null)
        {
            pipAlpha = Mathf.MoveTowards(pipAlpha, pipWanted ? 1f : 0f, dt / 0.5f);
            float e = Mathf.SmoothStep(0f, 1f, pipAlpha);
            pipGroup.alpha = e;
            pipRT.anchoredPosition = new Vector2(-40f + (1f - e) * 60f, -40f);
            pipGO.SetActive(pipAlpha > 0.001f);
        }

        phaseAlpha = Mathf.MoveTowards(phaseAlpha, 1f, dt / 0.3f);
        SetAlpha(phaseText, phaseAlpha);

        // ---- mood tag (the word carries the meaning, colour is only a hint)
        float mood = rx.Get("/crowd/mood", 0.5f);
        if (mood > 0.65f) { moodText.text = "BABYFACE"; moodText.color = new Color(1f, 0.85f, 0.35f); }
        else if (mood < 0.35f) { moodText.text = "HEEL"; moodText.color = new Color(1f, 0.35f, 0.35f); }
        else { moodText.text = "NEUTRAL"; moodText.color = new Color(0.85f, 0.85f, 0.85f); }

        // ---- scoreboard
        bool haveScores = rx.Has(AmplifyShow.ScoreAddr[0]);
        float total = 0f;
        float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.1f, energyMemory));
        for (int i = 0; i < 4; i++)
        {
            energy[i] += (Mathf.Clamp01(rx.Get(AmplifyShow.LevelAddr[i], 0f)) - energy[i]) * k;
            total += energy[i];
        }
        int leader = -1;
        float best = 0f;
        for (int i = 0; i < 4; i++)
        {
            raw[i] = haveScores ? rx.Get(AmplifyShow.ScoreAddr[i]) : (total > 0.01f ? energy[i] / total : 0.25f);
            if (raw[i] > best) { best = raw[i]; leader = i; }
        }
        if (best < leadThreshold) leader = -1;
        bool showWin = stage == AmplifyShow.Return && winner >= 0;
        if (showWin) leader = winner;

        float s = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, barSmoothing));
        for (int i = 0; i < 4; i++)
        {
            shown[i] += (raw[i] - shown[i]) * s;
            float w = Mathf.Clamp01(shown[i] * barScale) * TrackW;
            fills[i].rectTransform.sizeDelta = new Vector2(Mathf.Max(4f, w), 30f);
            pcts[i].text = Mathf.RoundToInt(shown[i] * 100f) + "%";
            bool lead = i == leader;
            leads[i].enabled = lead;
            leads[i].text = showWin ? "WIN" : "LEAD";
            outlines[i].effectDistance = lead ? new Vector2(4f, 4f) : new Vector2(1f, 1f);
            outlines[i].effectColor = lead ? Color.white : new Color(0f, 0f, 0f, 0.5f);
        }

        // ---- shockwave callout (rising edge of peak through 0.8)
        float peak = rx.Get("/crowd/peak", 0f);
        if (showShockwaveCallout && showShockwaveText && peak >= 0.8f && lastPeak < 0.8f) calloutT = 1f;
        lastPeak = peak;
        calloutT = Mathf.Max(0f, calloutT - dt);
        calloutGO.SetActive(calloutT > 0f);
        if (calloutT > 0f) SetAlpha(calloutText, Mathf.Clamp01(calloutT * 3f));
    }

    public void SetHudVisible(bool v)
    {
        hudVisible = v;
        if (root != null) root.SetActive(v);
    }

    // =====================================================================  UI construction

    void BuildUi()
    {
        font = AmplifyShow.DisplayFont();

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
        // bottom-RIGHT at 75% size, so it stays clear of the phase banner at the bottom centre
        var panel = NewRect("Panel", root.transform, new Vector2(1f, 0f), new Vector2(-30f, 30f), new Vector2(PanelW, PanelH));
        panelGO = panel.gameObject;
        panelGO.SetActive(showScoreboard);
        panel.localScale = new Vector3(0.75f, 0.75f, 1f);
        var plate = panel.gameObject.AddComponent<Image>();
        plate.color = new Color(0f, 0f, 0f, 0.55f);
        plate.raycastTarget = false;

        phaseText = NewText("Phase", panel, 20f, 6f, 360f, 56f, 48, TextAnchor.MiddleLeft, Color.white);
        phaseText.text = "";
        clockText = NewText("Clock", panel, 380f, 6f, 160f, 56f, 48, TextAnchor.MiddleLeft, AmplifyShow.Red);
        moodText = NewText("Mood", panel, 560f, 10f, 180f, 48f, 32, TextAnchor.MiddleRight, Color.white);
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

        // countdown number, top centre (under the callout)
        var cd = NewRect("Countdown", root.transform, new Vector2(0.5f, 1f), new Vector2(0f, -280f), new Vector2(400f, 220f), false, new Vector2(0.5f, 1f));
        countGO = cd.gameObject;
        countText = countGO.AddComponent<Text>();
        ConfigText(countText, 200, TextAnchor.MiddleCenter, Color.white);
        countText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        countGO.AddComponent<Outline>().effectDistance = new Vector2(4f, -4f);
        countGO.SetActive(false);

        // winner banner, centre
        var wb = NewRect("WinBanner", root.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, 120f), new Vector2(1400f, 130f), false, new Vector2(0.5f, 0.5f));
        winGO = wb.gameObject;
        var wbImg = winGO.AddComponent<Image>();
        wbImg.color = new Color(0f, 0f, 0f, 0.7f);
        wbImg.raycastTarget = false;
        var wt = NewRect("Text", wb, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1400f, 130f), false, new Vector2(0.5f, 0.5f));
        winText = wt.gameObject.AddComponent<Text>();
        ConfigText(winText, 88, TextAnchor.MiddleCenter, Color.white);
        winGO.SetActive(false);

        // NO OSC warning, top left
        var no = NewRect("NoOsc", root.transform, new Vector2(0f, 1f), new Vector2(40f, -40f),
            new Vector2(240f, 40f), false, new Vector2(0f, 1f));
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
            foreach (var cam in FindObjectsByType<Camera>())
                if (cam.name == "Arena Energy Cam" && cam.targetTexture != null) { energyCamFeed = cam.targetTexture; break; }
        }
        if (energyCamFeed != null)
        {
            var pip = NewRect("Pip", root.transform, new Vector2(1f, 1f), new Vector2(-40f, -40f), new Vector2(480f, 270f), false, new Vector2(1f, 1f));
            pipGO = pip.gameObject;
            var pipImg = pipGO.AddComponent<RawImage>();
            pipImg.texture = energyCamFeed;
            pipImg.raycastTarget = false;
            var tag = NewRect("Tag", pip, new Vector2(0f, 1f), new Vector2(10f, -10f), new Vector2(300f, 40f), false, new Vector2(0f, 1f));
            var tagImg = tag.gameObject.AddComponent<Image>();
            tagImg.color = AmplifyShow.Red;
            tagImg.raycastTarget = false;
            var tagT = NewRect("Text", tag, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(290f, 40f), false, new Vector2(0f, 0.5f));
            var tt = tagT.gameObject.AddComponent<Text>();
            ConfigText(tt, 28, TextAnchor.MiddleLeft, Color.white);
            tt.text = "ARENA ENERGY CAM";
            pipGroup = pipGO.AddComponent<CanvasGroup>();
            pipRT = pip;
            pipWanted = startWithPip && showEnergyCamPip;
            pipAlpha = pipWanted ? 1f : 0f;
            pipGroup.alpha = pipAlpha;
            pipGO.SetActive(pipWanted);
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
