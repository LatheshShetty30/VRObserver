using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Unity.WebRTC;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRObserver
{
    /// <summary>
    /// Streams a mono copy of the game camera's view to the observer app. The headset is the
    /// TCP server and the WebRTC offerer; one observer at a time, the newest one wins.
    /// The game camera and the XR display are never modified: a second camera renders into a
    /// texture, and only while an observer is connected.
    /// </summary>
    [AddComponentMenu("VR Observer/VR POV Streamer")]
    [DefaultExecutionOrder(32000)] // after scripts that move the camera
    public class VRPovStreamer : MonoBehaviour
    {
        const int MaxPendingConnections = 4;
        const float JoinTimeoutSeconds = 5;
        const float LowScale = 2f; // keeps both dimensions even, which hardware encoders need
        const int LowFps = 15;
        const int LowBitrateKbps = 600;
        const int MaxNameLength = 32; // keeps the discovery reply under the observer's size limit
        const string IdKey = "VRObserver.DeviceId";

        [Tooltip("Camera whose view is streamed. Empty uses Camera.main.")]
        public Camera sourceCamera;
        [Tooltip("Used instead of the asset made by Tools > VR Observer.")]
        public StreamerSettings settingsOverride;
        [Tooltip("Keep streaming across scene loads. Needs a root object without a camera.")]
        public bool persistAcrossScenes = true;
        [Tooltip("Turn off if the game already runs WebRTC.Update() itself.")]
        public bool runWebRtcUpdate = true;

        /// <summary>Human-readable state. Never contains the pairing key.</summary>
        public string Status { get; private set; } = "Not started";

        /// <summary>True while an observer is connected and receiving video.</summary>
        public bool IsObserved =>
            viewer != null && peer != null && peer.ConnectionState == RTCPeerConnectionState.Connected;

        static VRPovStreamer active;

        StreamerSettings settings;
        TcpListener listener;
        UdpClient discovery;
        readonly List<SignalConnection> pending = new List<SignalConnection>();
        SignalConnection viewer;
        RTCPeerConnection peer;
        RTCRtpSender rtpSender;
        VideoStreamTrack track;
        RenderTexture frame;
        Camera capture;
        Camera copiedFrom;
        Coroutine webRtcLoop;
        Coroutine negotiation;
        float nextFrame;
        bool highQuality;
        bool started;
        bool running;
#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject multicastLock;
#endif

        void Start()
        {
            started = true;
            StartStreaming();
        }

        // Start, not OnEnable, does the first run so callers can set fields after AddComponent.
        void OnEnable()
        {
            if (started) StartStreaming();
            Application.onBeforeRender += FollowPose;
        }

        void OnDisable()
        {
            Application.onBeforeRender -= FollowPose;
            StopStreaming();
        }

        void StartStreaming()
        {
            if (running) return;
            if (active != null && active != this)
            {
                Debug.LogWarning("[VRObserver] A streamer is already running; removing the extra one.");
                // A new scene brought its own streamer: hand its camera to the one that persists.
                if (sourceCamera != null) active.sourceCamera = sourceCamera;
                Destroy(this);
                return;
            }

            settings = settingsOverride != null ? settingsOverride : StreamerSettings.Load();
            if (settings == null || string.IsNullOrWhiteSpace(settings.pairingKey))
            {
                SetStatus("No pairing key. Set it in Tools > VR Observer.");
                return;
            }

            active = this;
            running = true;
            Application.runInBackground = true;
            if (persistAcrossScenes && transform.parent == null && GetComponent<Camera>() == null)
                DontDestroyOnLoad(gameObject);
            if (runWebRtcUpdate) webRtcLoop = StartCoroutine(WebRTC.Update());
            AcquireMulticastLock();
            Listen();
        }

        void Listen()
        {
            var port = 0;
            for (var i = 0; i < Protocol.PortRange && listener == null; i++)
            {
                var candidate = new TcpListener(IPAddress.Any, settings.signalingPort + i);
                try
                {
                    candidate.Server.ExclusiveAddressUse = true;
                    candidate.Start();
                    listener = candidate;
                    port = settings.signalingPort + i;
                }
                catch (SocketException) { candidate.Stop(); }
            }

            if (listener == null)
            {
                SetStatus("No free signaling port from " + settings.signalingPort);
                return;
            }

            try
            {
                discovery = Discovery.StartResponder(settings.discoveryPort, port, DeviceId() + "-" + port,
                    HeadsetName(), settings.pairingKey.Trim());
                SetStatus("Waiting for the observer (port " + port + ")");
            }
            catch (SocketException e)
            {
                SetStatus("Discovery unavailable (" + e.Message + "). Add by IP, port " + port);
            }
        }

        static string DeviceId()
        {
            var id = PlayerPrefs.GetString(IdKey, "");
            if (id.Length == 16) return id;
            id = Guid.NewGuid().ToString("N").Substring(0, 16);
            PlayerPrefs.SetString(IdKey, id);
            PlayerPrefs.Save();
            return id;
        }

        string HeadsetName()
        {
            var name = settings.headsetName;
            if (string.IsNullOrWhiteSpace(name)) name = SystemInfo.deviceName;
            if (string.IsNullOrWhiteSpace(name) || name == SystemInfo.unsupportedIdentifier) name = SystemInfo.deviceModel;
            name = name.Trim();
            return name.Length <= MaxNameLength ? name : name.Substring(0, MaxNameLength);
        }

        void SetStatus(string text)
        {
            if (Status == text) return;
            Status = text;
            Debug.Log("[VRObserver] " + text);
        }

        void Update()
        {
            if (!running) return;
            AcceptConnections();

            for (var i = pending.Count - 1; i >= 0; i--)
            {
                var candidate = pending[i];
                if (candidate.TryReceive(out var message) && message.type == "join")
                {
                    pending.RemoveAt(i);
                    StartSession(candidate);
                }
                else if (candidate.Closed || (DateTime.UtcNow - candidate.CreatedUtc).TotalSeconds > JoinTimeoutSeconds)
                {
                    candidate.Dispose();
                    pending.RemoveAt(i);
                }
            }

            if (viewer != null && viewer.Closed) EndSession("Observer disconnected. Waiting");
        }

        void AcceptConnections()
        {
            for (var accepted = 0; accepted < 8 && listener != null && listener.Pending(); accepted++)
            {
                TcpClient client = null;
                try
                {
                    client = listener.AcceptTcpClient();
                    var connection = new SignalConnection(client, settings.pairingKey.Trim(), true);
                    connection.SendHello();
                    // Drop the oldest, so idle sockets cannot lock out the real observer.
                    if (pending.Count >= MaxPendingConnections)
                    {
                        pending[0].Dispose();
                        pending.RemoveAt(0);
                    }
                    pending.Add(connection);
                }
                catch (Exception e) when (e is InvalidOperationException || e is IOException || e is SocketException)
                {
                    client?.Close();
                }
            }
        }

        void StartSession(SignalConnection connection)
        {
            EndSession(null);
            viewer = connection;
            highQuality = false;
            try
            {
                CreateFrame();

                var configuration = new RTCConfiguration { iceServers = new RTCIceServer[0] }; // LAN only
                var session = peer = new RTCPeerConnection(ref configuration);
                session.OnIceCandidate = candidate => connection.Send(new SignalMessage
                {
                    type = "ice",
                    data = candidate.Candidate,
                    mid = candidate.SdpMid,
                    mLine = candidate.SdpMLineIndex ?? 0
                });
                session.OnConnectionStateChange = state =>
                {
                    if (session != peer) return;
                    SetStatus("Observer: " + state);
                    if (state == RTCPeerConnectionState.Failed) connection.Dispose();
                };

                track = new VideoStreamTrack(frame);
                rtpSender = session.AddTrack(track);
                ApplyQuality();
                negotiation = StartCoroutine(Negotiate(session, connection));
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EndSession("Could not start video: " + e.Message);
            }
        }

        // Camera renders and blits share Unity's texture orientation, which is what the video
        // track expects, so no flip is applied on any graphics API.
        void CreateFrame()
        {
            var format = WebRTC.GetSupportedRenderTextureFormat(SystemInfo.graphicsDeviceType);
            frame = new RenderTexture(Even(settings.width), Even(settings.height), 24, format) { name = "VRObserver POV" };
            frame.Create();
            var previous = RenderTexture.active;
            RenderTexture.active = frame;
            GL.Clear(true, true, Color.black);
            RenderTexture.active = previous;
            nextFrame = 0;
        }

        static int Even(int value) => Mathf.Clamp(value, 64, 4096) & ~1;

        void ApplyQuality()
        {
            if (rtpSender == null) return;
            var parameters = rtpSender.GetParameters();
            foreach (var encoding in parameters.encodings)
            {
                encoding.scaleResolutionDownBy = highQuality ? 1.0 : LowScale;
                encoding.maxBitrate = (ulong)Mathf.Max(100, highQuality
                    ? settings.maxBitrateKbps : Mathf.Min(LowBitrateKbps, settings.maxBitrateKbps)) * 1000;
                encoding.maxFramerate = (uint)TargetFps();
            }
            var error = rtpSender.SetParameters(parameters);
            if (error.errorType != RTCErrorType.None)
                Debug.LogWarning("[VRObserver] Could not change video quality: " + error.message);
        }

        int TargetFps()
        {
            var fps = Mathf.Clamp(settings.fps, 1, 120);
            return highQuality ? fps : Mathf.Min(LowFps, fps);
        }

        IEnumerator Negotiate(RTCPeerConnection session, SignalConnection connection)
        {
            var offer = session.CreateOffer();
            yield return offer;
            if (session != peer) yield break;
            if (offer.IsError) { Fail(offer.Error); yield break; }

            var description = offer.Desc;
            // Sent before SetLocalDescription so the offer arrives ahead of any candidate.
            connection.Send(new SignalMessage { type = "offer", data = description.sdp });
            var local = session.SetLocalDescription(ref description);
            yield return local;
            if (session != peer) yield break;
            if (local.IsError) { Fail(local.Error); yield break; }

            while (session == peer && !connection.Closed)
            {
                if (!connection.TryReceive(out var message))
                {
                    yield return null;
                    continue;
                }

                if (message.type == "answer")
                {
                    var answer = new RTCSessionDescription { type = RTCSdpType.Answer, sdp = message.data };
                    var remote = session.SetRemoteDescription(ref answer);
                    yield return remote;
                    if (session != peer) yield break;
                    if (remote.IsError) { Fail(remote.Error); yield break; }
                    ApplyQuality();
                }
                else if (message.type == "ice")
                {
                    session.AddIceCandidate(new RTCIceCandidate(new RTCIceCandidateInit
                    {
                        candidate = message.data,
                        sdpMid = message.mid,
                        sdpMLineIndex = message.mLine
                    }));
                }
                else if (message.type == Protocol.Quality)
                {
                    highQuality = message.data == Protocol.QualityHigh;
                    ApplyQuality();
                }
            }
        }

        void Fail(RTCError error)
        {
            Debug.LogError("[VRObserver] " + error.message);
            negotiation = null; // this is the running coroutine; it ends by itself
            EndSession("Negotiation failed: " + error.message);
        }

        void EndSession(string newStatus)
        {
            if (negotiation != null) StopCoroutine(negotiation);
            negotiation = null;
            if (capture != null)
            {
                // Without a target texture an enabled camera would draw over the game.
                capture.enabled = false;
                capture.targetTexture = null;
            }
            viewer?.Dispose();
            viewer = null;
            rtpSender = null;
            var closing = peer;
            peer = null;
            closing?.Dispose();
            track?.Dispose();
            track = null;
            if (frame != null)
            {
                frame.Release();
                Destroy(frame);
                frame = null;
            }
            if (newStatus != null) SetStatus(newStatus);
        }

        Camera ResolveSource()
        {
            if (sourceCamera != null && sourceCamera != capture && sourceCamera.isActiveAndEnabled)
                return sourceCamera;
            var main = Camera.main;
            return main != capture ? main : null;
        }

        // Decides each frame whether the capture camera renders.
        void LateUpdate()
        {
            var source = running && frame != null && IsObserved ? ResolveSource() : null;
            var now = Time.unscaledTime;
            if (source == null || now < nextFrame)
            {
                if (capture != null) capture.enabled = false;
                return;
            }

            var interval = 1f / TargetFps();
            nextFrame = nextFrame + interval > now ? nextFrame + interval : now + interval;
            Prepare(source);
            capture.enabled = true;
        }

        void Prepare(Camera source)
        {
            if (capture == null)
            {
                var child = new GameObject("VR Observer Capture Camera");
                child.transform.SetParent(transform, false);
                capture = child.AddComponent<Camera>();
                capture.enabled = false;
                copiedFrom = null;
            }

            capture.CopyFrom(source);
            capture.stereoTargetEye = StereoTargetEyeMask.None;
            capture.targetTexture = frame;
            capture.rect = new Rect(0, 0, 1, 1);
            // CopyFrom brings the headset's projection along; build a plain mono one.
            capture.ResetAspect();
            capture.ResetWorldToCameraMatrix();
            capture.ResetProjectionMatrix();
            capture.ResetCullingMatrix();
            capture.fieldOfView = settings.fieldOfView > 0 ? Mathf.Clamp(settings.fieldOfView, 20, 150) : source.fieldOfView;

            if (copiedFrom != source)
            {
                copiedFrom = source;
                CopyExtras(source);
            }
            FollowPose(source);
        }

        // Components CopyFrom does not cover: a per-camera skybox and, in URP, the camera data.
        // URP is handled by name so the package does not depend on it.
        void CopyExtras(Camera source)
        {
            var sky = source.GetComponent<Skybox>();
            var copy = capture.GetComponent<Skybox>();
            if (sky != null && copy == null) copy = capture.gameObject.AddComponent<Skybox>();
            if (copy != null) copy.material = sky != null ? sky.material : null;

            if (GraphicsSettings.currentRenderPipeline == null) return;
            var data = source.GetComponent("UniversalAdditionalCameraData");
            if (data == null) return;
            var type = data.GetType();
            var target = capture.GetComponent(type);
            if (target == null) target = capture.gameObject.AddComponent(type);
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(data), target);
            // The setter can be stripped under IL2CPP; rendering to a texture already keeps this off the headset.
            var allowXr = type.GetProperty("allowXRRendering");
            if (allowXr != null && allowXr.CanWrite) allowXr.SetValue(target, false);
        }

        // Runs again just before rendering, after head tracking has applied its late pose.
        [BeforeRenderOrder(1000)]
        void FollowPose()
        {
            if (capture == null || !capture.enabled) return;
            var source = ResolveSource();
            if (source != null) FollowPose(source);
        }

        void FollowPose(Camera source)
        {
            capture.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        }

        // A headset taken off pauses the app; drop the session so the observer reconnects cleanly.
        void OnApplicationPause(bool paused)
        {
            if (!running) return;
            if (paused)
            {
                EndSession("Paused");
                ReleaseMulticastLock();
            }
            else
            {
                AcquireMulticastLock();
                SetStatus("Waiting for the observer");
            }
        }

        // Android drops broadcast packets unless a multicast lock is held.
        void AcquireMulticastLock()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (multicastLock != null) return;
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var context = activity.Call<AndroidJavaObject>("getApplicationContext"))
                using (var wifi = context.Call<AndroidJavaObject>("getSystemService", "wifi"))
                {
                    multicastLock = wifi.Call<AndroidJavaObject>("createMulticastLock", "vrobserver");
                    multicastLock.Call("setReferenceCounted", false);
                    multicastLock.Call("acquire");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[VRObserver] No multicast lock; add this headset by IP if it is not found: " + e.Message);
                multicastLock?.Dispose();
                multicastLock = null;
            }
#endif
        }

        void ReleaseMulticastLock()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (multicastLock == null) return;
            try { multicastLock.Call("release"); }
            catch (Exception e) { Debug.LogWarning("[VRObserver] " + e.Message); }
            multicastLock.Dispose();
            multicastLock = null;
#endif
        }

        void StopStreaming()
        {
            if (!running) return;
            running = false;
            EndSession(null);
            foreach (var connection in pending) connection.Dispose();
            pending.Clear();
            listener?.Stop();
            listener = null;
            discovery?.Dispose();
            discovery = null;
            if (webRtcLoop != null) StopCoroutine(webRtcLoop);
            webRtcLoop = null;
            ReleaseMulticastLock();
            if (active == this) active = null;
            SetStatus("Stopped");
        }

        void OnDestroy()
        {
            StopStreaming();
            if (capture != null) Destroy(capture.gameObject);
        }
    }
}
