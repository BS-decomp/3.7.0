using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

public static class BSBuild
{
    public const string Version = "0.0.1";
    public const string ProductName = "vlalStrike";
    public const string CompanyName = "byvlal";
    public const string BundleIdentifier = "com.byvlal.vlalstrike";

    const string IconAsset = "Assets/AppIcon.jpg";

    static string Home { get { return Environment.GetEnvironmentVariable("HOME"); } }

    static string ProjectRoot { get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..")); } }

    static string BuildRoot { get { return Path.Combine(ProjectRoot, "build"); } }

    static void ConfigureAndroidSdk()
    {
        EditorPrefs.SetString("AndroidSdkRoot", Home + "/android/sdk");
        EditorPrefs.SetString("AndroidNdkRootR21D", Home + "/android/sdk/ndk/21.4.7075529");
        EditorPrefs.SetString("Jdk11Path", Home + "/android/jdk11");
        EditorPrefs.SetBool("JdkUseEmbedded", true);
        EditorPrefs.SetBool("SdkUseEmbedded", false);
        EditorPrefs.SetBool("NdkUseEmbedded", false);
        EditorPrefs.SetBool("NdkDisableSettingValidation", true);
        EditorPrefs.SetInt("AndroidJVMMaxHeapSize", 2048);
    }

    static void ApplyIcon()
    {
        AssetDatabase.ImportAsset(IconAsset, ImportAssetOptions.ForceSynchronousImport);
        TextureImporter importer = AssetImporter.GetAtPath(IconAsset) as TextureImporter;
        if (importer == null)
        {
            throw new Exception("Icon not found: " + IconAsset);
        }
        importer.textureType = TextureImporterType.Default;
        importer.textureShape = TextureImporterShape.Texture2D;
        importer.mipmapEnabled = false;
        importer.alphaIsTransparency = false;
        importer.maxTextureSize = 1024;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.SaveAndReimport();

        Texture2D icon = AssetDatabase.LoadAssetAtPath<Texture2D>(IconAsset);
        if (icon == null)
        {
            throw new Exception("Icon failed to load: " + IconAsset);
        }

        int[] sizes = PlayerSettings.GetIconSizesForTargetGroup(BuildTargetGroup.Standalone, IconKind.Application);
        Texture2D[] textures = new Texture2D[sizes.Length];
        for (int i = 0; i < textures.Length; i++)
        {
            textures[i] = icon;
        }
        PlayerSettings.SetIconsForTargetGroup(BuildTargetGroup.Standalone, textures, IconKind.Application);

        PlatformIconKind[] kinds = PlayerSettings.GetSupportedIconKindsForPlatform(BuildTargetGroup.Android);
        for (int k = 0; k < kinds.Length; k++)
        {
            PlatformIconKind kind = kinds[k];
            if (kind.ToString().IndexOf("Legacy", StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }
            PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(BuildTargetGroup.Android, kind);
            for (int i = 0; i < icons.Length; i++)
            {
                if (icons[i].layerCount < 1)
                {
                    icons[i].layerCount = 1;
                }
                icons[i].SetTexture(icon, 0);
            }
            PlayerSettings.SetPlatformIcons(BuildTargetGroup.Android, kind, icons);
        }

        Debug.Log("BSCONFIG icon=" + icon.width + "x" + icon.height + " standalone=" + textures.Length);
    }

    public static void ConfigureProject()
    {
        ConfigureAndroidSdk();

        PlayerSettings.companyName = CompanyName;
        PlayerSettings.productName = ProductName;
        PlayerSettings.bundleVersion = Version;
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, BundleIdentifier);
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Standalone, BundleIdentifier);

        PlayerSettings.Android.bundleVersionCode = 1;
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel22;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
        PlayerSettings.Android.useCustomKeystore = false;
        PlayerSettings.Android.androidIsGame = true;
        PlayerSettings.Android.forceInternetPermission = true;
        EditorUserBuildSettings.buildAppBundle = false;

        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.Android, ManagedStrippingLevel.Disabled);
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.IL2CPP);
        PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.Standalone, ManagedStrippingLevel.Disabled);
        PlayerSettings.SetArchitecture(BuildTargetGroup.Standalone, 1);

        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new GraphicsDeviceType[] { GraphicsDeviceType.OpenGLES3 });

        ApplyIcon();
        AssetDatabase.SaveAssets();

        Debug.Log("BSCONFIG product=" + PlayerSettings.productName
            + " version=" + PlayerSettings.bundleVersion
            + " android=" + PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android)
            + " standalone=" + PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Standalone)
            + " backend_android=" + PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android)
            + " backend_standalone=" + PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone)
            + " arch=" + PlayerSettings.Android.targetArchitectures);
    }

    public static void Check()
    {
        Debug.Log("BSCHECK android=" + BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android)
            + " win64=" + BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64)
            + " linux64=" + BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneLinux64)
            + " backend_standalone=" + PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone));
        EditorApplication.Exit(0);
    }

    static void Build(BuildTarget target, string output)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        Debug.Log("BSBUILD target=" + target + " out=" + output + " scenes=" + scenes.Length);

        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = output,
            target = target,
            options = BuildOptions.None
        });

        Debug.Log("BSBUILD result=" + report.summary.result
            + " errors=" + report.summary.totalErrors
            + " size=" + report.summary.totalSize
            + " time=" + report.summary.totalTime);

        if (report.summary.result != BuildResult.Succeeded)
        {
            EditorApplication.Exit(1);
        }
    }

    public static void Build()
    {
        BuildAndroid();
    }

    public static void BuildAndroid()
    {
        ConfigureProject();
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64;
        AssetDatabase.SaveAssets();
        Build(BuildTarget.Android, Path.Combine(BuildRoot, "vlalStrike-" + Version + ".apk"));
        EditorApplication.Exit(0);
    }

    public static void BuildAndroidMono()
    {
        ConfigureProject();
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.Mono2x);
        AssetDatabase.SaveAssets();
        Build(BuildTarget.Android, Path.Combine(BuildRoot, "vlalStrike-" + Version + ".apk"));
        EditorApplication.Exit(0);
    }

    public static void PrepareWindows()
    {
        ConfigureProject();
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
        AssetDatabase.SaveAssets();
        Debug.Log("BSPREP backend_standalone=" + PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone));
        EditorApplication.Exit(0);
    }

    public static void BuildWindows64()
    {
        if (PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone) != ScriptingImplementation.Mono2x)
        {
            Debug.LogError("BSBUILD Windows requires Mono. Run BSBuild.PrepareWindows first.");
            EditorApplication.Exit(2);
            return;
        }

        Build(BuildTarget.StandaloneWindows64, Path.Combine(BuildRoot, "windows64", "vlalStrike.exe"));

        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.IL2CPP);
        AssetDatabase.SaveAssets();
        EditorApplication.Exit(0);
    }

    public static void BuildLinux64()
    {
        if (PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone) != ScriptingImplementation.IL2CPP)
        {
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.IL2CPP);
            AssetDatabase.SaveAssets();
        }

        Build(BuildTarget.StandaloneLinux64, Path.Combine(BuildRoot, "linux64", "vlalStrike.x86_64"));
        EditorApplication.Exit(0);
    }
}
