# Recording and screenshots

Tell the people wearing the headsets that they are being recorded, and follow your local rules on consent.

## With the Unity observer (VRObserver.exe)

1. Start the game on the headset, then the observer. Wait for the tile to show video with a green dot.
2. Start recording:
   - **One headset:** press **Rec** on its tile, or select it and press `R`.
   - **All headsets:** press **Record all**.
3. A red **REC** badge and timer show while recording. There is a short wait while full quality arrives.
4. Stop with **Stop** on the tile, `R`, or **Stop all**.
5. Press **Open folder** to find the files.

**Screenshot:** **Shot** on a tile, **Screenshot** in the focus view, or `S`.

| | |
|---|---|
| Folder | `Videos\VRObserver`, screenshots in `Screenshots` (change in **Settings**) |
| Names | `<headset>_<date>_<time>.avi` or `.mp4`, screenshots `.png` |
| Format | MJPEG `.avi`; H.264 `.mp4` if ffmpeg is found (untested) |
| Size | About 1 MB per second per headset as `.avi` in the test room |
| Long recordings | `.avi` files split before 1.9 GB |

**For smaller files**, install [ffmpeg](https://ffmpeg.org/download.html) and either add it to PATH or enter the
full path to `ffmpeg.exe` in **Settings > ffmpeg path**. Then record a few seconds and check you get an `.mp4`.

**Recording fps** in **Settings** sets the file's frame rate (default 30).

## With the Python observer

| Action | Key |
|---|---|
| Start or stop recording every headset | `R` |
| Screenshot | `S` |
| Quit, finishing files | `Q` |

Files are H.264 `.mp4` and `.png` in `Videos\VRObserver`, or the folder given with `--out`. No ffmpeg install is
needed. To record a fixed length with no window:

```powershell
.venv\Scripts\python tools\observer.py --auto 60 --out D:\captures
```

Close its window with `Q`, not the window's close button, so files are finished properly.

## Both

- There is no audio. To add commentary or game sound, record it separately and combine in a video editor.
- Check free disk space before long or multi-headset recordings.
- Play a short test recording before a session that matters.
