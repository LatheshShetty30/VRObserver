using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRObserver.App
{
    public enum StreamState { Connecting, Live, Reconnecting, Offline }

    /// <summary>One headset. All members are used on the Unity main thread only.</summary>
    public interface IStreamSource
    {
        string Id { get; }
        string DisplayName { get; }
        /// <summary>"ip:port" of the headset's signaling endpoint.</summary>
        string Address { get; }
        StreamState State { get; }
        /// <summary>Latest decoded picture, or null while there is no video. The object may change; re-read it every frame.</summary>
        Texture Texture { get; }
        int Width { get; }
        int Height { get; }
        float Fps { get; }
        float Kbps { get; }
        /// <summary>Asks the headset for full resolution and bitrate (focused or recording) instead of the grid preview.</summary>
        bool HighQuality { get; set; }
    }

    public interface IStreamHub
    {
        IReadOnlyList<IStreamSource> Streams { get; }
        event Action<IStreamSource> Added;
        event Action<IStreamSource> Removed;
        bool Searching { get; }
        /// <summary>Search the network now. Also runs periodically on its own.</summary>
        void Refresh();
        /// <summary>Add a headset by "ip" or "ip:port" for networks that block broadcasts. Returns false if the text is invalid.</summary>
        bool AddManual(string address);
        /// <summary>Disconnect and forget a headset (and its manual address). It may be rediscovered by a later search.</summary>
        void Remove(string id);
        /// <summary>Drop every connection and search again, for example after the pairing key changed.</summary>
        void Restart();
    }

    public interface ICaptureService
    {
        bool IsRecording(string streamId);
        int RecordingCount { get; }
        /// <summary>Returns false and sets error if recording could not start.</summary>
        bool StartRecording(IStreamSource source, out string error);
        /// <summary>Finishes the file. Safe to call if not recording.</summary>
        void StopRecording(string streamId);
        void StopAll();
        TimeSpan Elapsed(string streamId);
        /// <summary>Saves a PNG. The callback runs on the main thread with (path, null) or (null, error).</summary>
        void Screenshot(IStreamSource source, Action<string, string> done);
        /// <summary>Raised on the main thread with a user-readable message, e.g. a saved file or a failure.</summary>
        event Action<string> Notice;
    }
}
