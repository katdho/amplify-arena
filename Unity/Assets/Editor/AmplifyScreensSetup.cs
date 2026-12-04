#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// Menu: AMPLIFY > 4. Add Sandbox Screens and Ring Figures   (re-runnable; also called by step 2)
///
/// Replaces the single-feed jumbotron with a centre-hung board whose four faces each carry three panels,
/// so every seat sees all three without blind spots:
///   LEFT    Screen_Info     phase, break clock, giant 20-second countdown, host prompt caption, winner
///   CENTRE  OverviewFeed    "Arena Overview Cam": bird's-eye orbit of the whole bowl
///   RIGHT   Screen_Energy   "Arena Energy Cam" on the leading section + the four section meters
/// Also adds the overview camera, points the Energy Cam at the crowd (EnergyCamDirector),
/// the AmplifyScreenGraphics component that draws the left/right panels, and placeholder figures in the ring.
/// </summary>
public static class AmplifyScreensSetup
{
    const string RootName = "Amplify_Arena";
    const string ScreensName = "Amplify_Screens";
    const string FiguresName = "Amplify_RingFigures";
    const string MatDir = "Assets/Amplify/Materials";
    const string GenDir = "Assets/Amplify/Generated";

    // centre-hung board
    const float JY = 12.8f;           // board centre height
    const float Half = 7.15f;         // half width of the (square) board
    const float BoardH = 3.7f;
    const float SideW = 4.0f, SideH = 2.25f, MainW = 5.6f, MainH = 3.15f, Gap = 0.15f;

    static readonly string[] OldJumbotron =
        { "Jumbotron_Frame", "Jumbotron_Underside", "Screen_NegZ", "Screen_PosZ", "Screen_PosX", "Screen_NegX", "Hanger" };

    [MenuItem("AMPLIFY/4. Add Sandbox Screens and Ring Figures")]
    public static void Run()
    {
        var root = GameObject.Find(RootName);
        if (root == null) { Warn("Run  AMPLIFY > 1. Build Arena Scene  first."); return; }
        var ctrl = root.transform.Find("Amplify_Controller");
        var driver = ctrl != null ? ctrl.GetComponent<ArenaVisualDriver>() : null;
        var receiver = ctrl != null ? ctrl.GetComponent<CrowdOscReceiver>() : null;
        if (driver == null || receiver == null) { Warn("Amplify_Controller was not found. Re-run step 1."); return; }
        if (Shader.Find("Universal Render Pipeline/Lit") == null) { Warn("URP shaders not found."); return; }

        var surf = new List<Renderer>();
        if (driver.surfaces != null) foreach (var r in driver.surfaces) if (r != null) surf.Add(r);

        Build(root.transform, receiver, surf);

        driver.surfaces = surf.ToArray();
        EditorUtility.SetDirty(driver);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        Debug.Log("[AMPLIFY] Sandbox screens, overview cam, energy cam director and ring figures added. Save the scene.");
    }

