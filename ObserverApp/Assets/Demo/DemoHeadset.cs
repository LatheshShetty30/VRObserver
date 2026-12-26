using System;
using System.Collections.Generic;
using VRObserver;
using VRObserver.App;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// A pretend headset for testing without hardware: a colourful room, a camera that looks
/// around by itself and a streamer. Active only in the scene named DemoHeadset.
/// Options: -key &lt;pairing key&gt; (default: the observer's saved key), -name &lt;headset name&gt;.
/// </summary>
public class DemoHeadset : MonoBehaviour
{
    const string SceneName = "DemoHeadset";

    readonly List<TextMesh> labels = new List<TextMesh>();
    readonly List<Transform> spinners = new List<Transform>();
    readonly Dictionary<Color, Material> materials = new Dictionary<Color, Material>();
    Transform head;
    Mesh cube;
    Shader shader;
    VRPovStreamer streamer;
    string headsetName;
    float seed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (SceneManager.GetActiveScene().name != SceneName) return;
        new GameObject("Demo Headset").AddComponent<DemoHeadset>();
    }

    static string Argument(string name)
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    // The observer is a separate product on this PC, so its settings are in a sibling folder.
    static string ObserverKey()
    {
        var file = System.IO.Path.Combine(Application.persistentDataPath, "..", "VR Observer", "observer.json");
        if (System.IO.File.Exists(file))
            return JsonUtility.FromJson<ObserverConfig>(System.IO.File.ReadAllText(file)).pairingKey;
        return ObserverConfig.Load().pairingKey;
    }

    void Start()
    {
        Application.runInBackground = true;
        Application.targetFrameRate = 60;

        headsetName = Argument("-name");
        if (string.IsNullOrWhiteSpace(headsetName))
            headsetName = "Demo Headset " + System.Diagnostics.Process.GetCurrentProcess().Id % 1000;
        seed = (headsetName.GetHashCode() & 0xffff) / 65535f;

        var camera = Camera.main;
        if (camera == null)
        {
            camera = new GameObject("Demo Camera") { tag = "MainCamera" }.AddComponent<Camera>();
        }
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.05f, 0.05f, 0.08f);
        camera.fieldOfView = 80;
        head = camera.transform;
        head.position = new Vector3(0, 1.6f, 0);

        BuildRoom();

        var settings = ScriptableObject.CreateInstance<StreamerSettings>();
        var key = Argument("-key");
        settings.pairingKey = string.IsNullOrWhiteSpace(key) ? ObserverKey() : key.Trim();
        settings.headsetName = headsetName;
        streamer = new GameObject("Demo Streamer").AddComponent<VRPovStreamer>();
        streamer.sourceCamera = camera;
        streamer.settingsOverride = settings;
    }

    void BuildRoom()
    {
        cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        shader = Resources.Load<Shader>("DemoLit");

        for (var x = -5; x < 5; x++)
            for (var z = -5; z < 5; z++)
                Box(new Vector3(x + .5f, -.05f, z + .5f), new Vector3(1, .1f, 1),
                    (x + z & 1) == 0 ? Hue(0f, .35f, .55f) : Hue(0f, .2f, .3f));

        var directions = new[] { Vector3.forward, Vector3.right, Vector3.back, Vector3.left };
        for (var i = 0; i < 4; i++)
        {
            var direction = directions[i];
            var rotation = Quaternion.LookRotation(direction);
            Box(direction * 5.05f + Vector3.up * 2, new Vector3(10, 4, .1f), Hue(.15f + i * .22f, .55f, .75f))
                .rotation = rotation;
            Box(direction * 4.4f + rotation * Vector3.right * 4.4f + Vector3.up * 2, new Vector3(.4f, 4, .4f),
                Hue(.6f + i * .1f, .7f, .95f));
            Label(direction * 4.9f + Vector3.up * 1.9f, rotation);
        }

        for (var i = 0; i < 8; i++)
        {
            var angle = i * Mathf.PI / 4 + .4f;
            var box = Box(new Vector3(Mathf.Sin(angle) * 3, .6f + i % 3 * .7f, Mathf.Cos(angle) * 3),
                Vector3.one * .45f, Hue(i / 8f, .8f, 1f));
            spinners.Add(box);
        }
    }

    Color Hue(float offset, float saturation, float value) =>
        Color.HSVToRGB(Mathf.Repeat(seed + offset, 1), saturation, value);

    Transform Box(Vector3 position, Vector3 scale, Color color)
    {
        if (!materials.TryGetValue(color, out var material))
            materials[color] = material = new Material(shader) { color = color };
        var go = new GameObject("Box", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(transform, false);
        go.transform.position = position;
        go.transform.localScale = scale;
        go.GetComponent<MeshFilter>().sharedMesh = cube;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go.transform;
    }

    void Label(Vector3 position, Quaternion rotation)
    {
        var text = new GameObject("Label").AddComponent<TextMesh>();
        text.transform.SetParent(transform, false);
        text.transform.SetPositionAndRotation(position, rotation);
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.fontSize = 80;
        text.characterSize = 0.04f;
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.GetComponent<MeshRenderer>().sharedMaterial = text.font.material;
        labels.Add(text);
    }

    void Update()
    {
        var t = Time.time;
        head.rotation = Quaternion.Euler(
            Mathf.Sin(t * .43f + seed * 9) * 14,
            t * 14 + Mathf.Sin(t * .31f) * 30 + seed * 360,
            Mathf.Sin(t * .7f) * 2);
        head.position = new Vector3(Mathf.Sin(t * .21f) * .4f, 1.6f + Mathf.Sin(t * 1.3f) * .02f, Mathf.Cos(t * .17f) * .4f);

        for (var i = 0; i < spinners.Count; i++)
            spinners[i].Rotate(new Vector3(20, 35 + i * 7, 10) * Time.deltaTime);

        var content = headsetName + "\n" + DateTime.Now.ToString("HH:mm:ss.f");
        foreach (var label in labels) label.text = content;
    }

    void OnGUI()
    {
        GUI.Label(new Rect(10, 10, Screen.width - 20, 40),
            headsetName + (streamer != null ? " - " + streamer.Status : ""));
    }
}
