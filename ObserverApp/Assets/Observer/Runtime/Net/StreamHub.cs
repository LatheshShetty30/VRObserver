using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using Unity.WebRTC;
using UnityEngine;

namespace VRObserver.App
{
    /// <summary>
    /// Keeps one connection per headset: those found by discovery and those added by address.
    /// </summary>
    public class StreamHub : MonoBehaviour, IStreamHub
    {
        const float SearchInterval = 3;
        const int SearchTimeoutMs = 1500;
        const float ForgetAfterSeconds = 20;

        readonly List<HeadsetStream> streams = new List<HeadsetStream>();
        readonly HashSet<IPAddress> localAddresses = new HashSet<IPAddress>();
        ObserverConfig config;
        Task<List<DiscoveredHeadset>> search;
        float nextSearch;
        string lastSearchError;

        internal ObserverConfig Config => config;

        public IReadOnlyList<IStreamSource> Streams => streams;
        public event Action<IStreamSource> Added;
        public event Action<IStreamSource> Removed;
        public bool Searching => search != null && !search.IsCompleted;

        public void Initialize(ObserverConfig config)
        {
            this.config = config;
            StartCoroutine(WebRTC.Update()); // exactly one per application
            ReadLocalAddresses();
            AddSavedHosts();
            nextSearch = 0;
        }

        public void Refresh()
        {
            nextSearch = 0;
        }

        public void Restart()
        {
            if (config == null) return;
            foreach (var stream in streams.ToArray()) Drop(stream);
            search = null; // a search signed with the old key must not be applied
            ReadLocalAddresses();
            AddSavedHosts();
            nextSearch = 0;
        }

        public bool AddManual(string address)
        {
            if (config == null || !TryParseAddress(address, out var host, out var port)) return false;
            var text = host + ":" + port;
            if (streams.Exists(s => string.Equals(s.ManualAddress, text, StringComparison.OrdinalIgnoreCase)))
                return true;

            if (!config.manualHosts.Exists(h => string.Equals(h, text, StringComparison.OrdinalIgnoreCase)))
            {
                config.manualHosts.Add(text);
                config.Save();
            }

            var endpoint = IPAddress.TryParse(host, out var ip) ? new IPEndPoint(Normalize(ip), port) : null;
            var existing = endpoint == null ? null : FindByEndpoint(endpoint);
            if (existing != null && existing.ManualAddress == null) existing.ManualAddress = text;
            else AddStream(new HeadsetStream(this, "manual:" + text, text) { ManualAddress = text, Endpoint = endpoint });
            return true;
        }

        public void Remove(string id)
        {
            var stream = streams.Find(s => s.Id == id);
            if (stream == null) return;
            if (stream.ManualAddress != null)
            {
                var text = stream.ManualAddress;
                var removed = config.manualHosts.RemoveAll(h => TryParseAddress(h, out var host, out var port)
                    && string.Equals(host + ":" + port, text, StringComparison.OrdinalIgnoreCase));
                if (removed > 0) config.Save();
            }
            Drop(stream);
        }

        void Update()
        {
            if (config == null) return;
            var now = Time.realtimeSinceStartup;

            if (search != null && search.IsCompleted)
            {
                var finished = search;
                search = null;
                if (finished.Status == TaskStatus.RanToCompletion)
                {
                    lastSearchError = null;
                    Apply(finished.Result);
                    ForgetVanished();
                }
                else
                {
                    var error = finished.Exception?.GetBaseException().Message ?? "cancelled";
                    if (error != lastSearchError) Debug.LogWarning("[VRObserver] Search failed: " + error);
                    lastSearchError = error;
                }
            }

            if (search == null && now >= nextSearch)
            {
                nextSearch = now + SearchInterval;
                var port = config.discoveryPort;
                var key = config.pairingKey;
                // Off the main thread: listing network adapters can take a few milliseconds.
                search = Task.Run(() => Discovery.FindAll(port, key, SearchTimeoutMs));
            }

            foreach (var stream in streams) stream.RefreshIdleState();
        }