    /// <summary>Builds everything under the arena root. Adds its glowing trim to 'surfaces'.</summary>
    public static void Build(Transform root, CrowdOscReceiver receiver, List<Renderer> surfaces)
    {
        EnsureFolder(MatDir);
        EnsureFolder(GenDir);

        // ---- remove the old single-feed jumbotron and any previous run
        var dress = root.Find("Amplify_Dressing");
        if (dress != null)
        {
            var kill = new List<GameObject>();
            foreach (Transform c in dress) if (System.Array.IndexOf(OldJumbotron, c.name) >= 0) kill.Add(c.gameObject);
            foreach (var g in kill) Object.DestroyImmediate(g);
        }
        foreach (var n in new[] { ScreensName, FiguresName })
        {
            var old = root.Find(n);
            if (old != null) Object.DestroyImmediate(old.gameObject);
        }
        surfaces.RemoveAll(r => r == null);

        var screens = new GameObject(ScreensName).transform;
        screens.SetParent(root, false);
        Undo.RegisterCreatedObjectUndo(screens.gameObject, "AMPLIFY screens");
        Transform ring = root.Find("Ring");

        // ---- render textures
        var infoRT = MakeRT("Screen_Info", 1280, 720, 24);
        var energyRT = MakeRT("Screen_Energy", 1280, 720, 24);
        var overviewRT = MakeRT("OverviewFeed", 1920, 1080, 24);

        // ---- Arena Overview Cam (centre panel): bird's-eye orbit of the whole bowl.
        // Kept below the board's sight line (height/radius < 1.46) so the board never blocks the ring.
        var ovGO = new GameObject("Arena Overview Cam");
        ovGO.transform.SetParent(screens, false);
        var ov = ovGO.AddComponent<Camera>();
        ov.targetTexture = overviewRT;
        ov.fieldOfView = 60f;
        ov.farClipPlane = 300f;
        ov.clearFlags = CameraClearFlags.SolidColor;
        ov.backgroundColor = Color.black;
        ov.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        var orbit = ovGO.AddComponent<OrbitCamera>();
        orbit.target = ring;
        orbit.radius = 30f; orbit.height = 34f; orbit.lookHeight = 0f; orbit.degreesPerSecond = 6f; orbit.startAngle = 180f;
        orbit.closeRadius = 12f; orbit.closeHeight = 5f; orbit.closeLookHeight = 1.6f; orbit.closeDegreesPerSecond = 14f;

        // ---- Arena Energy Cam (right panel): reuse the dressing's camera, or make one
        Camera energyCam = null;
        foreach (var c in root.GetComponentsInChildren<Camera>(true))
            if (c.name == "Arena Energy Cam") { energyCam = c; break; }
        if (energyCam == null)
        {
            var feed = MakeRT("EnergyCamFeed", 1280, 720, 24);
            var ecGO = new GameObject("Arena Energy Cam");
            ecGO.transform.SetParent(screens, false);
            energyCam = ecGO.AddComponent<Camera>();
            energyCam.targetTexture = feed;
            energyCam.clearFlags = CameraClearFlags.SolidColor;
            energyCam.backgroundColor = Color.black;
            energyCam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        }
        energyCam.fieldOfView = 42f;
        var oldOrbit = energyCam.GetComponent<OrbitCamera>();
        if (oldOrbit != null) oldOrbit.enabled = false;
        var director = energyCam.GetComponent<EnergyCamDirector>();
        if (director == null) director = energyCam.gameObject.AddComponent<EnergyCamDirector>();
        director.rx = receiver;
        EditorUtility.SetDirty(director);

        // ---- materials
        Material frame = MakeLit("Dress_ScreenFrame", new Color(0.03f, 0.03f, 0.04f), Color.black, false);
        Material truss = MakeLit("Dress_Truss", new Color(0.07f, 0.07f, 0.08f), Color.black, false);
        Material led = MakeLit("Dress_LED", new Color(0.05f, 0.05f, 0.06f), Color.white, true);
        Material infoMat = ScreenMat("Screen_Info", infoRT);
        Material ovMat = ScreenMat("Screen_Overview", overviewRT);
        Material energyMat = ScreenMat("Screen_Energy", energyRT);

        // ---- the board
        var board = new GameObject("CenterHung").transform;
        board.SetParent(screens, false);
        Prim(PrimitiveType.Cube, "Board_Frame", board, new Vector3(0, JY, 0), new Vector3(Half * 2f, BoardH, Half * 2f), Quaternion.identity, frame);
        surfaces.Add(Led("Board_Underside", board, new Vector3(0, JY - BoardH * 0.5f - 0.05f, 0), new Vector3(Half * 2f - 0.4f, 0.1f, Half * 2f - 0.4f), Quaternion.identity, led));

        // yaw 0 faces -Z; the visible side of a Quad is local -Z, local +X is the viewer's right
        var faces = new[] { (0f, Vector3.back), (180f, Vector3.forward), (-90f, Vector3.right), (90f, Vector3.left) };
        float sideX = MainW * 0.5f + Gap + SideW * 0.5f;
        for (int k = 0; k < faces.Length; k++)
        {
            var face = new GameObject("Face_" + k).transform;
            face.SetParent(board, false);
            face.localPosition = new Vector3(0, JY, 0) + faces[k].Item2 * (Half + 0.02f);
            face.localRotation = Quaternion.Euler(0, faces[k].Item1, 0);
            Quad("Panel_Info_" + k, face, new Vector3(-sideX, 0, 0), new Vector3(SideW, SideH, 1), infoMat);
            Quad("Panel_Overview_" + k, face, Vector3.zero, new Vector3(MainW, MainH, 1), ovMat);
            Quad("Panel_Energy_" + k, face, new Vector3(sideX, 0, 0), new Vector3(SideW, SideH, 1), energyMat);
            surfaces.Add(Led("Face_LED_" + k, face, new Vector3(0, -BoardH * 0.5f + 0.08f, -0.02f), new Vector3(Half * 2f - 0.2f, 0.08f, 0.04f), Quaternion.identity, led));
        }
        foreach (float sx in new[] { -6f, 6f })
            foreach (float sz in new[] { -6f, 6f })
                Prim(PrimitiveType.Cylinder, "Hanger", board, new Vector3(sx, 15.3f, sz), new Vector3(0.06f, 0.7f, 0.06f), Quaternion.identity, truss);

        // ---- graphics for the left / right panels
        var gfx = screens.gameObject.AddComponent<AmplifyScreenGraphics>();
        gfx.rx = receiver;
        gfx.energyCam = director;
        gfx.infoTexture = infoRT;
        gfx.energyTexture = energyRT;
        gfx.energyCamFeed = energyCam.targetTexture;
        EditorUtility.SetDirty(gfx);

        BuildFigures(root, receiver);
    }

    // ------------------------------------------------------------------ ring figures

