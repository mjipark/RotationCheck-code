// CuedTurnStudy.cs
// WA4 study task (scene: Assets/Scenes/WA4Study.unity). Written with AI assistance (Claude).
// Follows WA4_intro_related.tex, "방법" section:
//
//   * Rotation profiles with the same time to 90% of the angle (0.388 s):
//       Linear  T = 0.5 s    peak 360 deg/s, peak accel 1440 deg/s^2
//       Spring  T = 0.662 s  (k = 6.64) peak ~332 deg/s, peak accel ~9050 deg/s^2
//     Both are computed by SnapRotator; this script only sets durationSec per
//     profile. The t90 of both is computed from SnapRotator.Progress at session
//     start and logged (session_start), so a wrong setting shows in the data.
//   * Task: each trial shows a direction cue ("오른쪽으로 2번") and a target on
//     the wall that will be in front after 90 / 180 / 270 deg of turning in the
//     cued direction. Only the cued direction turns (SnapRotator.allowedDirection);
//     pushes the other way are logged and ignored. Input is locked during a snap
//     and after the last snap. The participant then points at the target with
//     the right controller and pulls the trigger.
//   * Same trial order in both conditions and for every participant (seed), and
//     the session ends by trial count, not by time, so the number of snaps is
//     identical across conditions (practice 6 + main 120 + A/B 12 by default).
//   * Every pointEvery-th main trial: point to the START direction (the wall
//     with the green marker at the start) on a top-down dial, without turning.
//     Practice has one probe with feedback. Practice turns net 0 deg, so the participant
//     faces the green start marker again; it stays until they confirm ("remember" step,
//     at least 2 s) and is removed for the main trials.
//   * FMS (0-20) every fmsIntervalSec, asked between trials and entered by the
//     participant (left stick up/down, trigger). fmsStopAt or more ends the
//     session at once ("fms_stop").
//   * Blind A/B block after the main trials: pairs of one 90 deg turn with each
//     profile, labelled A and B; the participant picks the more comfortable one
//     (left trigger = A, right = B). Pairs are run at several speeds (abT90Sec,
//     abPairsPerSpeed each); within a pair both turns have the same t90, so the
//     speed changes only between pairs and accumulated sickness affects A and B
//     alike. At each speed Linear comes first in half of the pairs. Pair order
//     is shuffled per participant and session. The main trials stay at 0.388 s.
//   * Head yaw/pitch relative to the body is logged every frame.
//
// Controls
//   Setup (experimenter): left stick up/down = participant, Y = session 1/2,
//     X = condition, A = participant instructions, A again = start, B = back.
//     Keyboard: Up/Down, S, C, Space, Backspace.
//   Running: left stick = turn, right controller + trigger (Enter) = point.
//     Stop: B + Y (Escape). Force quit: hold left Menu or both sticks (Q), 1 s.
//   Booth demo (demo day): right stick click (D) on the setup page toggles it,
//     left stick click (R) resets the booth votes. In the demo: left stick = turn,
//     X (C) = switch Linear/Spring, A (Space) = blind mission (hit MissionBalls balls with curve A,
//     then with curve B, pick the more comfortable one), B = back,
//     Before the intro: language screen, left trigger (1) = 한국어, right trigger (2) = English.
//   Both controllers are shown with Meta's controller model, which moves each button as it is pressed.

using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

public class CuedTurnStudy : MonoBehaviour
{
    enum State { Setup, Instructions, Running, Done, DemoLang, DemoIntro, Demo }
    enum DemoPhase { Free, QuizCountdown, QuizTurn, QuizGap, QuizChoose, Reveal }
    enum Phase { Cue, Aim, Gap, Pointing, PointFeedback, Fms, Remember, AbIntro, AbTurn, AbGap, AbChoose }
    enum AfterFms { Continue, StartAb, Finish }

    class Trial
    {
        public bool practice;
        public int number, angle, dir;
        public float offsetDeg, pitchDeg;
        public int Snaps => angle / 90;
    }

    [Header("References")]
    public SnapRotator rotator;
    public StudyLogger logger;
    public Transform rig;
    public Transform centerEye;
    [Tooltip("RightControllerAnchor")]
    public Transform pointer;
    [Tooltip("Atmosphere Room: its position is the room centre on the floor.")]
    public Transform room;
    public Material targetMaterial;
    public Material homeMaterial;
    [Tooltip("Vertex-colour material (Sprites/Default) for the panel, laser and dial.")]
    public Material ringMaterial;
    public TMP_FontAsset panelFont;
    public Mesh targetMesh;
    [Tooltip("Meta OVRControllerPrefab: shown on both hands, animates the buttons the visitor presses.")]
    public GameObject controllerPrefab;

    [Header("Session (set on the setup page)")]
    public int participantId = 1;
    public int sessionNumber = 1;
    public RotationProfile condition = RotationProfile.Linear;

    [Header("Rotation profiles (WA4: both reach 90% at 0.388 s)")]
    public float snapAngleDeg = 90f;
    public float linearDurationSec = 0.5f;
    public float springDurationSec = 0.662f;
    public float springK = 6.64f;

    [Header("Trials")]
    public int seed = 20261204;
    [Tooltip("Main trials = 3 angles x 2 directions x this.")]
    public int trialsPerCell = 10;
    public int pointEvery = 5;
    public float gapSec = 0.8f;
    public float targetSizeDeg = 5f;
    public float maxOffsetDeg = 10f;
    public float maxPitchDeg = 5f;
    public float aimPadDeg = 1f;

    [Header("FMS")]
    public float fmsIntervalSec = 60f;
    public int fmsStopAt = 15;

    [Header("A/B block")]
    [Tooltip("Time to 90% of the turn for the A/B speeds. Both profiles of a pair use the same value.")]
    public float[] abT90Sec = { 0.30f, 0.388f, 0.50f };
    public int abPairsPerSpeed = 2;
    int AbPairs => abPairs.Count;
    public float abGapSec = 1f;

    [Header("Pointing dial")]
    public float dialSpeedDegPerSec = 120f;
    public float answerLockSec = 0.5f;

    [Header("Room and safety")]
    public float roomHalfSize = 4f;
    public float wallHeight = 3f;
    public float laserLengthM = 8f;
    public float maxSessionSec = 1200f;
    public float quitHoldSec = 1f;

    [Header("Booth demo (demo day; nothing is logged)")]
    [Tooltip("Toggled on the setup page (right stick click / D) and remembered on the device.")]
    public bool boothDemo = false;
    [Tooltip("Duration T of every demo turn, the same for both profiles (WA3 design: same angle, same time, same mean speed).")]
    public float demoDurationSec = 0.5f;
    public float demoQuizGapSec = 1f;

    static readonly Color HitColor = new Color32(29, 154, 91, 255);
    const string Dim = "<color=#B4B6C6>", Key1 = "<color=#FFC94D><b>", End = "</b></color>";

    State state = State.Setup;
    Phase phase;
    float phaseT;
    readonly List<Trial> trials = new List<Trial>();
    int trialIdx, mainDone, probeIdx;
    Trial cur;
    int remaining, snapNo, wrongPushes, clickMisses;
    float cueT, firstTurnT, lastTurnEndT, rotStartT, headAtRotStart;
    GameObject target, home;
    Vector3 targetPos;
    float targetR, targetYaw;
    bool hover;

    // geometry
    Vector3 roomCentre;
    float floorY, eyeHeight, rigYaw0;

    // pointing
    GameObject dial;
    Transform dialArrow, truthArrow;
    float arrowDeg, startArrowDeg;
    System.Random dialRng;

    // FMS
    int fmsIndex, fmsMinutes, fmsValue;
    string fmsKind;
    float fmsDueT, fmsPromptT;
    AfterFms afterFms;

    // A/B
    class AbPair { public float t90; public bool linearFirst; }
    readonly List<AbPair> abPairs = new List<AbPair>();
    int abIdx, abStep, abDir;

    // UI and input
    InstructionPanel panel, hints;
    LineRenderer laser;
    Transform laserDot;
    Vector3 laserEnd;
    int stickHeldDir;
    float stickHoldT, quitHeld;
    string note = "";
    float t90Linear, t90Spring;

    // ------------------------------------------------------------- lifecycle

