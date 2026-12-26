# Setting up your Unity game to be observed

This adds the VR Observer streamer to a Unity VR game, so the observer app can show what the wearer sees.

**Tested with:** Unity 6000.3.17f1, Built-in render pipeline, OpenXR, a Quest 3S (standalone) and Quest Link
(PCVR). URP, the Meta XR SDK and other headsets are untested.

## Before you start

| You need | Notes |
|---|---|
| Unity 6000.3 | Older versions are refused by the package. |
| A VR project that already runs on your headset | Get that working first, so problems are easier to place. |
| The observer app, run once | It creates the pairing key. See the [manual](OBSERVER_MANUAL.md). |
| Headset and PC on one network | Required for standalone headsets. |
| For Quest builds | Android Build Support (with SDK, NDK and OpenJDK) in Unity Hub, and developer mode on the headset. |

## 1. Add the package

Download or clone this repository, then in your game project:

1. Open **Window > Package Manager**.
2. Press **+** > **Add package from disk**.
3. Choose `Packages/com.vrobserver.streaming/package.json`.

Unity also installs `com.unity.webrtc` 3.0.0, which the package depends on. Wait for the import to finish and
check that the Console has no errors.

To add it from GitHub instead, use **Add package from git URL** with
`https://github.com/LatheshShetty30/VRObserver.git?path=/Packages/com.vrobserver.streaming` (untested).

## 2. Open the tool and paste the pairing key

1. In the observer, open **Settings** and press **Copy** under the pairing key.
2. In Unity, open **Tools > VR Observer**.
3. Press **Create settings** (first time only).
4. Press **Paste** next to **Pairing key**.

The key is saved in `Assets/VRObserver/Resources/VRObserverStreamerSettings.asset`.

> **Keep the key private.** Add this line to your game's `.gitignore`:
> ```
> **/Assets/VRObserver/Resources/VRObserverStreamerSettings.asset*
> ```
> The key is also inside every build you make, so do not share builds with people who should not watch.

## 3. Choose the settings

| Setting | Default | What it does |
|---|---|---|
| Headset name | empty | Shown in the observer. Empty uses the device name. |
| Width, height | 1280 x 720 | Full-quality picture size. The grid preview is half of this. |
| Fps | 30 | Full-quality frame rate. The preview uses at most 15. |
| Max bitrate (kbps) | 6000 | Full-quality limit. The preview uses at most 600. |
| Field of view | 80 | Vertical, in degrees. 0 copies the game camera. |
| Signaling port, discovery port | 47830, 47810 | Change only if something else uses them. |

The name is stored in the build, so every headset running the same build shows the same name. To tell several
apart, leave it empty if their device names differ, or set it in code (see below).

## 4. Choose the camera and add the streamer

1. Open the **first scene** your game loads.
2. In the tool, under **Camera**, leave **Streamed camera** empty to use `Camera.main`, or drag your head camera in.
   - XR Origin: `XR Origin > Camera Offset > Main Camera`.
   - Meta XR `OVRCameraRig`: `TrackingSpace > CenterEyeAnchor`.
3. Press **Add streamer to scene**.
4. Save the scene.

The streamer stays alive when you load other scenes. If the next scene has its own camera tagged `MainCamera`
and you left the camera field empty, it follows that one.

## 5. Clear the checklist

The bottom of the tool lists problems. Most have a **Fix** button.

| Warning | What to do |
|---|---|
| The pairing key is empty | Paste it (step 2). |
| No camera is tagged MainCamera | Pick a camera, or press the **Tag as MainCamera** button. |
| This scene has no streamer yet | Press **Add streamer to scene**. |
| Internet Access is not set to Require | Press **Fix**. |
| WebRTC needs IL2CPP and ARM64 only | Press **Fix** (Android builds). |
| WebRTC video does not work with OpenGL | Put Direct3D11 first in **Player Settings** (Windows builds). |
| Overlay canvases are not streamed | Set the Canvas to **Screen Space - Camera** or **World Space**. |

Continue when it says **Ready to build**.

## 6. Build and run

**Standalone (Quest):** switch the platform to Android, then use **Build And Run**, or build an APK and run
`adb install -r YourGame.apk`. The package adds the network permissions for you.

**PCVR:** build for Windows, start Quest Link or your OpenXR runtime, then run the game. Allow it through Windows
Firewall on private networks.

## 7. Check that it works

1. Start the observer, then the game. Wear the headset so the app is not paused.
2. Within about 10 seconds a tile with your headset's name appears.
3. Turn your head: the picture follows.
4. Click the tile: the line under the video changes to 1280 x 720, **full quality**.
5. Press `S`, then check `Videos\VRObserver\Screenshots`.

Nothing appears? See [troubleshooting](OBSERVER_MANUAL.md#troubleshooting).

## Optional: control it from code

Set a different name per headset, or take the key from your own config, by giving the streamer its own settings
before it starts:

```csharp
using UnityEngine;
using VRObserver;

public class ObserverBootstrap : MonoBehaviour
{
    void Start()
    {
        var saved = StreamerSettings.Load();                 // made by Tools > VR Observer
        var settings = Instantiate(saved);
        settings.headsetName = PlayerPrefs.GetString("station", "Station 1");

        var streamer = new GameObject("VR Observer Streamer").AddComponent<VRPovStreamer>();
        streamer.settingsOverride = settings;                // set these before the next frame
        // streamer.sourceCamera = yourHeadCamera;           // otherwise Camera.main
    }
}
```

Use this instead of **Add streamer to scene**, not as well. `streamer.Status` is readable text and
`streamer.IsObserved` is true while someone is watching, which is useful for showing wearers a "you are being
observed" marker.

## What the observer does not see

- The picture is a second, flat camera that follows the head. It is not a copy of the lens image.
- Passthrough video and compositor layers are drawn by the headset, not by your camera, so they are not included.
- Screen Space - Overlay UI.
- Audio.

## For a working example

`TestGame/` in this repository is a minimal VR project with the streamer set up in code. See
`TestGame/Assets/VRTest.cs`.
