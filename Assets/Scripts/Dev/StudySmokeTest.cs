#if UNITY_EDITOR
// Editor-only scripted run of the WA4 scene. Not compiled into builds.
// Start (Unity closed):
//   Unity -batchmode -projectPath . -executeMethod StudySmokeTest.Run -logFile <log>
// It opens WA4Study, enters Play Mode with a short session (6 main trials, 2 A/B
// pairs at two speeds, FMS every 5 s), plays it through keyboard events sent to the Input
// System (the same path as the simulator keys), checks the CSV files and exits
// with 0 (pass) or 1 (fail). Lines starting with [SMOKE] carry the result.
// The session is logged as P99; its files are moved to Logs/WA4Smoke afterwards.
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

public class StudySmokeTest : MonoBehaviour
{
    const string Flag = "WA4_SMOKE";
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    // Same run, recorded from the eye camera at 30 fps game time, slowed so the cues can be read.
    // Frames go to Logs/WA4Video/walkthrough (see StudyVideo.cs).
    public static void RunVideo()
    {
        SessionState.SetBool("WA4_VIDEO", true);
        Run();
    }

    // Booth demo only (WA3 timing), recorded from the eye camera for the backup video.
    // Frames go to Logs/WA4Video/demo_wa3.
    public static void RunDemoVideo()
    {
        SessionState.SetBool("WA5_DEMO_VIDEO", true);
        Run();
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/WA4Study.unity", OpenSceneMode.Single);   // runtime assembly: cannot see StudySceneSetup
        SessionState.SetBool(Flag, true);
        EditorApplication.EnterPlaymode();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        if (!SessionState.GetBool(Flag, false)) return;
        SessionState.SetBool(Flag, false);
        var t = new GameObject("Smoke Test").AddComponent<StudySmokeTest>();
        if (SessionState.GetBool("WA5_DEMO_VIDEO", false))
        {
            SessionState.SetBool("WA5_DEMO_VIDEO", false);
            t.pace = 0.8f;
            t.demoOnly = true;
            var v = StudyVideo.StartRecording("demo_wa3", 30);
            v.captionText = () => "";   // no experimenter caption: this is what the visitor sees
        }
        if (SessionState.GetBool("WA4_VIDEO", false))
        {
            SessionState.SetBool("WA4_VIDEO", false);
            t.pace = 0.7f;
            StudyVideo.StartRecording("walkthrough", 30);
        }
    }

    float pace;   // extra wait before each action (video only)
    bool demoOnly;   // RunDemoVideo: skip the study, record the booth demo
    CuedTurnStudy s;
    IEnumerator Pause() { if (pace > 0f) yield return new WaitForSeconds(pace); }
    Keyboard kb;
    Transform aim;
    readonly List<string> fails = new List<string>();
    readonly List<float> snapYaw = new List<float>();
    int rejectedSeen;

