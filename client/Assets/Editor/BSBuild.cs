using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

public static class BSBuild
{
    static string Home { get { return Environment.GetEnvironmentVariable("HOME"); } }

    static void Configure()
    {
        EditorPrefs.SetString("AndroidSdkRoot", Home + "/android/sdk");
        EditorPrefs.SetString("AndroidNdkRootR21D", Home + "/android/sdk/ndk/21.4.7075529");
        EditorPrefs.SetString("Jdk11Path", Home + "/android/jdk11");
        EditorPrefs.SetBool("JdkUseEmbedded", true);
        EditorPrefs.SetBool("SdkUseEmbedded", false);
        EditorPrefs.SetBool("NdkUseEmbedded", false);
        EditorPrefs.SetBool("NdkDisableSettingValidation", true);
        EditorPrefs.SetInt("AndroidJVMMaxHeapSize", 2048);

        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.Android, ManagedStrippingLevel.Disabled);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel22;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
        PlayerSettings.Android.useCustomKeystore = false;
        PlayerSettings.Android.androidIsGame = true;
        PlayerSettings.Android.forceInternetPermission = true;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.rexetstudio.blockstrike");
        PlayerSettings.bundleVersion = "3.7.0";
        PlayerSettings.Android.bundleVersionCode = 1;
        EditorUserBuildSettings.buildAppBundle = false;
        AssetDatabase.SaveAssets();
    }

    public static void Check()
    {
        Configure();
        bool supported = BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android);
        Debug.Log("BSCHECK supported=" + supported);
        Debug.Log("BSCHECK sdk=" + EditorPrefs.GetString("AndroidSdkRoot"));
        Debug.Log("BSCHECK ndk=" + EditorPrefs.GetString("AndroidNdkRoot"));
        Debug.Log("BSCHECK jdk=" + EditorPrefs.GetString("JdkRoot"));
        Debug.Log("BSCHECK backend=" + PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android));
        Debug.Log("BSCHECK arch=" + PlayerSettings.Android.targetArchitectures);
        EditorApplication.Exit(supported ? 0 : 2);
    }

    public static void Build()
    {
        Configure();
        string outDir = Path.Combine(Home, "bs370", "build");
        Directory.CreateDirectory(outDir);
        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        Debug.Log("BSBUILD scenes=" + scenes.Length);
        var opts = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = Path.Combine(outDir, "BlockStrike-3.7.0.apk"),
            target = BuildTarget.Android,
            options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("BSBUILD result=" + report.summary.result + " errors=" + report.summary.totalErrors + " size=" + report.summary.totalSize + " time=" + report.summary.totalTime);
        EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }
}
