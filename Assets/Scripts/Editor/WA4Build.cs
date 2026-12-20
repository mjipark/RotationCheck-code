// WA4Build.cs  (Editor only)
// Menu: RotationCheck > Build WA4 APK
// Batch: Unity -batchmode -quit -projectPath . -executeMethod WA4Build.Build -logFile Logs/wa4build.log
// Written with AI assistance (Claude).
//
// Builds an Android APK that opens the WA4 study scene, without changing the
// scene list in Build Settings (the APK contains only WA4Study).
// Output: Builds/RotationCheckWA4.apk

using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class WA4Build
{
    public const string Output = "Builds/RotationCheckWA4.apk";

    [MenuItem("RotationCheck/Build WA4 APK")]
    public static void Build()
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);

        var options = new BuildPlayerOptions
        {
            scenes = new[] { StudySceneSetup.ScenePath },
            locationPathName = Output,
            target = BuildTarget.Android,
            options = BuildOptions.None,
        };
        BuildReport report = BuildPipeline.BuildPlayer(options);
        var s = report.summary;
        Debug.Log($"[WA4Build] {s.result}: {s.outputPath}, {s.totalSize / (1024 * 1024)} MB, {s.totalErrors} errors, {s.totalTime.TotalSeconds:0} s");
        if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
    }
}
