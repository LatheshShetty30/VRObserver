using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using VRObserver;

/// <summary>
/// Builds the test game for PCVR and for standalone Quest headsets. The pairing key is taken
/// from the observer app on this PC, so run the observer once first.
/// </summary>
public static class TestBuild
{
    const string Scene = "Assets/VRTest.unity";
    const string SettingsPath = "Assets/VRObserver/Resources/" + StreamerSettings.ResourceName + ".asset";

    [Serializable]
    class ObserverKey { public string pairingKey = ""; }

    [MenuItem("Tools/VR Test/Build PCVR (Windows)")]
    public static void BuildPcvr()
    {
        Prepare(BuildTargetGroup.Standalone, "PCVR");
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 960;
        PlayerSettings.defaultScreenHeight = 540;
        Build(BuildTarget.StandaloneWindows64, BuildTargetGroup.Standalone, "../Builds/PCVR/VRTest.exe");
    }

    [MenuItem("Tools/VR Test/Build standalone (Quest APK)")]
    public static void BuildQuest()
    {
        Prepare(BuildTargetGroup.Android, "Quest");
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.vrobserver.testgame");
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)32;
        PlayerSettings.Android.forceInternetPermission = true;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
        Build(BuildTarget.Android, BuildTargetGroup.Android, "../Builds/Quest/VRTest.apk");
    }

    static void Prepare(BuildTargetGroup group, string headsetName)
    {
        PlayerSettings.companyName = "VRObserver";
        PlayerSettings.productName = "VR Observer Test";
        PlayerSettings.colorSpace = ColorSpace.Linear;
        EnableOpenXR(group);
        WriteStreamerSettings(headsetName);
        if (!File.Exists(Scene))
            EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene), Scene);
    }

    static void EnableOpenXR(BuildTargetGroup group)
    {
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey,
                out XRGeneralSettingsPerBuildTarget all))
        {
            Directory.CreateDirectory("Assets/XR");
            all = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(all, "Assets/XR/XRGeneralSettings.asset");
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, all, true);
        }
        if (!all.HasSettingsForBuildTarget(group)) all.CreateDefaultSettingsForBuildTarget(group);
        if (!all.HasManagerSettingsForBuildTarget(group)) all.CreateDefaultManagerSettingsForBuildTarget(group);
        var manager = all.ManagerSettingsForBuildTarget(group);
        if (!manager.activeLoaders.Any(l => l is OpenXRLoader)
            && !XRPackageMetadataStore.AssignLoader(manager, typeof(OpenXRLoader).FullName, group))
            throw new InvalidOperationException("Could not enable OpenXR for " + group);

        FeatureHelpers.RefreshFeatures(group);
        var openXr = OpenXRSettings.GetSettingsForBuildTargetGroup(group);
        openXr.renderMode = OpenXRSettings.RenderMode.MultiPass;
        foreach (var feature in openXr.GetFeatures())
        {
            var type = feature.GetType().Name;
            if (type.Contains("Touch") && type.EndsWith("Profile")
                || group == BuildTargetGroup.Android && type == "MetaQuestFeature")
            {
                feature.enabled = true;
                EditorUtility.SetDirty(feature);
                Debug.Log("[VRTest] OpenXR feature on: " + type);
            }
        }
        EditorUtility.SetDirty(openXr);
        EditorUtility.SetDirty(manager);
        AssetDatabase.SaveAssets();
    }

    static void WriteStreamerSettings(string headsetName)
    {
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData/LocalLow/VRObserver/VR Observer/observer.json");
        if (!File.Exists(file))
            throw new InvalidOperationException("Run the observer app once first: it creates the pairing key.");

        var settings = AssetDatabase.LoadAssetAtPath<StreamerSettings>(SettingsPath);
        if (settings == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            settings = ScriptableObject.CreateInstance<StreamerSettings>();
            AssetDatabase.CreateAsset(settings, SettingsPath);
        }
        settings.pairingKey = JsonUtility.FromJson<ObserverKey>(File.ReadAllText(file)).pairingKey;
        settings.headsetName = headsetName;
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssets();
    }

    static void Build(BuildTarget target, BuildTargetGroup group, string output)
    {
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { Scene },
            locationPathName = output,
            target = target,
            targetGroup = group
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException($"Build {report.summary.result}: {output}");
        Debug.Log("[VRTest] Built " + Path.GetFullPath(output));
    }
}
