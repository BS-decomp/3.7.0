using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class BSBuildLinuxMono
{
    public static void Build()
    {
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
        PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.Standalone, ManagedStrippingLevel.Disabled);
        AssetDatabase.SaveAssets();
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "build", "linux64"));
        Directory.CreateDirectory(root);
        string output = Path.Combine(root, "vlalStrike.x86_64");
        string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = output,
            target = BuildTarget.StandaloneLinux64,
            options = BuildOptions.None
        });
        Debug.Log("LINUXMONO result=" + report.summary.result + " errors=" + report.summary.totalErrors + " out=" + output);
        EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }
}