    void Start()
    {
        rotator.RotationStarted += OnRotationStarted;
        rotator.RotationFinished += OnRotationFinished;
        rotator.InputRejected += OnInputRejected;
        rotator.inputEnabled = false;
        rotator.allowedDirection = 0;
        if (room == null) { var r = GameObject.Find("Atmosphere Room"); if (r != null) room = r.transform; }
        t90Linear = T90(RotationProfile.Linear);
        t90Spring = T90(RotationProfile.Spring);
        SetProfile(condition);
        panel = InstructionPanel.Create(centerEye, ringMaterial, panelFont);
        hints = InstructionPanel.Create(centerEye, ringMaterial, panelFont);
        ShowControllers();
        CreateLaser();
        boothDemo = PlayerPrefs.GetInt(DemoPrefKey, boothDemo ? 1 : 0) == 1;
        demoSpring = PlayerPrefs.GetInt(DemoSpringKey, 0);
        demoVotes = PlayerPrefs.GetInt(DemoVotesKey, 0);
        boothBest = PlayerPrefs.GetInt(BestKey, 0);
        popClip = MakeTone(700f, 1400f, 0.14f, 30f);
        beepClip = MakeTone(660f, 660f, 0.12f, 22f);
        goClip = MakeTone(990f, 1480f, 0.3f, 9f);
        missClip = MakeTone(330f, 200f, 0.2f, 14f);
        ShowSetup();
    }

    void OnDestroy()
    {
        if (rotator == null) return;
        rotator.RotationStarted -= OnRotationStarted;
        rotator.RotationFinished -= OnRotationFinished;
        rotator.InputRejected -= OnInputRejected;
    }

    void Update()
    {
        UpdateLaser();
        UpdateForceQuit();
        if (quitHeld > 0f) return;
        switch (state)
        {
            case State.Setup:
                int step = StickStep();
                if (step != 0) { participantId = Mathf.Max(1, participantId + step); ShowSetup(); }
                if (Pressed(OVRInput.Button.Four, Key.S)) { sessionNumber = sessionNumber == 1 ? 2 : 1; ShowSetup(); }
                if (Pressed(OVRInput.Button.Three, Key.C))
                {
                    condition = condition == RotationProfile.Linear ? RotationProfile.Spring : RotationProfile.Linear;
                    SetProfile(condition);
                    ShowSetup();
                }
                if (Pressed(OVRInput.Button.SecondaryThumbstick, Key.D))
                {
                    boothDemo = !boothDemo;
                    PlayerPrefs.SetInt(DemoPrefKey, boothDemo ? 1 : 0);
                    PlayerPrefs.Save();
                    ShowSetup();
                }
                if (boothDemo && Pressed(OVRInput.Button.PrimaryThumbstick, Key.R))
                {
                    demoSpring = demoVotes = 0;
                    boothBest = 0;
                    PlayerPrefs.SetInt(DemoSpringKey, 0);
                    PlayerPrefs.SetInt(DemoVotesKey, 0);
                    PlayerPrefs.SetInt(BestKey, 0);
                    PlayerPrefs.Save();
                    ShowSetup();
                }
                if (Pressed(OVRInput.Button.One, Key.Space))
                {
                    if (boothDemo) { state = State.DemoLang; panel.ShowBare(LanguagePage()); }
                    else { state = State.Instructions; panel.ShowPage(ParticipantPage()); }
                }
                break;

            case State.DemoLang:
                if (Pressed(OVRInput.Button.Two, Key.Backspace)) { ShowSetup(); break; }
                string lang = ReadAbChoice();
                if (lang == null) break;
                english = lang == "B";
                PlayerPrefs.SetInt(LangKey, english ? 1 : 0);
                PlayerPrefs.Save();
                state = State.DemoIntro;
                panel.ShowPage(DemoPage(), DemoPageWidth);
                break;

            case State.DemoIntro:
                if (Pressed(OVRInput.Button.Two, Key.Backspace)) ShowSetup();
                else if (Pressed(OVRInput.Button.One, Key.Space) && !rotator.IsRotating) BeginDemo();
                break;

            case State.Demo:
                UpdateDemo();
                break;

            case State.Instructions:
                if (Pressed(OVRInput.Button.Two, Key.Backspace)) ShowSetup();
                else if (Pressed(OVRInput.Button.One, Key.Space) && !rotator.IsRotating) BeginSession();
                break;

            case State.Running:
                if (AbortPressed()) { Stop("restart"); break; }
                if (logger.T >= maxSessionSec) { Stop("time_cap"); break; }
                logger.Head(phase.ToString(), rotator.IsRotating, BodyYaw, HeadYaw, HeadPitch);
                UpdatePhase();
                break;

            case State.Done:
                if (Pressed(OVRInput.Button.One, Key.Space)) ShowSetup();
                break;
        }
    }

    // --------------------------------------------------------------- session

    void BeginSession()
    {
        note = "";
        SetProfile(condition);
        roomCentre = room != null ? room.position : new Vector3(centerEye.position.x, rig.position.y, centerEye.position.z);
        floorY = room != null ? room.position.y : rig.position.y;
        AlignParticipant();
        BuildTrials();
        BuildAbOrder();
        dialRng = new System.Random(seed + 2);
        trialIdx = mainDone = probeIdx = 0;
        fmsIndex = fmsMinutes = fmsValue = 0;
        abIdx = 0;
        logger.Open(participantId, sessionNumber, condition);
        logger.Event("session_start",
            Inv($"seed={seed};snap={snapAngleDeg};linearT={linearDurationSec};springT={springDurationSec};springK={springK};") +
            Inv($"t90Linear={t90Linear:0.000};t90Spring={t90Spring:0.000};trials={trials.Count};perCell={trialsPerCell};") +
            Inv($"pointEvery={pointEvery};fmsInterval={fmsIntervalSec};fmsStopAt={fmsStopAt};abT90={string.Join("/", abT90Sec)};abPerSpeed={abPairsPerSpeed};eyeHeight={eyeHeight:0.00}"));
        if (Mathf.Abs(t90Linear - t90Spring) > 0.01f)
            Debug.LogWarning($"[CuedTurnStudy] t90 differs: Linear {t90Linear:0.000} s, Spring {t90Spring:0.000} s");
        state = State.Running;
        home = MakeBall("Start Marker", homeMaterial, 0f, 0f, 6f, out _, out _);
        StartTrial();
    }

    void BuildTrials()
    {
        trials.Clear();
        var rng = new System.Random(seed);   // same order for every participant and both conditions
        int n = 1;
        foreach (var (a, d) in new[] { (90, 1), (270, -1), (180, 1) })   // net 0: practice ends facing the start marker
            trials.Add(new Trial { practice = true, number = n++, angle = a, dir = d });
        var main = new List<Trial>();
        for (int r = 0; r < trialsPerCell; r++)
            foreach (int a in new[] { 90, 180, 270 })
                foreach (int d in new[] { -1, 1 })
                    main.Add(new Trial { angle = a, dir = d });
        Shuffle(main, rng);
        foreach (var t in main) t.number = n++;
        trials.AddRange(main);
        foreach (var t in trials)
        {
            t.offsetDeg = (float)(rng.NextDouble() * 2 - 1) * maxOffsetDeg;
            t.pitchDeg = (float)(rng.NextDouble() * 2 - 1) * maxPitchDeg;
        }
    }

    void BuildAbOrder()
    {
        abPairs.Clear();
        for (int sp = 0; sp < abT90Sec.Length; sp++)
            for (int i = 0; i < abPairsPerSpeed; i++)   // Linear first in half the pairs at each speed
                abPairs.Add(new AbPair { t90 = abT90Sec[sp], linearFirst = (i + sp) % 2 == 0 });
        // Differs per participant and session so that A is not always the same profile.
        var rng = new System.Random(seed ^ (participantId * 7919 + sessionNumber * 104729));
        Shuffle(abPairs, rng);
        abDir = rng.Next(2) == 0 ? -1 : 1;
    }

    void Stop(string reason)
    {
        rotator.inputEnabled = false;
        rotator.allowedDirection = 0;
        DestroyTaskObjects();
        logger.Event("session_end", Inv($"{reason};t={logger.T:0.0};trialsDone={trialIdx};mainDone={mainDone};abDone={abIdx}"));
        logger.Close();
        SetProfile(condition);
        state = State.Done;
        string title = reason == "completed" ? "끝났습니다" : "중단되었습니다";
        panel.ShowPage($"<size=150%><b>{title}</b></size>\n수고하셨습니다.\n헤드셋을 벗어 주세요.", 1.1f, true);
        if (reason != "completed") note = $"Stopped: {reason} (trial {trialIdx}, t={logger.T:0} s)";
    }

