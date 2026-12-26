using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRObserver.App.EditorTools
{
    /// <summary>
    /// Menu and headless build entry points:
    /// Unity -batchmode -quit -projectPath ObserverApp -executeMethod VRObserver.App.EditorTools.BuildScript.BuildAll
    /// </summary>
    public static class BuildScript
    {
        const string ObserverScene = "Assets/Scenes/Observer.unity";
        const string DemoScene = "Assets/Scenes/DemoHeadset.unity";

        [MenuItem("Tools/VR Observer App/Create scenes")]
        public static void CreateScenes()
        {
            Directory.CreateDirectory("Assets/Scenes");
            CreateScene(ObserverScene, true);
            CreateScene(DemoScene, false);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ObserverScene, true) };
            AssetDatabase.SaveAssets();
        }

        static void CreateScene(string path, bool observer)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (observer)
            {
                // The UI covers the window; this camera only clears it.
                var camera = new GameObject("Main Camera").AddComponent<Camera>();
                camera.tag = "MainCamera";
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.05f, 0.06f, 0.08f);
                camera.cullingMask = 0;
            }
            EditorSceneManager.SaveScene(scene, path);
        }

        [MenuItem("Tools/VR Observer App/Build observer (Windows)")]
        public static void BuildObserver() => Build(ObserverScene, "../Builds/Observer/VRObserver.exe", "VR Observer");

        [MenuItem("Tools/VR Observer App/Build simulated headset (Windows)")]
        public static void BuildDemoHeadset() => Build(DemoScene, "../Builds/DemoHeadset/DemoHeadset.exe", "VR Observer Demo Headset");

        public static void BuildAll()
        {
            BuildObserver();
            BuildDemoHeadset();
        }

        static void Build(string scene, string output, string product)
        {
            if (!File.Exists(scene)) CreateScenes();
            PlayerSettings.companyName = "VRObserver";
            var previousProduct = PlayerSettings.productName;
            PlayerSettings.productName = product;
            PlayerSettings.colorSpace = ColorSpace.Gamma;
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            // Direct3D 11: the path com.unity.webrtc is most reliable on.
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,
                new[] { UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 });
            try
            {
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scene },
                    locationPathName = output,
                    target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException($"Build {report.summary.result}: {output}");
                Debug.Log("[VRObserver] Built " + Path.GetFullPath(output));
            }
            finally
            {
                PlayerSettings.productName = previousProduct;
            }
        }
    }
}