    static void BuildFigures(Transform root, CrowdOscReceiver receiver)
    {
        var figs = new GameObject(FiguresName).transform;
        figs.SetParent(root, false);
        Undo.RegisterCreatedObjectUndo(figs.gameObject, "AMPLIFY figures");

        // light warm body with a little self-illumination (below the 0.9 bloom threshold) so the figures
        // read in the dark arena without glowing; trunks stay red / blue, the host is off-white with red trim
        Material body = MakeLit("Fig_Body", new Color(0.85f, 0.66f, 0.52f), new Color(0.28f, 0.2f, 0.15f), true);
        Material host = MakeLit("Fig_Host", new Color(0.92f, 0.92f, 0.9f), new Color(0.35f, 0.35f, 0.34f), true);
        Material hostTrim = MakeLit("Fig_HostTrim", new Color(0.4f, 0.02f, 0.04f), new Color(1.6f, 0.1f, 0.15f), true);
        Material redT = MakeLit("Fig_WrestlerA", new Color(0.3f, 0.02f, 0.03f), new Color(2.2f, 0.15f, 0.2f), true);
        Material blueT = MakeLit("Fig_WrestlerB", new Color(0.02f, 0.06f, 0.3f), new Color(0.1f, 0.5f, 2.2f), true);

        var rf = figs.gameObject.AddComponent<RingFigures>();
        rf.rx = receiver;
        rf.host = Figure("Host", figs, host, hostTrim, new Vector3(0f, -0.9f, -0.6f), true, 0.9f);
        rf.wrestlerA = Figure("Wrestler_A", figs, body, redT, new Vector3(-1.1f, 1.3f, 0f), false, 1.15f);
        rf.wrestlerB = Figure("Wrestler_B", figs, body, blueT, new Vector3(1.1f, 1.3f, 0f), false, 1.15f);
        EditorUtility.SetDirty(rf);
    }

    // feet at the transform's origin, facing +Z
    static Transform Figure(string name, Transform parent, Material bodyMat, Material trim, Vector3 pos, bool mic, float bulk)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = pos;
        Prim(PrimitiveType.Capsule, "Body", t, new Vector3(0, 0.8f, 0), new Vector3(0.5f * bulk, 0.8f, 0.38f * bulk), Quaternion.identity, bodyMat);
        Prim(PrimitiveType.Sphere, "Head", t, new Vector3(0, 1.78f, 0), Vector3.one * 0.3f, Quaternion.identity, bodyMat);
        Prim(PrimitiveType.Cube, "Trim", t, new Vector3(0, 0.95f, 0), new Vector3(0.52f * bulk, 0.14f, 0.4f * bulk), Quaternion.identity, trim);
        Prim(PrimitiveType.Cube, "Chest", t, new Vector3(0, 1.3f, 0.17f * bulk), new Vector3(0.28f, 0.22f, 0.06f), Quaternion.identity, trim);   // shows which way they face
        if (mic)
            Prim(PrimitiveType.Cylinder, "Mic", t, new Vector3(0.2f, 1.6f, 0.22f), new Vector3(0.05f, 0.1f, 0.05f), Quaternion.Euler(60, 0, 0), trim);
        return t;
    }

    // ------------------------------------------------------------------ helpers

    static void Warn(string msg) { EditorUtility.DisplayDialog("AMPLIFY", msg, "OK"); }

    static RenderTexture MakeRT(string name, int w, int h, int depth)
    {
        string path = GenDir + "/" + name + ".renderTexture";
        var rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
        if (rt == null)
        {
            rt = new RenderTexture(w, h, depth) { name = name, useMipMap = false, wrapMode = TextureWrapMode.Clamp };
            AssetDatabase.CreateAsset(rt, path);
        }
        return rt;
    }

    static Material ScreenMat(string name, Texture tex)
    {
        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        var m = LoadOrCreate(name, unlit != null ? unlit : Shader.Find("Universal Render Pipeline/Lit"));
        m.SetTexture("_BaseMap", tex);
        m.SetColor("_BaseColor", new Color(1.15f, 1.15f, 1.15f, 1f));
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material LoadOrCreate(string name, Shader shader)
    {
        string path = MatDir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
        else if (m.shader != shader) m.shader = shader;
        return m;
    }

    static Material MakeLit(string name, Color baseColor, Color emission, bool emissive)
    {
        var m = LoadOrCreate(name, Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", baseColor);
        m.SetFloat("_Smoothness", 0.25f);
        m.SetFloat("_Metallic", 0f);
        if (emissive)
        {
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            m.SetColor("_EmissionColor", emission);
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    static Renderer Led(string name, Transform parent, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
    {
        return Prim(PrimitiveType.Cube, name, parent, pos, scale, rot, mat).GetComponent<Renderer>();
    }

    static void Quad(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        Prim(PrimitiveType.Quad, name, parent, pos, scale, Quaternion.identity, mat);
    }

    static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col != null) Object.DestroyImmediate(col);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = rot;
        go.transform.localScale = scale;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
#endif
