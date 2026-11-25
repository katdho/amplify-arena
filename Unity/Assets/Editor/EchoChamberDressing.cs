
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

public static class EchoChamberDressing
{
    const string RootName = "EchoChamber_Arena";
    const string DressName = "EchoChamber_Dressing";
    const string MatDir = "Assets/EchoChamber/Materials";
    const string GenDir = "Assets/EchoChamber/Generated";

    [MenuItem("Echo Chamber/Add Audience, Screen and Details")]
    public static void Dress()
    {
        var root = GameObject.Find(RootName);
        if (root == null) { Warn("Run  Echo Chamber > Build Arena Scene  first."); return; }

        Transform ctrl = root.transform.Find("EchoChamber_Controller");
        ArenaVisualDriver driver = ctrl != null ? ctrl.GetComponent<ArenaVisualDriver>() : null;
        CrowdOscReceiver receiver = ctrl != null ? ctrl.GetComponent<CrowdOscReceiver>() : null;
        if (driver == null || receiver == null || driver.zones == null || driver.zones.Length < 4)
        {
            Warn("EchoChamber_Controller (driver with 4 zones) was not found. Re-run Build Arena Scene.");
            return;
        }
        if (Shader.Find("Universal Render Pipeline/Lit") == null)
        {
            Warn("URP shaders not found. Use the Universal 3D template.");
            return;
        }

        // Remove a previous dressing (re-runnable)
        Transform oldDress = root.transform.Find(DressName);
        if (oldDress != null) Object.DestroyImmediate(oldDress.gameObject);

        EnsureFolder(MatDir);
        EnsureFolder(GenDir);

        Transform dress = new GameObject(DressName).transform;
        dress.SetParent(root.transform, false);
        Undo.RegisterCreatedObjectUndo(dress.gameObject, "Echo Chamber details");

        // Existing driver lists (drop references to destroyed objects)
        var surfList = new List<Renderer>();
        if (driver.surfaces != null)
            foreach (var r in driver.surfaces) if (r != null) surfList.Add(r);

        var zoneLists = new List<Renderer>[4];
        for (int i = 0; i < 4; i++)
        {
            zoneLists[i] = new List<Renderer>();
            if (driver.zones[i].renderers != null)
                foreach (var r in driver.zones[i].renderers) if (r != null) zoneLists[i].Add(r);
        }

        // ---------------- materials ----------------
        Material truss = MakeLit("Dress_Truss", new Color(0.07f, 0.07f, 0.08f), Color.black, false);
        Material frame = MakeLit("Dress_ScreenFrame", new Color(0.03f, 0.03f, 0.04f), Color.black, false);
        Material led = MakeLit("Dress_LED", new Color(0.05f, 0.05f, 0.06f), Color.white, true);

        // ---------------- ring skirt LEDs ----------------
        foreach (float y in new[] { 0.15f, 1.1f })
        {
            surfList.Add(Led("Skirt_N", dress, new Vector3(0, y, 4.03f), new Vector3(8.06f, 0.08f, 0.06f), Quaternion.identity, led));
            surfList.Add(Led("Skirt_S", dress, new Vector3(0, y, -4.03f), new Vector3(8.06f, 0.08f, 0.06f), Quaternion.identity, led));
            surfList.Add(Led("Skirt_E", dress, new Vector3(4.03f, y, 0), new Vector3(0.06f, 0.08f, 8.06f), Quaternion.identity, led));
            surfList.Add(Led("Skirt_W", dress, new Vector3(-4.03f, y, 0), new Vector3(0.06f, 0.08f, 8.06f), Quaternion.identity, led));
        }

        // ---------------- ramp edge strips ----------------
        float rampRise = 1.2f, rampRun = 12f;
        float rampLen = Mathf.Sqrt(rampRise * rampRise + rampRun * rampRun);
        float rampAngle = Mathf.Atan2(rampRise, rampRun) * Mathf.Rad2Deg;
        surfList.Add(Led("RampEdge_L", dress, new Vector3(-2.45f, 0.63f, 10f), new Vector3(0.1f, 0.06f, rampLen), Quaternion.Euler(-rampAngle, 0, 0), led));
        surfList.Add(Led("RampEdge_R", dress, new Vector3(2.45f, 0.63f, 10f), new Vector3(0.1f, 0.06f, rampLen), Quaternion.Euler(-rampAngle, 0, 0), led));

        // ---------------- stage edge strips ----------------
        surfList.Add(Led("StageEdge_F", dress, new Vector3(0, 1.23f, 16.02f), new Vector3(14.04f, 0.06f, 0.08f), Quaternion.identity, led));
        surfList.Add(Led("StageEdge_L", dress, new Vector3(-7.02f, 1.23f, 19f), new Vector3(0.08f, 0.06f, 6.04f), Quaternion.identity, led));
        surfList.Add(Led("StageEdge_R", dress, new Vector3(7.02f, 1.23f, 19f), new Vector3(0.08f, 0.06f, 6.04f), Quaternion.identity, led));

        // ---------------- tier edge lights (section coloured) ----------------
        const int edgeSegs = 40;
        for (int t = 0; t < 5; t++)
        {
            if (t == 3) continue;                         // tier 3's riser already carries the ribbon boards
            float rf = 28f + 3f * t - 1.5f - 0.04f;       // just in front of the tier's front face
            float h = (t + 1) * 1.2f;
            float arc = 2f * Mathf.PI * rf / edgeSegs * 0.9f;
            for (int k = 0; k < edgeSegs; k++)
            {
                float ang = (float)k / edgeSegs * 360f;
                Vector3 p = new Vector3(Mathf.Sin(ang * Mathf.Deg2Rad) * rf, h - 0.08f, Mathf.Cos(ang * Mathf.Deg2Rad) * rf);
                var rend = Led("TierEdge_" + t + "_" + k, dress, p, new Vector3(arc, 0.07f, 0.05f), Quaternion.Euler(0, ang, 0), led);
                zoneLists[Mathf.Min(3, k / (edgeSegs / 4))].Add(rend);
            }
        }

        // ---------------- lighting truss (ring + cross beams) ----------------
        const float trussR = 12f, trussY = 16f;
        const int trussSegs = 24;
        for (int i = 0; i < trussSegs; i++)
        {
            float a0 = (float)i / trussSegs * Mathf.PI * 2f;
            float a1 = (float)(i + 1) / trussSegs * Mathf.PI * 2f;
            Vector3 p0 = new Vector3(Mathf.Sin(a0) * trussR, trussY, Mathf.Cos(a0) * trussR);
            Vector3 p1 = new Vector3(Mathf.Sin(a1) * trussR, trussY, Mathf.Cos(a1) * trussR);
            float len = (p1 - p0).magnitude;
            Prim(PrimitiveType.Cylinder, "Truss_" + i, dress, (p0 + p1) * 0.5f,
                 new Vector3(0.18f, len * 0.51f, 0.18f),
                 Quaternion.FromToRotation(Vector3.up, (p1 - p0).normalized), truss);
        }
        Prim(PrimitiveType.Cylinder, "Truss_CrossX", dress, new Vector3(0, trussY, 0), new Vector3(0.18f, trussR, 0.18f), Quaternion.Euler(0, 0, 90), truss);
        Prim(PrimitiveType.Cylinder, "Truss_CrossZ", dress, new Vector3(0, trussY, 0), new Vector3(0.18f, trussR, 0.18f), Quaternion.Euler(90, 0, 0), truss);

        // ---------------- 8 fixtures with spotlights ----------------
        Vector3 aim = new Vector3(0, 1.3f, 0);
        for (int k = 0; k < 8; k++)
        {
            float angDeg = k * 45f + 22.5f;
            float ar = angDeg * Mathf.Deg2Rad;
            Vector3 pos = new Vector3(Mathf.Sin(ar) * trussR, trussY - 0.3f, Mathf.Cos(ar) * trussR);
            Vector3 dir = (aim - pos).normalized;
            Quaternion rot = Quaternion.LookRotation(dir);
            int sec = Mathf.Min(3, Mathf.FloorToInt(angDeg / 90f));

            Prim(PrimitiveType.Cube, "Fixture_" + k, dress, pos, new Vector3(0.7f, 0.5f, 0.9f), rot, truss);
            zoneLists[sec].Add(Led("FixtureLens_" + k, dress, pos + dir * 0.5f, new Vector3(0.45f, 0.45f, 0.08f), rot, led));

            var lightGO = new GameObject("FixtureLight_" + k);
            lightGO.transform.SetParent(dress, false);
            lightGO.transform.position = pos;
            lightGO.transform.rotation = rot;
            var light = lightGO.AddComponent<Light>();
            light.type = LightType.Spot;
            light.spotAngle = 30f;
            light.range = 40f;
            light.intensity = 80f;                       // raise/lower to taste
            light.color = Color.Lerp(Color.white, driver.zones[sec].tint, 0.45f);
            light.shadows = LightShadows.None;
        }

        // ---------------- render texture + Arena Energy Cam ----------------
        string rtPath = GenDir + "/EnergyCamFeed.renderTexture";
        AssetDatabase.DeleteAsset(rtPath);
        var rt = new RenderTexture(1280, 720, 24) { name = "EnergyCamFeed" };
        AssetDatabase.CreateAsset(rt, rtPath);

        var camGO = new GameObject("Arena Energy Cam");
        camGO.transform.SetParent(dress, false);
        var cam = camGO.AddComponent<Camera>();
        cam.targetTexture = rt;
        cam.fieldOfView = 40f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        var orbit = camGO.AddComponent<OrbitCamera>();
        orbit.target = root.transform.Find("Ring");
        orbit.radius = 14f; orbit.height = 5.5f; orbit.lookHeight = 1.8f; orbit.degreesPerSecond = 8f;

        // ---------------- jumbotron ----------------
        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        Material screenMat = LoadOrCreate("Dress_Screen", unlit != null ? unlit : Shader.Find("Universal Render Pipeline/Lit"));
        screenMat.SetTexture("_BaseMap", rt);
        screenMat.SetColor("_BaseColor", new Color(1.15f, 1.15f, 1.15f, 1f));
        EditorUtility.SetDirty(screenMat);

        const float jy = 12.5f;
        Prim(PrimitiveType.Cube, "Jumbotron_Frame", dress, new Vector3(0, jy, 0), new Vector3(8f, 5f, 8f), Quaternion.identity, frame);
        surfList.Add(Led("Jumbotron_Underside", dress, new Vector3(0, jy - 2.55f, 0), new Vector3(7.6f, 0.1f, 7.6f), Quaternion.identity, led));

        // A Quad's visible side faces -Z; rotate each so it faces outward.
        Quad("Screen_NegZ", dress, new Vector3(0, jy, -4.02f), Quaternion.Euler(0, 0, 0), screenMat);
        Quad("Screen_PosZ", dress, new Vector3(0, jy, 4.02f), Quaternion.Euler(0, 180, 0), screenMat);
        Quad("Screen_PosX", dress, new Vector3(4.02f, jy, 0), Quaternion.Euler(0, -90, 0), screenMat);
        Quad("Screen_NegX", dress, new Vector3(-4.02f, jy, 0), Quaternion.Euler(0, 90, 0), screenMat);

        foreach (float sx in new[] { -3.5f, 3.5f })
            foreach (float sz in new[] { -3.5f, 3.5f })
                Prim(PrimitiveType.Cylinder, "Hanger", dress, new Vector3(sx, 15.4f, sz), new Vector3(0.06f, 0.6f, 0.06f), Quaternion.identity, truss);

        // ---------------- audience ----------------
        Shader pshader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (pshader == null) pshader = Shader.Find("Universal Render Pipeline/Unlit");
        Material crowdMat = LoadOrCreate("Dress_Crowd", pshader);
        crowdMat.SetColor("_BaseColor", Color.white);
        EditorUtility.SetDirty(crowdMat);

        var crowdGO = new GameObject("Crowd");
        crowdGO.transform.SetParent(dress, false);
        var aud = crowdGO.AddComponent<CrowdAudience>();      // also adds a ParticleSystem
        aud.crowd = receiver;
        aud.sectionTints = new[] { driver.zones[0].tint, driver.zones[1].tint, driver.zones[2].tint, driver.zones[3].tint };

        var ps = crowdGO.GetComponent<ParticleSystem>();
        var main = ps.main; main.playOnAwake = false; main.loop = true;
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = false;
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var psr = crowdGO.GetComponent<ParticleSystemRenderer>();
        psr.renderMode = ParticleSystemRenderMode.Mesh;
        psr.mesh = Resources.GetBuiltinResource<Mesh>("Capsule.fbx");
        psr.alignment = ParticleSystemRenderSpace.World;
        psr.sharedMaterial = crowdMat;
        psr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        psr.receiveShadows = false;

        // ---------------- atmosphere ----------------
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = 0.008f;
        RenderSettings.fogColor = new Color(0.015f, 0.015f, 0.03f);

        // ---------------- register new glowing parts with the driver ----------------
        driver.surfaces = surfList.ToArray();
        for (int i = 0; i < 4; i++) driver.zones[i].renderers = zoneLists[i].ToArray();
        EditorUtility.SetDirty(driver);

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        Selection.activeGameObject = dress.gameObject;
        Debug.Log("[EchoChamber] Added audience, jumbotron, truss and LED trim. Press Play to see the crowd. Save the scene.");
    }

    [MenuItem("Echo Chamber/Remove Audience, Screen and Details")]
    public static void RemoveDressing()
    {
        var root = GameObject.Find(RootName);
        if (root == null) return;
        var d = root.transform.Find(DressName);
        if (d != null)
        {
            Undo.DestroyObjectImmediate(d.gameObject);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }
    }

    // ------------------------------------------------------------------ helpers

    static void Warn(string msg) { EditorUtility.DisplayDialog("Echo Chamber", msg, "OK"); }

    static Renderer Led(string name, Transform parent, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
    {
        return Prim(PrimitiveType.Cube, name, parent, pos, scale, rot, mat).GetComponent<Renderer>();
    }

    static void Quad(string name, Transform parent, Vector3 pos, Quaternion rot, Material mat)
    {
        Prim(PrimitiveType.Quad, name, parent, pos, new Vector3(8f, 4.5f, 1f), rot, mat);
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

    static Material LoadOrCreate(string name, Shader shader)
    {
        string path = MatDir + "/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        else if (m.shader != shader)
        {
            m.shader = shader;
        }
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

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
#endif