    void DestroyTaskObjects()
    {
        if (target != null) Destroy(target);
        if (home != null) Destroy(home);
        if (dial != null) Destroy(dial);
        target = home = dial = null;
        hover = false;
    }

    // ----------------------------------------------------------------- phases

    void SetPhase(Phase p) { phase = p; phaseT = 0f; }

    void UpdatePhase()
    {
        phaseT += Time.deltaTime;
        switch (phase)
        {
            case Phase.Cue:
                if (TriggerDown()) { clickMisses++; logger.Event("click_during_cue", rotator.IsRotating ? "turning" : ""); }
                break;

            case Phase.Aim:
                hover = IsPointedAt(targetPos, targetR);
                target.transform.localScale = Vector3.one * targetR * 2f * (hover ? 1.15f : 1f);
                if (TriggerDown())
                {
                    if (hover) Hit();
                    else { clickMisses++; logger.Event("click_miss", $"trial={cur.number}"); }
                }
                break;

            case Phase.Gap:
                if (phaseT >= gapSec) NextStep();
                break;

            case Phase.Pointing:
                UpdateDial();
                if (TriggerDown() && phaseT >= answerLockSec) AnswerPointing();
                break;

            case Phase.PointFeedback:
                if (phaseT >= 2f) { Destroy(dial); dial = null; SetPhase(Phase.Gap); }
                break;

            case Phase.Fms:
                int step = StickStep();
                if (step != 0) { fmsValue = Mathf.Clamp(fmsValue + step, 0, 20); ShowFms(); }
                if ((TriggerDown() || Pressed(OVRInput.Button.One, Key.Space)) && phaseT >= answerLockSec) AnswerFms();
                break;

            case Phase.Remember:
                if ((TriggerDown() || Pressed(OVRInput.Button.One, Key.Space)) && phaseT >= RememberMinSec)
                {
                    Destroy(home); home = null;
                    logger.Event("main_start", Inv($"rememberSec={phaseT:0.00};bodyYaw={BodyYaw:0}"));
                    Prompt("");
                    StartTrial();
                }
                break;

            case Phase.AbIntro:
                if ((TriggerDown() || Pressed(OVRInput.Button.One, Key.Space)) && phaseT >= answerLockSec) StartAbTurn();
                break;

            case Phase.AbGap:
                if (phaseT >= abGapSec) StartAbTurn();
                break;

            case Phase.AbChoose:
                if (phaseT < answerLockSec) break;
                var kb = Keyboard.current;
                string ch = ReadAbChoice();
                if (ch != null) AnswerAb(ch);
                break;
        }
    }

    // What comes after a trial (and its probe): FMS if due, the next trial, or the end of the main block.
    void NextStep()
    {
        // After the last trial the end_main question replaces a due interval one (no two questions in a row).
        if (trialIdx < trials.Count && logger.T >= (fmsMinutes + 1) * fmsIntervalSec)
        {
            fmsMinutes = Mathf.FloorToInt(logger.T / fmsIntervalSec);   // one prompt even if several minutes passed
            StartFms("minute", fmsMinutes * fmsIntervalSec, AfterFms.Continue);
            return;
        }
        if (trialIdx < trials.Count) { StartTrial(); return; }
        StartFms("end_main", logger.T, AbPairs > 0 ? AfterFms.StartAb : AfterFms.Finish);
    }

    // ----------------------------------------------------------------- trials

    void StartTrial()
    {
        // Before the first main trial: the participant faces the start marker again (practice nets 0 deg);
        // it stays until they confirm, then it is removed for the rest of the session.
        if (home != null && !trials[trialIdx].practice) { StartRemember(); return; }
        cur = trials[trialIdx++];
        targetYaw = Mathf.DeltaAngle(0f, BodyYaw + cur.dir * cur.angle + cur.offsetDeg);
        target = MakeBall("Target", targetMaterial, targetYaw, cur.pitchDeg, targetSizeDeg, out targetPos, out targetR);
        remaining = cur.Snaps;
        snapNo = 0;
        wrongPushes = clickMisses = 0;
        cueT = logger.T;
        firstTurnT = lastTurnEndT = float.NaN;
        hover = false;
        rotator.allowedDirection = cur.dir;
        rotator.inputEnabled = true;
        logger.Event("cue", $"trial={cur.number};angle={cur.angle};dir={cur.dir};practice={(cur.practice ? 1 : 0)}");
        SetPhase(Phase.Cue);
        ShowCue();
    }

    const float RememberMinSec = 2f;   // look at the marker for at least this long

    void StartRemember()
    {
        rotator.inputEnabled = false;
        rotator.allowedDirection = 0;
        SetPhase(Phase.Remember);
        logger.Event("remember_shown", Inv($"bodyYaw={BodyYaw:0}"));
        Prompt("<b>초록 공 = 처음 정면</b>\n이 방향을 기억하세요. 곧 사라집니다.\n<size=90%>기억했으면 <b>트리거</b></size>");
    }

    void ShowCue()
    {
        string side = cur.dir > 0 ? "오른쪽" : "왼쪽";
        string head = cur.practice ? $"<size=90%>{Dim}연습 {cur.number}/3</color></size>\n" : "";
        Prompt(head + $"<size=150%><b>{side}</b>으로 <b>{remaining}</b>번</size>");
    }

    void Hit()
    {
        float hitT = logger.T;
        logger.Trial(cur.practice, cur.number, cur.angle, cur.dir, cur.Snaps, targetYaw, cueT, firstTurnT, lastTurnEndT, hitT,
                     wrongPushes, clickMisses, HeadYaw);
        Destroy(target); target = null; hover = false;
        Prompt("");
        if (!cur.practice) mainDone++;
        bool lastPractice = cur.practice && (trialIdx >= trials.Count || !trials[trialIdx].practice);
        if (lastPractice) { StartPointing(true); return; }
        if (!cur.practice && pointEvery > 0 && mainDone % pointEvery == 0) { StartPointing(false); return; }
        SetPhase(Phase.Gap);
    }

    // -------------------------------------------------------------- rotation

    void OnRotationStarted(int dir)
    {
        rotStartT = logger.T;
        headAtRotStart = HeadYaw;
        if (state == State.Running && phase == Phase.Cue && float.IsNaN(firstTurnT)) firstTurnT = rotStartT;
    }

    void OnRotationFinished(int dir, float elapsed, int frames)
    {
        if (state == State.Demo) { DemoRotationFinished(); return; }
        if (state != State.Running) return;
        string block = phase == Phase.AbTurn ? "ab" : cur != null && cur.practice ? "practice" : "main";
        int trialNo = phase == Phase.AbTurn ? abIdx + 1 : cur.number;
        snapNo++;
        logger.Rotation(block, trialNo, snapNo, rotator.profile, dir, rotStartT, rotator.durationSec, elapsed, frames, headAtRotStart, HeadYaw);

        if (phase == Phase.Cue)
        {
            remaining--;
            if (remaining > 0) { ShowCue(); return; }
            rotator.inputEnabled = false;
            rotator.allowedDirection = 0;
            lastTurnEndT = logger.T;
            SetPhase(Phase.Aim);
            Prompt(cur.practice ? "<size=90%><b>주황 공</b>을 오른쪽 컨트롤러로 가리키고 <b>트리거</b></size>" : "");
        }
        else if (phase == Phase.AbTurn)
        {
            rotator.inputEnabled = false;
            rotator.allowedDirection = 0;
            abStep++;
            if (abStep == 1) { SetPhase(Phase.AbGap); Prompt(""); }
            else { SetPhase(Phase.AbChoose); Prompt("<b>어느 회전이 더 편했나요?</b>\n왼쪽 트리거 = <b>A</b>    오른쪽 트리거 = <b>B</b>"); }
        }
    }

    void OnInputRejected(int dir)
    {
        if (state != State.Running) return;
        wrongPushes++;
        logger.Event("wrong_dir_push", $"phase={phase};dir={dir}");
    }

    // -------------------------------------------------------------- pointing

    void StartPointing(bool practiceProbe)
    {
        startArrowDeg = (float)(dialRng.NextDouble() * 360.0 - 180.0);   // random start, no anchor at "front"
        arrowDeg = startArrowDeg;
        BuildDial();
        SetPhase(Phase.Pointing);
        logger.Event("pointing_shown", $"probe={probeIdx};practice={(practiceProbe ? 1 : 0)}");
        Prompt("<b>처음 정면</b>(초록 공)은 지금 어느 쪽인가요?\n<size=90%>오른쪽 스틱으로 화살표를 돌리고 <b>트리거</b></size>");
        pointingPractice = practiceProbe;
    }

