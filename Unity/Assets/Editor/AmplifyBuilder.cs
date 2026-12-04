
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

public static class AmplifyBuilder
{
    const string RootName = "Amplify_Arena";
    const string MatDir = "Assets/Amplify/Materials";
    const string GenDir = "Assets/Amplify/Generated";

    // ------------------------------------------------------------------ menu items

    [MenuItem("AMPLIFY/1. Build Arena Scene")]
    public static void Build()
    {
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null)
        {
            EditorUtility.DisplayDialog("AMPLIFY",
                "The URP Lit shader was not found.\nCreate the project from the 'Universal 3D' template.", "OK");
            return;
        }

        var old = GameObject.Find(RootName);
        if (old != null) Object.DestroyImmediate(old);

        EnsureFolder(MatDir);
        EnsureFolder(GenDir);

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build AMPLIFY");

        // ---------------- materials ----------------
        Material dark = MakeMat("Arena_Dark", new Color(0.04f, 0.04f, 0.05f), Color.black, false);
        Material seat = MakeMat("Arena_Seats", new Color(0.07f, 0.07f, 0.09f), Color.black, false);
        Material rope = MakeMat("Arena_Rope", new Color(0.3f, 0.02f, 0.02f), new Color(1.5f, 0.1f, 0.1f), true);
        Material apron = MakeMat("Arena_Apron", new Color(0.05f, 0.05f, 0.05f), new Color(1.0f, 0.8f, 0.3f), true);
        Material ramp = MakeMat("Arena_Ramp", new Color(0.05f, 0.05f, 0.06f), new Color(0.3f, 0.6f, 1.0f), true);
        Material stage = MakeMat("Arena_Stage", new Color(0.05f, 0.05f, 0.06f), new Color(0.8f, 0.8f, 1.0f), true);
        Material screen = MakeMat("Arena_Screen", new Color(0.05f, 0.05f, 0.06f), new Color(0.6f, 0.4f, 1.0f), true);
        Material ribbon = MakeMat("Arena_Ribbon", new Color(0.05f, 0.05f, 0.06f), new Color(1.0f, 1.0f, 1.0f), true);
        Material shock = MakeMat("Arena_Shock", new Color(0.0f, 0.0f, 0.0f), new Color(2f, 2f, 2f), true);
        shock.SetFloat("_Cull", 0f);   // double-sided, so the ring is visible from any angle

        // ---------------- floor ----------------
        Prim(PrimitiveType.Plane, "Floor", root.transform, Vector3.zero, new Vector3(12f, 1f, 12f), Quaternion.identity, dark);

        // ---------------- ring ----------------
        var ringRoot = new GameObject("Ring").transform;
        ringRoot.SetParent(root.transform, false);

        Prim(PrimitiveType.Cube, "RingPlatform", ringRoot, new Vector3(0, 0.6f, 0), new Vector3(8f, 1.2f, 8f), Quaternion.identity, dark);
        Prim(PrimitiveType.Cube, "RingCanvas", ringRoot, new Vector3(0, 1.25f, 0), new Vector3(6f, 0.1f, 6f), Quaternion.identity,
            MakeMat("Arena_Canvas", new Color(0.4f, 0.4f, 0.42f), Color.black, false));   // light grey mat, like a real WWE ring

        var surfaces = new List<Renderer>();

        // Apron = four emissive strips around the canvas
        surfaces.Add(Prim(PrimitiveType.Cube, "Apron_N", ringRoot, new Vector3(0, 1.25f, 3.5f), new Vector3(8f, 0.1f, 1f), Quaternion.identity, apron).GetComponent<Renderer>());
        surfaces.Add(Prim(PrimitiveType.Cube, "Apron_S", ringRoot, new Vector3(0, 1.25f, -3.5f), new Vector3(8f, 0.1f, 1f), Quaternion.identity, apron).GetComponent<Renderer>());
        surfaces.Add(Prim(PrimitiveType.Cube, "Apron_E", ringRoot, new Vector3(3.5f, 1.25f, 0), new Vector3(1f, 0.1f, 6f), Quaternion.identity, apron).GetComponent<Renderer>());
        surfaces.Add(Prim(PrimitiveType.Cube, "Apron_W", ringRoot, new Vector3(-3.5f, 1.25f, 0), new Vector3(1f, 0.1f, 6f), Quaternion.identity, apron).GetComponent<Renderer>());

        // Corner posts
        float[] sign = { -1f, 1f };
        foreach (float sx in sign)
            foreach (float sz in sign)
                Prim(PrimitiveType.Cylinder, "Post", ringRoot, new Vector3(3f * sx, 1.3f + 0.75f, 3f * sz),
                     new Vector3(0.12f, 0.75f, 0.12f), Quaternion.identity, dark);

