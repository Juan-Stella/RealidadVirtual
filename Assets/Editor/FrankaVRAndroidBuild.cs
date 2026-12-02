using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Compila el APK de Cardboard (celular A). Desde el menu o en modo batch:
///   Unity.exe -batchmode -buildTarget Android -projectPath RUTA
///             -executeMethod FrankaVRAndroidBuild.BuildBatch [-apkPath Builds/Android/FrankaVR.apk]
/// Aplica antes "12 - Preparar Cardboard Android". Necesita el modulo Android del editor
/// (Android Build Support + SDK/NDK + OpenJDK).
/// </summary>
public static class FrankaVRAndroidBuild
{
    const string DefaultOutput = "Builds/Android/FrankaVR.apk";
    // El identificador heredado (com.DefaultCompany.3D-Project) tiene un guion: Android no lo acepta.
    const string AndroidId = "com.frankavr.simulador";

    [MenuItem("FrankaVR/13 - Compilar APK Android")]
    public static void BuildMenu()
    {
        if (Build(DefaultOutput)) EditorUtility.RevealInFinder(Path.GetFullPath(DefaultOutput));
    }

    public static void BuildBatch()
    {
        string path = DefaultOutput;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-apkPath") path = args[i + 1];
        EditorApplication.Exit(Build(path) ? 0 : 1);
    }

    static bool Build(string path)
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android &&
            !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
        {
            Debug.LogError("[APK] No se pudo cambiar a Android: falta el modulo Android del editor?");
            return false;
        }
        FrankaVRSetupWizard.ConfigureCardboardAndroid();
        string id = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
        if (string.IsNullOrEmpty(id) || id.Contains("-") || id.Contains("DefaultCompany"))
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, AndroidId);
        EditorUserBuildSettings.buildAppBundle = false;
        AssetDatabase.SaveAssets();

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
        string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = path,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = BuildOptions.None
        });
        BuildSummary s = report.summary;
        Debug.Log("[APK] " + s.result + " · " + Path.GetFullPath(path) + " · " + (s.totalSize / (1024f * 1024f)).ToString("0.0") +
                  " MB · " + s.totalErrors + " errores · " + s.totalTime.TotalMinutes.ToString("0.0") + " min");
        return s.result == BuildResult.Succeeded;
    }
}