    bool pointingPractice;

    void UpdateDial()
    {
        float x = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch).x;
        var kb = Keyboard.current;
        if (kb != null) { if (kb.leftArrowKey.isPressed) x = -1f; if (kb.rightArrowKey.isPressed) x = 1f; }
        if (Mathf.Abs(x) > 0.15f) arrowDeg = Mathf.DeltaAngle(0f, arrowDeg + x * dialSpeedDegPerSec * Time.deltaTime);
        dialArrow.localRotation = Quaternion.Euler(0f, 0f, -arrowDeg);
    }

    void AnswerPointing()
    {
        float truth = Mathf.DeltaAngle(BodyYaw, 0f);   // start direction relative to the body, + = right
        if (pointingPractice) logger.Event("practice_pointing", Inv($"truth={truth:0};response={arrowDeg:0.0};sec={phaseT:0.00}"));
        else logger.Pointing(probeIdx++, cur.number, BodyYaw, truth, arrowDeg, startArrowDeg, phaseT);
        Prompt("");
        if (pointingPractice)
        {
            truthArrow.gameObject.SetActive(true);
            truthArrow.localRotation = Quaternion.Euler(0f, 0f, -truth);
            Prompt("<color=#5BD08F><b>초록 화살표</b></color>가 정답입니다.");
            SetPhase(Phase.PointFeedback);
            return;
        }
        Destroy(dial); dial = null;
        SetPhase(Phase.Gap);
    }

    // Top-down dial in front of the head: centre = you, up = where you face now.
    void BuildDial()
    {
        if (dial != null) Destroy(dial);
        dial = new GameObject("Pointing Dial");
        Vector3 f = Flat(centerEye.forward);
        dial.transform.position = centerEye.position + f * 0.9f + Vector3.down * 0.22f;
        dial.transform.rotation = Quaternion.LookRotation(f, Vector3.up);
        const float R = 0.2f;
        var circle = Line(dial.transform, "Circle", Color.white, 0.006f, 65);
        for (int i = 0; i <= 64; i++)
        {
            float a = i / 64f * Mathf.PI * 2f;
            circle.SetPosition(i, new Vector3(Mathf.Sin(a) * R, Mathf.Cos(a) * R, 0f));
        }
        var front = Line(dial.transform, "Front Tick", new Color(1f, 0.79f, 0.3f), 0.012f, 2);
        front.SetPosition(0, new Vector3(0f, R * 0.9f, 0f));
        front.SetPosition(1, new Vector3(0f, R * 1.12f, 0f));
        var label = new GameObject("Front Label").AddComponent<TextMeshPro>();
        label.transform.SetParent(dial.transform, false);
        label.transform.localPosition = new Vector3(0f, R * 1.3f, 0f);
        if (panelFont != null) label.font = panelFont;
        label.text = "지금 정면";
        label.fontSize = 0.5f;
        label.alignment = TextAlignmentOptions.Center;
        label.rectTransform.sizeDelta = new Vector2(0.4f, 0.08f);
        var me = Line(dial.transform, "You", Color.white, 0.03f, 2);
        me.SetPosition(0, new Vector3(0f, -0.01f, 0f));
        me.SetPosition(1, new Vector3(0f, 0.01f, 0f));
        dialArrow = Arrow(dial.transform, "Response Arrow", Color.white, R * 0.85f);
        truthArrow = Arrow(dial.transform, "Truth Arrow", HitColor, R * 0.85f);
        truthArrow.gameObject.SetActive(false);
    }

    Transform Arrow(Transform parent, string name, Color c, float len)
    {
        var holder = new GameObject(name).transform;
        holder.SetParent(parent, false);
        holder.localPosition = new Vector3(0f, 0f, -0.002f);
        var lr = Line(holder, "Shaft", c, 0.01f, 2);
        lr.SetPosition(0, Vector3.zero);
        lr.SetPosition(1, new Vector3(0f, len, 0f));
        var hd = Line(holder, "Head", c, 0.01f, 3);
        hd.SetPosition(0, new Vector3(-0.03f, len - 0.04f, 0f));
        hd.SetPosition(1, new Vector3(0f, len, 0f));
        hd.SetPosition(2, new Vector3(0.03f, len - 0.04f, 0f));
        return holder;
    }

    LineRenderer Line(Transform parent, string name, Color c, float width, int count)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.positionCount = count;
        lr.widthMultiplier = width;
        lr.numCapVertices = 2;
        lr.alignment = LineAlignment.TransformZ;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        if (ringMaterial != null) lr.sharedMaterial = ringMaterial;
        lr.startColor = lr.endColor = c;
        return lr;
    }

    // ------------------------------------------------------------------- FMS

    void StartFms(string kind, float dueT, AfterFms next)
    {
        rotator.inputEnabled = false;
        fmsKind = kind;
        fmsDueT = dueT;
        fmsPromptT = logger.T;
        afterFms = next;
        SetPhase(Phase.Fms);
        logger.Event("fms_prompt", $"index={fmsIndex};kind={kind}");
        ShowFms();
    }

    void ShowFms() => Prompt($"<b>지금 멀미는 어느 정도인가요?</b>\n<size=200%><b>{fmsValue}</b></size> {Dim}/ 20</color>\n" +
                             "<size=90%>0 = 전혀 없음 · 20 = 매우 심함\n왼쪽 스틱 위/아래로 고르고 <b>트리거</b></size>");

    void AnswerFms()
    {
        logger.Fms(fmsIndex++, fmsKind, fmsDueT, fmsPromptT, fmsValue);
        // Next interval counts from the answer: a question shown just before a boundary is not followed by another at once.
        fmsMinutes = Mathf.Max(fmsMinutes, Mathf.FloorToInt(logger.T / fmsIntervalSec));
        Prompt("");
        if (fmsValue >= fmsStopAt) { Stop("fms_stop"); return; }
        switch (afterFms)
        {
            case AfterFms.Continue: SetPhase(Phase.Gap); phaseT = gapSec; break;   // next step at once
            case AfterFms.StartAb: StartAb(); break;
            case AfterFms.Finish: Stop("completed"); break;
        }
    }

    // ------------------------------------------------------------------- A/B

    void StartAb()
    {
        abIdx = 0;
        abStep = 0;
        logger.Event("ab_start", $"pairs={AbPairs}");
        SetPhase(Phase.AbIntro);
        Prompt("<b>회전 비교</b>\n<b>A</b>와 <b>B</b>를 한 번씩 돌아 보고\n더 편한 쪽을 고르세요.\n<size=90%>시작: <b>트리거</b></size>");
    }

    void StartAbTurn()
    {
        var pair = abPairs[abIdx];
        bool isA = abStep == 0;
        SetProfile(isA == pair.linearFirst ? RotationProfile.Linear : RotationProfile.Spring, pair.t90);
        if (isA) snapNo = 0;
        rotator.allowedDirection = abDir;
        rotator.inputEnabled = true;
        SetPhase(Phase.AbTurn);
        string side = abDir > 0 ? "오른쪽" : "왼쪽";
        Prompt($"<size=90%>{Dim}비교 {abIdx + 1}/{AbPairs}</color></size>\n<size=150%><b>{(isA ? "A" : "B")}</b></size>\n{side}으로 1번");
    }

    void AnswerAb(string choice)
    {
        var pair = abPairs[abIdx];
        var a = pair.linearFirst ? RotationProfile.Linear : RotationProfile.Spring;
        var b = pair.linearFirst ? RotationProfile.Spring : RotationProfile.Linear;
        logger.Ab(abIdx, pair.t90, abDir, a, DurationFor(a, pair.t90), b, DurationFor(b, pair.t90), choice, phaseT);
        abIdx++;
        abStep = 0;
        abDir = -abDir;   // alternate direction across pairs; same direction within a pair
        if (abIdx < AbPairs) { SetPhase(Phase.AbGap); Prompt(""); return; }
        SetProfile(condition);
        StartFms("final", logger.T, AfterFms.Finish);
    }

    // ------------------------------------------------------------ booth demo
    // Demo day (WA5): free turning with a visible Linear/Spring toggle, and a
    // one-pair blind quiz whose answer is shown afterwards. Both profiles use
    // the same duration T (demoDurationSec), as in the WA3 design and the pilot. Nothing goes to the
    // study logs; only the booth vote count is kept on the device (PlayerPrefs).
    // The votes are informal and are not study data.

    const string LangKey = "boothLangEn";
    const float DemoPageWidth = 2.4f;   // wide, so few lines wrap and the page stays short (before DemoScale)
    const float DemoScale = 0.9f;       // booth demo panels at 90%: the (short) intro page fits in view on the Quest 3S
    // Small blank line between sections of a page.
    const string Gap = "<size=45%> </size>\n";
    const float DemoPromptBottom = 0.17f;   // 6.5 deg: clear of the 5 deg balls
    const string DemoPrefKey = "boothDemo", DemoSpringKey = "boothDemoSpring", DemoVotesKey = "boothDemoVotes";
    // Written as dark-panel colours; InstructionPanel.Recolour maps them to the light palette:
    // linear = amber, spring = violet, button names = accent blue, so no two meanings share a colour.
    const string LinCol = "<color=#E8A13A>", SprCol = "<color=#9B98FF>";
    static string Cap(string k) => InstructionPanel.Cap(k);
    void Hint(string s) => hints.ShowHint(s);

    // Language of the booth demo, chosen once on the language screen (the setup page and the
    // study stay Korean).
    bool english;
    string L(string ko, string en) => english ? en : ko;
    // Button as a controller-style icon (Ⓐ, Ⓡ, ◀◉▶ ...), the same in both languages. `ko` names it
    // where a page spells the button out next to its icon.
    // Triggers have no letter on the controller, so they are written out ("오른쪽 트리거") instead of an icon.
    static bool IsTrigger(string en) => en.Contains("rigger");
    string K(string ko, string en) => IsTrigger(en) ? $"<color=#FFC94D><b>{L(ko, en)}</b></color>" : InstructionPanel.Btn(en);
    string KN(string ko, string en) => IsTrigger(en) ? K(ko, en) : $"{InstructionPanel.Btn(en)} <color=#FFC94D>{L(ko, en)}</color>";   // icon + name

    // One pill: both languages side by side, the trigger for each under it.
    static string LanguagePage() =>
        "<size=170%><b>한국어</b><pos=58%>English</size>\n" +
        "<size=95%><color=#FFC94D><b>왼쪽 트리거</b></color><pos=58%><color=#FFC94D><b>Right trigger</b></color></size>";

    // Meta's controller model on each hand. OVRControllerHelper picks the model for the connected
    // controllers and animates the stick, buttons and triggers as they are pressed.
    void ShowControllers()
    {
        if (controllerPrefab == null || rig == null) return;
        foreach (var t in rig.GetComponentsInChildren<Transform>(true))
        {
            bool left = t.name == "LeftControllerAnchor", right = t.name == "RightControllerAnchor";
            if (!left && !right) continue;
            var go = Instantiate(controllerPrefab, t, false);
            var h = go.GetComponent<OVRControllerHelper>();
            if (h == null) continue;
            h.m_controller = left ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            h.m_showState = OVRInput.InputDeviceShowState.Always;
        }
    }

    RotationProfile revealA, revealB, revealPicked;

    // Blind mission, "beat the clock": a glowing orb appears 90, 180 or 270 deg away; the visitor
    // turns to it (either way) and shoots it with the right trigger, MissionBalls orbs per curve, as
    // fast as they can. The time of each round is shown, and the booth's best round is kept on the device.
    // Fading orbs: MissionBalls orbs per round, one at a time. Each fades (shrinks) and vanishes after
    // OrbLife seconds (shorter for each orb); hit it before then. Next orb comes right after a hit or a miss. Score = hits.
    const int MissionBalls = 12;
    // Speeds up: the first orb lasts OrbLifeStart s, the last OrbLifeEnd s (same schedule in A and B).
    const float OrbLifeStart = 3.5f, OrbLifeEnd = 2.5f;
    float OrbLife => Mathf.Lerp(OrbLifeStart, OrbLifeEnd, OrbIndex / (float)(MissionBalls - 1));
    const string BestKey = "boothBestHits";
    int missionHits, missionMiss, boothBest;
    float missionStartT, orbT0;
    readonly float[] missionSec = new float[2];
    readonly int[] hitRound = new int[2];
    readonly System.Text.StringBuilder orbMarks = new System.Text.StringBuilder();
    int OrbIndex => missionHits + missionMiss;
    Transform glow;          // pulsing halo around the current orb
    AudioClip popClip, beepClip, goClip, missClip;

    // Game layer (space orbs). Identical for both curves, so it cannot favour one:
    //   * the same orb sequence (direction and offset of each orb, relative to where you face) in A and B;
    //   * 3-2-1-GO countdown before each round (turning locked until GO);
    //   * a rank per round from its time (S/A/B/C).
    readonly int[] orbAway = new int[MissionBalls];
    readonly float[] orbJitter = new float[MissionBalls];
    int lastCount;
    readonly string[] rankRound = new string[2];

    static string Rank(int hits) => hits >= 12 ? "S" : hits >= 10 ? "A" : hits >= 7 ? "B" : "C";
    static string RankCol(string r) => r == "S" ? "#FFD166" : r == "A" ? "#8FE3B0" : r == "B" ? "#8FC8FF" : "#B4B6C6";
    string RankTag(int step) => $"<color={RankCol(rankRound[step])}><b>{rankRound[step]}</b></color>";
    DemoPhase demoPhase;
    float demoT;
    int demoTurns, demoSpring, demoVotes, quizStep;
    bool quizLinearFirst;
    RotationProfile demoProfile = RotationProfile.Spring;

    void BeginDemo()
    {
        note = "";
        roomCentre = room != null ? room.position : new Vector3(centerEye.position.x, rig.position.y, centerEye.position.z);
        floorY = room != null ? room.position.y : rig.position.y;
        AlignParticipant();
        DestroyTaskObjects();
        // No green start marker in the demo: it belongs to the study's "point to the start" task.
        demoTurns = 0;
        // Demo balls sit at eye height (pitch 0, 5 deg radius): the prompt and the button bar sit
        // 6.5 deg from the view centre instead of 12, so the visitor need not look up or down.
        panel.promptBottom = hints.promptBottom = DemoPromptBottom;
        state = State.Demo;
        StartDemoFree();
    }

    void StartDemoFree()
    {
        if (target != null) { Destroy(target); target = null; glow = null; hover = false; }
        demoPhase = DemoPhase.Free;
        demoT = 0f;
        SetDemoProfile(demoProfile);
        rotator.allowedDirection = 0;
        rotator.inputEnabled = true;
        ShowDemoFree();
    }

    // WA3 timing: both profiles run for the same T (Spring reaches 99% of the angle within T).
    void SetDemoProfile(RotationProfile p)
    {
        SetProfile(p);
        rotator.durationSec = demoDurationSec;
    }

    string ProfileName(RotationProfile p) =>
        p == RotationProfile.Linear ? $"{LinCol}<b>{L("선형", "Linear")}</b></color>" : $"{SprCol}<b>{L("스프링", "Spring")}</b></color>";

    string ProfileHow(RotationProfile p) => p == RotationProfile.Linear
        ? L("처음부터 끝까지 고르게 빨라졌다가 느려짐", "Speeds up and slows down evenly, start to finish")
        : L("출발할 때 확 돌고, 끝에서 천천히 멈춤", "Kicks off fast, then eases to a gentle stop");

    string ProfileShort(RotationProfile p) => p == RotationProfile.Linear
        ? L("고르게 빨라졌다 느려짐", "Even speed-up and slow-down")
        : L("확 출발해서 천천히 멈춤", "Fast start, gentle stop");

    // The buttons go in the bar below the view, so the top prompt stays at three short lines.
    void ShowDemoFree()
    {
        // No turn counter: the text stays the same while turning, so the panel does not pop on every turn.
        Prompt($"<size=90%>{Dim}{L("지금 방식", "Now")}</color></size>  <size=150%>{ProfileName(demoProfile)}</size>\n" +
               $"<size=90%>{ProfileShort(demoProfile)} ({L($"{demoDurationSec:0.0}초에 90°", $"90° in {demoDurationSec:0.0} s")})</size>");
        Hint($"<size=85%>{K("왼쪽 스틱", "Left stick")} {L("돌기", "turn")}   {K("X", "X")} {L("방식 바꾸기", "switch curve")}   " +
             $"{K("A", "A")} {L("미션", "mission")}   {K("B", "B")} {L("나가기", "exit")}</size>");
    }

    void UpdateDemo()
    {
        demoT += Time.deltaTime;
        if (Pressed(OVRInput.Button.Two, Key.Backspace)) { EndDemo(); return; }
        switch (demoPhase)
        {
            case DemoPhase.Free:
                if (rotator.IsRotating) break;
                if (Pressed(OVRInput.Button.Three, Key.C))
                {
                    demoProfile = demoProfile == RotationProfile.Linear ? RotationProfile.Spring : RotationProfile.Linear;
                    SetDemoProfile(demoProfile);
                    ShowDemoFree();
                }
                else if (Pressed(OVRInput.Button.One, Key.Space)) StartQuiz();
                break;

            case DemoPhase.QuizCountdown:
                int left = 3 - Mathf.FloorToInt(demoT);
                if (left != lastCount)
                {
                    lastCount = left;
                    if (left > 0) { PlayAtEye(beepClip); ShowCountdown(left); }
                    else { PlayAtEye(goClip); BeginRound(); }
                }
                break;

            case DemoPhase.QuizTurn:
                if (target == null) break;
                float life = (Time.time - orbT0) / OrbLife;
                if (life >= 1f) { MissionOrbDone(false); break; }   // faded away: a miss
                hover = IsPointedAt(targetPos, targetR);
                // shrinks to 45% as it fades; the hit test keeps the full size so a shrinking orb is still fair
                target.transform.localScale = Vector3.one * targetR * 2f * Mathf.Lerp(1f, 0.45f, life * life) * (hover ? 1.15f : 1f);
                if (glow != null) glow.localScale = Vector3.one * (1.4f + 0.15f * Mathf.Sin(Time.time * 6f));
                if (TriggerDown() && hover) MissionOrbDone(true);
                break;

            case DemoPhase.QuizGap:   // the round's rank, then round B or the choice
                if (demoT < 2.6f) break;
                if (quizStep == 1) StartQuizTurn();
                else { demoPhase = DemoPhase.QuizChoose; demoT = 0f; ShowQuizChoose(); }
                break;

            case DemoPhase.QuizChoose:
                if (demoT < answerLockSec) break;
                string ch = ReadAbChoice();
                if (ch != null) AnswerQuiz(ch);
                break;

            case DemoPhase.Reveal:
                if (demoT >= answerLockSec && (TriggerDown() || Pressed(OVRInput.Button.One, Key.Space))) StartDemoFree();
                break;
        }
    }

    void StartQuiz()
    {
        quizLinearFirst = Random.value < 0.5f;
        quizStep = 0;
        // One orb sequence for the whole mission: both curves get exactly the same turns.
        int[] away = { 90, 180, -90 };
        for (int k = 0; k < MissionBalls; k++)
        {
            orbAway[k] = away[Random.Range(0, away.Length)];
            orbJitter[k] = Random.Range(-8f, 8f);
        }
        StartQuizTurn();
    }

    // One round with curve A (quizStep 0) or B (1): countdown first, turning locked until GO.
    void StartQuizTurn()
    {
        bool isA = quizStep == 0;
        SetDemoProfile(isA == quizLinearFirst ? RotationProfile.Linear : RotationProfile.Spring);
        rotator.allowedDirection = 0;
        rotator.inputEnabled = false;
        demoPhase = DemoPhase.QuizCountdown;
        demoT = 0f;
        lastCount = -1;
    }

    void ShowCountdown(int n)
    {
        string ab = quizStep == 0 ? "A" : "B";
        Prompt($"<size=85%>{Dim}{L($"미션 {ab} · 에너지 오브 {MissionBalls}개", $"Mission {ab} · {MissionBalls} energy orbs")}</color></size>\n" +
               $"<size=230%><b>{n}</b></size>");
        Hint($"<size=85%>{Dim}{L("준비!", "Get ready!")}</color></size>");
    }

    void BeginRound()
    {
        rotator.inputEnabled = true;
        demoPhase = DemoPhase.QuizTurn;
        demoT = 0f;
        missionHits = missionMiss = 0;
        orbMarks.Clear();
        missionStartT = Time.time;
        SpawnMissionBall();
        ShowQuizTurn();
    }

    void PlayAtEye(AudioClip c) { if (c != null && centerEye != null) AudioSource.PlayClipAtPoint(c, centerEye.position, 0.8f); }

    void SpawnMissionBall()
    {
        float yaw = Mathf.DeltaAngle(0f, BodyYaw + orbAway[OrbIndex] + orbJitter[OrbIndex]);
        orbT0 = Time.time;
        target = MakeBall("Target", targetMaterial, yaw, 0f, targetSizeDeg, out targetPos, out targetR);
        hover = false;
        // Glowing orb: the orange lights itself (emission), and a soft see-through halo pulses around it.
        var orb = target.GetComponent<MeshRenderer>().material;
        orb.EnableKeyword("_EMISSION");
        orb.SetColor("_EmissionColor", new Color(1f, 0.38f, 0.05f) * 0.55f);   // glows but stays orange
        var g = new GameObject("Glow");
        g.transform.SetParent(target.transform, false);
        if (targetMesh != null) g.AddComponent<MeshFilter>().sharedMesh = targetMesh;
        var gr = g.AddComponent<MeshRenderer>();
        gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (ringMaterial != null) gr.material = new Material(ringMaterial) { color = new Color(1f, 0.62f, 0.2f, 0.3f) };
        glow = g.transform;
    }

    // Short sine sweep f0 -> f1 with exponential decay, made in code so no audio asset is needed.
    static AudioClip MakeTone(float f0, float f1, float dur, float decay)
    {
        const int rate = 44100;
        int n = (int)(rate * dur);
        var d = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            phase += Mathf.Lerp(f0, f1, t / dur) / rate;
            d[i] = Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Exp(-t * decay) * 0.7f;
        }
        var clip = AudioClip.Create("Tone", n, 1, rate, false);
        clip.SetData(d, 0);
        return clip;
    }

    void MissionOrbDone(bool hit)
    {
        if (hit) { if (popClip != null) AudioSource.PlayClipAtPoint(popClip, targetPos, 1f); missionHits++; }   // pop from the orb's direction
        else { PlayAtEye(missClip); missionMiss++; }
        orbMarks.Append(hit ? "<color=#FFC94D>●</color>" : "<color=#FF8A7A>×</color>");
        Destroy(target); target = null; glow = null; hover = false;
        if (OrbIndex < MissionBalls) { SpawnMissionBall(); ShowQuizTurn(); return; }
        missionSec[quizStep] = Time.time - missionStartT;
        hitRound[quizStep] = missionHits;
        rankRound[quizStep] = Rank(missionHits);
        if (missionHits > boothBest)
        {
            boothBest = missionHits;
            PlayerPrefs.SetInt(BestKey, boothBest);
            PlayerPrefs.Save();
        }
        rotator.inputEnabled = false;
        PlayAtEye(goClip);
        quizStep++;
        demoT = 0f;
        demoPhase = DemoPhase.QuizGap;
        ShowQuizGap();
    }

    void ShowQuizTurn()
    {
        string ab = quizStep == 0 ? "A" : "B";
        string dots = $"{orbMarks}{Dim}{new string('○', MissionBalls - OrbIndex)}</color>";
        Prompt($"<size=85%>{Dim}{L("미션", "Mission")}</color> <b>{ab}</b></size>\n" +
               $"<size=130%><b>{L("사라지기 전에 맞춰보자!", "Hit it before it fades!")}</b></size>\n" +
               $"<size=80%><cspace=0.15em>{dots}</cspace></size>  <b>{missionHits}</b>{Dim}/{MissionBalls}</color>");
        Hint($"<size=85%>{K("왼쪽 스틱", "Left stick")} {L("돌기", "turn")}   {K("오른쪽 트리거", "Right trigger")} {L("맞추기", "shoot")}   " +
             $"{K("B", "B")} {L("나가기", "exit")}</size>");
    }

    void ShowQuizGap()
    {
        int st = quizStep - 1;
        string ab = st == 0 ? "A" : "B";
        string next = st == 0
            ? L("이번엔 다른 방식으로 미션 <b>B</b>! 더 높은 랭크 노려보자!", "Now mission <b>B</b> with the other curve. Go for a higher rank!")
            : L("둘 다 끝! 이제 비교해보자", "Both done! Time to compare");
        Prompt($"{L($"미션 {ab}", $"Mission {ab}")}  <size=200%>{RankTag(st)}</size> {L("랭크!", "rank!")}\n" +
               $"<size=90%>{L($"{MissionBalls}개 중 <b>{hitRound[st]}개</b> 맞춤", $"<b>{hitRound[st]}</b> of {MissionBalls} hit")}</size>\n" +
               $"<size=85%>{Dim}{next}</color></size>");
        Hint("");
    }

    void ShowQuizChoose()
    {
        Prompt($"<size=130%><b>{L("어느 회전이 내 눈에 더 편했을까?", "Which one felt more comfortable?")}</b></size>");
        Hint($"{KN("왼쪽 트리거", "Left trigger")}  <size=130%><b>A</b></size>        {KN("오른쪽 트리거", "Right trigger")}  <size=130%><b>B</b></size>");
    }

    void DemoRotationFinished()
    {
        demoTurns++;   // counted for the log only, not shown
    }

    void AnswerQuiz(string choice)
    {
        var a = quizLinearFirst ? RotationProfile.Linear : RotationProfile.Spring;
        var b = quizLinearFirst ? RotationProfile.Spring : RotationProfile.Linear;
        var picked = choice == "A" ? a : b;
        demoVotes++;
        if (picked == RotationProfile.Spring) demoSpring++;
        PlayerPrefs.SetInt(DemoVotesKey, demoVotes);
        PlayerPrefs.SetInt(DemoSpringKey, demoSpring);
        PlayerPrefs.Save();
        demoPhase = DemoPhase.Reveal;
        demoT = 0f;
        revealA = a; revealB = b; revealPicked = picked;
        ShowReveal();
    }

    void ShowReveal()
    {
        string spring = ProfileName(RotationProfile.Spring);
        Prompt(L($"내가 고른 건 <size=130%>{ProfileName(revealPicked)}</size>\n", $"You picked <size=130%>{ProfileName(revealPicked)}</size>\n") +
               $"<size=90%>{L("미션 A", "Mission A")} = {ProfileName(revealA)}  {RankTag(0)} · {hitRound[0]}/{MissionBalls}\n" +
               $"{L("미션 B", "Mission B")} = {ProfileName(revealB)}  {RankTag(1)} · {hitRound[1]}/{MissionBalls}</size>\n" +
               $"<size=90%>{Dim}{L($"파일럿(3명): </color>{spring}{Dim}이 100회전당 멀미 13% 낮음", $"Pilot (3 people): </color>{spring}{Dim} had 13% less sickness per 100 turns")}</color></size>");
        Hint($"<size=85%>{K("오른쪽 트리거", "Right trigger")} {L("계속", "continue")}   " +
             $"{Dim}{L($"부스 최고 기록 {boothBest}/{MissionBalls} · {demoVotes}명 중 {demoSpring}명이 스프링", $"Booth best {boothBest}/{MissionBalls} · {demoSpring} of {demoVotes} picked Spring")}</color></size>");
    }

    void EndDemo()
    {
        rotator.inputEnabled = false;
        rotator.allowedDirection = 0;
        DestroyTaskObjects();
        SetProfile(condition);
        Prompt("");
        Hint("");
        panel.promptBottom = hints.promptBottom = 0.32f;
        ShowSetup();
    }

    static string ReadAbChoice()
    {
        var kb = Keyboard.current;
        bool a = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.LTouch) || (kb != null && kb.digit1Key.wasPressedThisFrame);
        bool b = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch) || (kb != null && kb.digit2Key.wasPressedThisFrame);
        return a != b ? (a ? "A" : "B") : null;
    }

    // Seen by the visitor.
    // Laid out like the poster. The study result is NOT shown here, only after the visitor's blind
    // vote (Reveal), so it cannot sway the vote.
    // Sections: who/what, the question, the two curves, the buttons, safety, then one big call to action.
    string DemoPage()
    {
        string curves = $"{ProfileName(RotationProfile.Linear)}<pos=18%>{ProfileHow(RotationProfile.Linear)}\n" +
                        $"{ProfileName(RotationProfile.Spring)}<pos=18%>{ProfileHow(RotationProfile.Spring)}\n";
        // All buttons on one line (icons as on the controller), so the page stays short.
        string buttons = $"<size=90%>{K("", "Left stick")} {L("돌기", "turn")}    {K("", "X")} {L("회전방식 바꾸기", "switch curve")}    " +
                         $"{K("", "A")} {L("미션", "mission")}    {K("", "B")} {L("나가기", "exit")}</size>\n";
        return english
            ? $"<size=130%><b>Both turn 90° in {demoDurationSec:0.0} s. Which makes you less dizzy?</b></size>\n" +
              $"<size=85%>{Dim}Same angle, same time. Only <b>when it accelerates hardest</b> differs.</color></size>\n" + Gap +
              curves + Gap + buttons +
              $"<size=85%>{Dim}Mission: hit 12 fading energy orbs with each hidden curve, get ranked, then pick the comfier one.</color></size>\n" + Gap +
              $"<align=center><size=115%>Press {K("", "A")} to start</size></align>"
            : $"<size=130%><b>똑같이 {demoDurationSec:0.0}초 도는데, 어느 쪽이 덜 어지러울까?</b></size>\n" +
              $"<size=85%>{Dim}각도도 시간도 같고, 다른 건 <b>언제 세게 가속하느냐</b> 하나뿐임</color></size>\n" + Gap +
              curves + Gap + buttons +
              $"<size=85%>{Dim}미션: 숨겨진 두 방식으로, 사라지는 에너지 오브 12개 맞추기 → 랭크 확인 → 더 편한 쪽 고르기</color></size>\n" + Gap +
              $"<align=center><size=115%>{K("", "A")} 버튼을 눌러 시작</size></align>";
    }

    // -------------------------------------------------------------- profiles

    // t90 <= 0: the main-trial duration. Otherwise the duration that gives this t90
    // (t90 scales with the duration, the shape of each profile is unchanged).
    void SetProfile(RotationProfile p, float t90 = 0f)
    {
        rotator.profile = p;
        rotator.snapAngleDeg = snapAngleDeg;
        rotator.springK = springK;
        rotator.durationSec = DurationFor(p, t90);
    }

    float DurationFor(RotationProfile p, float t90)
    {
        float baseT = p == RotationProfile.Spring ? springDurationSec : linearDurationSec;
        float baseT90 = p == RotationProfile.Spring ? t90Spring : t90Linear;
        return t90 > 0f && baseT90 > 0f ? baseT * t90 / baseT90 : baseT;
    }

    // Time to 90% of the angle, from SnapRotator's own Progress function.
    float T90(RotationProfile p)
    {
        SetProfile(p);
        float lo = 0f, hi = 1f;
        for (int i = 0; i < 40; i++) { float m = (lo + hi) / 2f; if (rotator.Progress(m) >= 0.9f) hi = m; else lo = m; }
        return hi * rotator.durationSec;
    }

    // --------------------------------------------------------------- geometry

    void AlignParticipant()
    {
        Vector3 f = Flat(centerEye.forward);
        if (f.sqrMagnitude > 0.5f)
            rig.RotateAround(centerEye.position, Vector3.up, Vector3.SignedAngle(f, Vector3.forward, Vector3.up));
        Vector3 d = roomCentre - centerEye.position; d.y = 0f;
        rig.position += d;
        rigYaw0 = rig.eulerAngles.y;
        eyeHeight = centerEye.position.y - floorY;
        if (eyeHeight < 0.6f || eyeHeight > 2.2f) eyeHeight = 1.2f;   // no tracking (editor)
    }

    float BodyYaw => Mathf.DeltaAngle(rigYaw0, rig.eulerAngles.y);
    float HeadYaw => Mathf.DeltaAngle(rig.eulerAngles.y, Yaw(centerEye.forward));
    float HeadPitch => -Mathf.Asin(Mathf.Clamp(centerEye.forward.y, -1f, 1f)) * Mathf.Rad2Deg;   // + = down, Unity convention
    static float Yaw(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
    static Vector3 Flat(Vector3 v) => Vector3.ProjectOnPlane(v, Vector3.up).normalized;

    // Ball on the wall at room yaw / pitch (seen from the eye), sizeDeg angular radius.
    GameObject MakeBall(string name, Material mat, float yaw, float pitch, float sizeDeg, out Vector3 pos, out float radius)
    {
        Vector3 dir = Quaternion.AngleAxis(rigYaw0 + yaw, Vector3.up) * Vector3.forward;
        float toWall = roomHalfSize / Mathf.Max(Mathf.Abs(dir.x), Mathf.Abs(dir.z));
        float dy = toWall * Mathf.Tan(pitch * Mathf.Deg2Rad);
        float dist = Mathf.Sqrt(toWall * toWall + dy * dy);
        radius = dist * Mathf.Tan(sizeDeg * Mathf.Deg2Rad);
        float y = Mathf.Clamp(eyeHeight + dy, radius + 0.1f, wallHeight - radius - 0.1f);
        pos = new Vector3(roomCentre.x, floorY + y, roomCentre.z) + dir * (toWall - radius * 0.5f);
        var go = new GameObject(name);
        go.transform.position = pos;
        go.transform.localScale = Vector3.one * radius * 2f;
        if (targetMesh != null) go.AddComponent<MeshFilter>().sharedMesh = targetMesh;
        var mr = go.AddComponent<MeshRenderer>();
        if (mat != null) mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    bool IsPointedAt(Vector3 pos, float r)
    {
        if (pointer == null) return false;
        Vector3 to = pos - pointer.position;
        return Vector3.Angle(pointer.forward, to) <= Mathf.Atan2(r, to.magnitude) * Mathf.Rad2Deg + aimPadDeg;
    }

    void CreateLaser()
    {
        if (pointer == null) return;
        var go = new GameObject("Laser");
        laser = go.AddComponent<LineRenderer>();
        laser.positionCount = 2;
        laser.widthMultiplier = 0.004f;
        laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (ringMaterial != null) laser.sharedMaterial = ringMaterial;
        laser.startColor = new Color(1f, 1f, 1f, 0.9f);
        laser.endColor = new Color(1f, 1f, 1f, 0.15f);
        var dot = new GameObject("Laser Dot");
        dot.transform.localScale = Vector3.one * 0.03f;
        if (targetMesh != null) dot.AddComponent<MeshFilter>().sharedMesh = targetMesh;
        var mr = dot.AddComponent<MeshRenderer>();
        if (ringMaterial != null) mr.material = new Material(ringMaterial);
        laserDot = dot.transform;
    }

    // Laser to the target when on it, else to the wall or floor it hits.
    void UpdateLaser()
    {
        if (laser == null) return;
        bool show = state == State.Demo ? demoPhase == DemoPhase.QuizTurn : state != State.Running || phase == Phase.Aim || phase == Phase.Cue;
        laser.enabled = show;
        laserDot.gameObject.SetActive(show);
        if (!show) return;
        Vector3 o = pointer.position, d = pointer.forward;
        float len = laserLengthM;
        if (hover && target != null) len = Mathf.Max(0.05f, Vector3.Dot(targetPos - o, d) - targetR);
        else
        {
            Vector3 c = room != null ? room.position : roomCentre;
            float H = roomHalfSize;
            float Hit(float oc, float dc, float plane) => Mathf.Abs(dc) < 1e-5f || (plane - oc) / dc <= 0f ? float.MaxValue : (plane - oc) / dc;
            float t = Mathf.Min(Hit(o.x, d.x, c.x + Mathf.Sign(d.x) * H), Hit(o.z, d.z, c.z + Mathf.Sign(d.z) * H));
            t = Mathf.Min(t, Hit(o.y, d.y, c.y));
            if (t < len) len = t;
        }
        laserEnd = o + d * len;
        laser.SetPosition(0, o);
        laser.SetPosition(1, laserEnd);
        laserDot.position = laserEnd;
        laserDot.GetComponent<MeshRenderer>().material.color = hover ? HitColor : Color.white;
    }

    // ------------------------------------------------------------------ input

    static bool Pressed(OVRInput.Button b, Key k)
    {
        var kb = Keyboard.current;
        return OVRInput.GetDown(b) || (kb != null && kb[k].wasPressedThisFrame);
    }

    static bool TriggerDown()
    {
        var kb = Keyboard.current;
        return OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch)
               || (kb != null && kb.enterKey.wasPressedThisFrame);
    }

    // Left stick up/down: one step per push, repeats after 0.45 s held.
    int StickStep()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.upArrowKey.wasPressedThisFrame) return 1;
        if (kb != null && kb.downArrowKey.wasPressedThisFrame) return -1;
        float y = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch).y;
        int d = y > 0.7f ? 1 : y < -0.7f ? -1 : 0;
        if (d == 0) { if (Mathf.Abs(y) < 0.3f) stickHeldDir = 0; return 0; }
        if (d != stickHeldDir) { stickHeldDir = d; stickHoldT = 0f; return d; }
        stickHoldT += Time.deltaTime;
        if (stickHoldT >= 0.45f) { stickHoldT -= 0.12f; return d; }
        return 0;
    }

    static bool AbortPressed()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame) return true;
        return OVRInput.Get(OVRInput.Button.Two) && OVRInput.Get(OVRInput.Button.Four);
    }

    void UpdateForceQuit()
    {
        var kb = Keyboard.current;
        bool held = OVRInput.Get(OVRInput.Button.Start)
                    || (OVRInput.Get(OVRInput.Button.PrimaryThumbstick, OVRInput.Controller.LTouch)
                        && OVRInput.Get(OVRInput.Button.PrimaryThumbstick, OVRInput.Controller.RTouch))
                    || (kb != null && kb.qKey.isPressed);
        if (!held) { quitHeld = 0f; return; }
        quitHeld += Time.unscaledDeltaTime;
        if (quitHeld < quitHoldSec) return;
        quitHeld = 0f;
        if (state == State.Running) Stop("force_quit");
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    // ------------------------------------------------------------------ panel

    void Prompt(string s) => panel.ShowPrompt(s);

    void ShowSetup()
    {
        state = State.Setup;
        InstructionPanel.Scale = boothDemo ? DemoScale : 1f;   // the study keeps its tested size
        rotator.inputEnabled = false;
        rotator.allowedDirection = 0;
        string n = note.Length > 0 ? $"<color=#FF9C8F>{note}</color>\n" : "";
        string cond = condition == RotationProfile.Linear ? "선형" : "스프링";
        panel.ShowPage(n + "<size=140%><b>실험자 설정</b></size>\n" +
            $"참가자<pos=30%><b>P{participantId:00}</b><pos=55%>{Cap("왼쪽 스틱")} 위/아래\n" +
            $"회기<pos=30%><b>{sessionNumber}</b><pos=55%>{Cap("Y")} 바꾸기\n" +
            $"조건<pos=30%><b>{cond}</b><pos=55%>{Cap("X")} 바꾸기\n" +
            $"<size=85%>{Dim}t90 선형 {t90Linear:0.000}초, 스프링 {t90Spring:0.000}초 · 시행 {trialsPerCell * 6}번 · A/B {abT90Sec.Length}개 속도 × {abPairsPerSpeed}</color></size>\n" +
            $"모드<pos=30%><b>{(boothDemo ? "부스 데모" : "실험")}</b><pos=55%>{Cap("오른쪽 스틱 누르기")} 바꾸기\n" +
            (boothDemo ? $"{Dim}부스 투표: 스프링 {demoSpring} / {demoVotes}</color><pos=55%>{Cap("왼쪽 스틱 누르기")} 초기화\n" : "") +
            $"{Cap("A")}  다음 (그다음 헤드셋 건네기)\n" +
            $"<size=85%>{Dim}중단: B + Y · 종료: 왼쪽 메뉴 버튼이나 두 스틱을 1초 누르기</color></size>");
    }

    // Seen by the participant: never names the condition.
    string ParticipantPage()
    {
        int n = 1;
        string Row(string t) => $"{Key1}{n++}{End}<pos=7%><indent=7%>{t}</indent>\n";
        return "<size=140%><b>진행 방법</b></size>\n" +
               Row("의자에 등을 대고 앉아 <b>머리는 정면</b>을 보세요.") +
               Row("처음 정면에 있는 <b>초록 공</b>의 방향을 기억하세요.") +
               Row("\"오른쪽으로 2번\"이 나오면 <b>왼쪽 스틱</b>을 그쪽으로 2번 미세요.") +
               Row("<b>주황 공</b>이 보이면 <b>오른쪽 컨트롤러</b>로 가리키고 <b>트리거</b>.") +
               Row("가끔 <b>처음 정면</b>이 어디인지 화살표로 답합니다.") +
               Row("1분마다 멀미 정도를 <b>0~20</b>으로 고릅니다.") +
               "<color=#FF9C8F>불편하면 언제든 말씀하세요. 바로 멈춥니다.</color>\n" +
               $"{Cap("A")}  시작 (연습 3번부터)";
    }

    // ------------------------------------------------------------------ misc

    static void Shuffle<T>(IList<T> list, System.Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (list[i], list[j]) = (list[j], list[i]); }
    }

    static string Inv(System.FormattableString s) => System.FormattableString.Invariant(s);
}
