using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace VRObserver.EditorTools
{
    /// <summary>Tools &gt; VR Observer: sets up a game to stream its camera to the observer.</summary>
    public class SetupWindow : EditorWindow
    {
        const string Folder = "Assets/VRObserver/Resources";
        const string AssetPath = Folder + "/" + StreamerSettings.ResourceName + ".asset";
        const string ObjectName = "VR Observer Streamer";

        Camera sourceCamera;
        bool showKey;
        Vector2 scroll;

        [MenuItem("Tools/VR Observer")]
        static void Open() => GetWindow<SetupWindow>("VR Observer").minSize = new Vector2(380, 420);

        [MenuItem("CONTEXT/Camera/Stream this camera to VR Observer")]
        static void StreamThisCamera(MenuCommand command)
        {
            GetSettings();
            var camera = (Camera)command.context;
            // A prefab asset cannot be referenced from the scene; fall back to the main camera.
            AddStreamer(EditorUtility.IsPersistent(camera) ? null : camera);
            Open();
        }

        void OnEnable()
        {
            var streamer = FindStreamer();
            if (streamer != null) sourceCamera = streamer.sourceCamera;
        }

        void OnHierarchyChange() => Repaint();

        static VRPovStreamer FindStreamer() => FindAnyObjectByType<VRPovStreamer>(FindObjectsInactive.Include);

        static StreamerSettings GetSettings()
        {
            var settings = AssetDatabase.LoadAssetAtPath<StreamerSettings>(AssetPath);
            if (settings != null) return settings;
            var parent = "Assets";
            foreach (var part in Folder.Split('/').Skip(1))
            {
                if (!AssetDatabase.IsValidFolder(parent + "/" + part)) AssetDatabase.CreateFolder(parent, part);
                parent += "/" + part;
            }
            settings = CreateInstance<StreamerSettings>();
            AssetDatabase.CreateAsset(settings, AssetPath);
            AssetDatabase.SaveAssets();
            return settings;
        }

        static void AddStreamer(Camera camera)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("VR Observer", "Leave Play mode first.", "OK");
                return;
            }

            var streamer = FindStreamer();
            if (streamer == null)
            {
                var go = new GameObject(ObjectName);
                Undo.RegisterCreatedObjectUndo(go, "Add VR Observer streamer");
                streamer = Undo.AddComponent<VRPovStreamer>(go);
            }
            Undo.RecordObject(streamer, "Set streamed camera");
            streamer.sourceCamera = camera;
            PrefabUtility.RecordPrefabInstancePropertyModifications(streamer);
            EditorUtility.SetDirty(streamer);
            EditorSceneManager.MarkSceneDirty(streamer.gameObject.scene);
            EditorGUIUtility.PingObject(streamer.gameObject);
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            var settings = AssetDatabase.LoadAssetAtPath<StreamerSettings>(AssetPath);
            if (settings == null)
            {
                EditorGUILayout.HelpBox("Creates the settings asset this game streams with.", MessageType.Info);
                if (GUILayout.Button("Create settings")) GetSettings();
                EditorGUILayout.EndScrollView();
                return;
            }

            var serialized = new SerializedObject(settings);
            DrawPairing(serialized);
            DrawVideo(serialized);
            if (serialized.ApplyModifiedProperties()) AssetDatabase.SaveAssetIfDirty(settings);
            DrawCamera();
            DrawChecklist(settings);
            EditorGUILayout.EndScrollView();
        }

        void DrawPairing(SerializedObject serialized)
        {
            EditorGUILayout.LabelField("Pairing", EditorStyles.boldLabel);
            var key = serialized.FindProperty("pairingKey");
            EditorGUILayout.BeginHorizontal();
            key.stringValue = showKey
                ? EditorGUILayout.TextField("Pairing key", key.stringValue).Trim()
                : EditorGUILayout.PasswordField("Pairing key", key.stringValue).Trim();
            if (GUILayout.Button("Paste", GUILayout.Width(50)))
            {
                key.stringValue = (EditorGUIUtility.systemCopyBuffer ?? "").Trim();
                GUI.FocusControl(null);
            }
            showKey = GUILayout.Toggle(showKey, "Show", EditorStyles.miniButton, GUILayout.Width(45));
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.PropertyField(serialized.FindProperty("headsetName"),
                new GUIContent("Headset name", "Empty uses the device name."));
            EditorGUILayout.HelpBox("Copy the key from the observer app's settings. It is stored in the built game, "
                + "so keep the asset out of public repositories and do not share builds.", MessageType.None);
        }

        static void DrawVideo(SerializedObject serialized)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Video", EditorStyles.boldLabel);
            foreach (var name in new[] { "width", "height", "fps", "maxBitrateKbps" })
                EditorGUILayout.PropertyField(serialized.FindProperty(name));
            var fov = serialized.FindProperty("fieldOfView");
            fov.floatValue = EditorGUILayout.Slider(
                new GUIContent("Field of view", "Vertical, in degrees. 0 copies the game camera."), fov.floatValue, 0, 150);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Network", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serialized.FindProperty("signalingPort"));
            EditorGUILayout.PropertyField(serialized.FindProperty("discoveryPort"));
        }

        void DrawCamera()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Camera", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            sourceCamera = (Camera)EditorGUILayout.ObjectField("Streamed camera", sourceCamera, typeof(Camera), true);
            if (GUILayout.Button("Use Main Camera", GUILayout.Width(120))) sourceCamera = null;
            EditorGUILayout.EndHorizontal();
            if (sourceCamera != null && EditorUtility.IsPersistent(sourceCamera)) sourceCamera = null;
            EditorGUILayout.LabelField(" ", sourceCamera == null ? "Uses Camera.main at run time" : "Uses " + sourceCamera.name);

            var streamer = FindStreamer();
            if (GUILayout.Button(streamer == null ? "Add streamer to scene" : "Update streamer in scene"))
                AddStreamer(sourceCamera);

            if (Camera.main != null) return;
            var candidate = sourceCamera != null ? sourceCamera : FindAnyObjectByType<Camera>();
            if (candidate != null && GUILayout.Button("Tag '" + candidate.name + "' as MainCamera"))
            {
                Undo.RecordObject(candidate.gameObject, "Tag MainCamera");
                candidate.gameObject.tag = "MainCamera";
                EditorSceneManager.MarkSceneDirty(candidate.gameObject.scene);
            }
        }

        void DrawChecklist(StreamerSettings settings)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Checklist", EditorStyles.boldLabel);
            var problems = 0;

            void Warn(string text, Action fix = null)
            {
                problems++;
                EditorGUILayout.HelpBox(text, MessageType.Warning);
                if (fix != null && GUILayout.Button("Fix")) fix();
            }

            if (string.IsNullOrWhiteSpace(settings.pairingKey)) Warn("The pairing key is empty.");
            if (sourceCamera == null && Camera.main == null) Warn("No camera is tagged MainCamera and none is picked.");
            if (FindStreamer() == null) Warn("This scene has no streamer yet. Add it to the first scene the game loads.");
            var scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path) || scene.isDirty) Warn("The scene has unsaved changes.");

            if (!PlayerSettings.Android.forceInternetPermission)
                Warn("Android: Internet Access is not set to Require.",
                    () => PlayerSettings.Android.forceInternetPermission = true);
            if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android) != ScriptingImplementation.IL2CPP
                || PlayerSettings.Android.targetArchitectures != AndroidArchitecture.ARM64)
                Warn("Android: WebRTC needs IL2CPP and ARM64 only.", () =>
                {
                    PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                    PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                });

            const BuildTarget windows = BuildTarget.StandaloneWindows64;
            if (!PlayerSettings.GetUseDefaultGraphicsAPIs(windows)
                && PlayerSettings.GetGraphicsAPIs(windows).FirstOrDefault() == GraphicsDeviceType.OpenGLCore)
                Warn("Windows: WebRTC video does not work with OpenGL. Put Direct3D11 first in Player Settings.");
            if (HasOverlayCanvas())
                Warn("Screen Space - Overlay canvases are not streamed. Use Screen Space - Camera or World Space.");

            if (problems == 0) EditorGUILayout.HelpBox("Ready to build.", MessageType.Info);
            EditorGUILayout.HelpBox("Android builds can use Vulkan or OpenGL ES 3. Screen Space - Overlay UI never "
                + "appears in the stream.", MessageType.None);
        }

        // By name, so the package does not require the UI module.
        static bool HasOverlayCanvas()
        {
            var type = Type.GetType("UnityEngine.Canvas, UnityEngine.UIModule");
            if (type == null) return false;
            return FindObjectsByType(type, FindObjectsSortMode.None).Any(canvas =>
            {
                using (var serialized = new SerializedObject(canvas))
                    return serialized.FindProperty("m_RenderMode")?.intValue == 0;
            });
        }
    }
}
