using UnityEngine;
using UnityEngine.UIElements;

namespace VRObserver.App
{
    public partial class ObserverUI
    {
        const float HideControlsAfter = 2.5f;

        VisualElement fullscreenView, fullscreenBar;
        Image fullscreenVideo;
        Label fullscreenName, fullscreenState;
        Button fullscreenRecord;
        bool fullscreen;
        float lastPointer;
        int windowWidth, windowHeight;
        FullScreenMode windowMode;

        void BuildFullscreen()
        {
            fullscreenView = Ui.Box(root, "fullscreen");
            fullscreenVideo = Ui.Video(fullscreenView);
            var centre = Ui.Box(fullscreenView, "center");
            centre.pickingMode = PickingMode.Ignore;
            fullscreenState = Ui.Text(centre, "", "muted");

            fullscreenBar = Ui.Box(fullscreenView, "fsbar");
            fullscreenName = Ui.Text(fullscreenBar, "", "fsname");
            Ui.Button(fullscreenBar, "Screenshot (S)", () => Screenshot(Selected));
            fullscreenRecord = Ui.Button(fullscreenBar, "Record (R)", () => ToggleRecord(Selected));
            Ui.Button(fullscreenBar, "Exit (Esc)", () => SetFullscreen(false));

            fullscreenView.RegisterCallback<PointerMoveEvent>(e => lastPointer = Time.unscaledTime);
            fullscreenView.RegisterCallback<PointerDownEvent>(e =>
            {
                lastPointer = Time.unscaledTime;
                if (e.button == 0 && e.clickCount == 2 && !Ui.Within<Button>(e.target)) SetFullscreen(false);
            });
            Ui.Visible(fullscreenView, false);
        }

        void SetFullscreen(bool on)
        {
            if (on == fullscreen || (on && Selected == null)) return;
            fullscreen = on;
            Ui.Visible(fullscreenView, on);
            if (on)
            {
                windowWidth = Screen.width;
                windowHeight = Screen.height;
                windowMode = Screen.fullScreenMode;
                var display = Screen.mainWindowDisplayInfo;
                Screen.SetResolution(display.width, display.height, FullScreenMode.FullScreenWindow);
                lastPointer = Time.unscaledTime;
            }
            else
            {
                Screen.SetResolution(windowWidth, windowHeight, windowMode);
                UnityEngine.Cursor.visible = true;
                Ui.Show(fullscreenVideo, null);
            }
            nextTextUpdate = 0;
            root.Focus();
        }

        void UpdateFullscreen(StreamViews selected)
        {
            if (!fullscreen) return;
            if (selected == null)
            {
                SetFullscreen(false);
                return;
            }

            var source = selected.Source;
            Ui.Show(fullscreenVideo, source.Texture);
            fullscreenState.text = Describe(source);
            var recording = capture.IsRecording(source.Id);
            // A small REC marker stays visible after the other controls fade.
            var controls = Time.unscaledTime - lastPointer < HideControlsAfter;
            fullscreenBar.style.opacity = controls ? 1 : 0;
            fullscreenBar.SetEnabled(controls);
            UnityEngine.Cursor.visible = controls;
            fullscreenName.text = recording
                ? source.DisplayName + "   REC " + Ui.Time(capture.Elapsed(source.Id))
                : source.DisplayName;
            fullscreenRecord.text = recording ? "Stop recording (R)" : "Record (R)";
            fullscreenRecord.EnableInClassList("recording", recording);
        }
    }
}
