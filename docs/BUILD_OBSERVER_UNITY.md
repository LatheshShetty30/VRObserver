# Build the observer with Unity

This produces `VRObserver.exe`, the full observer app for Windows.

## You need

- Windows 10 or 11.
- Unity **6000.3** (tested with 6000.3.17f1), installed through Unity Hub. The Windows build support that comes
  with the editor is enough.
- [Git](https://git-scm.com/), or download the repository as a ZIP from GitHub.
- An internet connection the first time, so Unity can download `com.unity.webrtc`.

## Get the code

```
git clone https://github.com/LatheshShetty30/VRObserver.git
```

Keep the folder layout: `ObserverApp` refers to `Packages/com.vrobserver.streaming` beside it.

## Build from the editor

1. In Unity Hub choose **Add > Add project from disk** and select the `ObserverApp` folder.
2. Open it and wait for the import. The Console should show no errors.
3. Choose **Tools > VR Observer App > Build observer (Windows)**.
4. The app is written to `Builds/Observer/VRObserver.exe`.

To test without a headset, also choose **Build simulated headset (Windows)**.

## Build from the command line

Close the editor first. In PowerShell, from the repository folder:

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.3.17f1\Editor\Unity.exe" -batchmode -quit `
  -projectPath "$PWD\ObserverApp" `
  -executeMethod VRObserver.App.EditorTools.BuildScript.BuildAll `
  -logFile "$PWD\build.log" | Out-Null
```

`BuildAll` builds the observer and the simulated headset. If there is no `.exe` afterwards, search `build.log`
for `error`.

## First run

1. Run `Builds/Observer/VRObserver.exe`.
2. Allow it through Windows Firewall on **Private** networks.
3. Open **Settings** and copy the pairing key into your game ([Unity setup](UNITY_SETUP.md)).

To check the build without a headset:

```
Builds\DemoHeadset\DemoHeadset.exe -name Alpha
```

A tile named Alpha should appear in the observer within about 10 seconds.

## Put it on another PC

Copy the whole `Builds/Observer` folder. The `.exe` does not work on its own. The other PC creates its own key;
paste your game's key into its **Settings**.

## Problems

| Problem | Fix |
|---|---|
| "Package com.vrobserver.streaming not found" | `Packages` must sit next to `ObserverApp`. |
| Build menu missing | The scripts did not compile. Read the first error in the Console. |
| "It looks like another Unity instance is running" | Close the editor before a command-line build. |
| Window closes with a crash report | Seen on one test PC, also with an empty project. Update Unity or the graphics driver. |
