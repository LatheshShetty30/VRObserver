# VR Observer: user manual

The observer is a Windows app that shows the point of view of the VR headsets on your network, and saves
screenshots and recordings.

## Install and first start

1. Build it: open `ObserverApp` in Unity 6000.3 and use **Tools > VR Observer App > Build observer (Windows)**.
2. Run `Builds/Observer/VRObserver.exe`. To use it on another PC, copy the whole `Builds/Observer` folder.
3. If Windows Firewall asks, allow it on **Private** networks.

On first start it creates a **pairing key**. Only games that carry this key can be watched. Copy it into your game
as described in the [Unity setup guide](UNITY_SETUP.md).

## The main screen

![Grid view with one headset live](images/observer-grid.png)

| Area | What it does |
|---|---|
| Top bar | Headset and live counts, **Record all**, **Stop all**, **Open folder**, **Settings** |
| Left sidebar | Headset list, **Search**, name filter, **Add by IP address** |
| Middle | One tile per headset, with **Shot**, **Rec** and **Focus** |

The dot beside each name shows its state:

| Dot | State | Meaning |
|---|---|---|
| Green | Live | Video is arriving. |
| Amber | Connecting | Found, waiting for video. |
| Orange | Reconnecting | Was live and dropped. It retries by itself. |
| Grey | Offline | Not answering. |

Headsets appear on their own. The observer searches every few seconds, and forgets one that has been gone for
about 20 seconds unless you added it by address.

## Watching one headset

Click a tile or a name, or press `1`-`9`.

![Focus view while recording](images/observer-focus.png)

The line under the video shows address, state, resolution, frame rate, bitrate and quality. Other headsets stay
in the strip on the right. **Back** or `G` returns to the grid.

**Fullscreen:** press `F` or double-click the video. Controls fade after a few seconds and return when you move the
mouse. A recording marker stays. `Esc` leaves.

**Quality:** unselected headsets send a small preview (640 x 360, 15 fps) to save network and headset power. A
headset you select or record sends full quality (normally 1280 x 720, 30 fps).

## Screenshots and recording

| To | Do this |
|---|---|
| Screenshot | **Shot**, **Screenshot**, or `S` |
| Record one headset | **Rec**, **Record**, or `R`; press again to stop |
| Record every live headset | **Record all** |
| Stop all recordings | **Stop all** |
| Find the files | **Open folder** |

- Files go to `Videos\VRObserver`, named from the headset and time, such as `Quest_20261226_163218.avi`.
  Screenshots are PNG files in the `Screenshots` folder inside it.
- A screenshot from the grid waits about a second for the full-quality picture first.
- Without ffmpeg, video is MJPEG `.avi`: large (several GB per hour per headset) and split before 1.9 GB.
  With [ffmpeg](https://ffmpeg.org/) on PATH, or set in **Settings**, it is H.264 `.mp4` (untested).
- There is no sound.
- Closing the app during a recording finishes the file first.

Tell the people wearing the headsets that they are being watched or recorded.

## Keyboard

| Key | Action |
|---|---|
| `1`-`9` | Open that headset |
| `Left` / `Right` | Previous / next headset |
| `F` | Fullscreen on or off |
| `S` | Screenshot |
| `R` | Start or stop recording |
| `G` | Grid |
| `Esc` | Close a dialog, leave fullscreen, or return to the grid |

With only one headset connected, `S`, `R` and `F` work without selecting it first.

## Settings

| Setting | Notes |
|---|---|
| Pairing key | **Show**, **Copy**, **Paste**, **Regenerate**. A new key means rebuilding every game with it. |
| Output folder | Empty returns to `Videos\VRObserver`. |
| ffmpeg path | Empty searches PATH. |
| Recording fps | 1 to 60. |
| Discovery port | Must match the game's setting. |

Press **Save** to apply. Settings are stored in
`%USERPROFILE%\AppData\LocalLow\VRObserver\VR Observer\observer.json`, which contains the key.

To watch the same headsets from another PC, paste the same key into that PC's observer. A headset serves one
observer at a time: the newest connection wins.

## Add a headset by IP address

Use this when your network blocks broadcasts. Type the headset's IP address (on Quest: Wi-Fi settings, the
connected network's details) and press **Add**. Add `:port` if the game does not use 47830. Press **x** beside a
headset to remove it.

## Troubleshooting

| Problem | Check |
|---|---|
| No headsets appear | Is the game running and the headset awake (worn)? Same network? Same pairing key? Firewall allows the observer? Then try **Add by IP address**. |
| Appears but stays Connecting | The firewall on either end, or the network's "client isolation". Guest and hotel Wi-Fi often has it. |
| Keeps reconnecting | Another observer is connected to the same headset, or the Wi-Fi is weak. |
| Black picture | The game camera is not the one streamed: check [step 4 of setup](UNITY_SETUP.md#4-choose-the-camera-and-add-the-streamer). |
| UI missing from the picture | Screen Space - Overlay UI is never streamed. |
| Choppy video | Use 5 or 6 GHz Wi-Fi close to the router, watch fewer headsets, or lower the game's bitrate. |
| Game says "No pairing key" | Paste the key in **Tools > VR Observer** and rebuild. |
| App crashes while closing | Seen on one test PC, also with an empty Unity project. Update Unity or the graphics driver. |

To see whether the problem is in the network or in the app, close the observer and run
`python tools/check_headset.py`. It reports whether headsets answer and whether the key matches.

**Network ports:** UDP 47810-47817 (discovery) and TCP 47830-47837 (connection) on the headset, plus UDP ports
chosen at run time for video.