        void Apply(List<DiscoveredHeadset> found)
        {
            foreach (var headset in found)
            {
                var endpoint = new IPEndPoint(Normalize(headset.Signaling.Address), headset.Signaling.Port);
                var stream = streams.Find(s => s.DiscoveredId == headset.Id) ?? FindByEndpoint(endpoint);
                if (stream != null)
                {
                    stream.Seen(headset.Id, headset.Name, endpoint);
                    continue;
                }
                stream = new HeadsetStream(this, headset.Id, headset.Name);
                stream.Seen(headset.Id, headset.Name, endpoint);
                AddStream(stream);
            }
        }

        void ForgetVanished()
        {
            var now = Time.realtimeSinceStartup;
            foreach (var stream in streams.ToArray())
                if (stream.ManualAddress == null && stream.State != StreamState.Live
                    && now - stream.LastSeen > ForgetAfterSeconds)
                    Drop(stream);
        }

        HeadsetStream FindByEndpoint(IPEndPoint endpoint)
        {
            return streams.Find(s => endpoint.Equals(s.Endpoint));
        }

        /// <summary>
        /// A manual host name only gets an endpoint once resolved. If discovery already lists that
        /// headset, keep one entry, or the two connections would keep replacing each other.
        /// </summary>
        internal bool MergeDuplicate(HeadsetStream manual)
        {
            var other = streams.Find(s => s != manual && s.ManualAddress == null && manual.Endpoint.Equals(s.Endpoint));
            if (other == null) return false;
            other.ManualAddress = manual.ManualAddress;
            Drop(manual);
            return true;
        }

        void AddStream(HeadsetStream stream)
        {
            streams.Add(stream);
            stream.Start();
            Added?.Invoke(stream);
        }

        void Drop(HeadsetStream stream)
        {
            if (!streams.Remove(stream)) return;
            stream.Stop();
            Removed?.Invoke(stream);
        }

        void AddSavedHosts()
        {
            foreach (var saved in config.manualHosts.ToArray()) AddManual(saved);
        }

        /// <summary>This PC's own addresses all count as loopback, so one headset app is not connected twice.</summary>
        internal IPAddress Normalize(IPAddress address)
        {
            return localAddresses.Contains(address) ? IPAddress.Loopback : address;
        }

        void ReadLocalAddresses()
        {
            localAddresses.Clear();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                        if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                            localAddresses.Add(unicast.Address);
                }
            }
            catch (Exception e)
            {
                Debug.Log("[VRObserver] Could not list network interfaces: " + e.Message);
            }
        }

        static bool TryParseAddress(string text, out string host, out int port)
        {
            host = null;
            port = Protocol.SignalingPort;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim();

            var colon = text.IndexOf(':');
            if (colon >= 0)
            {
                if (!int.TryParse(text.Substring(colon + 1), out port) || port < 1 || port > 65535) return false;
                text = text.Substring(0, colon);
            }
            if (text.Length == 0) return false;

            // Something made of digits and dots must be a complete IPv4 address, not a host name.
            if (Array.TrueForAll(text.ToCharArray(), c => c == '.' || (c >= '0' && c <= '9')))
            {
                var parts = text.Split('.');
                if (parts.Length != 4 || !Array.TrueForAll(parts, p => byte.TryParse(p, out _))) return false;
                host = IPAddress.Parse(text).ToString();
                return true;
            }

            if (Uri.CheckHostName(text) != UriHostNameType.Dns) return false;
            host = text;
            return true;
        }

        // Close WebRTC while the engine is still fully alive; doing it only in OnDestroy is too late on quit.
        void OnApplicationQuit() => OnDestroy();

        void OnDestroy()
        {
            foreach (var stream in streams) stream.Stop();
            streams.Clear();
        }
    }
}