    object Get(object o, string n) => o.GetType().GetField(n, F).GetValue(o);
    string Str(string n) => Get(s, n).ToString();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); Debug.Log($"[SMOKE] {(ok ? "ok  " : "FAIL")} {what}"); }

    IEnumerator Start()
    {
        s = FindAnyObjectByType<CuedTurnStudy>();
        if (s == null) { Finish("no CuedTurnStudy in scene"); yield break; }
        var settings = ScriptableObject.Instantiate(InputSystem.settings);   // copy: the asset is not changed
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        InputSystem.settings = settings;
        kb = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();

        s.boothDemo = false;   // the study path first; the demo is checked after it (RunDemo)
        s.participantId = 99;
        s.trialsPerCell = 1;
        s.pointEvery = 2;
        s.abT90Sec = new[] { 0.30f, 0.50f };   // 2 speeds x 1 pair
        s.abPairsPerSpeed = 1;
        s.fmsIntervalSec = 5f;
        s.gapSec = 0.2f;
        aim = new GameObject("Smoke Aim").transform;
        s.pointer = aim;
        s.rotator.RotationFinished += (d, e, f) => snapYaw.Add(s.rig.eulerAngles.y);
        s.rotator.InputRejected += d => rejectedSeen++;

        StudyVideo.SeatEye(s.rig, s.centerEye, s.room);   // no tracking in batch mode: eye at seated height
        yield return new WaitForSeconds(1f);
        yield return Pause(); yield return Pause();
        Check(Str("state") == "Setup", "starts on setup page");
        if (demoOnly) { yield return RunDemo(true); Finish(null); yield break; }
        yield return Press(Key.C);
        Check(s.condition == RotationProfile.Spring && Mathf.Approximately(s.rotator.durationSec, 0.662f), "C switches to Spring, T = 0.662");
        float t90L = (float)Get(s, "t90Linear"), t90S = (float)Get(s, "t90Spring");
        Check(Mathf.Abs(t90L - 0.388f) < 0.002f && Mathf.Abs(t90S - 0.388f) < 0.002f, $"t90 Linear {t90L:0.0000}, Spring {t90S:0.0000}");
        yield return Pause(); yield return Pause();
        yield return Press(Key.Space);
        for (int i = 0; i < 6; i++) yield return Pause();
        Check(Str("state") == "Instructions", "Space shows participant page");
        yield return Press(Key.Space);
        Check(Str("state") == "Running", "Space starts the session");
        float yaw0 = s.rig.eulerAngles.y;
        bool triedWrong = false;

        float deadline = Time.time + 240f;
        while (Str("state") == "Running" && Time.time < deadline)
        {
            PlaceAim();
            switch (Str("phase"))
            {
                case "Cue":
                    if (s.rotator.IsRotating) break;
                    aim.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(s.rig.forward, Vector3.up) - Vector3.up * 0.15f);   // hand resting forward
                    yield return Pause();
                    int dir = (int)Get(Get(s, "cur"), "dir");
                    if (!triedWrong) { triedWrong = true; yield return Press(dir > 0 ? Key.LeftArrow : Key.RightArrow); }
                    yield return Press(dir > 0 ? Key.RightArrow : Key.LeftArrow);
                    while (s.rotator.IsRotating) yield return null;
                    break;
                case "Aim":
                    if (pace > 0f) yield return SwingAim((Vector3)Get(s, "targetPos"));
                    aim.rotation = Quaternion.LookRotation((Vector3)Get(s, "targetPos") - aim.position);
                    yield return null; yield return null;
                    yield return Press(Key.Enter);
                    break;
                case "Pointing":
                    yield return new WaitForSeconds(0.6f);
                    yield return Pause(); yield return Pause();
                    yield return Hold(Key.RightArrow, 0.3f);
                    yield return Press(Key.Enter);
                    break;
                case "Fms":
                    yield return new WaitForSeconds(0.6f);
                    yield return Pause();
                    if ((int)Get(s, "fmsValue") == 0) yield return Press(Key.UpArrow);   // stays at 1, far from the stop at 15
                    yield return Press(Key.Enter);
                    break;
                case "Remember":
                    Check(Mathf.Abs(Mathf.DeltaAngle(yaw0, s.rig.eulerAngles.y)) < 0.01f, "practice ends facing the start marker");
                    yield return new WaitForSeconds(2.1f);
                    yield return Pause();
                    yield return Press(Key.Enter);
                    Check(Str("phase") == "Cue" && Get(s, "home") == null, "trigger removes the marker and starts the main trials");
                    break;
                case "AbIntro":
                    yield return new WaitForSeconds(0.6f);
                    yield return Pause(); yield return Pause();
                    yield return Press(Key.Enter);
                    break;
                case "AbTurn":
                    if (s.rotator.IsRotating) break;
                    yield return Pause();
                    yield return Press((int)Get(s, "abDir") > 0 ? Key.RightArrow : Key.LeftArrow);
                    while (s.rotator.IsRotating) yield return null;
                    break;
                case "AbChoose":
                    yield return new WaitForSeconds(0.6f);
                    yield return Pause();
                    yield return Press(Key.Digit1);
                    break;
            }
            yield return null;
        }
        Check(Str("state") == "Done", $"session reaches Done (state {Str("state")}, {Time.time:0} s)");
        Check(rejectedSeen == 1, $"one wrong-direction push rejected ({rejectedSeen})");
        bool allNinety = true;
        float prev = yaw0;
        foreach (var y in snapYaw) { float d = Mathf.Abs(Mathf.DeltaAngle(prev, y)); if (Mathf.Abs(d - 90f) > 0.01f) allNinety = false; prev = y; }
        Check(allNinety, $"every snap turns the rig exactly 90 deg ({snapYaw.Count} snaps)");
        for (int i = 0; i < 4; i++) yield return Pause();   // end page in the video
        CheckFiles();
        yield return RunDemo();
        Finish(null);
    }

    // Booth demo: free turns with the profile toggle, one blind pair, vote count, back to setup. No logging.
    IEnumerator RunDemo(bool fromSetup = false)
    {
        if (!fromSetup)
        {
            yield return Press(Key.Space);                   // Done -> Setup
            Check(Str("state") == "Setup", "Space on the end page returns to setup");
        }
        yield return Press(Key.D);
        Check(s.boothDemo, "D turns the booth demo on");
        yield return Press(Key.R);
        Check((int)Get(s, "demoVotes") == 0, "R resets the booth votes");
        yield return Press(Key.Space);
        Check(Str("state") == "DemoLang", "Space shows the language screen");
        for (int i = 0; i < 4; i++) yield return Pause();
        yield return Press(System.Environment.GetEnvironmentVariable("DEMO_LANG") == "en" ? Key.Digit2 : Key.Digit1);
        Check(Str("state") == "DemoIntro", "a trigger picks the language and shows the demo page");
        for (int i = 0; i < 7; i++) yield return Pause();   // video: time to read the intro
        yield return Press(Key.Space);
        Check(Str("state") == "Demo" && Str("demoPhase") == "Free", "Space starts the demo (free turning)");
        float eps = 0.003f;
        Check((RotationProfile)Get(s, "demoProfile") == RotationProfile.Spring && Mathf.Abs(s.rotator.durationSec - s.demoDurationSec) < eps,
              $"demo starts on Spring, T = {s.rotator.durationSec:0.000}");
        float y0 = s.rig.eulerAngles.y;
        yield return Pause(); yield return Pause();
        yield return Press(Key.LeftArrow);
        while (s.rotator.IsRotating) yield return null;
        yield return null; yield return null;   // the rotator re-arms only after a frame with the stick at centre
        yield return Pause();
        yield return Press(Key.RightArrow);
        while (s.rotator.IsRotating) yield return null;
        yield return Pause();
        Check((int)Get(s, "demoTurns") == 2 && Mathf.Abs(Mathf.DeltaAngle(y0, s.rig.eulerAngles.y)) < 0.01f, $"free turns go both ways (turns {(int)Get(s, "demoTurns")}, net {Mathf.DeltaAngle(y0, s.rig.eulerAngles.y):0.0} deg)");
        yield return Press(Key.C);
        Check((RotationProfile)Get(s, "demoProfile") == RotationProfile.Linear && s.rotator.profile == RotationProfile.Linear
              && Mathf.Abs(s.rotator.durationSec - s.demoDurationSec) < eps, "C switches the demo to Linear, same T");
        Check(!s.logger.IsOpen, "demo writes no study logs");
        if (pace > 0f)   // video: show two Linear turns too
        {
            foreach (var k in new[] { Key.LeftArrow, Key.RightArrow })
            {
                yield return Pause(); yield return Pause();
                yield return Press(k);
                while (s.rotator.IsRotating) yield return null;
                yield return null; yield return null;
            }
            yield return Pause(); yield return Pause();
        }

        yield return Press(Key.Space);
        Check(Str("demoPhase") == "QuizCountdown" && !s.rotator.inputEnabled, "A starts the 3-2-1 countdown, turning locked");
        float goBy = Time.time + 6f;
        while (Str("demoPhase") != "QuizTurn" && Time.time < goBy) yield return null;
        Check(Str("demoPhase") == "QuizTurn" && Get(s, "target") != null, "GO: the first orb appears");
        bool linearFirst = (bool)Get(s, "quizLinearFirst");
        var profiles = new List<RotationProfile>();
        int seenStep = -1, shots = 0;
        float deadline = Time.time + 300f;
        while (Str("demoPhase") != "QuizChoose" && Time.time < deadline)
        {
            var tgt = Get(s, "target") as GameObject;
            if (Str("demoPhase") == "QuizTurn" && tgt != null && !s.rotator.IsRotating)
            {
                int step = (int)Get(s, "quizStep");
                if (step != seenStep) { seenStep = step; profiles.Add(s.rotator.profile); }
                Vector3 tp = (Vector3)Get(s, "targetPos");
                float off = Vector3.SignedAngle(Vector3.ProjectOnPlane(s.rig.forward, Vector3.up),
                                                Vector3.ProjectOnPlane(tp - s.centerEye.position, Vector3.up), Vector3.up);
                if (Mathf.Abs(off) > 45f)   // turn towards the ball, the short way
                {
                    yield return Pause();
                    yield return Press(off > 0f ? Key.RightArrow : Key.LeftArrow);
                    while (s.rotator.IsRotating) yield return null;
                    yield return null; yield return null;
                }
                else
                {
                    PlaceAim();
                    if (pace > 0f) yield return SwingAim(tp);
                    aim.rotation = Quaternion.LookRotation(tp - aim.position);
                    yield return null;
                    yield return Press(Key.Enter);
                    shots++;
                }
            }
            yield return null;
        }
        int hA = ((int[])Get(s, "hitRound"))[0], hB = ((int[])Get(s, "hitRound"))[1];
        Check(shots >= hA + hB && hA + hB >= 12, $"mission: 12 fading orbs per curve, played through ({hA} + {hB}, {shots} shots)");
        var want = linearFirst ? new[] { RotationProfile.Linear, RotationProfile.Spring } : new[] { RotationProfile.Spring, RotationProfile.Linear };
        Check(profiles.SequenceEqual(want), $"mission plays A then B ({string.Join("/", profiles)})");
        Check(Mathf.Abs(s.rotator.durationSec - s.demoDurationSec) < eps, $"mission uses the same T ({s.rotator.durationSec:0.000} s)");
        yield return new WaitForSeconds(0.6f);
        yield return Pause(); yield return Pause();
        yield return Press(Key.Digit1);
        Check(Str("demoPhase") == "Reveal" && (int)Get(s, "demoVotes") == 1 && (int)Get(s, "demoSpring") == (linearFirst ? 0 : 1),
              "choosing A reveals the answer and counts the vote");
        if (demoOnly) { for (int i = 0; i < 6; i++) yield return Pause(); yield break; }   // video ends on the reveal
        yield return new WaitForSeconds(0.6f);
        yield return Press(Key.Enter);
        Check(Str("demoPhase") == "Free" && s.rotator.inputEnabled && s.rotator.allowedDirection == 0, "trigger returns to free turning");
        yield return Press(Key.Backspace);
        Check(Str("state") == "Setup" && !s.rotator.inputEnabled && s.rotator.profile == s.condition, "B leaves the demo");
        yield return Press(Key.R);
        yield return Press(Key.D);
        Check(!s.boothDemo, "D turns the booth demo off again");
    }

    void PlaceAim()
    {
        Vector3 f = Vector3.ProjectOnPlane(s.rig.forward, Vector3.up).normalized;
        aim.position = s.centerEye.position + s.rig.right * 0.2f + Vector3.down * 0.35f + f * 0.3f;
    }

    // Turn the hand onto the target over 0.4 s, like a person would.
    IEnumerator SwingAim(Vector3 point)
    {
        Quaternion from = aim.rotation;
        for (float k = 0f; k < 1f; k += Time.deltaTime / 0.4f)
        {
            PlaceAim();
            aim.rotation = Quaternion.Slerp(from, Quaternion.LookRotation(point - aim.position), Mathf.SmoothStep(0f, 1f, k));
            yield return null;
        }
    }

    IEnumerator Press(Key k)
    {
        InputSystem.QueueStateEvent(kb, new KeyboardState(k));
        yield return null; yield return null;
        InputSystem.QueueStateEvent(kb, new KeyboardState());
        yield return null; yield return null;
    }

    IEnumerator Hold(Key k, float sec)
    {
        InputSystem.QueueStateEvent(kb, new KeyboardState(k));
        yield return new WaitForSeconds(sec);
        InputSystem.QueueStateEvent(kb, new KeyboardState());
        yield return null; yield return null;
    }

    // ---------------------------------------------------------------- files

    static List<Dictionary<string, string>> Csv(string path)
    {
        var lines = File.ReadAllLines(path);
        var head = lines[0].Split(',');
        return lines.Skip(1).Select(l => { var c = l.Split(','); return head.Select((h, i) => (h, v: i < c.Length ? c[i] : "")).ToDictionary(x => x.h, x => x.v); }).ToList();
    }

    static float Num(string v) => float.Parse(v, CultureInfo.InvariantCulture);

    void CheckFiles()
    {
        var dir = s.logger.Folder;
        var stamp = Directory.GetFiles(dir, "P99_S1_Spring_*_events.csv").OrderBy(p => p).LastOrDefault();
        if (stamp == null) { Check(false, "log files written"); return; }
        string prefix = stamp.Substring(0, stamp.Length - "events.csv".Length);
        string P(string k) => prefix + k + ".csv";

        var trials = Csv(P("trials"));
        Check(trials.Count == 9 && trials.Count(r => r["practice"] == "1") == 3, $"trials: 3 practice + 6 main ({trials.Count})");
        var cells = trials.Where(r => r["practice"] == "0").Select(r => r["angleDeg"] + "/" + r["dir"]).Distinct().Count();
        Check(cells == 6, $"main trials cover 3 angles x 2 directions ({cells})");
        Check(trials.All(r => Num(r["turnToHitSec"]) >= 0f && Num(r["cueToFirstTurnSec"]) >= 0f), "trial times are non-negative");
        Check(trials.Sum(r => int.Parse(r["wrongDirPushes"])) == 1, "the wrong push is in trials.csv");

        var rot = Csv(P("rotations"));
        var task = rot.Where(r => r["block"] != "ab").ToList();
        Check(task.Count == trials.Sum(r => int.Parse(r["snaps"])), $"snaps logged = snaps cued ({task.Count})");
        Check(task.All(r => r["profile"] == "Spring" && Mathf.Abs(Num(r["elapsedSec"]) - 0.662f) < 0.05f), "task snaps are Spring, about 0.662 s");
        var ab = rot.Where(r => r["block"] == "ab").ToList();
        Check(ab.Count == 4 && ab.Count(r => r["profile"] == "Linear") == 2, $"A/B: 4 snaps, 2 per profile ({ab.Count})");
        Check(ab.All(r => Mathf.Abs(Num(r["elapsedSec"]) - Num(r["durationSec"])) < 0.05f), "A/B snaps last their set duration");

        var pt = Csv(P("pointing"));
        Check(pt.Count == 3, $"pointing: 6 main / every 2 = 3 probes ({pt.Count})");
        Check(pt.All(r => { float v = Num(r["truthRelDeg"]); return Mathf.Abs(v - 90f * Mathf.Round(v / 90f)) < 0.05f; }), "pointing truth is a multiple of 90 deg (as expected with 90 deg snaps)");

        var fms = Csv(P("fms"));
        Check(fms.Any(r => r["kind"] == "minute") && fms.Any(r => r["kind"] == "end_main") && fms.Any(r => r["kind"] == "final"), $"FMS: interval, end_main and final ({fms.Count})");
        Check(fms.All(r => r["score"] != "" && int.Parse(r["score"]) >= 1), "FMS scores entered");

        var fmsT = fms.Select(r => Num(r["promptT"])).ToList();
        Check(fmsT.Zip(fmsT.Skip(1), (a, b) => b - a).All(d => d > 1.5f), "no two FMS questions back to back");

        var abRows = Csv(P("ab"));
        Check(abRows.Count == 2 && abRows.All(r => r["choice"] == "A" && r["chosenProfile"] == r["aProfile"]), $"A/B: 2 choices logged ({abRows.Count})");
        Check(abRows.Select(r => r["aProfile"]).Distinct().Count() == 2, "A is Linear in one pair and Spring in the other");
        Check(abRows.Select(r => r["t90Sec"]).Distinct().Count() == 2, $"A/B pairs at two speeds ({string.Join("/", abRows.Select(r => r["t90Sec"]))})");
        // Same t90 within a pair: Linear T = t90 / 0.7764, Spring T = t90 x 6.64 / 3.8897.
        bool matched = abRows.All(r =>
        {
            float t90 = Num(r["t90Sec"]);
            float Exp(string prof) => prof == "Linear" ? t90 / 0.7764f : t90 * 6.64f / 3.8897f;
            return Mathf.Abs(Num(r["aDurationSec"]) - Exp(r["aProfile"])) < 0.003f && Mathf.Abs(Num(r["bDurationSec"]) - Exp(r["bProfile"])) < 0.003f;
        });
        Check(matched, "A/B durations give the same t90 for both profiles");

        var head = Csv(P("head"));
        Check(head.Count > 100, $"head samples ({head.Count})");
        var ev = Csv(P("events"));
        Check(ev.Any(r => r["event"] == "session_end" && r["detail"].StartsWith("completed")), "session_end completed");

        var keep = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "WA4Smoke");
        Directory.CreateDirectory(keep);
        foreach (var f in Directory.GetFiles(dir, Path.GetFileName(prefix) + "*"))
            { var to = Path.Combine(keep, Path.GetFileName(f)); if (File.Exists(to)) File.Delete(to); File.Move(f, to); }
        Debug.Log($"[SMOKE] files moved to {keep}");
    }

    void Finish(string fatal)
    {
        if (fatal != null) fails.Add(fatal);
        Debug.Log(fails.Count == 0 ? "[SMOKE] PASS" : "[SMOKE] FAILED: " + string.Join(" | ", fails));
        if (Application.isBatchMode) EditorApplication.Exit(fails.Count == 0 ? 0 : 1);
        else EditorApplication.isPlaying = false;
    }
}
#endif
