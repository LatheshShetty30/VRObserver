using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace VRObserver
{
    /// <summary>A headset that answered a discovery query.</summary>
    public sealed class DiscoveredHeadset
    {
        public string Id;
        public string Name;
        public IPEndPoint Signaling;
    }

    /// <summary>
    /// The observer broadcasts a query and every headset replies directly to it.
    /// Query:  VROBS?1:nonce
    /// Reply:  VROBS!1:tcpPort:deviceId:base64(name):proof
    /// </summary>
    public static class Discovery
    {
        const string QueryPrefix = "VROBS?1:";
        const string ReplyPrefix = "VROBS!1:";

        /// <summary>
        /// Headset side. Binds the first free discovery port. Dispose the client to stop.
        /// Throws SocketException if every port in the range is taken.
        /// </summary>
        public static UdpClient StartResponder(int discoveryPort, int signalingPort, string deviceId, string name, string key)
        {
            var udp = BindFirstFree(discoveryPort);
            var encodedName = Convert.ToBase64String(Encoding.UTF8.GetBytes(Trim(name, 48)));
            Task.Run(async () =>
            {
                while (true)
                {
                    try
                    {
                        var request = await udp.ReceiveAsync();
                        var query = Encoding.ASCII.GetString(request.Buffer);
                        if (query.Length > 64 || !query.StartsWith(QueryPrefix)) continue;
                        var nonce = query.Substring(QueryPrefix.Length);
                        var reply = Encoding.ASCII.GetBytes(ReplyPrefix + signalingPort + ":" + deviceId + ":"
                            + encodedName + ":" + Proof(key, nonce, signalingPort, deviceId, encodedName));
                        await udp.SendAsync(reply, reply.Length, request.RemoteEndPoint);
                    }
                    catch (ObjectDisposedException) { return; }
                    catch (SocketException) { await Task.Delay(500); } // peer went away, or Wi-Fi dropped
                }
            });
            return udp;
        }

        static UdpClient BindFirstFree(int basePort)
        {
            for (var i = 0; ; i++)
            {
                try
                {
                    var udp = new UdpClient(AddressFamily.InterNetwork);
                    try
                    {
                        udp.Client.ExclusiveAddressUse = true;
                        udp.Client.Bind(new IPEndPoint(IPAddress.Any, basePort + i));
                        return udp;
                    }
                    catch { udp.Dispose(); throw; }
                }
                catch (SocketException) when (i + 1 < Protocol.PortRange) { }
            }
        }

        /// <summary>Observer side. Collects every headset that answers within the timeout.</summary>
        public static async Task<List<DiscoveredHeadset>> FindAll(int discoveryPort, string key, int timeoutMs)
        {
            var found = new Dictionary<string, DiscoveredHeadset>();
            using (var udp = new UdpClient(0, AddressFamily.InterNetwork))
            {
                udp.EnableBroadcast = true;
                var nonce = SignalConnection.NewNonce();
                var query = Encoding.ASCII.GetBytes(QueryPrefix + nonce);
                var targets = new List<IPAddress>(Targets());
                void SendQuery()
                {
                    foreach (var target in targets)
                        for (var i = 0; i < Protocol.PortRange; i++)
                        {
                            try { udp.Send(query, query.Length, new IPEndPoint(target, discoveryPort + i)); }
                            catch (SocketException) { }
                            catch (ObjectDisposedException) { return; }
                        }
                }

                SendQuery();
                // Wi-Fi drops broadcasts, especially to power-saving headsets, so ask twice.
                var repeat = Task.Delay(Math.Min(400, timeoutMs / 2)).ContinueWith(_ => SendQuery());

                var timeout = Task.Delay(timeoutMs);
                while (true)
                {
                    try
                    {
                        var receive = udp.ReceiveAsync();
                        if (await Task.WhenAny(receive, timeout) == timeout)
                        {
                            // Disposing the socket faults the pending receive; observe it.
                            _ = receive.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                            break;
                        }
                        var response = await receive;
                        var headset = Parse(response.Buffer, response.RemoteEndPoint.Address, nonce, key);
                        if (headset == null) continue;
                        // A headset on this PC answers on loopback and on the LAN address; keep loopback.
                        if (!found.ContainsKey(headset.Id) || IPAddress.IsLoopback(headset.Signaling.Address))
                            found[headset.Id] = headset;
                    }
                    catch (SocketException) { }
                }
            }
            return new List<DiscoveredHeadset>(found.Values);
        }

        static DiscoveredHeadset Parse(byte[] buffer, IPAddress from, string nonce, string key)
        {
            var text = Encoding.ASCII.GetString(buffer);
            if (text.Length > 256 || !text.StartsWith(ReplyPrefix)) return null;
            var parts = text.Substring(ReplyPrefix.Length).Split(':');
            if (parts.Length != 4 || !int.TryParse(parts[0], out var port) || port <= 0 || port > 65535) return null;
            if (parts[3] != Proof(key, nonce, port, parts[1], parts[2])) return null;
            try
            {
                return new DiscoveredHeadset
                {
                    Id = parts[1],
                    Name = Encoding.UTF8.GetString(Convert.FromBase64String(parts[2])),
                    Signaling = new IPEndPoint(from, port)
                };
            }
            catch (FormatException) { return null; }
        }

        static string Trim(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "Headset";
            return text.Length <= max ? text : text.Substring(0, max);
        }

        static string Proof(string key, string nonce, int port, string id, string name)
        {
            using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key)))
                return Convert.ToBase64String(hmac.ComputeHash(
                    Encoding.UTF8.GetBytes("discovery\n" + nonce + "\n" + port + "\n" + id + "\n" + name)));
        }

        static IEnumerable<IPAddress> Targets()
        {
            // Loopback covers a headset app (or simulator) running on the observer PC.
            var targets = new List<IPAddress> { IPAddress.Loopback, IPAddress.Broadcast };
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var ip = unicast.Address.GetAddressBytes();
                        var mask = unicast.IPv4Mask?.GetAddressBytes();
                        if (mask == null || mask.Length != 4) continue;
                        for (var i = 0; i < 4; i++) ip[i] |= (byte)~mask[i];
                        targets.Add(new IPAddress(ip));
                    }
                }
            }
            catch (Exception e)
            {
                Debug.Log("[VRObserver] Could not list network interfaces: " + e.Message);
            }
            return targets;
        }
    }
}
