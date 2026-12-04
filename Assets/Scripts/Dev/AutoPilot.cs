#if UNITY_EDITOR
// Editor-only demo player for the Meta XR Simulator. Not compiled into builds.
// Plays like a seated participant: head still, turns with 90° snaps, aims the
// "controller" at the target and pulls the trigger. Hints are off, so for a
// target out of view it guesses a direction and keeps snapping until it sees it.
// Added at runtime from AgentScripts/AutoPlay.cs; nothing in the scene changes.
using System.Collections;
using System.Reflection;
using UnityEngine;

public class AutoPilot : MonoBehaviour
{
    public TargetGame game;
    public float reactionSec = 0.35f;   // delay before moving the aim
    public float aimSec = 0.35f;        // time to swing the controller onto a target
    public float probeErrorSd = 15f;    // degrees of noise when pointing at the remembered star
    public float viewHalfDeg = 50f;     // what counts as "in view" when deciding to turn

    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    Transform aim;
    Transform hand;   // original pointer, put back on destroy
    int practiceDir = 1;

    object Get(object o, string name) => o.GetType().GetField(name, F).GetValue(o);
    void Call(object o, string name, params object[] a) => o.GetType().GetMethod(name, F).Invoke(o, a);
    string Str(string field) => Get(game, field).ToString();

    void Start()
    {
        if (game == null) game = FindAnyObjectByType<TargetGame>();
        hand = game.pointer;
        practiceDir = Random.value < 0.5f ? -1 : 1;
        aim = new GameObject("AutoPilotAim").transform;
        game.pointer = aim;
        StartCoroutine(Run());
    }

    // The simulator's head height depends on its tracking origin and changes once
    // tracking starts, so keep the eye at a seated height every frame.
    public float eyeHeightM = 1.2f;
    void Update()
    {
        if (game == null) return;
        float floor = game.room != null ? game.room.position.y : 0f;
        float dy = floor + eyeHeightM - game.centerEye.position.y;
        if (Mathf.Abs(dy) > 0.01f) game.rig.position += Vector3.up * dy;
    }

    void OnDestroy()
    {
        if (game != null && hand != null && game.pointer == aim) game.pointer = hand;   // only undo our own swap
        if (aim != null) Destroy(aim.gameObject);
    }

    Vector3 Eye => game.centerEye.position;
    Vector3 Body => Vector3.ProjectOnPlane(game.rig.forward, Vector3.up).normalized;
    void PlaceHand() => aim.position = Eye + game.rig.right * 0.2f - Vector3.up * 0.35f + Body * 0.3f;

    IEnumerator Run()
    {
        // Setup page -> participant page -> start.
        yield return new WaitForSeconds(1.5f);
        PlaceHand(); aim.rotation = Quaternion.LookRotation(Body);
        if (Str("state") == "Idle")
        {
            game.GetType().GetField("ready", F).SetValue(game, true); Call(game, "ShowIdle");
            yield return new WaitForSeconds(2f);
            Call(game, "BeginSession");
        }

        while (Str("state") == "Running")
        {
            PlaceHand();
            string phase = Str("phase");
            if (phase == "Learn" || phase == "Feedback") { yield return FaceStar(); yield return AimAndClick((Vector3)Get(game, "starPos")); }
            else if (phase == "PracticeTurn") { yield return new WaitForSeconds(0.4f); yield return Snap(practiceDir); yield return new WaitForSeconds(0.2f); }
            else if (phase == "Probe") yield return AnswerProbe();
            else yield return PlayTarget();
            yield return null;
        }
    }

    object LiveTarget()
    {
        var list = (IList)Get(game, "live");
        foreach (var t in list) if (Get(t, "st").ToString() == "Live") return t;
        return null;
    }

    IEnumerator PlayTarget()
    {
        var t = LiveTarget();
        if (t == null) { aim.rotation = Quaternion.Slerp(aim.rotation, Quaternion.LookRotation(Body), 0.1f); yield break; }
        yield return new WaitForSeconds(reactionSec);

        // Hints are off: if the target is out of view, guess a direction and keep it.
        int guess = Random.value < 0.5f ? -1 : 1;
        while (t == LiveTarget())
        {
            Vector3 to = (Vector3)Get(t, "pos") - Eye;
            float rel = Vector3.SignedAngle(Body, Vector3.ProjectOnPlane(to, Vector3.up), Vector3.up);
            if (Mathf.Abs(rel) <= viewHalfDeg) break;
            yield return Snap(guess);
            yield return new WaitForSeconds(0.15f);
        }
        if (t == LiveTarget()) yield return AimAndClick((Vector3)Get(t, "pos"), t);
    }

    IEnumerator Snap(int dir)
    {
        var rot = game.rotator;
        if (!rot.inputEnabled) yield break;
        Call(rot, "Begin", dir);
        while (rot.IsRotating) { PlaceHand(); yield return null; }
    }

    // Star may be on any wall: snap toward it until it is in view (the autopilot "sees" it).
    IEnumerator FaceStar()
    {
        yield return new WaitForSeconds(reactionSec);
        for (int i = 0; i < 4; i++)
        {
            Vector3 to = (Vector3)Get(game, "starPos") - Eye;
            float rel = Vector3.SignedAngle(Body, Vector3.ProjectOnPlane(to, Vector3.up), Vector3.up);
            if (Mathf.Abs(rel) <= viewHalfDeg) yield break;
            yield return Snap(rel > 0 ? 1 : -1);
            yield return new WaitForSeconds(0.15f);
        }
    }

    IEnumerator AimAndClick(Vector3 point, object target = null)
    {
        yield return new WaitForSeconds(reactionSec * 0.5f);
        Quaternion from = aim.rotation;
        for (float k = 0f; k < 1f; k += Time.deltaTime / aimSec)
        {
            if (target != null && target != LiveTarget()) yield break;
            PlaceHand();
            aim.rotation = Quaternion.Slerp(from, Quaternion.LookRotation(point - aim.position), Mathf.SmoothStep(0f, 1f, k));
            yield return null;
        }
        PlaceHand();
        aim.rotation = Quaternion.LookRotation(point - aim.position);
        yield return null;   // let the game see the hover this frame
        game.Click();
        yield return new WaitForSeconds(0.2f);
    }

    IEnumerator AnswerProbe()
    {
        yield return new WaitForSeconds(1.2f);   // "thinking"
        Vector3 star = (Vector3)Get(game, "starPos");
        Vector3 to = star - Eye;
        float err = probeErrorSd * Mathf.Sqrt(-2f * Mathf.Log(Mathf.Max(1e-4f, Random.value))) * Mathf.Cos(2f * Mathf.PI * Random.value);
        Vector3 guess = Eye + Quaternion.AngleAxis(err, Vector3.up) * to;
        // The star may be behind: snap toward it first, like a participant would.
        float rel = Vector3.SignedAngle(Body, Vector3.ProjectOnPlane(guess - Eye, Vector3.up), Vector3.up);
        while (Mathf.Abs(rel) > 60f && game.rotator.inputEnabled)
        {
            yield return Snap(rel > 0 ? 1 : -1);
            rel = Vector3.SignedAngle(Body, Vector3.ProjectOnPlane(guess - Eye, Vector3.up), Vector3.up);
        }
        if (Str("phase") == "Probe") yield return AimAndClick(guess);
    }
}
#endif
