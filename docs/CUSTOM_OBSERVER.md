# Redesign the observer, or write your own

Headsets do not care what is watching them. You can restyle the Unity observer, replace its interface, or write a
new one without Unity. The game-side package stays the same.

| You want to | Go to |
|---|---|
| Change colours, sizes, spacing | [Restyle](#a-restyle) |
| Change the layout or controls | [Replace the interface](#b-replace-the-interface) |
| Use another language or framework | [Without Unity](#c-without-unity) |

Whichever you choose, finish with [Make sure it works](#make-sure-it-works).

## A. Restyle

Edit `ObserverApp/Assets/Observer/Runtime/Resources/ObserverStyles.uss`. It is Unity's UI Toolkit style sheet,
close to CSS. No C# changes are needed. Rebuild with **Tools > VR Observer App > Build observer (Windows)**.

## B. Replace the interface

The interface talks to the rest of the app only through two interfaces in
`ObserverApp/Assets/Observer/Runtime/Contracts.cs`:

- `IStreamHub`: the list of headsets, events when one is added or removed, add by address, search.
- `ICaptureService`: record, stop, screenshot.

Each headset is an `IStreamSource` with a name, state, statistics, a `Texture` with the latest picture, and a
`HighQuality` switch.

1. Copy the project or make a git branch.
2. Write your interface class with `Initialize(ObserverConfig config, IStreamHub hub, ICaptureService capture)`.
3. In `ObserverApp.cs`, replace `ObserverUI` with your class.
4. Follow three rules:
   - Read `source.Texture` again every frame. It can be null, and the object can change.
   - Set `HighQuality = true` only for headsets shown large or being recorded.
   - Stop recording a headset when it is removed.

`SelfTest.cs` drives the interface by method name (`RecordAll`, `Select`, `SetFullscreen`, `OpenSettings`). Keep
those names, or update the self-test.

## C. Without Unity

You need a WebRTC library that can receive video, plus ordinary UDP and TCP sockets. Options include
[aiortc](https://github.com/aiortc/aiortc) (Python), Electron (Node sockets with the built-in browser WebRTC) and
[SIPSorcery](https://github.com/sipsorcery-org/sipsorcery) (.NET). A plain web page cannot do it, because browsers
cannot open raw UDP or TCP sockets.

A working example is [`tools/observer.py`](../tools/observer.py) ([manual](BUILD_OBSERVER_PYTHON.md)), tested against
the simulated headset. [`tools/check_headset.py`](../tools/check_headset.py) is a shorter one that stops before video.

### 1. Find headsets (UDP)

Broadcast to ports 47810 through 47817 (and send to 127.0.0.1 for games on the same PC):

```
VROBS?1:<nonce>
```

`<nonce>` is 16 random bytes in base64. Each headset replies to the sender:

```
VROBS!1:<tcpPort>:<deviceId>:<base64 name>:<proof>
proof = base64( HMAC-SHA256(key, "discovery\n" + nonce + "\n" + tcpPort + "\n" + deviceId + "\n" + base64Name) )
```

`key` is the pairing key string as UTF-8 bytes (do not base64-decode it). Ignore replies whose proof does not match.
Send the query twice, about 400 ms apart, since Wi-Fi drops broadcasts.

### 2. Connect (TCP)

Connect to the address the reply came from, on `tcpPort`. Every message, both ways, is a 4-byte big-endian length
followed by that many bytes of UTF-8 JSON (at most 65536):

```json
{"type":"", "nonce":"", "data":"", "mid":"", "mLine":0, "mac":""}
```

| Order | From | `type` | Content |
|---|---|---|---|
| 1 | headset | `hello` | `nonce`: the headset nonce. Not signed. |
| 2 | you | `join` | `nonce`: your own new nonce. Send within 5 seconds. |
| 3 | headset | `offer` | `data`: SDP offer |
| 4 | you | `answer` | `data`: SDP answer |
| any | both | `ice` | `data`: candidate, `mid`, `mLine` |
| any | you | `quality` | `data`: `high` or `low` |

### 3. Sign every message after `hello`

```
mac = base64( HMAC-SHA256(key, text) )
text = for each field: <length> + ":" + <field>, joined with nothing between
fields = headsetNonce, yourNonce, direction, sequence, type, data, mid, mLine
```

- `direction` is `S` for messages from the headset and `V` for yours.
- `sequence` starts at 0 and counts up separately in each direction. `join` is your 0; `offer` or the first
  signed headset message is its 0.
- Empty fields are written `0:`. `mLine` is written as a number, so zero is `1:0`.
- Length counts UTF-16 code units, which equals the character count for the ASCII values used here.

A wrong signature makes either side drop the connection. Verify the headset's signatures too.

### 4. Receive video (WebRTC)

- The headset makes the offer; you only answer. There is one video track and no audio.
- No STUN or TURN servers: local network only.
- The test headset offered VP8, VP9, H264 and AV1. Support at least VP8 or H264.
- It starts in low quality. Send `quality` = `high` after answering, for the headset you show large or record.
- One viewer per headset: a new `join` disconnects the previous one.
- With aiortc, ask for VP8: it was far smoother than the other offered codecs.
- Reconnect with a growing delay (1, 2, 4, then 8 seconds) if video stalls for several seconds or the socket closes.

## Make sure it works

Work through these in order. Each step depends on the one before.

1. **A headset to test against.** Run a game with the streamer, or without hardware build
   **Tools > VR Observer App > Build simulated headset (Windows)** and run
   `Builds/DemoHeadset/DemoHeadset.exe -name Alpha`. (It reads the key the Unity observer saved, so run that once,
   or pass `-key <key>`.)
2. **The headset and key are fine.** With no observer running, run `python tools/check_headset.py`. Every line
   should say `ok`. Elsewhere than the observer PC, set `VROBS_KEY`.
3. **Discovery.** Your app lists Alpha by name. With a wrong key it lists nothing.
4. **Video.** The picture is upright, the text in it reads correctly and the clock keeps moving.
5. **Quality.** Selecting a headset raises it to 1280 x 720 at about 30 fps; deselecting returns it to 640 x 360.
6. **Capture.** A screenshot opens and a recording plays back, both the right way up.
7. **Several headsets.** Run `-name Bravo` as well. Both show, and each is recorded to its own file.
8. **Recovery.** Close a headset app and start it again: it returns without restarting your observer.
9. **Real hardware.** Repeat steps 3 to 8 with a headset over Wi-Fi.

For the Unity observer, steps 3 to 6 are automated:

```
VRObserver.exe -selftest C:\temp\check -expect 2
```

It waits for two headsets, records, takes screenshots, writes `report.txt` and quits. It does not check
reconnection or keyboard shortcuts, and you still need to look at the images yourself.
