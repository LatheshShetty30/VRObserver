# VR Observer for Unity

**For VR games and apps made in Unity.** Add the VR Observer package to your Unity project, then watch
the in-game point of view of every headset on your network (standalone Quest or PCVR) from one Windows PC.
Pick a headset, view it fullscreen, take screenshots and record to disk.

Made for training sessions, classes and playtests. It does not work with VR apps built in other engines,
or with apps you cannot rebuild.

```
 Headset 1 (your game + streamer) --\
 Headset 2 (your game + streamer) ----> VR Observer on a PC   (WebRTC, local network)
 Headset N (your game + streamer) --/
```

| Folder | What it is |
|---|---|
| `Packages/com.vrobserver.streaming` | Unity package you add to your VR game, with the setup tool |
| `ObserverApp` | Unity project of the desktop observer (and a simulated headset for testing) |
| `tools` | Python observer and headset checker (no Unity) |
| `TestGame` | Small VR game for testing on PCVR and standalone Quest |
| `Builds` | Where builds are written (not in the repository) |

**Guides:** [set up your Unity game](docs/UNITY_SETUP.md) · [observer user manual](docs/OBSERVER_MANUAL.md) ·
[recording](docs/RECORDING.md) · [build the observer with Unity](docs/BUILD_OBSERVER_UNITY.md) ·
[build without Unity](docs/BUILD_OBSERVER_PYTHON.md) · [custom observer](docs/CUSTOM_OBSERVER.md) ·
[all manuals](docs/README.md)

Requires Unity 6000.3 and Windows for the observer.

## 1. Run the observer

Build it first: open `ObserverApp` in Unity and use **Tools > VR Observer App > Build observer (Windows)**.
Then run `Builds/Observer/VRObserver.exe` and allow it through Windows Firewall on **Private** networks.
On first start it creates a **pairing key**. Open **Settings** and press **Copy**.

## 2. Set up your VR game

1. In your game project: **Window > Package Manager > + > Add package from disk**, and choose
   `Packages/com.vrobserver.streaming/package.json`.
2. Open **Tools > VR Observer**.
3. Paste the pairing key and give the headset a name.
4. Pick the camera to stream (normally the XR **Main Camera**) and add the streamer to your first scene.
5. Clear any warnings in the checklist, then build and install the game on the headset.

Each headset needs a name you can recognise. An empty name uses the device name.

## 3. Watch

Put the headsets and the PC on the same network and start the game. Headsets appear on their own.
If your network blocks broadcasts, use **Add by IP address** in the sidebar.

| Action | How |
|---|---|
| Open one headset | Click its tile or its name, or press `1`-`9` |
| Switch headset | `Left` / `Right` |
| Fullscreen | `F` or double-click; `Esc` leaves |
| Screenshot | `S` |
| Start or stop recording | `R`; **Record all** records every headset |
| Back to the grid | `Esc` or `G` |

Files go to `Videos\VRObserver` (changeable in Settings); screenshots go to its `Screenshots` folder.

### Recording format

- With [ffmpeg](https://ffmpeg.org/) on PATH, or its path set in Settings: H.264 `.mp4`.
- Without it: MJPEG `.avi`, which needs no extra software but is large. In testing, 720p from the simple
  demo room took about 4 GB per hour per headset; detailed scenes will take more. Files split before 1.9 GB.

## Try it without a headset

Build the demo with **Tools > VR Observer App > Build simulated headset (Windows)**. Start the observer
once, then run `Builds/DemoHeadset/DemoHeadset.exe` one or more times:

```
DemoHeadset.exe -name Alpha
DemoHeadset.exe -name Bravo
```

On the observer PC the demo reads the pairing key by itself. Elsewhere pass `-key <key>`.

## Try it on a headset

`TestGame` is a small room with head tracking, controller markers and a clock. Run the observer once first:
the build copies its pairing key into the test game. Then open `TestGame` in Unity and use:

- **Tools > VR Test > Build PCVR (Windows)**: writes `Builds/PCVR/VRTest.exe`. Start Quest Link (or your
  OpenXR runtime), then run it.
- **Tools > VR Test > Build standalone (Quest APK)**: writes `Builds/Quest/VRTest.apk`. Install it with
  `adb install -r Builds/Quest/VRTest.apk`.

## Network

| Ports | Protocol | On | Purpose |
|---|---|---|---|
| 47810-47817 | UDP | headset | Discovery |
| 47830-47837 | TCP | headset | Signaling |
| chosen at run time | UDP | both | Video |

Use 5 GHz or 6 GHz Wi-Fi with client isolation turned off. Unselected headsets send a small preview;
the selected or recorded one sends full quality, which keeps the network load down.

## Limits

- The stream is a second, flat camera that follows the head. It costs the headset an extra render
  while someone is watching, and its field of view differs a little from what the lenses show.
- Screen-space overlay UI is not captured. World-space UI is.
- Video only, no audio.
- One observer per headset at a time.
- Local network only.

## Security and consent

Video is encrypted by WebRTC. Signaling is plain TCP, authenticated with the pairing key, so it can be
read but not joined or altered without the key. The key is inside every game build: do not share builds.
Tell the people wearing the headsets that their view is being watched and recorded.

## Credits

The protocol and signaling are adapted from
[WebCamFeed_WebRTC](https://github.com/LatheshShetty30/WebCamFeed_WebRTC) (MIT). See `LICENSE`.
