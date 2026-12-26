using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace VRObserver.App
{
    /// <summary>User settings of the observer app, stored as JSON in persistentDataPath.</summary>
    [Serializable]
    public class ObserverConfig
    {
        public string pairingKey = "";
        public string outputFolder = "";
        /// <summary>Path to ffmpeg.exe. Empty searches PATH; without ffmpeg, recordings are MJPEG .avi.</summary>
        public string ffmpegPath = "";
        public int recordFps = 30;
        public int jpegQuality = 80;
        public int discoveryPort = Protocol.DiscoveryPort;
        public List<string> manualHosts = new List<string>();

        static string FilePath => Path.Combine(Application.persistentDataPath, "observer.json");

        public static string DefaultOutputFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "VRObserver");

        public static ObserverConfig Load()
        {
            ObserverConfig config = null;
            try
            {
                if (File.Exists(FilePath)) config = JsonUtility.FromJson<ObserverConfig>(File.ReadAllText(FilePath));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRObserver] Could not read settings, kept a copy as observer.json.bak: " + e.Message);
                try { File.Copy(FilePath, FilePath + ".bak", true); }
                catch (IOException) { }
            }
            config = config ?? new ObserverConfig();
            if (config.manualHosts == null) config.manualHosts = new List<string>();
            if (string.IsNullOrWhiteSpace(config.outputFolder)) config.outputFolder = DefaultOutputFolder;
            if (string.IsNullOrWhiteSpace(config.pairingKey))
            {
                config.pairingKey = NewKey();
                config.Save();
            }
            return config;
        }

        public void Save()
        {
            try
            {
                var temporary = FilePath + ".tmp";
                File.WriteAllText(temporary, JsonUtility.ToJson(this, true));
                if (File.Exists(FilePath)) File.Replace(temporary, FilePath, null);
                else File.Move(temporary, FilePath);
            }
            catch (Exception e) { Debug.LogWarning("[VRObserver] Could not save settings: " + e.Message); }
        }

        public static string NewKey()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return Convert.ToBase64String(bytes);
        }
    }
}
