// StudyLogger.cs
// CSV logs for the WA4 cued-turn study (WA4Study scene). Written with AI assistance (Claude).
//
// One set of files per session, in
//   Application.persistentDataPath/RotationCheckWA4/
// (Quest: /sdcard/Android/data/<package name>/files/RotationCheckWA4/)
// File names: P01_S1_Spring_20261204_101500_<kind>.csv
//
//   trials    one line per cued trial (practice included, flagged)
//   rotations one line per 90 deg snap (main, practice and A/B blocks)
//   pointing  one line per "point to the start direction" probe
//   fms       one line per FMS answer
//   ab        one line per blind A/B pair
//   head      head yaw/pitch relative to the body, every frame while running
//   events    everything else
//
// Every line is flushed at once, so a stopped session keeps what was written.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

public class StudyLogger : MonoBehaviour
{
    readonly Dictionary<string, StreamWriter> files = new Dictionary<string, StreamWriter>();
    string id = "";        // participant,session,condition
    float start;

    public string Folder => Path.Combine(Application.persistentDataPath, "RotationCheckWA4");
    public bool IsOpen => files.Count > 0;
    public float T => Time.time - start;

    static string F(float v) => float.IsNaN(v) ? "" : v.ToString("0.###", CultureInfo.InvariantCulture);
    const string Key = "participant,session,condition,";

    public void Open(int participant, int session, RotationProfile condition)
    {
        Close();
        id = $"P{participant:00},{session},{condition}";
        start = Time.time;
        Directory.CreateDirectory(Folder);
        string prefix = Path.Combine(Folder, $"P{participant:00}_S{session}_{condition}_{DateTime.Now:yyyyMMdd_HHmmss}");
        Add(prefix, "trials", "practice,trial,angleDeg,dir,snaps,targetYawDeg,cueT,firstTurnT,lastTurnEndT,hitT," +
                              "cueToFirstTurnSec,turnToHitSec,wrongDirPushes,clickMisses,headYawAtHitDeg");
        Add(prefix, "rotations", "block,trial,snap,profile,dir,t,durationSec,elapsedSec,frames,headYawStartDeg,headYawEndDeg");
        Add(prefix, "pointing", "probe,afterTrial,t,bodyYawDeg,truthRelDeg,responseRelDeg,errorDeg,absErrorDeg,startArrowDeg,responseSec");
        Add(prefix, "fms", "index,kind,dueT,promptT,answerT,score");
        Add(prefix, "ab", "pair,t90Sec,dir,aProfile,aDurationSec,bProfile,bDurationSec,choice,chosenProfile,t,responseSec");
        Add(prefix, "head", "t,phase,rotating,bodyYawDeg,headYawDeg,headPitchDeg");
        Add(prefix, "events", "t,event,detail");
        Debug.Log($"[StudyLogger] Writing to {prefix}_*.csv");
    }

    void Add(string prefix, string kind, string header)
    {
        var w = new StreamWriter($"{prefix}_{kind}.csv", false) { AutoFlush = true };
        w.WriteLine(Key + header);
        files[kind] = w;
    }

    void Line(string kind, params object[] cols)
    {
        if (!files.TryGetValue(kind, out var w)) return;
        var parts = new string[cols.Length];
        for (int i = 0; i < cols.Length; i++)
            parts[i] = cols[i] is float f ? F(f) : cols[i] is bool b ? (b ? "1" : "0") : cols[i]?.ToString() ?? "";
        w.WriteLine(id + "," + string.Join(",", parts));
    }

    public void Trial(bool practice, int trial, int angle, int dir, int snaps, float targetYaw, float cueT, float firstTurnT,
                      float lastTurnEndT, float hitT, int wrongDirPushes, int clickMisses, float headYawAtHit)
        => Line("trials", practice, trial, angle, dir, snaps, targetYaw, cueT, firstTurnT, lastTurnEndT, hitT,
                firstTurnT - cueT, hitT - lastTurnEndT, wrongDirPushes, clickMisses, headYawAtHit);

    public void Rotation(string block, int trial, int snap, RotationProfile profile, int dir, float t, float duration,
                         float elapsed, int frames, float headStart, float headEnd)
        => Line("rotations", block, trial, snap, profile, dir, t, duration, elapsed, frames, headStart, headEnd);

    /// <summary>Angles relative to where the body faces, + = right. errorDeg = response - truth.</summary>
    public void Pointing(int probe, int afterTrial, float bodyYaw, float truthRel, float responseRel, float startArrow, float responseSec)
    {
        float err = Mathf.DeltaAngle(truthRel, responseRel);
        Line("pointing", probe, afterTrial, T, bodyYaw, truthRel, responseRel, err, Mathf.Abs(err), startArrow, responseSec);
    }

    public void Fms(int index, string kind, float dueT, float promptT, int score)
        => Line("fms", index, kind, dueT, promptT, T, score);

    public void Ab(int pair, float t90, int dir, RotationProfile a, float aDuration, RotationProfile b, float bDuration,
                   string choice, float responseSec)
        => Line("ab", pair, t90, dir, a, aDuration, b, bDuration, choice, choice == "A" ? a : b, T, responseSec);

    public void Head(string phase, bool rotating, float bodyYaw, float headYaw, float headPitch)
        => Line("head", T, phase, rotating, bodyYaw, headYaw, headPitch);

    public void Event(string name, string detail = "") => Line("events", T, name, detail);

    public void Close()
    {
        foreach (var w in files.Values) w.Dispose();
        files.Clear();
    }

    void OnDestroy() => Close();

    void OnApplicationQuit()
    {
        if (IsOpen) Event("session_end", "app_quit");
        Close();
    }

    void OnApplicationPause(bool paused) => Event(paused ? "app_paused" : "app_resumed");
}
