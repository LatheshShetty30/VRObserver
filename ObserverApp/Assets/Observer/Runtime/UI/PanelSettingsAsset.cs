// A PanelSettings saved as an asset keeps the UI Toolkit shaders referenced, so they are
// not stripped from player builds. The editor creates it; nothing has to be set up by hand.
#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.UIElements;

namespace VRObserver.App
{
    class PanelSettingsAsset : IPreprocessBuildWithReport
    {
        const string Folder = "Assets/Observer/Runtime/Resources";
        const string AssetPath = Folder + "/ObserverPanel.asset";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report) => Ensure();

        [InitializeOnLoadMethod]
        static void OnLoad() => EditorApplication.delayCall += Ensure;

        static void Ensure()
        {
            if (!Directory.Exists(Folder) || AssetDatabase.LoadAssetAtPath<PanelSettings>(AssetPath) != null) return;
            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Folder + "/ObserverTheme.tss");
            if (theme == null) return;
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = theme;
            AssetDatabase.CreateAsset(settings, AssetPath);
            AssetDatabase.SaveAssets();
        }
    }
}
#endif
