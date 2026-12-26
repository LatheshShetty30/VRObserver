# Build the observer without Unity (Python)

`tools/observer.py` is a small observer written in Python. It finds headsets, shows one window per headset,
records `.mp4` and takes screenshots.

It is simpler than the Unity app: no grid, sidebar, settings screen or per-headset record button, and no
automatic search for headsets that start after it. It asks every headset for full quality.

**Tested on:** Windows 11 with Python 3.15, against the simulated headset on the same PC and a Quest 3S over
Wi-Fi (one headset, 1280 x 720 at 30 fps, 45 seconds). Several real headsets, long sessions, macOS and Linux are
untested.

## 1. Install

1. Install [Python](https://www.python.org/downloads/) and tick **Add python.exe to PATH**.
2. Get the code: `git clone https://github.com/LatheshShetty30/VRObserver.git`, or download the ZIP.
3. In PowerShell, from the repository folder:

```powershell
python -m venv .venv
.venv\Scripts\python -m pip install -r tools\requirements.txt
```

## 2. Get the pairing key

The headset game and the observer must hold the same key.

- **The Unity observer has run on this PC:** nothing to do, its key is read automatically.
- **No Unity at all on this PC:** make a key once, keep it, and give the same one to your game:

```powershell
.venv\Scripts\python -c "import base64,os; print(base64.b64encode(os.urandom(32)).decode())"
$env:VROBS_KEY = "<the key>"
```

`$env:VROBS_KEY` lasts for that PowerShell window. Making or changing a game build still needs Unity
([Unity setup](UNITY_SETUP.md)); only the observer is free of it.

## 3. Run

Start the headset game first, then:

```powershell
.venv\Scripts\python tools\observer.py
```

With a video window in front:

| Key | Action |
|---|---|
| `R` | Start or stop recording all headsets |
| `S` | Screenshot of every headset |
| `Q` | Quit (finishes recordings) |

Options:

| Option | Meaning |
|---|---|
| `--host 10.0.0.5` | Connect to one headset by IP, when search does not work |
| `--port 47831` | Its port, if not 47830 |
| `--out D:\captures` | Where files go (default `Videos\VRObserver`) |
| `--key <key>` | Pairing key |
| `--auto 30` | No windows: record 30 seconds, take a screenshot, quit |

The picture can start choppy while the headset raises its rate: up to about 20 seconds with the simulated
headset, about 5 with a Quest 3S. Wait for it to smooth out before recording something important.

## 4. Build a standalone .exe (optional)

This makes one file that runs on a Windows PC without Python:

```powershell
.venv\Scripts\python -m pip install pyinstaller
.venv\Scripts\python -m PyInstaller --onefile --name VRObserverLite --paths tools --collect-all av --collect-all aiortc tools\observer.py
```

The result is `dist\VRObserverLite.exe` (about 100 MB). It takes the same options. On a PC without the Unity
observer, pass `--key` or set `VROBS_KEY`.

## 5. Make sure it works

1. `.venv\Scripts\python tools\check_headset.py` prints `ok` on every line.
2. `.venv\Scripts\python tools\observer.py --auto 30` prints each headset at `1280 x 720` and the saved files.
3. Open the `.mp4` and the `.png`: upright, readable, and the movement is smooth by the end.

## Problems

| Problem | Fix |
|---|---|
| "No headset answered" | Game running and headset worn? Same network and key? Try `--host`. |
| "the headset closed the connection" | The key differs from the game's. |
| Windows Firewall prompt | Allow on **Private** networks. |
| Stays choppy | Another observer is competing for the headset, or the Wi-Fi is weak. |

To change how it works, see [Custom observer](CUSTOM_OBSERVER.md) for the protocol.
