#if UNITY_ANDROID
using System.IO;
using System.Linq;
using System.Xml;
using UnityEditor.Android;

namespace VRObserver.EditorTools
{
    /// <summary>Adds the network permissions the streamer needs to the generated Android project.</summary>
    class AndroidManifestPostprocessor : IPostGenerateGradleAndroidProject
    {
        const string AndroidNamespace = "http://schemas.android.com/apk/res/android";

        static readonly string[] Permissions =
        {
            "android.permission.INTERNET",
            "android.permission.ACCESS_NETWORK_STATE",
            "android.permission.ACCESS_WIFI_STATE",
            "android.permission.CHANGE_WIFI_MULTICAST_STATE"
        };

        public int callbackOrder => 100;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var file = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(file)) return;
            var document = new XmlDocument();
            document.Load(file);
            var manifest = document.DocumentElement;
            var present = manifest.GetElementsByTagName("uses-permission").Cast<XmlElement>()
                .Select(e => e.GetAttribute("name", AndroidNamespace)).ToList();
            foreach (var permission in Permissions.Except(present))
            {
                var element = document.CreateElement("uses-permission");
                element.SetAttribute("name", AndroidNamespace, permission);
                manifest.AppendChild(element);
            }
            document.Save(file);
        }
    }
}
#endif