        // Ropes (3 per side)
        float[] ropeHeights = { 0.6f, 1.0f, 1.4f };
        foreach (float h in ropeHeights)
        {
            foreach (float sz in sign)   // sides along X (north / south)
                Prim(PrimitiveType.Cylinder, "Rope", ringRoot, new Vector3(0, 1.3f + h, 3f * sz),
                     new Vector3(0.04f, 3f, 0.04f), Quaternion.Euler(0, 0, 90), rope);
            foreach (float sx in sign)   // sides along Z (east / west)
                Prim(PrimitiveType.Cylinder, "Rope", ringRoot, new Vector3(3f * sx, 1.3f + h, 0),
                     new Vector3(0.04f, 3f, 0.04f), Quaternion.Euler(90, 0, 0), rope);
        }

        // ---------------- entrance ramp + stage + screen ----------------
        // Ramp runs from z=4 (floor level) to z=16 (height 1.2). Tilt = atan(rise/run).
        float rampRise = 1.2f, rampRun = 12f;
        float rampLen = Mathf.Sqrt(rampRise * rampRise + rampRun * rampRun);
        float rampAngle = Mathf.Atan2(rampRise, rampRun) * Mathf.Rad2Deg;
        surfaces.Add(Prim(PrimitiveType.Cube, "EntranceRamp", root.transform,
            new Vector3(0, 0.45f, 10f), new Vector3(5f, 0.3f, rampLen),
            Quaternion.Euler(-rampAngle, 0, 0), ramp).GetComponent<Renderer>());

        surfaces.Add(Prim(PrimitiveType.Cube, "Stage", root.transform,
            new Vector3(0, 0.6f, 19f), new Vector3(14f, 1.2f, 6f), Quaternion.identity, stage).GetComponent<Renderer>());

        surfaces.Add(Prim(PrimitiveType.Cube, "EntranceScreen", root.transform,
            new Vector3(0, 4.2f, 22.5f), new Vector3(14f, 6f, 0.3f), Quaternion.identity, screen).GetComponent<Renderer>());

        // ---------------- seating bowl (5 stepped tiers) ----------------
        var seating = new GameObject("Seating").transform;
        seating.SetParent(root.transform, false);
        const int tiers = 5, segs = 40;
        for (int t = 0; t < tiers; t++)
        {
            float r = 28f + 3f * t;
            float h = (t + 1) * 1.2f;
            float arc = 2f * Mathf.PI * r / segs * 0.985f;
            for (int k = 0; k < segs; k++)
            {
                float ang = (float)k / segs * 360f;
                Vector3 pos = new Vector3(Mathf.Sin(ang * Mathf.Deg2Rad) * r, h * 0.5f, Mathf.Cos(ang * Mathf.Deg2Rad) * r);
                Prim(PrimitiveType.Cube, "Seats_" + t + "_" + k, seating, pos, new Vector3(arc, h, 3f),
                     Quaternion.Euler(0, ang, 0), seat);
            }
        }

        // ---------------- ribbon boards (32 segments, 4 sections) ----------------
        var ribbonRoot = new GameObject("RibbonBoards").transform;
        ribbonRoot.SetParent(root.transform, false);
        const int ribSegs = 32;
        float ribR = 35.45f;                       // sits on the exposed riser of tier 3
        float ribW = 2f * Mathf.PI * ribR / ribSegs * 0.97f;
        var zoneRenderers = new List<Renderer>[4];
        for (int i = 0; i < 4; i++) zoneRenderers[i] = new List<Renderer>();

        for (int k = 0; k < ribSegs; k++)
        {
            float ang = (float)k / ribSegs * 360f;
            Vector3 pos = new Vector3(Mathf.Sin(ang * Mathf.Deg2Rad) * ribR, 4.2f, Mathf.Cos(ang * Mathf.Deg2Rad) * ribR);
            var go = Prim(PrimitiveType.Cube, "Ribbon_" + k, ribbonRoot, pos, new Vector3(ribW, 1.0f, 0.1f),
                          Quaternion.Euler(0, ang, 0), ribbon);
            zoneRenderers[k / (ribSegs / 4)].Add(go.GetComponent<Renderer>());
        }

        // ---------------- shockwave ring ----------------
        string meshPath = GenDir + "/ShockRing.asset";
        AssetDatabase.DeleteAsset(meshPath);
        Mesh ringMesh = ArenaVisualDriver.CreateRingMesh(0.95f, 1f, 128);
        AssetDatabase.CreateAsset(ringMesh, meshPath);

        var shockGO = new GameObject("ShockRing");
        shockGO.transform.SetParent(root.transform, false);
        shockGO.transform.position = new Vector3(0, 0.06f, 0);
        shockGO.AddComponent<MeshFilter>().sharedMesh = ringMesh;
        shockGO.AddComponent<MeshRenderer>().sharedMaterial = shock;
        shockGO.SetActive(false);

