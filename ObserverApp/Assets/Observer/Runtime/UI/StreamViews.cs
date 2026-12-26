using UnityEngine;
using UnityEngine.UIElements;

namespace VRObserver.App
{
    /// <summary>The elements that show one headset: grid tile, sidebar row and POV thumbnail.</summary>
    class StreamViews
    {
        public IStreamSource Source;
        /// <summary>Time the stream was last switched to high quality, or -1 while it is low.</summary>
        public float HighSince = -1;
        /// <summary>A screenshot waiting for the full resolution picture: deadline, or 0 for none.</summary>
        public float ShotAt;
        public int ShotWidth;

        public VisualElement Tile, Row, Thumb, TileDot, RowDot;
        public Image TileVideo, ThumbVideo;
        public Label TileState, TileBadge, TileName, TileFps, RowName, RowAddress, RowBadge, ThumbName;
        public Button TileRecord;

        public void SetVideo(Texture texture)
        {
            Ui.Show(TileVideo, texture);
            Ui.Show(ThumbVideo, texture);
        }

        public void RemoveFromHierarchy()
        {
            Tile.RemoveFromHierarchy();
            Row.RemoveFromHierarchy();
            Thumb.RemoveFromHierarchy();
        }
    }

    static class Ui
    {
        public static VisualElement Box(VisualElement parent, params string[] classes) => Add(parent, new VisualElement(), classes);

        public static Label Text(VisualElement parent, string text, params string[] classes) => Add(parent, new Label(text), classes);

        public static Button Button(VisualElement parent, string text, System.Action clicked, params string[] classes) =>
            Add(parent, new Button(clicked) { text = text }, classes);

        public static Image Video(VisualElement parent)
        {
            var image = Add(parent, new Image { scaleMode = ScaleMode.ScaleToFit }, "video");
            image.pickingMode = PickingMode.Ignore;
            return image;
        }

        public static T Add<T>(VisualElement parent, T element, params string[] classes) where T : VisualElement
        {
            foreach (var name in classes) element.AddToClassList(name);
            parent?.Add(element);
            return element;
        }

        /// <summary>Call every frame: the texture object can change, and its content changes in place.</summary>
        public static void Show(Image image, Texture texture)
        {
            var next = texture != null ? texture : null; // a destroyed texture counts as none
            if (image.image != next) image.image = next;
            if (next != null) image.MarkDirtyRepaint();
        }

        public static void Visible(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        public static bool Within<T>(object target) where T : VisualElement
        {
            for (var e = target as VisualElement; e != null; e = e.hierarchy.parent)
                if (e is T) return true;
            return false;
        }

        public static string Time(System.TimeSpan time) =>
            time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"mm\:ss");
    }
}
