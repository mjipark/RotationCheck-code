// TargetGame.cs
// Target task for the rotation experiment, following the browser demo
// (회전비교_데모.html). Written with AI assistance (Claude).
//
// Session flow
//   Idle     : experimenter sets participant ID and condition, A shows the
//              participant instructions (which never name the condition),
//              A again starts, B goes back.
//              Stick up/down = participant ID, X = toggle Linear/Spring,
//              Hints are fixed off for the study.
//              (Keyboard: Up/Down, C, Space.)
//   Running  : one target at a time (targetsPerRound = 1), numbered 1, 2, 3 ...
//              in order; the next appears pauseBetweenRoundsSec after the
//              previous one is hit or missed, and never during a turn.
//              (targetsPerRound = 3 gives the demo's rounds of 1-2-3.)
//              Targets sit at random places on the walls (the middle part of a wall, never a corner; random height
//              and size). The participant keeps the head still, points at a
//              target with the right controller and pulls the trigger to hit
//              it; it is missed after timeLimitSec. Turning is on the left
//              stick (90 deg snaps). Every fmsIntervalSec a "FMS?" prompt is shown.
//              RESTART: B + Y together (or Escape) stops the session at once
//              (e.g. FMS >= 15) and goes back to the start screen.
//   Any time   : FORCE QUIT: hold the left Menu button, or press both
//              thumbsticks in (or Q), for quitHoldSec: closes the log files
//              and quits the app. (The right Meta button belongs to the Quest
//              system; the app never sees it.)
//   Both are logged (session_end restart / force_quit) and printed to the
//   device log as "[TargetGame] RESTART" / "[TargetGame] FORCE QUIT".
//              ORIENTATION PROBE: a star is shown on a random wall; the
//              participant turns to find it and clicks it, and it disappears.
//              Once probeAfterTurns turns have been made since the star (or after
//              probeEvery targets if that is 0) and the target in play has ended,
//              they turn (snaps allowed) to face where
//              it is now and point at it, unseen; the angle error, the turns
//              made and whether the first turn went the long way are logged
//              without feedback, and a new star is shown.
//              PRACTICE (first, not analysed): star -> two instructed snaps ->
//              probe -> the star is shown again and must be found and clicked,
//              so everyone learns that the star stays fixed in the room.
//   Done     : sessionSec reached (the target in play and a due star question
//              finish first), all rounds played, or maxSessionSec hit. The end
//              screen asks the last FMS. A returns to Idle.
//
// Design choices (see report)
//   * Same seed in both conditions -> identical rounds (positions, sizes,
//     timing), so the amount of turning is matched across conditions.
//   * Target size is chosen as an angle (as seen from the centre of the
//     room), so near and far walls are equally hard.
//   * Pressing A puts the head over the room centre facing the +z wall, so
//     every session starts the same way. Target centres are within
//     maxOffsetDeg / maxVerticalDeg of a wall centre at eye height, i.e. near
//     the middle of the view after snapping, to limit eye movement.
//   * Clicks that hit nothing are logged as click_miss events.
//   * Direction hints (arrows at the edge of view) tell the participant which
//     way to turn. Off by default for the experiment: they would give away
//     direction and make the star probe easier. Logged in session_start.
//   * "Long-way" turns (more snaps than needed to face the target) are logged
//     as a search-efficiency measure only, NOT as sense of direction: targets
//     appear on an unseen random wall, so the first turn is a guess. Sense of
//     direction is measured by the star probe (probes CSV).
//   * Rotations are counted against the earliest target still showing.

using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;
using UnityEngine.InputSystem;

public class TargetGame : MonoBehaviour
{
    enum State { Idle, Running, Done }
    enum TState { Wait, Live, Done }

    [Header("References")]
    public SnapRotator rotator;
    public ExperimentLogger logger;
    public Transform rig;
    public Transform centerEye;
    [Tooltip("Room the targets are placed on (centre = room position, floor = its y).")]
    public Transform room;
    public Material targetMaterial;
    [Tooltip("Colour per target number 1, 2, 3 (demo: orange, pink, purple).")]
    public Material[] targetMaterials;
    [Tooltip("Material for rings, hints and bursts (Sprites/Default, uses vertex colour).")]
    public Material ringMaterial;
    [Tooltip("Korean panel font. After editing any text run RotationCheck > Rebuild Korean Font.")]
    public TMP_FontAsset panelFont;
    [Tooltip("Sphere mesh for targets. Avoids CreatePrimitive, which needs the physics module (stripped from the Quest build).")]
    public Mesh targetMesh;
    [Tooltip("Pointing controller (RightControllerAnchor). Its forward axis is the laser.")]
    public Transform pointer;
    public OVRInput.Controller pointerController = OVRInput.Controller.RTouch;

    [Header("Session")]
    public int participantId = 1;
    public int seed = 20261120;
    [Tooltip("Number of rounds prepared. Sessions end by time (sessionSec), so keep this above what anyone can play in that time; both conditions get the same sequence.")]
    public int roundCount = 400;
    [Tooltip("Planned session length in seconds. When it is reached, the current target (and a due star question) finishes, then the session ends.")]
    public float sessionSec = 600f;
    [Tooltip("Hard safety cap in seconds; ends the session at once.")]
    public float maxSessionSec = 900f;
    public float fmsIntervalSec = 60f;
    public float fmsPromptSec = 5f;

    [Header("Rounds (demo values)")]
    [Tooltip("1 = one target at a time (measured sessions). 3 = the demo's rounds of 1-2-3.")]
    public int targetsPerRound = 1;
    public float firstDelaySec = 0.3f;
    public float gapMinSec = 0.6f;
    public float gapMaxSec = 1.5f;
    [Tooltip("A target that is not hit within this time counts as missed.")]
    public float timeLimitSec = 3.5f;
    public float pauseBetweenRoundsSec = 0.8f;

    [Header("Placement")]
    public float roomHalfSize = 4f;
    public float wallHeight = 3f;
    [Tooltip("Target centres stay within this angle of a wall centre, horizontally.")]
    public float maxOffsetDeg = 15f;
    [Tooltip("Target centres stay within this angle of eye height.")]
    public float maxVerticalDeg = 10f;
    [Tooltip("Angular radius of a target seen from the room centre, degrees.")]
    public float sizeMinDeg = 2.5f, sizeMaxDeg = 8f;

