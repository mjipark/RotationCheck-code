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
//     Practice has one probe with feedback.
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

using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

public class CuedTurnStudy : MonoBehaviour
{
    enum State { Setup, Instructions, Running, Done }
    enum Phase { Cue, Aim, Gap, Pointing, PointFeedback, Fms, AbIntro, AbTurn, AbGap, AbChoose }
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

    static readonly Color HitColor = new Color32(29, 154, 91, 255);
    const string Dim = "<color=#C9D6E6>", Key1 = "<color=#FFC94D><b>", End = "</b></color>";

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
    InstructionPanel panel;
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
        CreateLaser();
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
                if (Pressed(OVRInput.Button.One, Key.Space)) { state = State.Instructions; panel.ShowPage(ParticipantPage()); }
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
        foreach (var (a, d) in new[] { (90, 1), (180, -1), (270, 1) })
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

            case Phase.AbIntro:
                if ((TriggerDown() || Pressed(OVRInput.Button.One, Key.Space)) && phaseT >= answerLockSec) StartAbTurn();
                break;

            case Phase.AbGap:
                if (phaseT >= abGapSec) StartAbTurn();
                break;

            case Phase.AbChoose:
                if (phaseT < answerLockSec) break;
                var kb = Keyboard.current;
                bool a = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.LTouch) || (kb != null && kb.digit1Key.wasPressedThisFrame);
                bool b = OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch) || (kb != null && kb.digit2Key.wasPressedThisFrame);
                if (a != b) AnswerAb(a ? "A" : "B");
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
        cur = trials[trialIdx++];
        if (!cur.practice && home != null) { Destroy(home); home = null; logger.Event("main_start"); }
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

    void ShowCue()
    {
        string side = cur.dir > 0 ? "오른쪽" : "왼쪽";
        string head = cur.practice ? $"<size=80%>{Dim}연습 {cur.number}/3</color></size>\n" : "";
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
            Prompt(cur.practice ? "<size=80%>오른쪽 컨트롤러로 표적을 가리키고 <b>트리거</b></size>" : "");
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
        Prompt("<b>처음 시작할 때 정면</b>(초록 표시)은 지금 어느 쪽인가요?\n<size=80%>오른쪽 스틱으로 화살표를 돌리고 <b>트리거</b></size>");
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

    void ShowFms() => Prompt($"<b>지금 멀미가 어느 정도인가요?</b>\n<size=200%><b>{fmsValue}</b></size> {Dim}/ 20</color>\n" +
                             "<size=75%>0 = 전혀 없음, 20 = 매우 심함\n왼쪽 스틱 위/아래로 바꾸고 <b>트리거</b></size>");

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
        Prompt("<b>회전 비교</b>\n회전 <b>A</b>와 <b>B</b>를 한 번씩 해 보고\n더 편한 쪽을 고릅니다.\n<size=80%><b>트리거</b>로 시작</size>");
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
        Prompt($"<size=80%>{Dim}비교 {abIdx + 1}/{AbPairs}</color></size>\n<size=150%><b>{(isA ? "A" : "B")}</b></size>\n{side}으로 1번");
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
        bool show = state != State.Running || phase == Phase.Aim || phase == Phase.Cue;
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
        rotator.inputEnabled = false;
        rotator.allowedDirection = 0;
        string n = note.Length > 0 ? $"<color=#FF9C8F>{note}</color>\n" : "";
        panel.ShowPage(n + "<size=140%><b>WA4 setup</b></size>\n" +
            $"Participant<pos=34%><b>P{participantId:00}</b><pos=58%>{Dim}left stick up/down</color>\n" +
            $"Session<pos=34%><b>{sessionNumber}</b><pos=58%>{Dim}Y to change</color>\n" +
            $"Condition<pos=34%><b>{condition}</b><pos=58%>{Dim}X to change</color>\n" +
            $"{Dim}t90 Linear {t90Linear:0.000} s, Spring {t90Spring:0.000} s; {trialsPerCell * 6} trials, A/B {abT90Sec.Length} speeds x {abPairsPerSpeed}</color>\n" +
            $"{Key1}A{End}  Next, then hand over the headset\n" +
            $"<size=80%>{Dim}Stop: B + Y.  Quit: hold left Menu or both sticks, 1 s</color></size>");
    }

    // Seen by the participant: never names the condition.
    string ParticipantPage()
    {
        int n = 1;
        string Row(string t) => $"{Key1}{n++}{End}<pos=7%><indent=7%>{t}</indent>\n";
        return "<size=140%><b>진행 방법</b></size>\n" +
               Row("의자에 등을 대고 <b>머리를 움직이지 말고</b> 정면을 보세요.") +
               Row("시작하면 정면에 <b>초록 표시</b>가 보입니다. 그 방향을 기억하세요.") +
               Row("화면에 나온 방향과 횟수대로 <b>왼쪽 스틱</b>을 밀어 회전하세요.") +
               Row("회전이 끝나면 <b>오른쪽 컨트롤러</b>로 표적을 가리키고 <b>트리거</b>를 당기세요.") +
               Row("가끔 <b>처음 정면</b>이 어느 쪽인지 화살표로 답합니다.") +
               Row("1분마다 멀미를 <b>0~20</b>으로 입력합니다.") +
               "<color=#FF9C8F>불편하면 언제든지 중단할 수 있습니다.</color>\n" +
               $"{Key1}A{End}  시작 (연습 3번부터)";
    }

    // ------------------------------------------------------------------ misc

    static void Shuffle<T>(IList<T> list, System.Random rng)
    {
        for (int i = list.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (list[i], list[j]) = (list[j], list[i]); }
    }

    static string Inv(System.FormattableString s) => System.FormattableString.Invariant(s);
}
