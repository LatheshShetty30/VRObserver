using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;

namespace VRObserver.App
{
    public partial class ObserverUI
    {
        VisualElement settingsDialog, confirmDialog;
        TextField keyField, folderField, ffmpegField, fpsField, portField;
        Button showKey;
        Label settingsError;

        bool DialogOpen => IsShown(settingsDialog) || IsShown(confirmDialog);

        static bool IsShown(VisualElement e) => e != null && e.style.display != DisplayStyle.None;

        void BuildHelp(VisualElement parent)
        {
            help = Ui.Box(parent, "helpwrap");
            var card = Ui.Box(help, "card");
            Ui.Text(card, "Waiting for headsets", "h2");
            Step(card, "1.  Copy the pairing key with the button below.");
            Step(card, "2.  In the VR game's Unity project, open Tools > VR Observer and paste the key.");
            Step(card, "3.  Put the headsets and this PC on the same network, then start the game.");
            Step(card, "4.  If Windows Firewall asks, allow VR Observer on private networks.");
            Step(card, "Headsets appear here on their own. If your network blocks broadcasts, add one by IP address on the left.");
            var actions = Ui.Box(card, "actions");
            Ui.Button(actions, "Settings", OpenSettings);
            Ui.Button(actions, "Copy pairing key", () =>
            {
                GUIUtility.systemCopyBuffer = config.pairingKey;
                Toast("Pairing key copied.");
            }, "primary");
        }

        static void Step(VisualElement card, string text) => Ui.Text(card, text, "wrap");

        void BuildSettings()
        {
            settingsDialog = Ui.Box(root, "modal");
            var card = Ui.Box(settingsDialog, "card");
            Ui.Text(card, "Settings", "h2");

            keyField = Ui.Add(card, new TextField("Pairing key") { isPasswordField = true });
            var keys = Ui.Box(card, "actions");
            showKey = Ui.Button(keys, "Show", () =>
            {
                keyField.isPasswordField = !keyField.isPasswordField;
                showKey.text = keyField.isPasswordField ? "Show" : "Hide";
            }, "small");
            Ui.Button(keys, "Copy", () =>
            {
                GUIUtility.systemCopyBuffer = keyField.value;
                Toast("Pairing key copied.");
            }, "small");
            Ui.Button(keys, "Paste", () => keyField.value = (GUIUtility.systemCopyBuffer ?? "").Trim(), "small");
            Ui.Button(keys, "Regenerate", () => Ui.Visible(confirmDialog, true), "small", "danger");

            folderField = Ui.Add(card, new TextField("Output folder"));
            ffmpegField = Ui.Add(card, new TextField("ffmpeg path"));
            ffmpegField.textEdition.placeholder = "empty: search PATH";
            Ui.Text(card, "Without ffmpeg, recordings are saved as MJPEG .avi files.", "muted", "wrap");
            fpsField = Ui.Add(card, new TextField("Recording fps"));
            portField = Ui.Add(card, new TextField("Discovery port"));
            settingsError = Ui.Text(card, "", "error", "wrap");

            var actions = Ui.Box(card, "actions");
            Ui.Button(actions, "Cancel", () => CloseDialog());
            Ui.Button(actions, "Save", SaveSettings, "primary");
            Ui.Visible(settingsDialog, false);

            confirmDialog = Ui.Box(root, "modal");
            var confirm = Ui.Box(confirmDialog, "card");
            Ui.Text(confirm, "Make a new pairing key?", "h2");
            Ui.Text(confirm, "Every headset stops connecting until the new key is pasted into its game and the game is rebuilt. "
                + "Nothing changes until you press Save.", "wrap");
            var buttons = Ui.Box(confirm, "actions");
            Ui.Button(buttons, "Keep current key", () => Ui.Visible(confirmDialog, false));
            Ui.Button(buttons, "Make new key", () =>
            {
                keyField.value = ObserverConfig.NewKey();
                Ui.Visible(confirmDialog, false);
            }, "danger");
            Ui.Visible(confirmDialog, false);
        }

        void OpenSettings()
        {
            SetFullscreen(false);
            keyField.value = config.pairingKey;
            keyField.isPasswordField = true;
            showKey.text = "Show";
            folderField.value = config.outputFolder;
            ffmpegField.value = config.ffmpegPath;
            fpsField.value = config.recordFps.ToString();
            portField.value = config.discoveryPort.ToString();
            settingsError.text = "";
            Ui.Visible(settingsDialog, true);
        }

        /// <summary>Closes the topmost dialog. Returns false if none was open.</summary>
        bool CloseDialog()
        {
            if (IsShown(confirmDialog)) Ui.Visible(confirmDialog, false);
            else if (IsShown(settingsDialog)) Ui.Visible(settingsDialog, false);
            else return false;
            return true;
        }

        void SaveSettings()
        {
            var key = keyField.value.Trim();
            var folder = folderField.value.Trim();
            var ffmpeg = ffmpegField.value.Trim().Trim('"');
            if (key.Length == 0) { settingsError.text = "The pairing key cannot be empty."; return; }
            if (!int.TryParse(fpsField.value, out var fps) || fps < 1 || fps > 60)
            {
                settingsError.text = "Recording fps must be a number from 1 to 60.";
                return;
            }
            if (!int.TryParse(portField.value, out var port) || port < 1024 || port > 65535 - Protocol.PortRange)
            {
                settingsError.text = "Discovery port must be a number from 1024 to " + (65535 - Protocol.PortRange) + ".";
                return;
            }
            if (folder.Length == 0) folder = ObserverConfig.DefaultOutputFolder;
            try { Directory.CreateDirectory(folder); }
            catch (Exception e) { settingsError.text = "Cannot use that folder: " + e.Message; return; }
            if (ffmpeg.Length > 0 && !File.Exists(ffmpeg)) { settingsError.text = "No file at that ffmpeg path."; return; }

            var restart = key != config.pairingKey || port != config.discoveryPort;
            config.pairingKey = key;
            config.outputFolder = folder;
            config.ffmpegPath = ffmpeg;
            config.recordFps = fps;
            config.discoveryPort = port;
            config.Save();
            CloseDialog();
            if (restart)
            {
                capture.StopAll();
                hub.Restart();
            }
            Toast("Settings saved.");
        }
    }
}