    [Header("Orientation probe")]
    [Tooltip("A probe follows every this many targets. 0 = no probes.")]
    public int probeEvery = 5;
    [Tooltip("If > 0, a probe is due once this many turns have been made since the star was clicked (it starts when the target in play ends). Fixes the difficulty of every probe in both conditions. 0 = use probeEvery targets.")]
    public int probeAfterTurns = 4;
    public float probeTimeoutSec = 15f;
    [Tooltip("Trigger pulls are ignored for this long after a star question appears (a late pull on the last target is not an answer).")]
    public float probeLockSec = 0.5f;
    [Tooltip("Angular radius of the star.")]
    public float starSizeDeg = 5f;

    [Header("Hit")]
    [Tooltip("Extra angle added to the target's own radius (seen from the controller) for the hit test.")]
    public float aimPadDeg = 1f;
    public float laserLengthM = 8f;

    [Header("Look")]
    public float popSec = 0.15f;
    [Tooltip("Short non-spatial click on a hit (no direction cue).")]
    public bool hitSound = true;

    [Header("Hints")]
    public bool showHints = false;
    [Tooltip("Show the arrow when the target is further than this from the view direction (horizontally).")]
    public float hintOutsideDeg = 40f;

    class Target
    {
        public int id, round, n;
        public string text;   // number shown on the target and its hint
        public float delay, yawDeg, pitchDeg, height, angRadDeg, worldR;
        public Vector3 pos;
        public TState st;
        public float spawnT, t, hoverK;
        public Material mat;
        public int rotations, wrong;
        public GameObject go, hint;
        public Transform disc;
        public LineRenderer dwellRing, timeRing;
    }

    static readonly Color HitColor = new Color32(29, 154, 91, 255);    // demo #1d9a5b
    static readonly Color MissColor = new Color32(217, 83, 79, 255);   // demo #d9534f
    static readonly Color TimeColor = new Color(0.11f, 0.14f, 0.2f, 0.55f);
    static readonly Color[] FallbackColors = {
        new Color32(255, 138, 42, 255), new Color32(232, 69, 122, 255), new Color32(138, 92, 240, 255) };
    const int RingSegments = 48;

    State state = State.Idle;
    readonly List<List<Target>> rounds = new List<List<Target>>();
    List<Target> live = new List<Target>();
    int roundIndex;
    float roundT, pause;
    int hits, misses;
    int fmsCount;
    float fmsHideAt = -1f;
    bool stickVArmed = true;
    Vector3 roomCentre;
    float floorY;
    Target pendingRotationTarget;
    bool pendingWrong;
    enum Phase { Learn, Targets, Probe, PracticeTurn, Feedback }
    Phase phase;
    GameObject star;
    Vector3 starPos, starOutward;
    float starYaw, starR, phaseT;
    int targetsSinceStar, turnsSinceStar, probeIndex;
    bool starHover;
    bool practice;                 // the first star/probe is practice, logged but not analysed
    int practiceTurns, practiceNet;
    float probeBody0, probeRel0;   // body yaw and star direction when the probe appeared
    int probeTurns, probeFirstDir; bool probeFirstLong;
    System.Random starRng;
    float eyeHeight, rigYaw0;
    Vector3 laserEnd;
    string runText = "", fmsText = "", doneText = "";
    InstructionPanel panel;
    bool ready;   // Idle: false = experimenter setup page, true = participant instructions
    Mesh arrowMesh;
    LineRenderer laser;
    Transform laserDot;
    Target hover;

    void Start()
    {
        rotator.RotationStarted += OnRotationStarted;
        rotator.RotationFinished += OnRotationFinished;
        rotator.inputEnabled = false;
        if (room == null) { var r = GameObject.Find("Atmosphere Room"); if (r != null) room = r.transform; }
        CreateLabel();
        CreateLaser();
        ShowIdle();
    }

    void OnDestroy()
    {
        if (rotator == null) return;
        rotator.RotationStarted -= OnRotationStarted;
        rotator.RotationFinished -= OnRotationFinished;
    }

    // ---------------------------------------------------------------- input

    bool Pressed(OVRInput.Button b, Key k)
    {
        var kb = Keyboard.current;
        return OVRInput.GetDown(b) || (kb != null && kb[k].wasPressedThisFrame);
    }

