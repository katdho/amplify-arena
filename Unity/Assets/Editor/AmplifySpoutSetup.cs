#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: AMPLIFY > 3. Add TouchDesigner Spout Layer
/// Re-runnable. Creates 3 RenderTextures, a "TD Spout" object with one KlakSpout SpoutReceiver per
/// stream, and wires AmplifyTextureBinder + AmplifyOscExtras onto the object holding CrowdOscReceiver.
///
/// KlakSpout is looked up by reflection so this file compiles even before the package is installed.
/// Renderers are found by the exact names AmplifyBuilder gives them (Ribbon_k, EntranceRamp, EntranceScreen).
/// </summary>
public static class AmplifySpoutSetup
{
    const string Dir = "Assets/Amplify/Generated";
    const string RootName = "TD Spout";

    // Sender names must match the TouchDesigner script (ENABLE_SPOUT = True).
    // Sizes only need to be close to the TD resolutions (receiver blits to fit).
    struct Stream { public string label, sender, rt; public int w, h; public bool slice; }
    static readonly Stream[] Streams =
    {
        new Stream { label = "Main",   sender = "AMPLIFY_Main",   rt = "TD_Main",   w = 1920, h = 1080, slice = false },
        new Stream { label = "Ramp",   sender = "AMPLIFY_Ramp",   rt = "TD_Ramp",   w = 2048, h = 256,  slice = false },
        new Stream { label = "Ribbon", sender = "AMPLIFY_Ribbon", rt = "TD_Ribbon", w = 4096, h = 128,  slice = true  },
    };

    [MenuItem("AMPLIFY/3. Add TouchDesigner Spout Layer")]
    public static void Run()
    {
        var ctrl = UnityEngine.Object.FindAnyObjectByType<CrowdOscReceiver>();
        if (ctrl == null) { Debug.LogError("[AMPLIFY] No CrowdOscReceiver in the scene. Open WWE-Arena first."); return; }

        Directory.CreateDirectory(Dir);
        AssetDatabase.Refresh();

        var rxType = FindType("Klak.Spout.SpoutReceiver");
        if (rxType == null)
            Debug.LogWarning("[AMPLIFY] KlakSpout (Klak.Spout.SpoutReceiver) not found. RenderTextures and the binder are still created; " +
                             "install jp.keijiro.klak.spout (or add Syphon receivers by hand) and assign them to the groups.");

        var old = GameObject.Find(RootName);
        if (old != null) Undo.DestroyObjectImmediate(old);
        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Add TD Spout");

        var binder = ctrl.GetComponent<AmplifyTextureBinder>() ?? Undo.AddComponent<AmplifyTextureBinder>(ctrl.gameObject);
        var groups = new AmplifyTextureBinder.Group[Streams.Length];

        for (int i = 0; i < Streams.Length; i++)
        {
            var s = Streams[i];
            var rt = MakeRT(s.rt, s.w, s.h);

            Behaviour receiver = null;
            if (rxType != null)
            {
                var go = new GameObject("Receiver_" + s.label);
                go.transform.SetParent(root.transform, false);
                receiver = (Behaviour)go.AddComponent(rxType);
                bool a = SetMember(receiver, s.sender, "sourceName", "_sourceName");
                bool b = SetMember(receiver, rt, "targetTexture", "_targetTexture");
                if (!a || !b) Debug.LogWarning("[AMPLIFY] Could not set Source Name / Target Texture on " + go.name + " automatically; set them in the Inspector.");
                EditorUtility.SetDirty(receiver);
            }

            var g = new AmplifyTextureBinder.Group { label = s.label, texture = rt, receiver = receiver, sliceAroundArena = s.slice };
            g.renderers = FindRenderers(s.label);
            Debug.Log("[AMPLIFY] " + s.label + ": " + g.renderers.Length + " renderer(s): " +
                      string.Join(", ", g.renderers.Take(6).Select(r => r.name)) + (g.renderers.Length > 6 ? ", ..." : ""));
            groups[i] = g;
        }
        binder.groups = groups;
        binder.Rebuild();
        EditorUtility.SetDirty(binder);

        if (ctrl.GetComponent<AmplifyOscExtras>() == null) Undo.AddComponent<AmplifyOscExtras>(ctrl.gameObject);

        EditorSceneManager.MarkSceneDirty(root.scene);
        Debug.Log("[AMPLIFY] Done. Expected counts: Ribbon 32, Ramp 1, Main 1+. Fix lists on AmplifyTextureBinder if they differ, " +
                  "then press Play with TouchDesigner running (ENABLE_SPOUT = True).");
    }

    static Renderer[] FindRenderers(string label)
    {
        Func<string, bool> pred;
        switch (label)
        {
            case "Ribbon":
                pred = n => n.StartsWith("ribbon_"); break;
            case "Ramp":
                pred = n => n == "entranceramp"; break;
            default: // Main: the entrance screen (the jumbotron keeps the Energy Cam)
                pred = n => n == "entrancescreen"; break;
        }
        return UnityEngine.Object.FindObjectsByType<Renderer>()
            .Where(r => !(r is ParticleSystemRenderer) && !r.transform.IsChildOf(GameObject.Find(RootName).transform) && pred(r.name.ToLowerInvariant()))
            .OrderBy(r => r.name, StringComparer.Ordinal)
            .ToArray();
    }

    static RenderTexture MakeRT(string name, int w, int h)
    {
        string path = Dir + "/" + name + ".renderTexture";
        var rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
        if (rt == null)
        {
            rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGBHalf)
            {
                name = name, useMipMap = false, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            AssetDatabase.CreateAsset(rt, path);
            AssetDatabase.SaveAssets();
        }
        return rt;
    }

    static Type FindType(string fullName)
    {
        // TypeCache only lists loaded editor-domain types (no stale assemblies, unlike AppDomain)
        foreach (var t in TypeCache.GetTypesDerivedFrom<UnityEngine.Behaviour>())
            if (t.FullName == fullName) return t;
        return null;
    }

    static bool SetMember(object o, object value, params string[] names)
    {
        const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var t = o.GetType();
        foreach (var n in names)
        {
            var p = t.GetProperty(n, F);
            if (p != null && p.CanWrite) { p.SetValue(o, value); return true; }
            var f = t.GetField(n, F);
            if (f != null) { f.SetValue(o, value); return true; }
        }
        return false;
    }
}
#endif
