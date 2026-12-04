// ExperimentLogger.cs
// Writes three CSV files per session. Written with AI assistance (Claude).
//
// On the Quest the files are in
//   /sdcard/Android/data/<package name>/files/RotationCheck/
// Pull them with:
//   adb pull /sdcard/Android/data/<package name>/files/RotationCheck/ .
// In the editor they are in Application.persistentDataPath/RotationCheck
// (the path is printed to the Console when a session starts).
//
// Every line is flushed at once, so a crash or a stopped session keeps
// everything written so far.

using System;
using System.Globalization;
using System.IO;
using UnityEngine;

public class ExperimentLogger : MonoBehaviour
{
    StreamWriter targets, rotations, events, probes;
    string participant = "";
    string condition = "";
    float sessionStart;

    public string Folder => Path.Combine(Application.persistentDataPath, "RotationCheck");
    public bool IsOpen => targets != null;

    static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    public void Open(int participantId, RotationProfile profile)
    {
        Close();
        participant = "P" + participantId.ToString("00");
        condition = profile.ToString();
        sessionStart = Time.time;
        Directory.CreateDirectory(Folder);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string prefix = Path.Combine(Folder, $"{participant}_{condition}_{stamp}");

        targets = NewWriter(prefix + "_targets.csv",
            "participant,condition,target,round,number,yawDeg,heightM,sizeDeg,spawnT,endT,timeSec,result,rotations,longWayRotations,headYawAtEndDeg");
        rotations = NewWriter(prefix + "_rotations.csv",
            "participant,condition,t,target,dir,longWay,elapsedSec,frames");
        probes = NewWriter(prefix + "_probes.csv",
            "participant,condition,probe,practice,t,targetsDone,turnsSinceStar,starYawDeg,bodyYawDeg,starRelativeToBodyDeg," +
            "probeTurns,firstTurnDir,firstTurnLongWay,bodyYawAtAnswerDeg," +
            "responseYawDeg,errorDeg,absErrorDeg,wallCorrect,responseSec,result,headYawDeg");
        events = NewWriter(prefix + "_events.csv",
            "participant,condition,t,event,detail");

        Debug.Log($"[ExperimentLogger] Writing to {prefix}_*.csv");
    }

    static StreamWriter NewWriter(string path, string header)
    {
        var w = new StreamWriter(path, false) { AutoFlush = true };
        w.WriteLine(header);
        return w;
    }

    float T => Time.time - sessionStart;

    /// <summary>One line per target when it is hit or missed. yawDeg is the target direction
    /// in room coordinates (0 = +z wall), sizeDeg its angular radius from the room centre.</summary>
    public void Target(int id, int round, int number, float yawDeg, float heightM, float sizeDeg,
                       float spawnT, float endT, bool hit, int rotationCount, int wrongCount, float headYawDeg)
    {
        targets?.WriteLine(string.Join(",", participant, condition, id, round, number, F(yawDeg), F(heightM),
            F(sizeDeg), F(spawnT), F(endT), F(endT - spawnT), hit ? "hit" : "miss",
            rotationCount, wrongCount, F(headYawDeg)));
    }

    public void Rotation(int targetIndex, int dir, bool wrong, float elapsed, int frames)
    {
        rotations?.WriteLine(string.Join(",", participant, condition, F(T), targetIndex, dir,
            wrong ? 1 : 0, F(elapsed), frames));
    }

    /// <summary>One line per orientation probe ("point to where the star was"). Yaws are in room
    /// coordinates, measured from the head. errorDeg is response minus star, + = too far right.</summary>
    // bodyYaw / starRel: when the probe appeared. probeTurns etc.: snaps made while answering.
    public void Probe(int index, bool practice, int targetsDone, int turns, float starYaw, float bodyYaw, float starRel,
                      int probeTurns, int firstTurnDir, bool firstTurnLongWay, float bodyYawAtAnswer,
                      float responseYaw, float error, bool wallCorrect, float responseSec, bool answered, float headYaw)
    {
        probes?.WriteLine(string.Join(",", participant, condition, index, practice ? 1 : 0, F(T), targetsDone, turns, F(starYaw),
            F(bodyYaw), F(starRel), probeTurns, firstTurnDir, probeTurns > 0 ? (firstTurnLongWay ? "1" : "0") : "",
            F(bodyYawAtAnswer), answered ? F(responseYaw) : "", answered ? F(error) : "",
            answered ? F(Mathf.Abs(error)) : "", answered ? (wallCorrect ? "1" : "0") : "", F(responseSec),
            answered ? "answered" : "timeout", F(headYaw)));
    }

    public void Event(string name, string detail = "")
    {
        events?.WriteLine(string.Join(",", participant, condition, F(T), name, detail));
    }

    public float SessionTime => T;

    public void Close()
    {
        targets?.Dispose(); targets = null;
        rotations?.Dispose(); rotations = null;
        events?.Dispose(); events = null;
        probes?.Dispose(); probes = null;
    }

    void OnDestroy() => Close();

    // Closed by the system (e.g. Meta button > Quit) while a session was running.
    void OnApplicationQuit()
    {
        if (IsOpen) Event("session_end", "app_quit");
        Close();
    }

    void OnApplicationPause(bool paused)
    {
        // Quest: taking the headset off or opening the Meta menu pauses the app.
        // Lines are already flushed, so a session that never resumes still has everything up to here.
        Event(paused ? "app_paused" : "app_resumed");
    }
}