    int StickVerticalStep()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.upArrowKey.wasPressedThisFrame) return 1;
        if (kb != null && kb.downArrowKey.wasPressedThisFrame) return -1;

        float y = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch).y;
        if (stickVArmed && Mathf.Abs(y) > 0.7f) { stickVArmed = false; return y > 0 ? 1 : -1; }
        if (Mathf.Abs(y) < 0.3f) stickVArmed = true;
        return 0;
    }

    bool AbortPressed()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame) return true;
        return OVRInput.Get(OVRInput.Button.Two) && OVRInput.Get(OVRInput.Button.Four);
    }

    // ----------------------------------------------------------------- loop

    [Header("Experimenter")]
    [Tooltip("Hold the left Menu button this long to force quit.")]
    public float quitHoldSec = 1f;
    float quitHeld;
    string idleNote = "";

    bool QuitHeld()
    {
        var kb = Keyboard.current;
        bool bothSticks = OVRInput.Get(OVRInput.Button.PrimaryThumbstick, OVRInput.Controller.LTouch)
                          && OVRInput.Get(OVRInput.Button.PrimaryThumbstick, OVRInput.Controller.RTouch);
        return OVRInput.Get(OVRInput.Button.Start) || bothSticks || (kb != null && kb.qKey.isPressed);
    }

    void UpdateForceQuit()
    {
        if (!QuitHeld()) { if (quitHeld > 0f) { quitHeld = 0f; RefreshLabel(); } return; }
        quitHeld += Time.unscaledDeltaTime;
        SetLabel($"Hold to QUIT...  {Mathf.Max(0f, quitHoldSec - quitHeld):0.0} s");
        if (quitHeld < quitHoldSec) return;
        quitHeld = 0f;
        Debug.Log($"[TargetGame] FORCE QUIT by experimenter (state={state}, t={logger.SessionTime:0.0}s)");
        if (state == State.Running) EndSession("force_quit");
        SetLabel("Quitting...");
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    void Restart()
    {
        Debug.Log($"[TargetGame] RESTART by experimenter (t={logger.SessionTime:0.0}s, round={roundIndex})");
        EndSession("restart");
        idleNote = $"Session stopped. Hits {hits}, missed {misses}.";
        ShowSetup();
    }

    // Puts the right text back after the quit countdown is released.
    void RefreshLabel()
    {
        if (state == State.Idle) ShowIdle();
        else if (state == State.Running) ShowRunLabel();
        else SetLabel(doneText);
    }

    // The FMS question comes first; the star / probe instruction returns when it goes.
    void ShowRunLabel() => SetLabel(fmsText.Length > 0 ? fmsText : runText);
    void SetRunText(string s) { runText = s; ShowRunLabel(); }

    void Update()
    {
        UpdateLaser();
        UpdateForceQuit();
        if (quitHeld > 0f) return;   // nothing else while the quit countdown runs
        switch (state)
        {
            case State.Idle:
                if (ready)
                {
                    // Participant page: A starts, B goes back to setup.
                    if (Pressed(OVRInput.Button.Two, Key.Backspace)) ShowSetup();
                    else if (Pressed(OVRInput.Button.One, Key.Space) && !rotator.IsRotating) BeginSession();
                    break;
                }
                int step = StickVerticalStep();
                if (step != 0) { participantId = Mathf.Max(1, participantId + step); ShowIdle(); }
                if (Pressed(OVRInput.Button.Three, Key.C))
                {
                    rotator.profile = rotator.profile == RotationProfile.Linear
                        ? RotationProfile.Spring : RotationProfile.Linear;
                    ShowIdle();
                }
                if (Pressed(OVRInput.Button.One, Key.Space)) { ready = true; ShowIdle(); }
                break;

            case State.Running:
                if (AbortPressed()) { Restart(); break; }
                UpdateFms();
                if (logger.SessionTime >= maxSessionSec) { EndSession("time_cap"); break; }
                UpdatePhase();
                break;

            case State.Done:
                if (Pressed(OVRInput.Button.One, Key.Space)) ShowSetup();
                break;
        }
    }

    void BeginSession()
    {
        idleNote = "";
        roomCentre = room != null ? room.position : new Vector3(centerEye.position.x, rig.position.y, centerEye.position.z);
        floorY = room != null ? room.position.y : rig.position.y;
        AlignParticipant();
        BuildRounds();
        starRng = new System.Random(seed + 1);   // own stream: target layout does not depend on probes
        logger.Open(participantId, rotator.profile);
        logger.Event("session_start",
            $"seed={seed};rounds={roundCount};sessionSec={sessionSec};perRound={targetsPerRound};limit={timeLimitSec};aim=pointer;pad={aimPadDeg};" +
            $"hints={(showHints ? 1 : 0)};snap={rotator.snapAngleDeg};T={rotator.durationSec};" +
            $"offset={maxOffsetDeg};vertical={maxVerticalDeg};probeEvery={probeEvery};probeAfterTurns={probeAfterTurns};eyeHeight={eyeHeight:0.00}");
        state = State.Running;
        roundIndex = 0;
        hits = misses = 0;
        fmsCount = 0;
        fmsHideAt = -1f;
        fmsText = "";
        live.Clear();
        hover = null;
        pendingRotationTarget = null;
        pendingWrong = false;
        probeIndex = 0;
        practice = probeEvery > 0;
        if (probeEvery > 0) StartLearn(); else StartTargets();
    }

    // Head over the room centre, facing the +z wall: same start for every session and participant.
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

    // Where the body faces, in room yaw: 0 = +z wall, changes only with snaps.
    float BodyYaw => Mathf.DeltaAngle(rigYaw0, rig.eulerAngles.y);
    float HeadYaw => Mathf.DeltaAngle(BodyYaw, Yaw(centerEye.forward));
    static float Yaw(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

    // ------------------------------------------------------ star and probe

    void UpdatePhase()
    {
        phaseT += Time.deltaTime;
        switch (phase)
        {
            case Phase.Targets:
                UpdateRound();
                break;
            case Phase.Learn:
            case Phase.Feedback:
                Vector3 to = starPos - pointer.position;
                starHover = Vector3.Angle(pointer.forward, to) <= Mathf.Atan2(starR, to.magnitude) * Mathf.Rad2Deg + aimPadDeg;
                star.transform.localScale = Vector3.one * starR * (starHover ? 1.15f : 1f);
                if (TriggerDown()) Click();
                break;
            case Phase.Probe:
                if (TriggerDown()) { if (!rotator.IsRotating && phaseT >= probeLockSec) Click(); }
                else if (phaseT >= probeTimeoutSec && !rotator.IsRotating) AnswerProbe(false);
                break;
            case Phase.PracticeTurn:
                if (Mathf.Abs(practiceNet) >= 2 && !rotator.IsRotating) { rotator.inputEnabled = false; StartProbe(); }
                break;
        }
    }

    void StartLearn()
    {
        phase = Phase.Learn;
        phaseT = 0f;
        rotator.inputEnabled = true;    // the star may be on any wall: turn to find it
        hover = null;
        int wall = starRng.Next(4);    // same sequence in both conditions (own seeded stream)
        float offset = ((float)starRng.NextDouble() * 2f - 1f) * maxOffsetDeg;
        // Practice star is straight ahead; two snaps the same way then put it behind.
        float yaw = (practice ? Mathf.Round(BodyYaw / 90f) : wall) * 90f + offset;
        WallPoint(yaw, 0f, starSizeDeg, out starPos, out starOutward, out starR);
        starYaw = Mathf.DeltaAngle(0f, yaw);
        MakeStar();
        logger.Event("star_shown", $"yaw={starYaw:0.#};body={BodyYaw:0.#};practice={(practice ? 1 : 0)}");
        SetRunText(practice
            ? "<b>연습: 별을 찾아 기억하세요</b>\n<size=80%>스틱으로 회전해서 별을 찾고, 조준해 트리거를 당기세요.\n별은 방 안의 그 자리에 계속 있습니다</size>"
            : "<b>별을 찾아 그 벽을 기억하세요</b>\n<size=80%>스틱으로 회전해서 별을 찾고, 조준해 트리거를 당기세요</size>");
    }

    void MakeStar()
    {
        star = new GameObject("Star");
        star.transform.SetPositionAndRotation(starPos, Quaternion.LookRotation(starOutward, Vector3.up));
        star.transform.localScale = Vector3.one * starR;
        star.AddComponent<MeshFilter>().sharedMesh = StarMesh();
        var mr = star.AddComponent<MeshRenderer>();
        if (ringMaterial != null) mr.sharedMaterial = ringMaterial;
    }

    void StartPracticeTurn()
    {
        phase = Phase.PracticeTurn;
        phaseT = 0f;
        practiceTurns = 0; practiceNet = 0;
        rotator.inputEnabled = true;
        SetRunText("<b>연습: 스틱을 같은 방향으로 두 번 미세요</b>\n<size=80%>왼쪽이든 오른쪽이든 괜찮아요</size>");
    }

    void StartFeedback()
    {
        phase = Phase.Feedback;
        phaseT = 0f;
        rotator.inputEnabled = true;
        MakeStar();
        logger.Event("practice_feedback");
        SetRunText("<b>별은 처음 자리에 그대로 있어요</b>\n<size=80%>스틱으로 회전해서 별을 찾고, 조준해 트리거를 당기세요.\n이제 본 과제를 시작합니다</size>");
    }

    void StartTargets()
    {
        phase = Phase.Targets;
        phaseT = 0f;
        targetsSinceStar = turnsSinceStar = 0;
        pause = 0.5f;
        rotator.inputEnabled = true;
        SetRunText("");
    }

    bool TimeUp => logger.SessionTime >= sessionSec;

    void StartProbe()
    {
        phase = Phase.Probe;
        phaseT = 0f;
        hover = null;
        probeBody0 = BodyYaw;
        probeRel0 = Mathf.DeltaAngle(BodyYaw, Yaw(starPos - centerEye.position));
        probeTurns = 0; probeFirstDir = 0; probeFirstLong = false;
        rotator.inputEnabled = true;    // turn to face the star's wall, then point
        logger.Event("probe_shown", $"probe={probeIndex};practice={(practice ? 1 : 0)}");
        SetRunText("<b>지금 별은 어디에 있나요?</b>\n<size=80%>스틱으로 회전해서 별이 있던 벽을 보고, 그 자리를 가리켜 트리거를 당기세요</size>");
    }

    void AnswerProbe(bool answered)
    {
        // Direction from the head to the spot the laser lands on, so the hand's position does not matter.
        float response = Yaw(laserEnd - centerEye.position);
        float truth = Yaw(starPos - centerEye.position);
        float err = Mathf.DeltaAngle(truth, response);
        bool wall = Mathf.Abs(err) <= 45f;
        logger.Probe(probeIndex, practice, hits + misses, turnsSinceStar - probeTurns, starYaw, probeBody0, probeRel0,
                     probeTurns, probeFirstDir, probeFirstLong, BodyYaw,
                     response, err, wall, phaseT, answered, HeadYaw);
        probeIndex++;
        rotator.inputEnabled = false;
        if (practice) { StartFeedback(); return; }   // practice only: show where the star really is
        if (roundIndex >= rounds.Count || TimeUp) { SetRunText(""); EndSession("completed"); }
        else StartLearn();   // no feedback on the answer
    }

    // Point on a wall at room yaw and pitch from the eye position, kept inside the wall.
    // Returns the distance from the eye; radius is the size of angRad degrees there.
    float WallPoint(float yaw, float pitch, float angRad, out Vector3 pos, out Vector3 outward, out float radius)
    {
        Vector3 dir = Quaternion.AngleAxis(yaw, Vector3.up) * Vector3.forward;
        float toWall = roomHalfSize / Mathf.Max(Mathf.Abs(dir.x), Mathf.Abs(dir.z));
        float dy = toWall * Mathf.Tan(pitch * Mathf.Deg2Rad);
        float dist = Mathf.Sqrt(toWall * toWall + dy * dy);
        radius = dist * Mathf.Tan(angRad * Mathf.Deg2Rad);
        float y = Mathf.Clamp(eyeHeight + dy, radius + 0.1f, wallHeight - radius - 0.1f);
        outward = Mathf.Abs(dir.x) > Mathf.Abs(dir.z) ? new Vector3(Mathf.Sign(dir.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(dir.z));
        pos = new Vector3(roomCentre.x, floorY + y, roomCentre.z) + dir * toWall - outward * 0.01f;
        return dist;
    }

    static Mesh starMesh;
    static Mesh StarMesh()
    {
        if (starMesh != null) return starMesh;
        var v = new Vector3[11]; var c = new Color[11]; var tri = new int[30];
        c[0] = new Color(1f, 0.85f, 0.25f);
        for (int i = 0; i < 10; i++)
        {
            float a = Mathf.PI / 2f + i * Mathf.PI / 5f, r = i % 2 == 0 ? 1f : 0.42f;
            v[i + 1] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f);
            c[i + 1] = new Color(0.95f, 0.62f, 0.05f);
            tri[i * 3] = 0; tri[i * 3 + 1] = i + 1; tri[i * 3 + 2] = (i + 1) % 10 + 1;
        }
        starMesh = new Mesh { name = "Star", vertices = v, colors = c, triangles = tri };
        starMesh.RecalculateBounds();
        return starMesh;
    }

    void EndSession(string reason)
    {
        rotator.inputEnabled = false;
        foreach (var tg in live) { if (tg.go != null) Destroy(tg.go); if (tg.hint != null) Destroy(tg.hint); }
        live.Clear();
        hover = null;
        if (star != null) { Destroy(star); star = null; }
        runText = fmsText = "";
        ready = false;
        logger.Event("session_end", $"{reason};t={logger.SessionTime:0.0};rounds={roundIndex};hits={hits};misses={misses}");
        logger.Close();
        state = State.Done;
        doneText = $"<size=150%><b>{(reason == "completed" ? "끝났습니다" : "중단되었습니다")}</b></size>\n맞힘 {hits}, 놓침 {misses}\n\n<b>지금 멀미가 어느 정도인가요?</b> (0~20)\n\n헤드셋을 벗어 주세요.";
        SetLabel(doneText);
    }

    void BuildRounds()
    {
        rounds.Clear();
        var rng = new System.Random(seed);
        float R() => (float)rng.NextDouble();
        int id = 0;
        for (int r = 0; r < roundCount; r++)
        {
            var list = new List<Target>();
            float t = firstDelaySec;
            for (int k = 0; k < targetsPerRound; k++)
            {
                if (k > 0) t += gapMinSec + R() * (gapMaxSec - gapMinSec);
                var tg = new Target
                {
                    id = id, round = r, delay = t,
                    // One per round: colours cycle and the number counts up. Rounds of 3: numbers 1-2-3.
                    n = targetsPerRound == 1 ? id % 3 + 1 : k + 1,
                    text = targetsPerRound == 1 ? (id + 1).ToString() : (k + 1).ToString(),
                    yawDeg = Mathf.DeltaAngle(0f, rng.Next(4) * 90f + (R() * 2f - 1f) * maxOffsetDeg),
                    pitchDeg = (R() * 2f - 1f) * maxVerticalDeg,
                    angRadDeg = sizeMinDeg + R() * (sizeMaxDeg - sizeMinDeg),
                };
                list.Add(tg);
                id++;
            }
            rounds.Add(list);
        }
    }

    // ---------------------------------------------------------------- rounds

    void UpdateRound()
    {
        float dt = Time.deltaTime;
        if (live.Count == 0)
        {
            pause -= dt;
            if (pause > 0f) return;
            bool last = roundIndex >= rounds.Count || TimeUp;
            bool due = probeAfterTurns > 0 ? turnsSinceStar >= probeAfterTurns : targetsSinceStar >= probeEvery;
            if (probeEvery > 0 && targetsSinceStar > 0 && (last || due))
            {
                rotator.inputEnabled = false;             // no new turns; let a running one finish
                if (!rotator.IsRotating && fmsText.Length == 0) StartProbe();   // not while FMS is asked
                return;
            }
            if (last) { EndSession("completed"); return; }
            live = new List<Target>(rounds[roundIndex]);
            foreach (var tg in live) tg.st = TState.Wait;
            roundIndex++;
            roundT = 0f;
        }

        roundT += dt;
        foreach (var tg in live)
            if (tg.st == TState.Wait && roundT >= tg.delay && !rotator.IsRotating) Spawn(tg);   // never mid-turn

        hover = rotator.IsRotating ? null : PointedTarget();
        if (TriggerDown()) Click();

        foreach (var tg in live)
        {
            if (tg.st != TState.Live) continue;
            tg.t += dt;
            // Pop in over popSec with a small overshoot, then grow 10% while the laser is on it.
            tg.hoverK = Mathf.MoveTowards(tg.hoverK, tg == hover ? 1f : 0f, dt / 0.08f);
            tg.go.transform.localScale = Vector3.one * PopScale(tg.t / popSec) * (1f + 0.1f * tg.hoverK);
            SetRing(tg.timeRing, tg.worldR * 1.12f, 1f - tg.t / timeLimitSec);
            tg.timeRing.startColor = tg.timeRing.endColor = (1f - tg.t / timeLimitSec) > 0.3f ? TimeColor : MissColor;
            SetRing(tg.dwellRing, tg.worldR * 1.3f, tg == hover ? 1f : 0f);   // green ring = pointing at it

            if (tg.t >= timeLimitSec) Finish(tg, false);
            else UpdateHint(tg);
        }

        bool allDone = true;
        foreach (var tg in live) if (tg.st != TState.Done) { allDone = false; break; }
        if (allDone) { live.Clear(); pause = pauseBetweenRoundsSec; }
    }

    void Spawn(Target tg)
    {
        // Flat bullseye on the wall, 1 cm in front of it. outward = wall normal pointing out of the room.
        Vector3 outward;
        WallPoint(tg.yawDeg, tg.pitchDeg, tg.angRadDeg, out tg.pos, out outward, out tg.worldR);
        tg.height = tg.pos.y - floorY;

        tg.st = TState.Live;
        tg.t = 0f; tg.hoverK = 0f; tg.rotations = 0; tg.wrong = 0;
        tg.spawnT = logger.SessionTime;

        // Local -z faces into the room; the disc, number and rings lie in the wall plane.
        tg.go = new GameObject($"Target r{tg.round} #{tg.n}");
        tg.go.transform.SetPositionAndRotation(tg.pos, Quaternion.LookRotation(outward, Vector3.up));
        tg.go.transform.localScale = Vector3.zero;   // pops in (see UpdateRound)

        var disc = new GameObject("Bullseye");
        disc.transform.SetParent(tg.go.transform, false);
        disc.transform.localScale = Vector3.one * tg.worldR;
        disc.AddComponent<MeshFilter>().sharedMesh = QuadMesh();
        var mr = disc.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        tg.mat = new Material(BullseyeMaterial(tg.n));
        mr.sharedMaterial = tg.mat;
        tg.disc = disc.transform;

        float fit = tg.text.Length <= 1 ? 1f : tg.text.Length == 2 ? 0.8f : 0.6f;   // fit 2-3 digits in the centre
        var num = MakeText(tg.go.transform, tg.text, tg.worldR * 0.075f * fit, Color.white);
        num.transform.localPosition = new Vector3(0f, 0f, -0.004f);

        tg.timeRing = MakeRing(tg.go.transform, "Time Ring", TimeColor, tg.worldR * 0.1f, -0.006f);
        tg.dwellRing = MakeRing(tg.go.transform, "Hover Ring", HitColor, tg.worldR * 0.16f, -0.006f);
        SetRing(tg.dwellRing, tg.worldR * 1.3f, 0f);
        logger.Event("target_spawn", $"id={tg.id};round={tg.round};n={tg.n};yaw={tg.yawDeg:0.#};h={tg.height:0.##};size={tg.angRadDeg:0.#}");
    }

    void Finish(Target tg, bool hit)
    {
        tg.st = TState.Done;
        if (hit) hits++; else misses++;
        targetsSinceStar++;
        float headYaw = HeadYaw;
        logger.Target(tg.id, tg.round, tg.n, tg.yawDeg, tg.height, tg.angRadDeg, tg.spawnT, logger.SessionTime,
                      hit, tg.rotations, tg.wrong, headYaw);
        if (hit)
        {
            StartCoroutine(Burst(tg.go.transform.position, tg.go.transform.rotation, tg.worldR, HitColor));
            StartCoroutine(Confetti(tg.go.transform.position, tg.go.transform.rotation, tg.worldR, ColorFor(tg.n)));
            PlayClick();
            Destroy(tg.go); Destroy(tg.mat);
        }
        else StartCoroutine(FadeOut(tg.go, tg.mat));   // miss: greys out and fades
        tg.go = null; tg.mat = null;
        if (tg.hint != null) { Destroy(tg.hint); tg.hint = null; }
    }

    bool TriggerDown()
    {
        var kb = Keyboard.current;
        return OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, pointerController)
               || (kb != null && kb.enterKey.wasPressedThisFrame);
    }

    /// <summary>Trigger pulled: hit the target under the laser, or log a click that hit nothing.</summary>
    public void Click()
    {
        if (state != State.Running) return;
        if (phase == Phase.Probe) { AnswerProbe(true); return; }
        if (phase == Phase.Learn || phase == Phase.Feedback)
        {
            if (!starHover || rotator.IsRotating) return;
            Destroy(star); star = null;
            PlayClick();
            if (phase == Phase.Feedback)
            {
                logger.Event("practice_done", $"sec={phaseT:0.##}");
                practice = false;
                StartLearn();
            }
            else
            {
                logger.Event("star_learned", $"sec={phaseT:0.##};practice={(practice ? 1 : 0)}");
                if (practice) StartPracticeTurn(); else StartTargets();
            }
            return;
        }
        if (phase == Phase.PracticeTurn) return;
        if (hover != null && hover.st == TState.Live) { Finish(hover, true); hover = null; }
        else logger.Event("click_miss", rotator.IsRotating ? "during_turn" : "");
    }

    // Live target closest to the laser, if the laser passes within its radius (+ aimPadDeg).
    Target PointedTarget()
    {
        if (pointer == null) return null;
        Target best = null; float bestErr = float.MaxValue;
        foreach (var tg in live)
        {
            if (tg.st != TState.Live) continue;
            Vector3 to = tg.pos - pointer.position;
            float err = Vector3.Angle(pointer.forward, to);
            float allowed = Mathf.Atan2(tg.worldR, to.magnitude) * Mathf.Rad2Deg + aimPadDeg;
            if (err <= allowed && err < bestErr) { best = tg; bestErr = err; }
        }
        return best;
    }

    void CreateLaser()
    {
        if (pointer == null) return;
        var go = new GameObject("Laser");
        laser = go.AddComponent<LineRenderer>();
        laser.useWorldSpace = true;
        laser.positionCount = 2;
        laser.widthMultiplier = 0.004f;
        laser.numCapVertices = 2;
        laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        laser.receiveShadows = false;
        if (ringMaterial != null) laser.sharedMaterial = ringMaterial;
        laser.startColor = new Color(1f, 1f, 1f, 0.9f);
        laser.endColor = new Color(1f, 1f, 1f, 0.15f);

        var dot = new GameObject("Laser Dot");
        dot.transform.localScale = Vector3.one * 0.03f;
        if (targetMesh != null) dot.AddComponent<MeshFilter>().sharedMesh = targetMesh;
        var mr = dot.AddComponent<MeshRenderer>();
        if (ringMaterial != null) { mr.material = new Material(ringMaterial); mr.material.color = Color.white; }
        laserDot = dot.transform;
    }

    // Laser from the controller to the target it points at, else to the wall/floor it hits.
    void UpdateLaser()
    {
        if (laser == null || pointer == null) return;
        Vector3 o = pointer.position, d = pointer.forward;
        float len = laserLengthM;
        if (state == State.Running && hover != null && hover.go != null)
            len = Mathf.Max(0.05f, Vector3.Dot(hover.pos - o, d) - 0.005f);
        else if (room != null || state == State.Running)
        {
            Vector3 c = room != null ? room.position : roomCentre;
            float H = roomHalfSize;
            float Hit(float oc, float dc, float plane) => Mathf.Abs(dc) < 1e-5f ? float.MaxValue : ((plane - oc) / dc > 0f ? (plane - oc) / dc : float.MaxValue);
            float t = Mathf.Min(Hit(o.x, d.x, c.x + Mathf.Sign(d.x) * H), Hit(o.z, d.z, c.z + Mathf.Sign(d.z) * H));
            t = Mathf.Min(t, Hit(o.y, d.y, c.y));
            if (t < len) len = t;
        }
        Vector3 end = o + d * len;
        laser.SetPosition(0, o);
        laser.SetPosition(1, end);
        laserDot.position = end;
        laserEnd = end;
        bool onStar = state == State.Running && phase == Phase.Learn && starHover;
        var col = hover != null || onStar ? HitColor : Color.white;
        laserDot.GetComponent<MeshRenderer>().material.color = col;
    }

    // easeOutBack: 0 -> 1 with a small overshoot.
    static float PopScale(float x)
    {
        if (x >= 1f) return 1f;
        x = Mathf.Clamp01(x);
        const float c1 = 1.70158f, c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }

    static Mesh quadMesh;
    static Mesh QuadMesh()
    {
        if (quadMesh != null) return quadMesh;
        quadMesh = new Mesh { name = "Target Quad" };
        quadMesh.vertices = new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0) };
        quadMesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        quadMesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        quadMesh.triangles = new[] { 0, 3, 2, 0, 2, 1 };
        quadMesh.RecalculateBounds();
        return quadMesh;
    }

    // Bullseye texture per target number: colour centre (with the number), then white / colour /
    // white rings, a colour rim and a thin dark edge. Anti-aliased, transparent outside the circle.
    readonly Dictionary<int, Material> bullseyeMats = new Dictionary<int, Material>();
    Material BullseyeMaterial(int n)
    {
        if (bullseyeMats.TryGetValue(n, out var m) && m != null) return m;
        const int S = 256;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = $"Bullseye {n}", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        Color c = ColorFor(n), w = new Color(1f, 0.98f, 0.95f), edge = Color.Lerp(c, Color.black, 0.45f);
        float[] stops = { 0.34f, 0.52f, 0.72f, 0.86f, 0.95f };   // ring boundaries (fraction of radius)
        Color[] cols = { c, w, c, w, c, edge };
        var px = new Color[S * S];
        float aa = 1.5f / (S * 0.5f);
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float dx = (x + 0.5f) / S * 2f - 1f, dy = (y + 0.5f) / S * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                Color col = cols[cols.Length - 1];
                for (int i = stops.Length - 1; i >= 0; i--)
                {
                    float k = Mathf.Clamp01((stops[i] - r) / aa + 0.5f);   // soft boundary
                    col = Color.Lerp(col, cols[i], k);
                }
                col.a = Mathf.Clamp01((1f - r) / aa + 0.5f);
                px[y * S + x] = col;
            }
        tex.SetPixels(px);
        tex.Apply(true);
        m = new Material(ringMaterial != null ? ringMaterial : new Material(Shader.Find("Sprites/Default"))) { name = tex.name, mainTexture = tex };
        bullseyeMats[n] = m;
        return m;
    }

    // Small pieces in the target's colour that fly out along the wall and fall, 0.6 s.
    IEnumerator Confetti(Vector3 pos, Quaternion rot, float r, Color col)
    {
        const int N = 14; const float life = 0.6f;
        var pieces = new Transform[N]; var vel = new Vector3[N]; var spin = new float[N];
        var mpb = new MaterialPropertyBlock();
        var renderers = new MeshRenderer[N];
        for (int i = 0; i < N; i++)
        {
            var go = new GameObject("Confetti");
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = Vector3.one * r * Random.Range(0.08f, 0.14f);
            go.AddComponent<MeshFilter>().sharedMesh = QuadMesh();
            renderers[i] = go.AddComponent<MeshRenderer>();
            if (ringMaterial != null) renderers[i].sharedMaterial = ringMaterial;
            float a = (i + Random.value * 0.6f) / N * Mathf.PI * 2f;
            vel[i] = rot * new Vector3(Mathf.Cos(a), Mathf.Sin(a), -0.4f) * r * Random.Range(3f, 6f);
            spin[i] = Random.Range(-540f, 540f);
            pieces[i] = go.transform;
        }
        for (float t = 0f; t < life; t += Time.deltaTime)
        {
            float k = t / life;
            var c = col; c.a = k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f;   // fade over the last 40%
            for (int i = 0; i < N; i++)
            {
                vel[i] += Vector3.down * 4f * Time.deltaTime;
                pieces[i].position += vel[i] * Time.deltaTime;
                pieces[i].Rotate(0f, 0f, spin[i] * Time.deltaTime, Space.Self);
                mpb.SetColor("_Color", c);
                renderers[i].SetPropertyBlock(mpb);
            }
            yield return null;
        }
        foreach (var p in pieces) Destroy(p.gameObject);
    }

    // Missed target: fades to grey and transparent over 0.3 s.
    IEnumerator FadeOut(GameObject go, Material mat)
    {
        const float life = 0.3f;
        var grey = new Color(0.6f, 0.62f, 0.66f);
        foreach (var lr in go.GetComponentsInChildren<LineRenderer>()) lr.positionCount = 0;
        var text = go.GetComponentInChildren<TextMesh>();
        for (float t = 0f; t < life; t += Time.deltaTime)
        {
            float k = t / life;
            var c = Color.Lerp(Color.white, grey, Mathf.Min(1f, k * 3f)); c.a = 1f - k;
            if (mat != null) mat.color = c;
            if (text != null) { var tc = text.color; tc.a = 1f - k; text.color = tc; }
            yield return null;
        }
        Destroy(go); if (mat != null) Destroy(mat);
    }

    AudioSource clickSource;
    void PlayClick()
    {
        if (!hitSound) return;
        if (clickSource == null)
        {
            // 70 ms, 1.2 kHz blip with a fast decay. spatialBlend 0: same in both ears, no direction cue.
            const int rate = 44100; int n = rate * 70 / 1000;
            var data = new float[n];
            for (int i = 0; i < n; i++) { float t = (float)i / rate; data[i] = Mathf.Sin(2f * Mathf.PI * 1200f * t) * Mathf.Exp(-t * 60f) * 0.6f; }
            var clip = AudioClip.Create("Hit Click", n, 1, rate, false);
            clip.SetData(data, 0);
            clickSource = centerEye.gameObject.AddComponent<AudioSource>();
            clickSource.clip = clip;
            clickSource.spatialBlend = 0f;
            clickSource.playOnAwake = false;
            clickSource.volume = 0.5f;
        }
        clickSource.Play();
    }

    Material MaterialFor(int n)
    {
        if (targetMaterials != null && targetMaterials.Length > 0) return targetMaterials[(n - 1) % targetMaterials.Length];
        return targetMaterial;
    }

    static Vector3 Flat(Vector3 v) => Vector3.ProjectOnPlane(v, Vector3.up).normalized;

    float YawTo(Target tg) =>
        Vector3.SignedAngle(Flat(centerEye.forward), Flat(tg.pos - centerEye.position), Vector3.up); // + = right

    Target Earliest()
    {
        foreach (var tg in live) if (tg.st == TState.Live) return tg;   // live is ordered 1, 2, 3
        return null;
    }

    void OnRotationStarted(int dir)
    {
        pendingRotationTarget = null;
        pendingWrong = false;
        if (state != State.Running) return;
        if (phase == Phase.Probe)
        {
            // Long way = more snaps than needed to face the star's wall (the participant can know where it is).
            bool longWay = IsWrongTurn(Mathf.DeltaAngle(BodyYaw, Yaw(starPos - centerEye.position)), dir, rotator.snapAngleDeg);
            if (probeTurns == 0) { probeFirstDir = dir; probeFirstLong = longWay; }
            probeTurns++;
            pendingWrong = longWay;
            return;
        }
        var tg = Earliest();
        if (tg == null) return;
        tg.rotations++;
        bool wrong = IsWrongTurn(Mathf.DeltaAngle(BodyYaw, tg.yawDeg), dir, rotator.snapAngleDeg);
        if (wrong) tg.wrong++;
        pendingRotationTarget = tg;
        pendingWrong = wrong;
    }

    /// <summary>Wrong = the target is already in front, or the other direction needs fewer snaps.
    /// Opposite wall: both directions need two, so neither is wrong.</summary>
    public static bool IsWrongTurn(float relYawDeg, int dir, float snapDeg)
    {
        int full = Mathf.RoundToInt(360f / snapDeg);
        int right = ((Mathf.RoundToInt(relYawDeg / snapDeg) % full) + full) % full;
        if (right == 0) return true;
        int left = full - right;
        return dir > 0 ? right > left : left > right;
    }

    void OnRotationFinished(int dir, float elapsed, int frames)
    {
        if (state != State.Running) return;
        if (phase == Phase.PracticeTurn) { practiceTurns++; practiceNet += dir; }
        turnsSinceStar++;
        logger.Rotation(pendingRotationTarget != null ? pendingRotationTarget.id : -1, dir, pendingWrong, elapsed, frames);
    }

    // ---------------------------------------------------------------- visuals

    // Arrow at the edge of view pointing toward a target that is out of sight (demo hint).
    void UpdateHint(Target tg)
    {
        float a = YawTo(tg);
        bool show = showHints && Mathf.Abs(a) > hintOutsideDeg;
        if (!show) { if (tg.hint != null) tg.hint.SetActive(false); return; }
        int side = a > 0 ? 1 : -1;
        if (tg.hint == null) tg.hint = MakeHint(tg);
        tg.hint.SetActive(true);
        tg.hint.transform.localPosition = new Vector3(side * 0.42f, -0.05f + (targetsPerRound == 1 ? 0f : (2 - tg.n) * 0.07f), 0.8f);
        tg.hint.transform.localRotation = Quaternion.Euler(0f, 0f, side > 0 ? 0f : 180f);
        var num = tg.hint.transform.GetChild(0);
        num.localPosition = new Vector3(-0.045f, 0f, 0f);
        num.localRotation = Quaternion.Euler(0f, 0f, side > 0 ? 0f : 180f);   // keep the number upright
    }

    GameObject MakeHint(Target tg)
    {
        if (arrowMesh == null)
        {
            arrowMesh = new Mesh { name = "Hint Arrow" };
            arrowMesh.vertices = new[] { new Vector3(0.02f, 0f, 0f), new Vector3(-0.012f, 0.02f, 0f), new Vector3(-0.012f, -0.02f, 0f) };
            arrowMesh.triangles = new[] { 0, 2, 1 };
            arrowMesh.colors = new[] { Color.white, Color.white, Color.white };
        }
        var go = new GameObject($"Hint {tg.n}");
        go.transform.SetParent(centerEye, false);
        var mf = go.AddComponent<MeshFilter>();
        var m = Instantiate(arrowMesh);
        var c = ColorFor(tg.n);
        m.colors = new[] { c, c, c };
        mf.sharedMesh = m;
        var mr = go.AddComponent<MeshRenderer>();
        if (ringMaterial != null) mr.sharedMaterial = ringMaterial;
        MakeText(go.transform, tg.text, 0.0035f, new Color(0.11f, 0.14f, 0.2f));
        return go;
    }

    Color ColorFor(int n)
    {
        var m = MaterialFor(n);
        if (m != null && m.HasProperty("_BaseColor")) return m.GetColor("_BaseColor");
        return FallbackColors[(n - 1) % FallbackColors.Length];
    }

    static TextMesh MakeText(Transform parent, string text, float charSize, Color c)
    {
        var go = new GameObject("Text");
        go.transform.SetParent(parent, false);
        var tm = go.AddComponent<TextMesh>();
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        tm.font = font;
        go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        tm.text = text;
        tm.fontSize = 64;
        tm.characterSize = charSize;
        tm.fontStyle = FontStyle.Bold;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = c;
        return tm;
    }

    LineRenderer MakeRing(Transform parent, string name, Color c, float width, float z)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0f, 0f, z);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.alignment = LineAlignment.TransformZ;
        lr.widthMultiplier = width;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        if (ringMaterial != null) lr.sharedMaterial = ringMaterial;
        lr.startColor = lr.endColor = c;
        lr.positionCount = 0;
        return lr;
    }

    /// <summary>Draws a clockwise arc from 12 o'clock covering fraction of a full circle.</summary>
    static void SetRing(LineRenderer lr, float r, float fraction)
    {
        if (lr == null) return;
        fraction = Mathf.Clamp01(fraction);
        if (fraction <= 0f) { lr.positionCount = 0; return; }
        int n = Mathf.Max(2, Mathf.CeilToInt(RingSegments * fraction) + 1);
        lr.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.PI / 2f - fraction * 2f * Mathf.PI * i / (n - 1);
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f));
        }
    }

    // Ring that expands and fades for 0.45 s: green after a hit, red after a miss (demo "burst").
    IEnumerator Burst(Vector3 pos, Quaternion rot, float r, Color col)
    {
        var holder = new GameObject("Burst");
        holder.transform.SetPositionAndRotation(pos, rot);
        var lr = MakeRing(holder.transform, "Ring", col, r * 0.25f, 0f);
        lr.loop = true;
        const float life = 0.45f;
        for (float t = 0f; t < life; t += Time.deltaTime)
        {
            float k = t / life;
            var c = col; c.a = 1f - k;
            lr.startColor = lr.endColor = c;
            SetRing(lr, r * (1f + 1.5f * k), 1f);
            lr.positionCount = Mathf.Max(0, lr.positionCount - 1);   // loop closes it
            yield return null;
        }
        Destroy(holder);
    }

    // ------------------------------------------------------------------- FMS

    void UpdateFms()
    {
        float t = logger.SessionTime;
        if (t >= (fmsCount + 1) * fmsIntervalSec && phase != Phase.Probe)   // a probe finishes first
        {
            fmsCount++;
            logger.Event("fms_prompt", $"minute={fmsCount}");
            fmsText = "<b>지금 멀미가 어느 정도인가요?</b>\n<size=80%>0(전혀 없음)부터 20(매우 심함)까지 말해 주세요</size>";
            ShowRunLabel();
            fmsHideAt = t + fmsPromptSec;
        }
        if (fmsHideAt > 0 && t >= fmsHideAt) { fmsText = ""; ShowRunLabel(); fmsHideAt = -1f; }
    }

    // ----------------------------------------------------------------- panel

    const string Dim = "<color=#C9D6E6>", Key1 = "<color=#FFC94D><b>", End = "</b></color>";

    void CreateLabel() => panel = InstructionPanel.Create(centerEye, ringMaterial, panelFont);

    // Short message: above the target area during a session, straight ahead otherwise.
    void SetLabel(string s)
    {
        if (panel == null) return;
        if (state == State.Running) panel.ShowPrompt(s);
        else panel.ShowPage(s, 1.1f, true);
    }

    void ShowSetup() { ready = false; ShowIdle(); }

    void ShowIdle()
    {
        state = State.Idle;
        rotator.inputEnabled = false;
        panel.ShowPage(ready ? ParticipantPage() : SetupPage());
    }

    // Seen by the experimenter only: names the condition.
    string SetupPage()
    {
        string note = idleNote.Length > 0 ? $"<color=#FF9C8F>{idleNote}</color>\n" : "";
        return note + "<size=140%><b>Experimenter setup</b></size>\n" +
               $"Participant<pos=34%><b>P{participantId:00}</b><pos=58%>{Dim}left stick up/down</color>\n" +
               $"Condition<pos=34%><b>{rotator.profile}</b><pos=58%>{Dim}X to change</color>\n" +
               $"Hints<pos=34%><b>{(showHints ? "On" : "Off")}</b><pos=58%>{Dim}fixed for the study</color>\n" +
               $"{Key1}A{End}  Next, then hand over the headset\n" +
               $"<size=80%>{Dim}Stop a session: B + Y\nQuit the app: hold left Menu or both sticks, 1 s</color></size>";
    }

    // Seen by the participant: never names the condition.
    string ParticipantPage()
    {
        int n = 1;
        string Row(string t) => $"{Key1}{n++}{End}<pos=7%><indent=7%>{t}</indent>\n";
        string s = "<size=140%><b>진행 방법</b></size>\n" +
                   Row("<b>머리를 움직이지 말고</b> 정면을 보세요.") +
                   Row("<b>왼쪽 스틱</b>을 좌우로 밀면 회전합니다.") +
                   Row("<b>오른쪽 컨트롤러</b>로 조준해 <b>트리거</b>를 당기세요.");
        if (showHints) s += Row("<b>화살표</b>는 보이지 않는 표적의 방향입니다.");
        if (probeEvery > 0) s += Row("<b>별</b>이 나오면 회전해서 찾고, 그 <b>벽을 기억</b>하세요. 별은 방 안에서 움직이지 않아요.") +
                                    Row("질문이 나오면 회전해서 <b>별이 있던 벽</b>을 보고 그 자리를 가리키세요. 처음에 <b>연습</b>이 한 번 있어요.");
        s += Row("질문이 나오면 멀미를 <b>0~20</b>으로 말해 주세요.") +
             "<color=#FF9C8F>불편하면 언제든지 중단할 수 있습니다.</color>\n" +
             $"{Key1}A{End}  시작";
        return s;
    }
}
