// StudySceneSetup.cs  (Editor only)
// Menu: RotationCheck > Build WA4 Study Scene
// Batch: Unity -batchmode -quit -projectPath . -executeMethod StudySceneSetup.Build
// Written with AI assistance (Claude).
//
// Copies SampleScene (it has the Meta camera rig) to Assets/Scenes/WA4Study.unity
// if that does not exist yet, builds the same room as DemoRoom (RoomAtmosphere),
// adds a "Study" object with SnapRotator + StudyLogger + CuedTurnStudy wired to
// the rig, saves, and adds the scene to the build list AFTER the existing
// scenes (the first enabled scene is the one the APK opens; move it up by hand
// when the WA4 build is made). Safe to run again: the Study object is reused.

using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class StudySceneSetup
{
    const string Src = "Assets/Scenes/SampleScene.unity";
    public const string ScenePath = "Assets/Scenes/WA4Study.unity";

    [MenuItem("RotationCheck/Build WA4 Study Scene")]
    public static void Menu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Build();
    }

    public static void Build()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null && !AssetDatabase.CopyAsset(Src, ScenePath))
        {
            Debug.LogError($"[StudySetup] Could not copy {Src} to {ScenePath}.");
            return;
        }
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        if (!RoomAtmosphere.FindRig(out var rig, out var centerEye)) return;
        foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
            if (cam.name == "Main Camera" && !cam.transform.IsChildOf(rig)) Undo.DestroyObjectImmediate(cam.gameObject);

        Undo.RecordObject(rig, "Level rig");
        rig.rotation = Quaternion.Euler(0f, rig.eulerAngles.y, 0f);
        RoomAtmosphere.Build(rig, centerEye);

        // A copied scene must not carry DemoRoom's experiment object.
        var old = GameObject.Find("Experiment");
        if (old != null) Undo.DestroyObjectImmediate(old);

        var go = GameObject.Find("Study") ?? new GameObject("Study");
        var rot = GetOrAdd<SnapRotator>(go);
        var log = GetOrAdd<StudyLogger>(go);
        var study = GetOrAdd<CuedTurnStudy>(go);
        rot.rig = rig;
        rot.centerEye = centerEye;
        rot.inputEnabled = false;
        study.rotator = rot;
        study.logger = log;
        study.rig = rig;
        study.centerEye = centerEye;
        study.pointer = ExperimentSceneSetup.FindDeep(rig, "RightControllerAnchor");
        if (study.pointer == null) Debug.LogWarning("[StudySetup] RightControllerAnchor not found; pointing will not work.");
        var roomGo = GameObject.Find("Atmosphere Room");
        study.room = roomGo != null ? roomGo.transform : null;
        study.roomHalfSize = RoomAtmosphere.HalfSize;
        study.wallHeight = RoomAtmosphere.WallHeight;
        study.targetMaterial = ExperimentSceneSetup.ColorMaterial("Target", new Color(1f, 0.54f, 0.16f));
        study.homeMaterial = ExperimentSceneSetup.ColorMaterial("StartMarker", new Color(0.11f, 0.6f, 0.36f));
        study.ringMaterial = ExperimentSceneSetup.RingMaterial();
        study.targetMesh = ExperimentSceneSetup.BuiltinSphere();
        var kr = AssetDatabase.LoadAssetAtPath<TMPro.TMP_FontAsset>(KoreanFontBuilder.FontPath);
        if (kr != null) study.panelFont = kr;
        else Debug.LogWarning("[StudySetup] Korean font asset not found; run RotationCheck > Build Korean Font first.");
        EditorUtility.SetDirty(rot);
        EditorUtility.SetDirty(study);

        AssetDatabase.SaveAssets();
        var scene = EditorSceneManager.GetActiveScene();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        var list = EditorBuildSettings.scenes.ToList();
        if (!list.Any(s => s.path == ScenePath))
        {
            list.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }
        Selection.activeGameObject = go;
        Debug.Log($"[StudySetup] {ScenePath} built. Play: Space = next/start, arrows = turn / dial, Enter = trigger, 1/2 = A/B, C = condition.");
    }

    static T GetOrAdd<T>(GameObject go) where T : Component
    {
        var c = go.GetComponent<T>();
        return c != null ? c : Undo.AddComponent<T>(go);
    }
}
