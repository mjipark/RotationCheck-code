#if UNITY_EDITOR
// Editor-only video capture for the WA4 scene (no headset needed). Not compiled into builds.
//   Walkthrough: Unity -batchmode -projectPath . -executeMethod StudySmokeTest.RunVideo
//   Comparison : Unity -batchmode -projectPath . -executeMethod StudyVideo.RunCompare
// Frames (JPG) go to Logs/WA4Video/<name>/. Encode (in Logs/WA4Video):
//   ffmpeg -framerate 30 -i walkthrough/f%05d.jpg -c:v libx264 -pix_fmt yuv420p WA4_walkthrough.mp4
//   ffmpeg -framerate 60 -i compare_linear/f%05d.jpg -framerate 60 -i compare_spring/f%05d.jpg \
//     -filter_complex "[0]scale=960:540[a];[1]scale=960:540[b];[a][b]hstack" -c:v libx264 -pix_fmt yuv420p WA4_linear_vs_spring.mp4
// Time.captureFramerate fixes game time per frame, so the video runs at real speed however
// slow the batch-mode rendering is.
// The capture camera sits on CenterEyeAnchor (the participant's eye, one eye, no lens
// distortion). The caption strip at the bottom is an experimenter overlay; the
// participant never sees it.
using System.Collections;
using System.IO;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public class StudyVideo : MonoBehaviour
{
    const string CompareFlag = "WA4_COMPARE";
    public static string Root => Path.Combine(Directory.GetCurrentDirectory(), "Logs", "WA4Video");

    string folder;
    int frame;
    Camera cam;
    RenderTexture rt;
    Texture2D tex;
    TextMeshPro caption;
    CuedTurnStudy study;
    SnapRotator rot;
    public System.Func<string> captionText;

    // ------------------------------------------------------------ recording

    public static StudyVideo StartRecording(string name, int fps)
    {
        Time.captureFramerate = fps;
        // The Android (Quest) quality level uses the on-tile Mobile renderer, which refuses
        // off-screen rendering. Use the PC level for the capture only (Play Mode, not saved).
        // The Meta Quest build profile replaces the quality list, so set the PC pipeline asset directly.
        var pcAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.RenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        Debug.Log($"[VIDEO] quality '{QualitySettings.names[QualitySettings.GetQualityLevel()]}' of [{string.Join(", ", QualitySettings.names)}], pipeline {(QualitySettings.renderPipeline != null ? QualitySettings.renderPipeline.name : "default")} -> {(pcAsset != null ? pcAsset.name : "none")}");
        if (pcAsset != null) QualitySettings.renderPipeline = pcAsset;
        var v = new GameObject("Study Video").AddComponent<StudyVideo>();
        v.folder = Path.Combine(Root, name);
        if (Directory.Exists(v.folder)) Directory.Delete(v.folder, true);
        Directory.CreateDirectory(v.folder);
        return v;
    }

    /// <summary>Puts the eye at a seated 1.2 m above the room floor (no tracking in batch mode).</summary>
    public static void SeatEye(Transform rig, Transform eye, Transform room)
    {
        float floor = room != null ? room.position.y : rig.position.y;
        rig.position += Vector3.up * (floor + 1.2f - eye.position.y);
    }

    void Start()
    {
        study = FindAnyObjectByType<CuedTurnStudy>();
        rot = FindAnyObjectByType<SnapRotator>();
        var eye = rot.centerEye;
        var src = eye.GetComponent<Camera>();
        cam = new GameObject("Capture Camera").AddComponent<Camera>();
        cam.transform.SetParent(eye, false);
        cam.fieldOfView = 72f;   // vertical; about 104 deg horizontal at 16:9 (Quest 3S is ~96 x 90 per eye)
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 100f;
        if (src != null) { cam.clearFlags = src.clearFlags; cam.backgroundColor = src.backgroundColor; cam.cullingMask = src.cullingMask; }
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        cam.enabled = false;
        rt = new RenderTexture(1280, 720, 24) { antiAliasing = 4 };
        cam.targetTexture = rt;
        tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);

        caption = new GameObject("Caption").AddComponent<TextMeshPro>();
        caption.transform.SetParent(cam.transform, false);
        caption.transform.localPosition = new Vector3(0f, -0.62f, 1f);
        if (study != null && study.panelFont != null) caption.font = study.panelFont;
        caption.fontSize = 0.38f;
        caption.color = new Color(0.05f, 0.08f, 0.16f);   // dark on the light floor
        caption.alignment = TextAlignmentOptions.Center;
        caption.rectTransform.sizeDelta = new Vector2(1.9f, 0.1f);
        caption.textWrappingMode = TextWrappingModes.NoWrap;
        if (captionText == null && study != null) captionText = StudyCaption;
    }

    void LateUpdate()
    {
        if (captionText != null) { caption.text = captionText(); caption.ForceMeshUpdate(); }   // render is manual: update the mesh first
        cam.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        File.WriteAllBytes(Path.Combine(folder, $"f{frame++:00000}.jpg"), tex.EncodeToJPG(92));
    }

    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    object Get(object o, string n) => o.GetType().GetField(n, F).GetValue(o);

    string StudyCaption()
    {
        string state = Get(study, "state").ToString();
        if (state != "Running") return $"[experimenter view]  {state}   condition {study.condition}";
        string phase = Get(study, "phase").ToString();
        var cur = Get(study, "cur");
        string trial = cur == null ? "" :
            $"trial {Get(cur, "number")} ({((bool)Get(cur, "practice") ? "practice" : "main")}, {Get(cur, "angle")}° {((int)Get(cur, "dir") > 0 ? "right" : "left")})";
        if (phase.StartsWith("Ab")) trial = $"A/B pair {(int)Get(study, "abIdx") + 1}, this turn {rot.profile}";
        return $"[experimenter view]  {study.condition}  |  {phase}  |  {trial}  |  t {study.logger.T:0.0} s";
    }

    // ------------------------------------------------------- side-by-side

    // WA3 timing: both profiles run for the same T (linearDurationSec, 0.5 s). Frames go to compare_wa3_*.
    public static void RunCompareWA3()
    {
        SessionState.SetBool("WA3_TIMING", true);
        RunCompare();
    }

    public static void RunCompare()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/WA4Study.unity", OpenSceneMode.Single);
        SessionState.SetBool(CompareFlag, true);
        EditorApplication.EnterPlaymode();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void HookCompare()
    {
        if (!SessionState.GetBool(CompareFlag, false)) return;
        SessionState.SetBool(CompareFlag, false);
        var study = FindAnyObjectByType<CuedTurnStudy>();
        study.enabled = false;   // no session, no panel: just the room and the turns
        var drv = new GameObject("Compare Driver").AddComponent<CompareDriver>();
        drv.study = study;
        drv.wa3 = SessionState.GetBool("WA3_TIMING", false);
        SessionState.SetBool("WA3_TIMING", false);
    }

    class CompareDriver : MonoBehaviour
    {
        public CuedTurnStudy study;
        public bool wa3;
        IEnumerator Start()
        {
            var rot = study.rotator;
            StudyVideo.SeatEye(study.rig, study.centerEye, study.room);
            var c = study.room != null ? study.room.position : study.rig.position;
            Vector3 d = c - study.centerEye.position; d.y = 0f;
            study.rig.position += d;   // eye over the room centre, like a session start
            float yaw0 = study.rig.eulerAngles.y;
            Vector3 pos0 = study.rig.position;
            int[] turns = { 1, 1, -1, -1, -1, 1 };
            foreach (var p in new[] { RotationProfile.Linear, RotationProfile.Spring })
            {
                study.rig.SetPositionAndRotation(pos0, Quaternion.Euler(0f, yaw0, 0f));
                rot.profile = p;
                rot.snapAngleDeg = study.snapAngleDeg;
                rot.springK = study.springK;
                rot.durationSec = wa3 ? study.linearDurationSec
                                : p == RotationProfile.Spring ? study.springDurationSec : study.linearDurationSec;
                var v = StartRecording((wa3 ? "compare_wa3_" : "compare_") + p.ToString().ToLower(), 60);
                float lastYaw = study.rig.eulerAngles.y, speed = 0f, turnStart = -1f;
                v.captionText = () =>
                {
                    float y = study.rig.eulerAngles.y;
                    speed = Mathf.Abs(Mathf.DeltaAngle(lastYaw, y)) / Time.deltaTime;
                    lastYaw = y;
                    string tt = rot.IsRotating ? $"{Time.time - turnStart:0.00} s into turn" : "";
                    return $"{p}  T = {rot.durationSec:0.000} s   |   {speed,4:0} °/s   {tt}";
                };
                yield return new WaitForSeconds(1f);
                foreach (int dir in turns)
                {
                    turnStart = Time.time;
                    rot.GetType().GetMethod("Begin", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(rot, new object[] { dir });
                    // Same number of frames per turn in both runs so the two halves stay in step.
                    yield return new WaitForSeconds(1.2f);
                }
                yield return new WaitForSeconds(0.5f);
                Destroy(v.gameObject);
                yield return null;
            }
            Time.captureFramerate = 0;
            Debug.Log("[VIDEO] compare frames done");
            if (Application.isBatchMode) EditorApplication.Exit(0); else EditorApplication.isPlaying = false;
        }
    }

    void OnDestroy()
    {
        if (cam != null) Destroy(cam.gameObject);   // with its caption: the next recording makes its own
        if (rt != null) rt.Release();
        Debug.Log($"[VIDEO] {frame} frames in {folder}");
    }
}
#endif
