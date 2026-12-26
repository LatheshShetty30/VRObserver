using UnityEngine;

namespace VRObserver.App
{
    /// <summary>Creates the whole observer at startup; the scene only needs a camera.</summary>
    public class ObserverApp : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            // Only in the observer scene, so the simulated-headset scene stays a plain headset.
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Observer") return;
            var go = new GameObject("VR Observer");
            DontDestroyOnLoad(go);
            go.AddComponent<ObserverApp>();
        }

        void Awake()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;

            var config = ObserverConfig.Load();
            var hub = gameObject.AddComponent<StreamHub>();
            var capture = gameObject.AddComponent<CaptureService>();
            var ui = gameObject.AddComponent<ObserverUI>();
            hub.Initialize(config);
            capture.Initialize(config);
            ui.Initialize(config, hub, capture);
            SelfTest.Attach(gameObject, config);
        }
    }
}
