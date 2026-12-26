using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace VRObserver.App
{
    /// <summary>
    /// Records any number of headsets and takes screenshots.
    ///
    /// Orientation: the video texture is upright in Unity's convention (v = 0 is the bottom).
    /// Unity keeps that convention for render textures on every API, including D3D11, so a
    /// blit followed by AsyncGPUReadback yields rows bottom first, the same layout as
    /// Texture2D raw data. Unity's PNG and JPG encoders expect exactly that and write upright
    /// files. ffmpeg's rawvideo input is top row first, so only that path flips (-vf vflip).
    /// </summary>
    public class CaptureService : MonoBehaviour, ICaptureService
    {
        public event Action<string> Notice;

        sealed class Recording
        {
            public IStreamSource Source;
            public double Requested;
            public double WarmUntil;     // wait for the high quality picture before opening the file
            public int InitialWidth, InitialHeight;
            public Segment Segment;      // null during warm-up
            public double BiggerSince;
        }

        ObserverConfig config;
        readonly Dictionary<string, Recording> recordings = new Dictionary<string, Recording>();
        readonly List<Segment> finishing = new List<Segment>();
        readonly ConcurrentQueue<Action> mainThread = new ConcurrentQueue<Action>();
        readonly List<string> ids = new List<string>();
        int pendingScreenshots;

        public void Initialize(ObserverConfig config) => this.config = config;

        public bool IsRecording(string streamId) => streamId != null && recordings.ContainsKey(streamId);
        public int RecordingCount => recordings.Count;

        public TimeSpan Elapsed(string streamId) =>
            streamId != null && recordings.TryGetValue(streamId, out var r)
                ? TimeSpan.FromSeconds(Time.realtimeSinceStartupAsDouble - r.Requested)
                : TimeSpan.Zero;

        public bool StartRecording(IStreamSource source, out string error)
        {
            error = null;
            if (config == null) error = "Capture is not initialized.";
            else if (source == null) error = "No headset selected.";
            else if (recordings.ContainsKey(source.Id)) return true;
            else if (source.Texture == null) error = "There is no video to record yet.";
            else if (!SystemInfo.supportsAsyncGPUReadback) error = "This graphics device cannot read back video.";
            if (error != null) return false;

            try
            {
                var folder = OutputFolder();
                Directory.CreateDirectory(folder);
                var probe = Path.Combine(folder, ".write_test_" + Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(probe, new byte[1]);
                File.Delete(probe);
            }
            catch (Exception e)
            {
                error = "Cannot write to the output folder: " + e.Message;
                return false;
            }

            var now = Time.realtimeSinceStartupAsDouble;
            var texture = source.Texture;
            recordings[source.Id] = new Recording
            {
                Source = source,
                Requested = now,
                // A preview-sized picture means full resolution has not arrived yet.
                WarmUntil = source.HighQuality && texture.width >= 960 ? now : now + 2.5,
                InitialWidth = texture.width,
                InitialHeight = texture.height
            };
            source.HighQuality = true;
            return true;
        }

        public void StopRecording(string streamId)
        {
            if (streamId == null || !recordings.TryGetValue(streamId, out var recording)) return;
            recordings.Remove(streamId);
            recording.Source.HighQuality = false; // the UI reasserts it for the focused stream
            if (recording.Segment == null)
                Notice?.Invoke("Recording of " + recording.Source.DisplayName + " stopped before any video was saved.");
            else
                Finish(recording.Segment);
        }

        public void StopAll()
        {
            foreach (var id in new List<string>(recordings.Keys)) StopRecording(id);
        }

        void Finish(Segment segment)
        {
            segment.Finish(Time.realtimeSinceStartupAsDouble);
            finishing.Add(segment);
        }

        // LateUpdate so that the quality request has the last word over the UI in this frame.
        void LateUpdate()
        {
            Drain();
            finishing.RemoveAll(s => s.Done);
            if (recordings.Count == 0) return;

            var now = Time.realtimeSinceStartupAsDouble;
            ids.Clear();
            ids.AddRange(recordings.Keys);
            foreach (var id in ids)
            {
                if (!recordings.TryGetValue(id, out var recording)) continue;
                try { Tick(recording, now); }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    Notice?.Invoke("Recording failed: " + e.Message);
                    StopRecording(id);
                }
            }
        }

        void Tick(Recording recording, double now)
        {
            var source = recording.Source;
            if (!source.HighQuality) source.HighQuality = true;

            if (recording.Segment != null && recording.Segment.Failed)
            {
                StopRecording(source.Id); // the worker already reported why
                return;
            }

            var texture = source.Texture;
            if (recording.Segment == null)
            {
                if (texture == null) return;
                var changed = texture.width != recording.InitialWidth || texture.height != recording.InitialHeight;
                if (!changed && now < recording.WarmUntil) return;
                recording.Segment = NewSegment(source, texture, now);
            }
            else if (texture != null)
            {
                // A smaller picture is scaled into the file. A clearly larger one that lasts gets a new file.
                var segment = recording.Segment;
                var larger = (long)texture.width * texture.height > (long)segment.Width * segment.Height * 5 / 4;
                if (!larger) recording.BiggerSince = 0;
                else if (recording.BiggerSince == 0) recording.BiggerSince = now;
                else if (now - recording.BiggerSince > 2)
                {
                    Finish(segment);
                    recording.BiggerSince = 0;
                    recording.Segment = NewSegment(source, texture, now);
                }
            }
            recording.Segment.Capture(texture, now);
        }

        Segment NewSegment(IStreamSource source, Texture texture, double now)
        {
            var ffmpeg = FfmpegSink.Locate(config.ffmpegPath);
            return new Segment(OutputFolder(), SafeName(source.DisplayName),
                Mathf.Max(16, texture.width & ~1), Mathf.Max(16, texture.height & ~1),
                Mathf.Clamp(config.recordFps, 1, 120), Mathf.Clamp(config.jpegQuality, 1, 100),
                ffmpeg, now, message => mainThread.Enqueue(() => Notice?.Invoke(message)));
        }

        string OutputFolder() => string.IsNullOrWhiteSpace(config.outputFolder)
            ? ObserverConfig.DefaultOutputFolder
            : config.outputFolder;

        public void Screenshot(IStreamSource source, Action<string, string> done)
        {
            var texture = source?.Texture;
            if (texture == null) { done?.Invoke(null, "There is no video to capture yet."); return; }
            if (!SystemInfo.supportsAsyncGPUReadback)
            {
                done?.Invoke(null, "This graphics device cannot read back video.");
                return;
            }

            var folder = Path.Combine(OutputFolder(), "Screenshots");
            var name = SafeName(source.DisplayName);
            int width = texture.width, height = texture.height;
            var target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            target.Create();
            Graphics.Blit(texture, target);
            pendingScreenshots++;
            AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32, request =>
            {
                target.Release();
                Destroy(target);
                if (request.hasError)
                {
                    pendingScreenshots--;
                    done?.Invoke(null, "Could not read the video picture.");
                    return;
                }
                var pixels = request.GetData<byte>().ToArray();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string path = null, error = null;
                    try
                    {
                        for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                        var png = ImageConversion.EncodeArrayToPNG(pixels, GraphicsFormat.R8G8B8A8_SRGB, (uint)width, (uint)height);
                        Directory.CreateDirectory(folder);
                        path = FileNames.Reserve(folder, name, ".png");
                        File.WriteAllBytes(path, png);
                    }
                    catch (Exception e)
                    {
                        path = null;
                        error = "Screenshot failed: " + e.Message;
                    }
                    mainThread.Enqueue(() =>
                    {
                        pendingScreenshots--;
                        done?.Invoke(path, error);
                    });
                });
            });
        }

        void Drain()
        {
            while (mainThread.TryDequeue(out var action))
            {
                try { action(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        void OnApplicationQuit() => Shutdown();
        void OnDestroy() => Shutdown();

        // Blocks until every file is finalized, so quitting never leaves a broken recording.
        void Shutdown()
        {
            if (pendingScreenshots > 0) AsyncGPUReadback.WaitAllRequests();
            StopAll();
            var deadline = DateTime.UtcNow.AddSeconds(20);
            foreach (var segment in finishing) segment.Wait(deadline);
            finishing.Clear();
            while (pendingScreenshots > 0 && DateTime.UtcNow < deadline)
            {
                Drain();
                Thread.Sleep(10);
            }
        }

        static string SafeName(string name)
        {
            var chars = (name ?? "").ToCharArray();
            var invalid = Path.GetInvalidFileNameChars();
            for (var i = 0; i < chars.Length; i++)
                if (Array.IndexOf(invalid, chars[i]) >= 0 || char.IsControl(chars[i]) || chars[i] == '"' || chars[i] == '%')
                    chars[i] = '_';
            var safe = new string(chars).Trim(' ', '.');
            if (safe.Length > 48) safe = safe.Substring(0, 48).Trim(' ', '.');
            return safe.Length == 0 ? "headset" : safe;
        }
    }

    static class FileNames
    {
        static readonly HashSet<string> taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>folder/name_yyyyMMdd_HHmmss[_n].ext, unused on disk and by this process. Thread safe.</summary>
        public static string Reserve(string folder, string name, string extension)
        {
            var stem = Path.Combine(folder, name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss",
                System.Globalization.CultureInfo.InvariantCulture));
            lock (taken)
            {
                var path = stem + extension;
                for (var n = 2; File.Exists(path) || !taken.Add(path); n++) path = stem + "_" + n + extension;
                return path;
            }
        }
    }
}
