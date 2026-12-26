namespace VRObserver
{
    /// <summary>Constants shared by the headset (sender) and the observer.</summary>
    public static class Protocol
    {
        /// <summary>Headsets bind the first free UDP port in [DiscoveryPort, DiscoveryPort + PortRange).</summary>
        public const int DiscoveryPort = 47810;
        /// <summary>Headsets listen on the first free TCP port in [SignalingPort, SignalingPort + PortRange).</summary>
        public const int SignalingPort = 47830;
        public const int PortRange = 8;

        // Message types used in SignalMessage.type, besides hello/join/offer/answer/ice.
        /// <summary>Observer to headset. data is QualityHigh or QualityLow.</summary>
        public const string Quality = "quality";
        public const string QualityHigh = "high";
        public const string QualityLow = "low";
    }
}
