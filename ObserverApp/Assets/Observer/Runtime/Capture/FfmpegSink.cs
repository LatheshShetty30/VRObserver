using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace VRObserver.App
{
    /// <summary>Pipes raw RGBA frames (bottom row first) into ffmpeg, producing a fragmented H.264 mp4.</summary>
    sealed class FfmpegSink
    {
        // exe path -> H.264 encoder name, or "" when unusable
        static readonly ConcurrentDictionary<string, string> encoders = new ConcurrentDictionary<string, string>();

        readonly Process process;
        readonly Stream input;
        readonly Queue<string> errors = new Queue<string>();

        /// <summary>A usable ffmpeg, from the configured path or PATH, or null.</summary>
        public static string Locate(string configured)
        {
            foreach (var candidate in Candidates(configured))
            {
                try
                {
                    if (File.Exists(candidate) && Encoder(candidate).Length > 0) return candidate;
                }
                catch (ArgumentException) { } // malformed PATH entry
            }
            return null;
        }

        static IEnumerable<string> Candidates(string configured)
        {
            if (!string.IsNullOrWhiteSpace(configured)) yield return configured.Trim().Trim('"');
            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(folder) || folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
                var windows = Path.DirectorySeparatorChar == '\\';
                yield return Path.Combine(folder.Trim().Trim('"'), windows ? "ffmpeg.exe" : "ffmpeg");
            }
        }

        public static void MarkBroken(string exe) => encoders[exe] = "";

        /// <summary>Probe again next time, for failures such as a full disk that may have been fixed.</summary>
        public static void Forget(string exe) => encoders.TryRemove(exe, out _);

        static string Encoder(string exe) => encoders.GetOrAdd(exe, path =>
        {
            try
            {
                var info = new ProcessStartInfo(path, "-hide_banner -encoders")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true
                };
                using (var probe = Process.Start(info))
                {
                    var read = probe.StandardOutput.ReadToEndAsync();
                    if (!probe.WaitForExit(5000)) { probe.Kill(); return ""; }
                    var list = read.Result;
                    if (list.Contains("libx264")) return "libx264";
                    return list.Contains("h264_mf") ? "h264_mf" : "";
                }
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[VRObserver] Cannot run ffmpeg: " + e.Message);
                return "";
            }
        });

        public FfmpegSink(string exe, string output, int width, int height, int fps)
        {
            var codec = Encoder(exe);
            var options = codec == "libx264" ? "-preset veryfast -crf 21" : "-b:v 8M";
            var arguments = "-hide_banner -loglevel error -nostats -y -f rawvideo -pix_fmt rgba"
                + $" -s {width}x{height} -r {fps} -i pipe:0 -vf vflip -an -c:v {codec} {options}"
                + $" -pix_fmt yuv420p -g {fps * 2} -movflags +frag_keyframe+empty_moov+default_base_moof"
                + " \"" + output + "\"";
            var info = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true
            };
            // A byte order mark on stdin would shift every raw frame.
            try { Console.InputEncoding = new UTF8Encoding(false); }
            catch (Exception) { }
            process = Process.Start(info);
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                lock (errors)
                {
                    errors.Enqueue(e.Data);
                    while (errors.Count > 5) errors.Dequeue();
                }
            };
            process.BeginErrorReadLine();
            input = process.StandardInput.BaseStream;
        }

        public void Write(byte[] frame) => input.Write(frame, 0, frame.Length);

        /// <summary>Finishes the file. Returns null on success, otherwise what went wrong.</summary>
        public string Close()
        {
            try { input.Close(); }
            catch (IOException) { }
            if (!process.WaitForExit(30000))
            {
                Kill();
                return "timed out.";
            }
            process.WaitForExit(); // flush the error reader
            var result = process.ExitCode == 0 ? null : Errors();
            process.Dispose();
            return result;
        }

        /// <summary>Gives up on this process and returns its last messages.</summary>
        public string Abort()
        {
            try { input.Close(); }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException) { }
            try { if (!process.WaitForExit(3000)) Kill(); }
            catch (InvalidOperationException) { }
            return Errors();
        }

        public void Kill()
        {
            try { process.Kill(); }
            catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception) { }
        }

        string Errors()
        {
            lock (errors) return errors.Count == 0 ? "no error message." : string.Join(" ", errors);
        }
    }
}
