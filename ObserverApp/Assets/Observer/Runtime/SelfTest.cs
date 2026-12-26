using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace VRObserver.App
{
    /// <summary>
    /// End-to-end check, started with "-selftest folder [-expect n]": waits for headsets, records,
    /// takes screenshots of the streams and the UI, writes report.txt and quits.
    /// </summary>
    public class SelfTest : MonoBehaviour
    {
        static string Argument(string name)
        {
            var args = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        /// <summary>Redirects output to the test folder. Does nothing in normal use.</summary>
        public static void Attach(GameObject app, ObserverConfig config)
        {
            var folder = Argument("-selftest");
            if (folder == null) return;
            config.outputFolder = folder;
            app.AddComponent<SelfTest>();
        }

        readonly StringBuilder report = new StringBuilder();
        string folder;

        IEnumerator Start()
        {
            folder = Argument("-selftest");
            Directory.CreateDirectory(folder);
            int.TryParse(Argument("-expect"), out var expected);
            expected = Mathf.Max(1, expected);
            var hub = GetComponent<StreamHub>();
            var capture = GetComponent<CaptureService>();
            var ui = GetComponent<ObserverUI>();
            capture.Notice += text => Log("notice: " + text);

            var deadline = Time.realtimeSinceStartup + 30;
            yield return new WaitUntil(() => hub.Streams.Count(s => s.State == StreamState.Live) >= expected
                || Time.realtimeSinceStartup > deadline);
            yield return new WaitForSeconds(4);
            Report(hub, "grid");
            yield return Shot("ui_grid");

            var sources = hub.Streams.ToList();
            // The same path as the Record all button.
            Call(ui, "RecordAll");
            if (sources.Count > 0) Call(ui, "Select", sources[0].Id);
            yield return new WaitForSeconds(8);
            Report(hub, "focus, recording " + capture.RecordingCount);
            yield return Shot("ui_focus");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-quit-while-recording") >= 0)
            {
                Log("quitting while recording");
                Application.Quit();
                yield break;
            }

            foreach (var source in sources)
                capture.Screenshot(source, (path, error) => Log("screenshot: " + (path ?? error)));
            Call(ui, "SetFullscreen", true);
            yield return new WaitForSeconds(2);
            yield return Shot("ui_fullscreen");
            Call(ui, "SetFullscreen", false);
            yield return new WaitForSeconds(1);
            capture.StopAll();
            Call(ui, "OpenSettings");
            yield return new WaitForSeconds(2);
            yield return Shot("ui_settings");
            yield return new WaitForSeconds(2);
            Log("done");
            Application.Quit();
        }

        void Report(StreamHub hub, string stage)
        {
            Log(stage + ": " + hub.Streams.Count + " headset(s)");
            foreach (var s in hub.Streams)
                Log($"  {s.DisplayName} {s.Address} {s.State} {s.Width}x{s.Height} fps {s.Fps:0} kbps {s.Kbps:0} hq {s.HighQuality}");
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var texture = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), texture.EncodeToPNG());
            Destroy(texture);
        }

        void Call(object target, string method, params object[] args)
        {
            var found = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (found == null) Log("missing method " + method);
            else found.Invoke(target, args);
        }

        void Log(string line)
        {
            report.AppendLine(line);
            File.WriteAllText(Path.Combine(folder, "report.txt"), report.ToString());
        }
    }
}
