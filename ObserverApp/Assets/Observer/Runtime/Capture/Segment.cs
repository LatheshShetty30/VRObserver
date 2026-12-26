using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace VRObserver.App
{
    /// <summary>
    /// One fixed-size recording: samples the video on a wall clock on the main thread and
    /// encodes on its own thread. When the encoder falls behind, pictures are skipped and the
    /// next one is repeated, so the playback duration always matches real time.
    /// </summary>
    sealed class Segment
    {
        const int MaxQueued = 6;
        const int MaxInFlight = 3;

        struct Item
        {
            public byte[] Pixels; // null repeats the previous picture
            public int Count;
        }

        public readonly int Width;
        public readonly int Height;
        public volatile bool Failed;
        public bool Done => !worker.IsAlive;

        readonly string folder, name, ffmpeg;
        readonly int fps, quality;
        readonly double start;
        readonly Action<string> report;
        readonly BlockingCollection<Item> queue = new BlockingCollection<Item>();
        readonly ConcurrentBag<byte[]> pool = new ConcurrentBag<byte[]>();
        readonly Thread worker;
        RenderTexture target;
        long scheduled;   // output frames already assigned to a readback or queued
        int carried;      // frames assigned to a readback that failed
        int inFlight;
        volatile FfmpegSink running;

        public Segment(string folder, string name, int width, int height, int fps, int quality,
            string ffmpeg, double start, Action<string> report)
        {
            this.folder = folder;
            this.name = name;
            Width = width;
            Height = height;
            this.fps = fps;
            this.quality = quality;
            this.ffmpeg = ffmpeg;
            this.start = start;
            this.report = report;
            target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            target.Create();
            worker = new Thread(Run) { IsBackground = true, Name = "Recorder " + name };
            worker.Start();
        }

        long Due(double now) => (long)((now - start) * fps) + 1;

        public void Capture(Texture source, double now)
        {
            if (source == null) return; // the gap is filled by the next picture or by Finish
            var count = (int)(Due(now) - scheduled);
            if (count <= 0 || inFlight >= MaxInFlight || queue.Count + inFlight >= MaxQueued) return;

            // After a video outage, fill the gap with the last picture rather than the new one.
            if (count > fps && inFlight == 0 && scheduled > 0)
            {
                queue.Add(new Item { Count = count - 1 + carried });
                scheduled += count - 1;
                carried = 0;
                count = 1;
            }

            Draw(source);
            scheduled += count;
            count += carried;
            carried = 0;
            inFlight++;
            AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32, request =>
            {
                inFlight--;
                if (request.hasError || queue.IsAddingCompleted)
                {
                    carried += count;
                    return;
                }
                var data = request.GetData<byte>();
                if (!pool.TryTake(out var pixels)) pixels = new byte[data.Length];
                data.CopyTo(pixels);
                queue.Add(new Item { Pixels = pixels, Count = count });
            });
        }

        void Draw(Texture source)
        {
            var scale = Mathf.Min((float)Width / source.width, (float)Height / source.height);
            var w = source.width * scale;
            var h = source.height * scale;
            if (Width - w < 2 && Height - h < 2)
            {
                Graphics.Blit(source, target);
                return;
            }
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            GL.Clear(false, true, Color.black);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, Width, Height, 0);
            Graphics.DrawTexture(new Rect((Width - w) / 2, (Height - h) / 2, w, h), source);
            GL.PopMatrix();
            RenderTexture.active = previous;
        }

        public void Finish(double now)
        {
            if (queue.IsAddingCompleted) return;
            if (inFlight > 0) AsyncGPUReadback.WaitAllRequests();
            var rest = (int)Math.Max(0, Due(now) - scheduled) + carried;
            if (rest > 0) queue.Add(new Item { Count = rest });
            queue.CompleteAdding();
            target.Release();
            UnityEngine.Object.Destroy(target);
            target = null;
        }

        volatile bool abort;

        public void Wait(DateTime deadline)
        {
            var remaining = (int)Math.Max(0, (deadline - DateTime.UtcNow).TotalMilliseconds);
            if (worker.Join(remaining)) return;
            abort = true; // skip the backlog so the file can still be closed properly
            running?.Kill(); // the mp4 is fragmented, so what was written still plays
            worker.Join(10000);
        }

        void Run()
        {
            AviWriter avi = null;
            byte[] current = null, jpeg = null;
            string path = null;
            try
            {
                if (ffmpeg != null)
                {
                    try
                    {
                        path = FileNames.Reserve(folder, name, ".mp4");
                        running = new FfmpegSink(ffmpeg, path, Width, Height, fps);
                    }
                    catch (Exception e)
                    {
                        report("ffmpeg could not start (" + e.Message + "). Recording as .avi.");
                        FfmpegSink.MarkBroken(ffmpeg);
                    }
                }

                foreach (var item in queue.GetConsumingEnumerable())
                {
                    if (item.Pixels != null)
                    {
                        if (current != null) pool.Add(current);
                        current = item.Pixels;
                        jpeg = null;
                    }
                    if (current == null) current = new byte[Width * Height * 4];

                    for (var i = 0; i < item.Count && !abort; i++)
                    {
                        if (running != null)
                        {
                            try
                            {
                                running.Write(current);
                                continue;
                            }
                            catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException)
                            {
                                report("ffmpeg stopped: " + running.Abort() + " Continuing as .avi.");
                                running = null;
                                FfmpegSink.Forget(ffmpeg);
                                DeleteIfEmpty(path);
                            }
                        }

                        if (jpeg == null)
                            jpeg = ImageConversion.EncodeArrayToJPG(current, GraphicsFormat.R8G8B8A8_SRGB,
                                (uint)Width, (uint)Height, 0, quality);
                        if (avi != null && !avi.HasRoom(jpeg.Length))
                        {
                            avi.Close();
                            report("Saved " + path);
                            avi = null;
                        }
                        if (avi == null)
                        {
                            path = FileNames.Reserve(folder, name, ".avi");
                            avi = new AviWriter(path, Width, Height, fps);
                        }
                        avi.Add(jpeg);
                    }
                }

                if (running != null)
                {
                    var error = running.Close();
                    running = null;
                    if (error != null) throw new IOException("ffmpeg could not finish the file: " + error);
                }
                avi?.Close();
                avi = null;
                if (path != null && File.Exists(path)) report("Saved " + path);
            }
            catch (Exception e)
            {
                Failed = true;
                Debug.LogWarning("[VRObserver] Recording failed: " + e);
                report("Recording of " + name + " stopped: " + e.Message);
                running?.Abort();
                running = null;
                try { avi?.Close(); }
                catch (Exception close) { Debug.LogWarning("[VRObserver] " + close.Message); }
            }
        }

        static void DeleteIfEmpty(string path)
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length < 1024) File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
