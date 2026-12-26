using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using VRObserver;

/// <summary>
/// A small VR room for testing the observer on a real headset (PCVR or standalone).
/// Shows the wearer the streamer status and a clock, so delay can be judged on the observer.
/// </summary>
public class VRTest : MonoBehaviour
{
    readonly List<Transform> spinners = new List<Transform>();
    readonly Dictionary<Color, Material> materials = new Dictionary<Color, Material>();
    readonly List<XRInputSubsystem> inputs = new List<XRInputSubsystem>();
    Transform head, leftHand, rightHand;
    TextMesh panel;
    VRPovStreamer streamer;
    Mesh cube;
    Shader shader;
    bool floorSet, headTracked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot() => new GameObject("VR Test").AddComponent<VRTest>();

    void Start()
    {
        Application.runInBackground = true;
        Screen.sleepTimeout = SleepTimeout.NeverSleep;

        var camera = new GameObject("Head") { tag = "MainCamera" }.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.05f, 0.05f, 0.08f);
        camera.nearClipPlane = 0.05f;
        head = camera.transform;
        head.position = new Vector3(0, 1.6f, 0);

        BuildRoom();
        leftHand = Box(Vector3.zero, new Vector3(.06f, .06f, .14f), new Color(.2f, .6f, 1f));
        rightHand = Box(Vector3.zero, new Vector3(.06f, .06f, .14f), new Color(1f, .55f, .2f));

        streamer = new GameObject("VR Observer Streamer").AddComponent<VRPovStreamer>();
        streamer.sourceCamera = camera;
    }

    void OnEnable() => Application.onBeforeRender += Track;
    void OnDisable() => Application.onBeforeRender -= Track;

    // Without a floor origin a headset may report height relative to where it started.
    void UseFloorOrigin()
    {
        SubsystemManager.GetSubsystems(inputs);
        foreach (var input in inputs)
            floorSet |= input.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
    }

    void Track()
    {
        headTracked = Follow(XRNode.CenterEye, head);
        leftHand.gameObject.SetActive(Follow(XRNode.LeftHand, leftHand));
        rightHand.gameObject.SetActive(Follow(XRNode.RightHand, rightHand));
    }

    static bool Follow(XRNode node, Transform target)
    {
        var device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid || !device.TryGetFeatureValue(CommonUsages.devicePosition, out var position)
            || !device.TryGetFeatureValue(CommonUsages.deviceRotation, out var rotation)) return false;
        target.SetPositionAndRotation(position, rotation);
        return true;
    }

    void Update()
    {
        if (!floorSet) UseFloorOrigin();
        Track();
        for (var i = 0; i < spinners.Count; i++)
            spinners[i].Rotate(new Vector3(20, 35 + i * 7, 10) * Time.deltaTime);
        panel.text = "VR OBSERVER TEST\n" + DateTime.Now.ToString("HH:mm:ss.f") + "\n"
            + streamer.Status + "\n" + (headTracked ? "Head tracked" : "No headset tracking");
    }

    void BuildRoom()
    {
        cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        shader = Resources.Load<Shader>("TestLit");

        for (var x = -4; x < 4; x++)
            for (var z = -4; z < 4; z++)
                Box(new Vector3(x + .5f, -.05f, z + .5f), new Vector3(1, .1f, 1),
                    (x + z & 1) == 0 ? new Color(.28f, .3f, .36f) : new Color(.18f, .2f, .25f));

        // One colour per wall, so the observer shows at a glance which way the wearer faces.
        var walls = new[] { new Color(.2f, .45f, .35f), new Color(.45f, .25f, .25f),
            new Color(.25f, .3f, .5f), new Color(.45f, .4f, .2f) };
        for (var i = 0; i < 4; i++)
        {
            var rotation = Quaternion.Euler(0, i * 90, 0);
            Box(rotation * Vector3.forward * 4.05f + Vector3.up * 1.5f, new Vector3(8, 3, .1f), walls[i])
                .rotation = rotation;
        }

        for (var i = 0; i < 6; i++)
        {
            var angle = i * Mathf.PI / 3 + .5f;
            spinners.Add(Box(new Vector3(Mathf.Sin(angle) * 2.5f, .6f + i % 3 * .6f, Mathf.Cos(angle) * 2.5f),
                Vector3.one * .3f, Color.HSVToRGB(i / 6f, .75f, 1f)));
        }

        panel = new GameObject("Panel").AddComponent<TextMesh>();
        panel.transform.position = new Vector3(0, 1.6f, 2.5f);
        panel.anchor = TextAnchor.MiddleCenter;
        panel.alignment = TextAlignment.Center;
        panel.fontSize = 64;
        panel.characterSize = 0.025f;
        panel.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        panel.GetComponent<MeshRenderer>().sharedMaterial = panel.font.material;
    }

    Transform Box(Vector3 position, Vector3 scale, Color color)
    {
        if (!materials.TryGetValue(color, out var material))
            materials[color] = material = new Material(shader) { color = color };
        var go = new GameObject("Box", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.position = position;
        go.transform.localScale = scale;
        go.GetComponent<MeshFilter>().sharedMesh = cube;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go.transform;
    }
}
