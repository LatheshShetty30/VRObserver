using UnityEngine;

namespace VRObserver
{
    /// <summary>
    /// Headset-side settings, baked into the game. Edit through Tools &gt; VR Observer.
    /// The asset lives in the game's Assets/VRObserver/Resources.
    /// </summary>
    public class StreamerSettings : ScriptableObject
    {
        public const string ResourceName = "VRObserverStreamerSettings";

        [Tooltip("Shared secret. Must equal the key shown in the observer app.")]
        public string pairingKey = "";
        [Tooltip("Name shown in the observer. Empty uses the device name.")]
        public string headsetName = "";

        [Header("Video")]
        public int width = 1280;
        public int height = 720;
        public int fps = 30;
        public int maxBitrateKbps = 6000;
        [Tooltip("Vertical field of view of the streamed picture. 0 copies the game camera.")]
        public float fieldOfView = 80f;

        [Header("Network")]
        public int signalingPort = Protocol.SignalingPort;
        public int discoveryPort = Protocol.DiscoveryPort;

        public static StreamerSettings Load() => Resources.Load<StreamerSettings>(ResourceName);
    }
}
