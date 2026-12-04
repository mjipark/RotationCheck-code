// ExperimentSceneSetup.cs  (Editor only)
// Menu: RotationCheck > Set Up Experiment Scene
// Written with AI assistance (Claude).
//
// What it does, all undoable and safe to run more than once:
//   1. Removes the stray "Main Camera" (the camera rig has its own cameras).
//   2. Builds the demo-style room (RoomAtmosphere.cs): striped walls that give
//      even optic flow when turning, 1 m floor grid, pale sky, soft light.
//      The old "Room" and "Landmarks" are disabled, not deleted.
//   4. Creates an "Experiment" object with SnapRotator, TargetGame and
//      ExperimentLogger, and wires them to the camera rig.
//   5. Saves the scene.

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ExperimentSceneSetup
{
    const string Dir = "Assets/Experiment";

    [MenuItem("RotationCheck/Set Up Experiment Scene")]
    public static void Run()
    {
        if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets", "Experiment");

        // 1. Main Camera ---------------------------------------------------
        var rigGo = GameObject.Find("[BuildingBlock] Camera Rig");
        if (rigGo == null) { Debug.LogError("[Setup] '[BuildingBlock] Camera Rig' not found."); return; }
        var rig = rigGo.transform;
        var centerEye = FindDeep(rig, "CenterEyeAnchor");
        if (centerEye == null) { Debug.LogError("[Setup] CenterEyeAnchor not found under the rig."); return; }

        foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
        {
            if (cam.name == "Main Camera" && !cam.transform.IsChildOf(rig))
            {
                Undo.DestroyObjectImmediate(cam.gameObject);
                Debug.Log("[Setup] Removed stray Main Camera.");
            }
        }

        // 2-3. Room atmosphere (demo look: striped walls, grid floor, pale sky) -----
        // Level the rig first: a pitch/roll stored on it tilts the whole world in the headset.
        Undo.RecordObject(rig, "Level rig");
        rig.rotation = Quaternion.Euler(0f, rig.eulerAngles.y, 0f);
        RoomAtmosphere.Build(rig, centerEye);

        // 4. Experiment object ----------------------------------------------
        var exp = GameObject.Find("Experiment");
        if (exp == null)
        {
            exp = new GameObject("Experiment");
            Undo.RegisterCreatedObjectUndo(exp, "Experiment");
        }
        var rot = GetOrAdd<SnapRotator>(exp);
        var log = GetOrAdd<ExperimentLogger>(exp);
        var game = GetOrAdd<TargetGame>(exp);
        rot.rig = rig;
        rot.centerEye = centerEye;
        game.rotator = rot;
        game.logger = log;
        game.rig = rig;
        game.centerEye = centerEye;
        game.pointer = FindDeep(rig, "RightControllerAnchor");
        if (game.pointer == null) Debug.LogWarning("[Setup] RightControllerAnchor not found; pointing will not work.");
        rot.snapAngleDeg = 90f;
        game.targetsPerRound = 1;          // one target at a time, none during a turn
        game.roundCount = 400;
        game.sessionSec = 600f;
        game.probeEvery = 0;   // stars off: with 90 deg snaps the star question measured turn counting
        game.probeAfterTurns = 4;
        game.showHints = false;
        game.maxSessionSec = 900f;
        game.pauseBetweenRoundsSec = 0.8f;
        var roomGo = GameObject.Find("Atmosphere Room");
        game.room = roomGo != null ? roomGo.transform : null;
        game.targetMaterial = ColorMaterial("Target", new Color(1f, 0.54f, 0.16f));
        // Demo palette: #ff8a2a, #e8457a, #8a5cf0 (cycled per target)
        game.targetMaterials = new[] {
            game.targetMaterial,
            ColorMaterial("Target2", new Color(0.91f, 0.27f, 0.48f)),
            ColorMaterial("Target3", new Color(0.54f, 0.36f, 0.94f)) };
        game.ringMaterial = RingMaterial();
        var kr = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(KoreanFontBuilder.FontPath);
        if (kr != null) game.panelFont = kr;
        game.targetMesh = BuiltinSphere();
        EditorUtility.SetDirty(rot);
        EditorUtility.SetDirty(game);

        // 5. Save ------------------------------------------------------------
        AssetDatabase.SaveAssets();
        var scene = EditorSceneManager.GetActiveScene();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Selection.activeGameObject = exp;
        Debug.Log("[Setup] Done. Press Play; in the simulator use Space to start, arrows to turn, C to switch condition.");
    }

    // ------------------------------------------------------------- helpers

    static T GetOrAdd<T>(GameObject go) where T : Component
    {
        var c = go.GetComponent<T>();
        return c != null ? c : Undo.AddComponent<T>(go);
    }

    internal static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t)
        {
            var f = FindDeep(c, name);
            if (f != null) return f;
        }
        return null;
    }

    static Shader LitShader()
    {
        var s = Shader.Find("Universal Render Pipeline/Lit");
        return s != null ? s : Shader.Find("Standard");
    }

    internal static Mesh BuiltinSphere()
    {
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        var mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(tmp);
        return mesh;
    }

    internal static Material RingMaterial()
    {
        string path = $"{Dir}/Ring.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            // Sprites/Default uses vertex colour + alpha, so LineRenderer colours and fades work.
            mat = new Material(Shader.Find("Sprites/Default"));
            AssetDatabase.CreateAsset(mat, path);
        }
        return mat;
    }

    internal static Material ColorMaterial(string name, Color c)
    {
        string path = $"{Dir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(LitShader());
            AssetDatabase.CreateAsset(mat, path);
        }
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", c);
        mat.color = c;
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
