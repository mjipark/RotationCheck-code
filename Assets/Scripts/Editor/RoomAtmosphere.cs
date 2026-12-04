// RoomAtmosphere.cs  (Editor only)
// Menu: RotationCheck > Build Room Atmosphere
// Written with AI assistance (Claude).
//
// Builds the room from the browser demo (회전비교_데모.html) in Unity:
//   * 8 x 8 m room, 3 m walls, open top under a pale sky colour (#e3f1fb).
//   * Light-blue walls with a thin darker vertical stripe every 0.5 m, so a
//     yaw turn produces even optic flow all around (same as the demo).
//   * Each wall is a slightly different shade (demo: 0 / 6 / 12 / 6), a weak
//     orientation cue. There are deliberately no strong landmarks (no coloured
//     pillars): the proposal measures orientation, and big landmarks would let
//     participants re-orient by sight and hide differences between conditions.
//   * Dark baseboard strip and a light floor with a 1 m grid.
//   * Unlit surfaces (flat look of the demo, cheap on Quest 3S), soft trilight
//     ambient, no shadows.
//
// The room is centred on the camera rig. The rig uses the FloorLevel tracking
// origin, so the floor is placed at the rig's y.
// Safe to run more than once: the previous "Atmosphere Room" is replaced,
// and the hand-made "Room" / "Landmarks" objects are disabled, not deleted.

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class RoomAtmosphere
{
    const string Dir = "Assets/Experiment";
    const string RootName = "Atmosphere Room";

    public const float HalfSize = 4f;       // demo ROOM
    public const float WallHeight = 3f;     // demo WALL_H
    const float StripePeriod = 0.5f;        // demo: stripe every 0.5 m
    const float BaseboardHeight = 0.08f;

    public static readonly Color Sky = new Color32(227, 241, 251, 255);          // #e3f1fb
    static readonly Color32 WallBase = new Color32(170, 214, 238, 255);
    static readonly Color32 WallStripe = new Color32(140, 188, 218, 255);
    static readonly int[] WallShade = { 0, 6, 12, 6 };
    static readonly Color FloorBase = new Color32(238, 240, 243, 255);
    static readonly Color FloorLine = new Color32(120, 130, 145, 255);
    static readonly Color Baseboard = new Color32(138, 177, 203, 255);           // rgba(80,110,140,.35) over the wall

    [MenuItem("RotationCheck/Build Room Atmosphere")]
    public static void BuildMenu()
    {
        if (!FindRig(out var rig, out var centerEye)) return;
        Build(rig, centerEye);
        var scene = EditorSceneManager.GetActiveScene();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[Atmosphere] Room built and scene saved.");
    }

    public static bool FindRig(out Transform rig, out Transform centerEye)
    {
        rig = null; centerEye = null;
        var rigGo = GameObject.Find("[BuildingBlock] Camera Rig");
        if (rigGo == null) { Debug.LogError("[Atmosphere] '[BuildingBlock] Camera Rig' not found."); return false; }
        rig = rigGo.transform;
        centerEye = FindDeep(rig, "CenterEyeAnchor");
        if (centerEye == null) { Debug.LogError("[Atmosphere] CenterEyeAnchor not found under the rig."); return false; }
        return true;
    }

    /// <summary>Builds the room around the rig and returns its bounds.</summary>
    public static Bounds Build(Transform rig, Transform centerEye)
    {
        if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets", "Experiment");

        // Retire older environment pieces (disabled, so nothing is lost).
        foreach (var n in new[] { "Room", "Landmarks" })
        {
            var go = GameObject.Find(n);
            if (go == null) continue;
            Undo.RecordObject(go, "Disable old environment");
            go.SetActive(false);
            Debug.Log($"[Atmosphere] Disabled old '{n}'.");
        }
        var prev = GameObject.Find(RootName);
        if (prev != null) Undo.DestroyObjectImmediate(prev);

        var origin = rig.GetComponentInChildren<OVRManager>();
        if (origin != null && origin.trackingOriginType != OVRManager.TrackingOrigin.FloorLevel)
            Debug.LogWarning("[Atmosphere] Tracking origin is not FloorLevel; the floor is placed at the rig's y and may not match the real floor.");

        Vector3 c = new Vector3(centerEye.position.x, rig.position.y, centerEye.position.z);
        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Atmosphere Room");
        root.transform.position = c;

        // Floor ---------------------------------------------------------------
        float size = HalfSize * 2f;
        var floorMat = UnlitMaterial("Atmo_Floor", FloorTexture(), Color.white, new Vector2(size, size));
        Quad(root.transform, "Floor", new Vector3(0, 0, 0), Quaternion.Euler(90, 0, 0), new Vector3(size, size, 1), floorMat);

        // Walls (index 0 = +z, then clockwise seen from above) -----------------
        var wallTex = WallTexture();
        var baseMat = UnlitMaterial("Atmo_Baseboard", null, Baseboard, Vector2.one);
        string[] names = { "North", "East", "South", "West" };
        for (int i = 0; i < 4; i++)
        {
            int sh = WallShade[i];
            var tint = new Color((WallBase.r - sh) / (float)WallBase.r,
                                 (WallBase.g - sh) / (float)WallBase.g,
                                 (WallBase.b - sh) / (float)WallBase.b);
            var mat = UnlitMaterial($"Atmo_Wall_{names[i]}", wallTex, tint, new Vector2(size / StripePeriod, 1f));
            var rot = Quaternion.Euler(0, 90 * i, 0);
            Quad(root.transform, $"Wall {names[i]}", rot * new Vector3(0, WallHeight / 2f, HalfSize), rot,
                 new Vector3(size, WallHeight, 1), mat);
            Quad(root.transform, $"Baseboard {names[i]}", rot * new Vector3(0, BaseboardHeight / 2f, HalfSize - 0.003f), rot,
                 new Vector3(size, BaseboardHeight, 1), baseMat);
        }

        // Sky: solid clear colour on every rig camera ---------------------------
        foreach (var cam in rig.GetComponentsInChildren<Camera>(true))
        {
            Undo.RecordObject(cam, "Sky colour");
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;
        }

        // Lighting: soft ambient, one warm key light without shadows ------------
        RenderSettings.skybox = null;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.86f, 0.92f, 0.97f);
        RenderSettings.ambientEquatorColor = new Color(0.78f, 0.82f, 0.86f);
        RenderSettings.ambientGroundColor = new Color(0.62f, 0.64f, 0.66f);
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (l.type != LightType.Directional) continue;
            Undo.RecordObject(l, "Key light");
            Undo.RecordObject(l.transform, "Key light");
            l.color = new Color(1f, 0.97f, 0.92f);
            l.intensity = 1.1f;
            l.shadows = LightShadows.None;
            l.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
        }

        AssetDatabase.SaveAssets();
        return new Bounds(c + Vector3.up * WallHeight / 2f, new Vector3(size, WallHeight, size));
    }

    // ------------------------------------------------------------- helpers

    static void Quad(Transform parent, string name, Vector3 localPos, Quaternion localRot, Vector3 scale, Material m)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.DestroyImmediate(q.GetComponent<Collider>());
        q.name = name;
        q.transform.SetParent(parent, false);
        q.transform.localPosition = localPos;
        q.transform.localRotation = localRot;
        q.transform.localScale = scale;
        var r = q.GetComponent<MeshRenderer>();
        r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    static Shader UnlitShader()
    {
        var s = Shader.Find("Universal Render Pipeline/Unlit");
        return s != null ? s : Shader.Find("Unlit/Texture");
    }

    static Material UnlitMaterial(string name, Texture2D tex, Color tint, Vector2 tiling)
    {
        string path = $"{Dir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null) { mat = new Material(UnlitShader()); AssetDatabase.CreateAsset(mat, path); }
        if (mat.HasProperty("_BaseMap")) { mat.SetTexture("_BaseMap", tex); mat.SetTextureScale("_BaseMap", tiling); }
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
        mat.mainTexture = tex;
        mat.mainTextureScale = tiling;
        mat.color = tint;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // One 0.5 m wall period: light blue with a ~1.6 cm darker stripe at the left edge.
    static Texture2D WallTexture()
    {
        const int w = 128, h = 4, stripe = 4;
        return SaveTexture("Atmo_WallStripe", w, h, (x, y) => x < stripe ? (Color)WallStripe : (Color)WallBase);
    }

    // One 1 m floor cell: near-white with a soft grey line on two edges.
    static Texture2D FloorTexture()
    {
        const int n = 128, line = 2;
        var lineCol = Color.Lerp(FloorBase, FloorLine, 0.3f);
        return SaveTexture("Atmo_FloorGrid", n, n, (x, y) =>
            (x < line || x >= n - line || y < line || y >= n - line) ? lineCol : FloorBase);
    }

    static Texture2D SaveTexture(string name, int w, int h, System.Func<int, int, Color> px)
    {
        string path = $"{Dir}/{name}.asset";
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        bool create = tex == null || tex.width != w || tex.height != h;
        if (create) tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = name };
        var data = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                data[y * w + x] = px(x, y);
        tex.SetPixels(data);
        tex.Apply(true);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Trilinear;
        tex.anisoLevel = 8;
        if (create)
        {
            var old = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (old != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(tex, path);
        }
        else EditorUtility.SetDirty(tex);
        return tex;
    }

    public static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t)
        {
            var f = FindDeep(c, name);
            if (f != null) return f;
        }
        return null;
    }
}
