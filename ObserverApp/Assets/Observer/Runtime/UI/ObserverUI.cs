using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace VRObserver.App
{
    /// <summary>The whole observer interface: headset list, live grid, focused POV and fullscreen.</summary>
    public partial class ObserverUI : MonoBehaviour
    {
        const float QualitySettleSeconds = 1.5f;

        ObserverConfig config;
        IStreamHub hub;
        ICaptureService capture;
        PanelSettings panel;
        readonly List<StreamViews> views = new List<StreamViews>();

        VisualElement root, main, grid, focus, strip, help, list, toasts;
        Label count, searching, listEmpty, focusName, focusState, focusBadge, stats;
        Image focusVideo;
        Button recordAll, stopAll, focusRecord;
        TextField filter, manual;

        string selectedId;
        float nextTextUpdate;
        bool initialized;

        public void Initialize(ObserverConfig config, IStreamHub hub, ICaptureService capture)
        {
            this.config = config;
            this.hub = hub;
            this.capture = capture;
            // Unity remembers the last screen mode, for example after Alt+F4 in fullscreen.
            if (Screen.fullScreenMode != FullScreenMode.Windowed) Screen.SetResolution(1600, 900, FullScreenMode.Windowed);

            BuildDocument();
            BuildTopBar();
            var body = Ui.Box(root, "body");
            BuildSidebar(body);
            BuildMain(body);
            BuildFullscreen();
            BuildSettings();
            toasts = Ui.Box(root, "toasts");
            toasts.pickingMode = PickingMode.Ignore;

            hub.Added += OnAdded;
            hub.Removed += OnRemoved;
            capture.Notice += Toast;
            foreach (var source in hub.Streams) OnAdded(source);
            initialized = true;
        }

        void BuildDocument()
        {
            var saved = Resources.Load<PanelSettings>("ObserverPanel");
            panel = saved != null ? Instantiate(saved) : ScriptableObject.CreateInstance<PanelSettings>();
            panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("ObserverTheme");
            panel.scaleMode = PanelScaleMode.ConstantPixelSize;

            var host = new GameObject("Observer UI");
            host.SetActive(false);
            host.transform.SetParent(transform, false);
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = panel;
            host.SetActive(true);

            root = document.rootVisualElement;
            root.AddToClassList("app");
            root.style.flexGrow = 1;
            var styles = Resources.Load<StyleSheet>("ObserverStyles");
            if (styles != null) root.styleSheets.Add(styles);
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font != null) root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(font));

            root.focusable = true;
            root.RegisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
            // Arrow keys switch headsets here, so they must not also move keyboard focus.
            root.RegisterCallback<NavigationMoveEvent>(e =>
            {
                if (Ui.Within<TextField>(e.target)) return;
                e.StopPropagation();
                root.focusController?.IgnoreEvent(e);
            }, TrickleDown.TrickleDown);
        }

        void BuildTopBar()
        {
            var bar = Ui.Box(root, "topbar");
            Ui.Text(bar, "VR OBSERVER", "h1");
            count = Ui.Text(bar, "", "pill");
            searching = Ui.Text(bar, "Searching...", "searching");
            Ui.Box(bar, "spacer");
            recordAll = Ui.Button(bar, "Record all", RecordAll);
            stopAll = Ui.Button(bar, "Stop all", () => capture.StopAll(), "danger");
            Ui.Button(bar, "Open folder", OpenFolder);
            Ui.Button(bar, "Settings", OpenSettings);
        }

        void BuildSidebar(VisualElement body)
        {
            var side = Ui.Box(body, "sidebar");
            var head = Ui.Box(side, "row");
            Ui.Text(head, "HEADSETS", "bold", "grow");
            Ui.Button(head, "Search", () => hub.Refresh(), "small");

            filter = Ui.Add(side, new TextField());
            filter.textEdition.placeholder = "Filter by name or address";
            filter.style.marginTop = 8;

            var scroll = Ui.Add(side, new ScrollView(ScrollViewMode.Vertical), "list");
            list = scroll.contentContainer;
            listEmpty = Ui.Text(list, "No headsets yet.", "muted");

            Ui.Text(side, "Add by IP address", "muted");
            var row = Ui.Box(side, "row");
            manual = Ui.Add(row, new TextField(), "grow");
            manual.textEdition.placeholder = "192.168.1.20";
            manual.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) AddManual();
            }, TrickleDown.TrickleDown);
            Ui.Button(row, "Add", AddManual);
        }

        void BuildMain(VisualElement body)
        {
            main = Ui.Box(body, "main");

            grid = Ui.Add(main, new ScrollView(ScrollViewMode.Vertical), "grid");
            BuildHelp(main);

            focus = Ui.Box(main, "focus");
            var column = Ui.Box(focus, "stagecol");
            var head = Ui.Box(column, "row");
            head.style.marginBottom = 8;
            Ui.Button(head, "Back", ShowGrid);
            focusName = Ui.Text(head, "", "h2", "grow", "clip");
            focusName.style.marginBottom = 0;
            focusName.style.marginLeft = 8;

            var stage = Ui.Box(column, "stage");
            focusVideo = Ui.Video(stage);
            var centre = Ui.Box(stage, "center");
            centre.pickingMode = PickingMode.Ignore;
            focusState = Ui.Text(centre, "", "muted");
            focusBadge = Ui.Text(stage, "", "rec", "badge");
            stage.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0 && e.clickCount == 2) SetFullscreen(true); });

            var controls = Ui.Box(column, "controls");
            Ui.Button(controls, "Screenshot (S)", () => Screenshot(Selected));
            focusRecord = Ui.Button(controls, "Record (R)", () => ToggleRecord(Selected));
            Ui.Button(controls, "Fullscreen (F)", () => SetFullscreen(true), "primary");
            stats = Ui.Text(column, "", "stats", "clip");

            var scroll = Ui.Add(focus, new ScrollView(ScrollViewMode.Vertical), "strip");
            strip = scroll.contentContainer;
        }

        // ---- headsets ----

        void OnAdded(IStreamSource source)
        {
            if (views.Any(v => v.Source == source)) return;
            var view = new StreamViews { Source = source };
            var id = source.Id;

            view.Tile = Ui.Box(grid.contentContainer, "tile");
            var picture = Ui.Box(view.Tile, "picture");
            view.TileVideo = Ui.Video(picture);
            var centre = Ui.Box(picture, "center");
            view.TileState = Ui.Text(centre, "", "muted");
            view.TileBadge = Ui.Text(picture, "", "rec", "badge");
            var bar = Ui.Box(view.Tile, "tilebar");
            view.TileDot = Ui.Box(bar, "dot");
            view.TileName = Ui.Text(bar, "", "grow", "clip", "bold");
            view.TileFps = Ui.Text(bar, "", "muted");
            Ui.Button(bar, "Shot", () => Screenshot(view), "small");
            view.TileRecord = Ui.Button(bar, "Rec", () => ToggleRecord(view), "small");
            Ui.Button(bar, "Focus", () => Select(id), "small");
            view.Tile.RegisterCallback<ClickEvent>(e => { if (!Ui.Within<Button>(e.target)) Select(id); });

            view.Row = Ui.Box(list, "item");
            view.RowDot = Ui.Box(view.Row, "dot");
            var names = Ui.Box(view.Row, "grow");
            view.RowName = Ui.Text(names, "", "clip", "bold");
            view.RowAddress = Ui.Text(names, "", "muted", "clip");
            view.RowBadge = Ui.Text(view.Row, "REC", "rec");
            Ui.Button(view.Row, "x", () => Forget(id), "small").tooltip = "Disconnect and forget";
            view.Row.RegisterCallback<ClickEvent>(e => { if (!Ui.Within<Button>(e.target)) Select(id); });

            view.Thumb = Ui.Box(strip, "thumb");
            view.ThumbVideo = Ui.Video(view.Thumb);
            view.ThumbName = Ui.Text(view.Thumb, "", "caption", "clip");
            view.Thumb.RegisterCallback<ClickEvent>(e => Select(id));

            views.Add(view);
            nextTextUpdate = 0;
        }

        void OnRemoved(IStreamSource source)
        {
            var view = views.FirstOrDefault(v => v.Source == source);
            if (view == null) return;
            if (capture.IsRecording(source.Id)) capture.StopRecording(source.Id);
            view.RemoveFromHierarchy();
            views.Remove(view);
            if (selectedId == source.Id)
            {
                ShowGrid();
                Toast(source.DisplayName + " disconnected.");
            }
            nextTextUpdate = 0;
        }

        StreamViews Find(string id) => id == null ? null : views.FirstOrDefault(v => v.Source.Id == id);

        StreamViews Selected => Find(selectedId);

        void Select(string id)
        {
            selectedId = id;
            nextTextUpdate = 0;
            root.Focus();
        }

        void ShowGrid()
        {
            SetFullscreen(false);
            selectedId = null;
            nextTextUpdate = 0;
        }

        void Cycle(int step)
        {
            if (views.Count == 0) return;
            var index = views.FindIndex(v => v.Source.Id == selectedId);
            index = index < 0 ? (step > 0 ? 0 : views.Count - 1) : (index + step + views.Count) % views.Count;
            Select(views[index].Source.Id);
        }

        void Forget(string id)
        {
            if (capture.IsRecording(id)) capture.StopRecording(id);
            hub.Remove(id);
        }

        void AddManual()
        {
            var text = manual.value.Trim();
            if (text.Length == 0) return;
            if (!hub.AddManual(text)) { Toast("Not a valid address: " + text); return; }
            manual.value = "";
            Toast("Added " + text);
        }

        // ---- capture ----

        void ToggleRecord(StreamViews view)
        {
            if (view == null) return;
            var id = view.Source.Id;
            if (capture.IsRecording(id)) capture.StopRecording(id);
            else StartRecording(view);
            nextTextUpdate = 0;
        }

        void StartRecording(StreamViews view)
        {
            if (view.Source.Texture == null) { Toast(view.Source.DisplayName + ": no video to record yet."); return; }
            if (!capture.StartRecording(view.Source, out var error))
                Toast("Could not record " + view.Source.DisplayName + ": " + error);
        }

        void RecordAll()
        {
            foreach (var view in views)
                if (view.Source.State == StreamState.Live && !capture.IsRecording(view.Source.Id))
                    StartRecording(view);
            nextTextUpdate = 0;
        }

        // A grid preview is low resolution: ask for full quality first and capture once it arrives.
        void Screenshot(StreamViews view)
        {
            if (view == null) return;
            if (view.Source.Texture == null) { Toast(view.Source.DisplayName + ": no video to capture yet."); return; }
            if (view.HighSince >= 0 && Time.unscaledTime - view.HighSince >= QualitySettleSeconds) TakeScreenshot(view.Source);
            else if (view.ShotAt <= 0)
            {
                view.ShotWidth = view.Source.Width;
                view.ShotAt = Time.unscaledTime + QualitySettleSeconds;
            }
        }

        void TakeScreenshot(IStreamSource source)
        {
            capture.Screenshot(source, (path, error) =>
            {
                if (error != null) Toast("Screenshot failed: " + error);
                else Toast("Screenshot saved: " + path);
            });
        }

        void OpenFolder()
        {
            try
            {
                var folder = Path.GetFullPath(config.outputFolder);
                Directory.CreateDirectory(folder);
                Application.OpenURL(new Uri(folder).AbsoluteUri);
            }
            catch (Exception e) { Toast("Could not open the folder: " + e.Message); }
        }

        void Toast(string message)
        {
            if (toasts == null || string.IsNullOrEmpty(message)) return;
            while (toasts.childCount >= 5) toasts.RemoveAt(0);
            var toast = Ui.Text(toasts, message, "toast");
            toast.enableRichText = false; // messages can contain headset names
            toast.schedule.Execute(toast.RemoveFromHierarchy).StartingIn(5000);
        }

        // ---- shortcuts ----

        void OnKey(KeyDownEvent e)
        {
            if (e.keyCode == KeyCode.None) return;
            if (e.keyCode == KeyCode.Escape)
            {
                if (!CloseDialog())
                {
                    if (fullscreen) SetFullscreen(false);
                    else ShowGrid();
                }
                root.Focus();
                e.StopPropagation();
                return;
            }
            if (DialogOpen || Ui.Within<TextField>(e.target) || e.ctrlKey || e.altKey || e.commandKey) return;

            var number = e.keyCode >= KeyCode.Alpha1 && e.keyCode <= KeyCode.Alpha9 ? e.keyCode - KeyCode.Alpha1
                : e.keyCode >= KeyCode.Keypad1 && e.keyCode <= KeyCode.Keypad9 ? e.keyCode - KeyCode.Keypad1
                : -1;
            // With one headset connected, S, R and F need no selection first.
            var target = Selected ?? (views.Count == 1 ? views[0] : null);

            if (number >= 0) { if (number < views.Count) Select(views[number].Source.Id); }
            else if (e.keyCode == KeyCode.LeftArrow) Cycle(-1);
            else if (e.keyCode == KeyCode.RightArrow) Cycle(1);
            else if (e.keyCode == KeyCode.G) ShowGrid();
            else if (e.keyCode == KeyCode.F)
            {
                if (fullscreen) SetFullscreen(false);
                else if (target != null || views.Count > 0)
                {
                    Select((target ?? views[0]).Source.Id);
                    SetFullscreen(true);
                }
            }
            else if (e.keyCode == KeyCode.S || e.keyCode == KeyCode.R)
            {
                if (target == null) Toast("Select a headset first (click it or press 1-9).");
                else if (e.keyCode == KeyCode.S) Screenshot(target);
                else ToggleRecord(target);
            }
            else return;
            e.StopPropagation();
        }

        // ---- per frame ----

        void Update()
        {
            if (!initialized) return;
            panel.scale = Mathf.Clamp(Screen.height / 900f, 0.85f, 2f);
            // Without a focused element, key events are not delivered.
            if (root.panel != null && root.panel.focusController.focusedElement == null) root.Focus();

            ApplyQuality();
            var selected = Selected;
            foreach (var view in views)
            {
                var texture = view.Source.Texture;
                view.SetVideo(texture);
                if (view.ShotAt > 0 && (Time.unscaledTime >= view.ShotAt || view.Source.Width > view.ShotWidth))
                {
                    view.ShotAt = 0;
                    TakeScreenshot(view.Source);
                }
            }
            Ui.Show(focusVideo, selected?.Source.Texture);
            UpdateFullscreen(selected);

            if (Time.unscaledTime < nextTextUpdate) return;
            nextTextUpdate = Time.unscaledTime + 0.2f;
            UpdateText(selected);
            LayoutGrid();
        }

        void ApplyQuality()
        {
            foreach (var view in views)
            {
                var high = view.Source.Id == selectedId || view.ShotAt > 0 || capture.IsRecording(view.Source.Id);
                if (view.Source.HighQuality != high) view.Source.HighQuality = high;
                if (!high) view.HighSince = -1;
                else if (view.HighSince < 0) view.HighSince = Time.unscaledTime;
            }
        }

        void UpdateText(StreamViews selected)
        {
            var live = views.Count(v => v.Source.State == StreamState.Live);
            count.text = views.Count + (views.Count == 1 ? " headset" : " headsets") + "  |  " + live + " live";
            searching.style.visibility = hub.Searching ? Visibility.Visible : Visibility.Hidden;
            stopAll.text = capture.RecordingCount > 0 ? "Stop all (" + capture.RecordingCount + ")" : "Stop all";
            stopAll.SetEnabled(capture.RecordingCount > 0);
            recordAll.SetEnabled(views.Any(v => v.Source.State == StreamState.Live && !capture.IsRecording(v.Source.Id)));

            var query = filter.value.Trim();
            foreach (var view in views)
            {
                var source = view.Source;
                var recording = capture.IsRecording(source.Id);
                var elapsed = recording ? "REC " + Ui.Time(capture.Elapsed(source.Id)) : "";

                SetState(view.TileDot, source.State);
                SetState(view.RowDot, source.State);
                view.TileName.text = view.RowName.text = view.ThumbName.text = source.DisplayName;
                view.RowAddress.text = source.Address;
                view.TileState.text = Describe(source);
                view.TileFps.text = source.State == StreamState.Live ? source.Fps.ToString("0") + " fps" : "";
                view.TileBadge.text = elapsed;
                Ui.Visible(view.TileBadge, recording);
                Ui.Visible(view.RowBadge, recording);
                view.Tile.EnableInClassList("recording", recording);
                view.TileRecord.EnableInClassList("recording", recording);
                view.TileRecord.text = recording ? "Stop" : "Rec";
                view.TileRecord.SetEnabled(recording || source.Texture != null);
                view.Row.EnableInClassList("selected", source.Id == selectedId);
                view.Thumb.EnableInClassList("selected", source.Id == selectedId);
                Ui.Visible(view.Row, query.Length == 0
                    || source.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                    || source.Address.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            Ui.Visible(listEmpty, views.Count == 0);

            Ui.Visible(focus, selected != null);
            Ui.Visible(grid, selected == null && views.Count > 0);
            Ui.Visible(help, selected == null && views.Count == 0);
            if (selected == null) return;

            var current = selected.Source;
            var rec = capture.IsRecording(current.Id);
            focusName.text = current.DisplayName;
            focusState.text = Describe(current);
            focusBadge.text = rec ? "REC " + Ui.Time(capture.Elapsed(current.Id)) : "";
            Ui.Visible(focusBadge, rec);
            focusRecord.text = rec ? "Stop recording (R)" : "Record (R)";
            focusRecord.EnableInClassList("recording", rec);
            focusRecord.SetEnabled(rec || current.Texture != null);
            stats.text = current.Address + "    " + current.State + "    " + current.Width + " x " + current.Height
                + "    " + current.Fps.ToString("0") + " fps    " + current.Kbps.ToString("0") + " kbps    "
                + (current.HighQuality ? "full quality" : "preview quality");
        }

        static string Describe(IStreamSource source)
        {
            switch (source.State)
            {
                case StreamState.Connecting: return "Connecting...";
                case StreamState.Reconnecting: return "Reconnecting...";
                case StreamState.Offline: return "Offline";
                default: return source.Texture == null ? "Waiting for video..." : "";
            }
        }

        static void SetState(VisualElement dot, StreamState state)
        {
            dot.EnableInClassList("live", state == StreamState.Live);
            dot.EnableInClassList("connecting", state == StreamState.Connecting);
            dot.EnableInClassList("reconnecting", state == StreamState.Reconnecting);
        }

        // Picks the column count that gives the largest 16:9 tiles; scrolls when they would get too small.
        void LayoutGrid()
        {
            const float gap = 14, bar = 36, minimum = 260;
            var width = main.layout.width - 30;
            var height = main.layout.height - 16;
            if (views.Count == 0 || !(width > 0) || !(height > 0)) return;

            float best = 0;
            for (var columns = 1; columns <= views.Count; columns++)
            {
                var rows = (views.Count + columns - 1) / columns;
                var size = Mathf.Min(width / columns - gap, (height / rows - gap - bar) * 16f / 9f);
                best = Mathf.Max(best, size);
            }
            if (best < minimum)
            {
                var columns = Mathf.Max(1, Mathf.FloorToInt(width / (minimum + gap)));
                best = width / columns - gap;
            }
            best = Mathf.Floor(best);
            foreach (var view in views)
            {
                view.Tile.style.width = best;
                view.Tile.style.height = Mathf.Floor(best * 9f / 16f) + bar;
            }
        }

        void OnDestroy()
        {
            UnityEngine.Cursor.visible = true;
            if (hub != null)
            {
                hub.Added -= OnAdded;
                hub.Removed -= OnRemoved;
            }
            if (capture != null) capture.Notice -= Toast;
            if (panel != null) Destroy(panel);
        }
    }
}