        // ---------------- lighting ----------------
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.02f, 0.02f, 0.03f);
        RenderSettings.skybox = null;
        RenderSettings.fog = false;

        bool foundDir = false;
        foreach (var l in Object.FindObjectsByType<Light>())
        {
            if (l.type == LightType.Directional)
            {
                l.intensity = 0.15f;
                l.color = new Color(0.6f, 0.7f, 1f);
                foundDir = true;
            }
        }
        if (!foundDir)
        {
            var dl = new GameObject("Fill Light").AddComponent<Light>();
            dl.transform.SetParent(root.transform, false);
            dl.type = LightType.Directional;
            dl.intensity = 0.15f;
            dl.color = new Color(0.6f, 0.7f, 1f);
            dl.transform.rotation = Quaternion.Euler(50, -30, 0);
        }

        var spot = new GameObject("Ring Spot").AddComponent<Light>();
        spot.transform.SetParent(root.transform, false);
        spot.type = LightType.Spot;
        spot.transform.position = new Vector3(0, 14f, 0);
        spot.transform.rotation = Quaternion.Euler(90, 0, 0);
        spot.spotAngle = 45f;
        spot.range = 25f;
        spot.intensity = 8f;

        // ---------------- camera ----------------
        Camera cam = Camera.main;
        if (cam == null)
        {
            var camGO = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = camGO.AddComponent<Camera>();
            camGO.AddComponent<AudioListener>();
        }
        Vector3 camPos = new Vector3(0, 14f, -24f);
        cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(new Vector3(0, 2f, 8f) - camPos));
        cam.fieldOfView = 60f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;

        // ---------------- post-processing volume (bloom is what makes emission "glow") ----------------
        BuildVolume(root.transform);

        // ---------------- controller: receiver + driver ----------------
        var ctrl = new GameObject("Amplify_Controller");
        ctrl.transform.SetParent(root.transform, false);
        var receiver = ctrl.AddComponent<CrowdOscReceiver>();
        var driver = ctrl.AddComponent<ArenaVisualDriver>();

        driver.crowd = receiver;
        driver.surfaces = surfaces.ToArray();
        driver.shockRing = shockGO.transform;
        driver.waveOrigin = ringRoot;
        driver.babyfacePalette = MakeGradient(new Color(1f, 0.8f, 0.25f), Color.white, new Color(0.3f, 0.6f, 1f));
        driver.heelPalette = MakeGradient(new Color(0.7f, 0.0f, 0.05f), new Color(0.5f, 0.1f, 0.8f), new Color(1f, 0.2f, 0.5f));

        string[] letters = { "A", "B", "C", "D" };
        Color[] tints = { new Color(1f, 0.3f, 0.3f), new Color(0.3f, 0.5f, 1f), new Color(0.3f, 1f, 0.5f), new Color(1f, 0.85f, 0.3f) };
        driver.zones = new ArenaVisualDriver.Zone[4];
        for (int i = 0; i < 4; i++)
        {
            driver.zones[i] = new ArenaVisualDriver.Zone
            {
                name = "Section " + letters[i],
                oscAddress = "/section" + letters[i] + "/level",
                tint = tints[i],
                renderers = zoneRenderers[i].ToArray()
            };
        }
        EditorUtility.SetDirty(driver);

        // ---------------- finish ----------------
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        Selection.activeGameObject = root;
        Debug.Log("[Amplify] Arena built. Press Play. (With no OSC input, simulated crowd data drives it.) " +
                  "Save the scene with Ctrl/Cmd+S.");
    }

    [MenuItem("AMPLIFY/Remove/Arena")]
    public static void Remove()
    {
        var old = GameObject.Find(RootName);
        if (old != null)
        {
            Undo.DestroyObjectImmediate(old);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }
    }

    [MenuItem("AMPLIFY/Trigger Test Shockwave (Play Mode)")]
    public static void TestShockwave()
    {
        if (!Application.isPlaying) { Debug.LogWarning("[Amplify] Enter Play mode first."); return; }
        var d = Object.FindAnyObjectByType<ArenaVisualDriver>();
        if (d != null) d.TriggerShockwave();
    }

    // ------------------------------------------------------------------ helpers

    static void BuildVolume(Transform parent)
    {
        var volGO = new GameObject("Post FX Volume");
        volGO.transform.SetParent(parent, false);
        var vol = volGO.AddComponent<Volume>();
        vol.isGlobal = true;

        string path = GenDir + "/Amplify_PostFX.asset";
        AssetDatabase.DeleteAsset(path);
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(profile, path);

        var bloom = profile.Add<Bloom>(true);
        bloom.threshold.Override(0.9f);
        bloom.intensity.Override(1.5f);
        bloom.scatter.Override(0.7f);
        AssetDatabase.AddObjectToAsset(bloom, profile);

        var tone = profile.Add<Tonemapping>(true);
        tone.mode.Override(TonemappingMode.ACES);
        AssetDatabase.AddObjectToAsset(tone, profile);

        var vig = profile.Add<Vignette>(true);
        vig.intensity.Override(0.3f);
        AssetDatabase.AddObjectToAsset(vig, profile);

        EditorUtility.SetDirty(profile);
        vol.sharedProfile = profile;
    }

    static Gradient MakeGradient(Color a, Color b, Color c)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 0.5f), new GradientColorKey(c, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        return g;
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
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    static Material MakeMat(string name, Color baseColor, Color emission, bool emissive)
    {
        string path = MatDir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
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

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
#endif