using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Unity.WebRTC;
using UnityEngine;

namespace VRObserver.App
{
    /// <summary>
    /// The observer's connection to one headset. The headset is the TCP server and makes the
    /// WebRTC offer; this side answers, shows the track and reconnects for as long as it exists.
    /// </summary>
    class HeadsetStream : IStreamSource
    {
        const float ConnectTimeout = 4;
        const float NegotiationTimeout = 10;
        const float FirstFrameTimeout = 10;
        const float StallTimeout = 6;
        const float StableSeconds = 10;
        const float OfflineAfterUnseen = 8;
        const int OfflineAfterFailures = 3;

        readonly StreamHub hub;
        Coroutine runner;
        TcpClient connecting;
        SignalConnection link;
        RTCPeerConnection peer;
        VideoStreamTrack track;
        Texture texture;
        bool negotiated;
        bool highQuality;
        bool wasLive;
        bool retryNow;
        int failures;
        float liveSince;

        public HeadsetStream(StreamHub hub, string id, string name)
        {
            this.hub = hub;
            Id = id;
            DisplayName = name;
            LastSeen = Time.realtimeSinceStartup;
        }

        public string Id { get; }
        public string DisplayName { get; private set; }
        /// <summary>"host:port" when the user added this headset by address, otherwise null.</summary>
        public string ManualAddress { get; set; }
        /// <summary>Id announced by discovery, or null if it never answered a search.</summary>
        public string DiscoveredId { get; private set; }
        /// <summary>Last known signaling endpoint; null for a host name not resolved yet.</summary>
        public IPEndPoint Endpoint { get; set; }
        public float LastSeen { get; private set; }

        public string Address => Endpoint != null ? Endpoint.ToString() : ManualAddress;
        public StreamState State { get; private set; } = StreamState.Connecting;
        public Texture Texture => State == StreamState.Live && texture != null ? texture : null;
        public int Width => Texture != null ? texture.width : 0;
        public int Height => Texture != null ? texture.height : 0;
        public float Fps { get; private set; }
        public float Kbps { get; private set; }

        public bool HighQuality
        {
            get => highQuality;
            set
            {
                if (highQuality == value) return;
                highQuality = value;
                if (negotiated) SendQuality();
            }
        }

        public void Seen(string discoveredId, string name, IPEndPoint endpoint)
        {
            var now = Time.realtimeSinceStartup;
            // Back after an absence, or moved: do not sit out the rest of the backoff.
            if (State != StreamState.Live && (!endpoint.Equals(Endpoint) || now - LastSeen > OfflineAfterUnseen))
            {
                retryNow = true;
                failures = 0;
            }
            DiscoveredId = discoveredId;
            DisplayName = name;
            LastSeen = now;
            if (State != StreamState.Live) Endpoint = endpoint;
        }

        public void Start()
        {
            runner = hub.StartCoroutine(Run());
        }

        public void Stop()
        {
            if (runner != null && hub != null) hub.StopCoroutine(runner);
            runner = null;
            CloseSession();
            State = StreamState.Offline;
        }

        public void RefreshIdleState()
        {
            if (State != StreamState.Live) State = IdleState();
        }

        StreamState IdleState()
        {
            var unseen = ManualAddress == null && Time.realtimeSinceStartup - LastSeen > OfflineAfterUnseen;
            if (unseen || failures >= OfflineAfterFailures) return StreamState.Offline;
            return wasLive ? StreamState.Reconnecting : StreamState.Connecting;
        }

        IEnumerator Run()
        {
            while (true)
            {
                liveSince = 0;
                retryNow = false;
                State = IdleState();

                // Stepped by hand so an exception ends this attempt, not the whole reconnect loop.
                var session = Session();
                while (true)
                {
                    bool more;
                    try { more = session.MoveNext(); }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[VRObserver] {DisplayName}: {e.Message}");
                        break;
                    }
                    if (!more) break;
                    yield return session.Current;
                }

                // A short-lived picture (for example two observers taking turns) still backs off.
                var stable = liveSince > 0 && Time.realtimeSinceStartup - liveSince >= StableSeconds;
                failures = stable ? 0 : failures + 1;
                CloseSession();
                State = IdleState();

                var retryAt = Time.realtimeSinceStartup + Mathf.Min(8, 1 << Mathf.Min(failures, 3));
                while (!retryNow && Time.realtimeSinceStartup < retryAt) yield return null;
            }
        }

