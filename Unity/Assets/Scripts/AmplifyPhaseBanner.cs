using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Top-left corner label for the demo video: says plainly which PHASE the show is in, in BOTH views.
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
    public Vector2 margin = new Vector2(28f, 28f);

    const float W = 720f;
    static readonly string[] Steps = { "IN", "CHALLENGE", "AMBIENT", "COUNTDOWN", "OUT" };

    GameObject root;
    Image headBg, dot, subBg, descBg;
    Text headText, subText, descText;
    readonly Image[] stepBars = new Image[5];
    readonly Text[] stepLabels = new Text[5];
    GameObject stepRow;
    RectTransform headRT;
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
        headRT.sizeDelta = new Vector2(headW, headRT.sizeDelta.y);   // LIVE / FINALE: a compact tag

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
        var rootRT = root.GetComponent<RectTransform>();

        var box = Rect("Banner", rootRT, margin.x, margin.y, W, 220f);

        headBg = Img("Head", box, 0f, 0f, W, 72f, AmplifyShow.Red);
        headRT = headBg.rectTransform;
        headRT.pivot = new Vector2(0f, 1f);
        dot = Img("Dot", headRT, 20f, 18f, 34f, 34f, AmplifyShow.Red);
        dot.sprite = Disc();
        headText = Txt("Text", headRT, 22f, 0f, W - 30f, 72f, 50);

        subBg = Img("Sub", box, 0f, 72f, W, 50f, new Color(0f, 0f, 0f, 0.8f));
        subText = Txt("Text", subBg.rectTransform, 22f, 0f, W - 30f, 50f, 34);
        descBg = Img("Desc", box, 0f, 122f, W, 40f, new Color(0f, 0f, 0f, 0.65f));
        descText = Txt("Text", descBg.rectTransform, 22f, 0f, W - 30f, 40f, 24);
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