        IEnumerator Session()
        {
            var target = Endpoint;
            var discoveryIsFresh = DiscoveredId != null && Time.realtimeSinceStartup - LastSeen < OfflineAfterUnseen;
            if (ManualAddress != null && !discoveryIsFresh)
            {
                var colon = ManualAddress.LastIndexOf(':');
                var host = ManualAddress.Substring(0, colon);
                var port = int.Parse(ManualAddress.Substring(colon + 1));
                if (!IPAddress.TryParse(host, out var ip))
                {
                    var resolve = Dns.GetHostAddressesAsync(host);
                    Observe(resolve);
                    var resolveBy = Time.realtimeSinceStartup + ConnectTimeout;
                    while (!resolve.IsCompleted && Time.realtimeSinceStartup < resolveBy) yield return null;
                    if (resolve.Status != TaskStatus.RanToCompletion) yield break;
                    ip = Array.Find(resolve.Result, a => a.AddressFamily == AddressFamily.InterNetwork);
                    if (ip == null) yield break;
                }
                target = Endpoint = new IPEndPoint(hub.Normalize(ip), port);
                if (hub.MergeDuplicate(this)) yield break;
            }
            if (target == null) yield break;

            connecting = new TcpClient(AddressFamily.InterNetwork);
            var connect = connecting.ConnectAsync(target.Address, target.Port);
            Observe(connect);
            var connectBy = Time.realtimeSinceStartup + ConnectTimeout;
            while (!connect.IsCompleted && Time.realtimeSinceStartup < connectBy) yield return null;
            if (connect.Status != TaskStatus.RanToCompletion) yield break;

            var signal = link = new SignalConnection(connecting, hub.Config.pairingKey, false);
            connecting = null; // the connection owns the socket now

            var configuration = new RTCConfiguration { iceServers = new RTCIceServer[0] }; // LAN only
            var session = peer = new RTCPeerConnection(ref configuration);
            var failed = false;

            session.OnIceCandidate = candidate =>
            {
                if (session != peer) return;
                signal.Send(new SignalMessage
                {
                    type = "ice",
                    data = candidate.Candidate,
                    mid = candidate.SdpMid,
                    mLine = candidate.SdpMLineIndex ?? 0
                });
            };
            session.OnConnectionStateChange = state =>
            {
                if (session != peer) return;
                if (state == RTCPeerConnectionState.Failed || state == RTCPeerConnectionState.Closed) failed = true;
            };
            session.OnTrack = e =>
            {
                if (session != peer || !(e.Track is VideoStreamTrack video)) return;
                ReleaseTrack();
                track = video;
                video.OnVideoReceived += ShowVideo;
            };

            var negotiateBy = Time.realtimeSinceStartup + NegotiationTimeout;
            var lastProgress = 0f;
            var nextStats = 0f;
            var statsTime = 0f;
            long lastDecoded = 0, lastBytes = 0;

            while (!signal.Closed && !failed)
            {
                while (signal.TryReceive(out var message))
                {
                    if (message.type == "hello")
                    {
                        signal.Send(new SignalMessage { type = "join" });
                    }
                    else if (message.type == "offer")
                    {
                        var offer = new RTCSessionDescription { type = RTCSdpType.Offer, sdp = message.data };
                        var remote = session.SetRemoteDescription(ref offer);
                        yield return remote;
                        if (remote.IsError) throw new InvalidOperationException(remote.Error.message);

                        var answer = session.CreateAnswer();
                        yield return answer;
                        if (answer.IsError) throw new InvalidOperationException(answer.Error.message);

                        var description = answer.Desc;
                        signal.Send(new SignalMessage { type = "answer", data = description.sdp });
                        var local = session.SetLocalDescription(ref description);
                        yield return local;
                        if (local.IsError) throw new InvalidOperationException(local.Error.message);

                        negotiated = true;
                        lastProgress = Time.realtimeSinceStartup;
                        SendQuality();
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
                }

                var now = Time.realtimeSinceStartup;
                if (!negotiated)
                {
                    if (now > negotiateBy) yield break;
                }
                else
                {
                    if (now >= nextStats)
                    {
                        nextStats = now + 1;
                        var request = session.GetStats();
                        yield return request;
                        if (!request.IsError)
                        {
                            long decoded = 0, bytes = 0;
                            foreach (var stats in request.Value.Stats.Values)
                            {
                                if (stats.Type != RTCStatsType.InboundRtp) continue;
                                decoded += Number(stats, "framesDecoded");
                                bytes += Number(stats, "bytesReceived");
                            }
                            request.Value.Dispose();

                            now = Time.realtimeSinceStartup;
                            if (statsTime > 0)
                            {
                                var elapsed = Mathf.Max(0.1f, now - statsTime);
                                Fps = Math.Max(0, decoded - lastDecoded) / elapsed;
                                Kbps = Math.Max(0, bytes - lastBytes) * 8 / elapsed / 1000;
                            }
                            if (decoded > lastDecoded)
                            {
                                lastProgress = now;
                                LastSeen = now; // a headset sending video is present even if discovery misses it
                            }
                            statsTime = now;
                            lastDecoded = decoded;
                            lastBytes = bytes;
                        }
                    }
                    if (now - lastProgress > (texture != null ? StallTimeout : FirstFrameTimeout)) yield break;
                }
                yield return null;
            }
        }

        // Also called again if the resolution changes, for example after a quality switch.
        void ShowVideo(Texture received)
        {
            texture = received;
            if (liveSince <= 0) liveSince = Time.realtimeSinceStartup;
            wasLive = true;
            State = StreamState.Live;
        }

        void SendQuality()
        {
            link?.Send(new SignalMessage
            {
                type = Protocol.Quality,
                data = highQuality ? Protocol.QualityHigh : Protocol.QualityLow
            });
        }

        void CloseSession()
        {
            negotiated = false;
            connecting?.Close();
            connecting = null;
            link?.Dispose();
            link = null;

            texture = null; // owned by the track, which destroys it
            Fps = Kbps = 0;
            if (State == StreamState.Live) State = StreamState.Reconnecting;

            var closing = peer;
            peer = null; // callbacks check this and ignore the old session
            if (closing != null)
            {
                closing.OnIceCandidate = null;
                closing.OnConnectionStateChange = null;
                closing.OnTrack = null;
            }
            ReleaseTrack();
            closing?.Dispose();
        }

        void ReleaseTrack()
        {
            if (track == null) return;
            track.OnVideoReceived -= ShowVideo;
            track.Dispose();
            track = null;
            texture = null;
        }

        static void Observe(Task task)
        {
            // An abandoned connect or lookup faults later; this keeps it from going unobserved.
            task.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }

        static long Number(RTCStats stats, string name)
        {
            return stats.Dict.TryGetValue(name, out var value) ? Convert.ToInt64(value) : 0;
        }
    }
}
