using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VRObserver.App
{
    /// <summary>Minimal AVI 1.0 (MJPEG, one video stream, idx1 index).</summary>
    sealed class AviWriter
    {
        const long MaxBytes = 1900L * 1024 * 1024;

        readonly FileStream file;
        readonly BinaryWriter writer;
        readonly int fps;
        readonly List<uint> offsets = new List<uint>();
        readonly List<uint> sizes = new List<uint>();
        long moviStart;      // position of the 'movi' fourcc
        long moviEnd;        // end of the last complete chunk
        long flagsAt, totalFramesAt, mainBufferAt, rateAt, lengthAt, streamBufferAt;
        int largest;

        public AviWriter(string path, int width, int height, int fps)
        {
            this.fps = fps;
            file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1); // unbuffered: nothing is left pending when the disk fills
            writer = new BinaryWriter(file, Encoding.ASCII);

            Tag("RIFF"); writer.Write(0); Tag("AVI ");
            Tag("LIST"); writer.Write(4 + 64 + 124); Tag("hdrl");

            Tag("avih"); writer.Write(56);
            writer.Write(1000000 / fps);                    // microseconds per frame
            rateAt = file.Position; writer.Write(0);        // max bytes per second
            writer.Write(0);                                // padding granularity
            flagsAt = file.Position; writer.Write(0x10);    // AVIF_HASINDEX
            totalFramesAt = file.Position; writer.Write(0);
            writer.Write(0);                                // initial frames
            writer.Write(1);                                // streams
            mainBufferAt = file.Position; writer.Write(0);
            writer.Write(width);
            writer.Write(height);
            for (var i = 0; i < 4; i++) writer.Write(0);

            Tag("LIST"); writer.Write(4 + 64 + 48); Tag("strl");
            Tag("strh"); writer.Write(56);
            Tag("vids"); Tag("MJPG");
            writer.Write(0);                                // flags
            writer.Write(0);                                // priority and language
            writer.Write(0);                                // initial frames
            writer.Write(1);                                // scale
            writer.Write(fps);                              // rate
            writer.Write(0);                                // start
            lengthAt = file.Position; writer.Write(0);
            streamBufferAt = file.Position; writer.Write(0);
            writer.Write(-1);                               // quality
            writer.Write(0);                                // sample size
            writer.Write((short)0); writer.Write((short)0);
            writer.Write((short)width); writer.Write((short)height);

            Tag("strf"); writer.Write(40);
            writer.Write(40);
            writer.Write(width);
            writer.Write(height);
            writer.Write((short)1);                         // planes
            writer.Write((short)24);                        // bits
            Tag("MJPG");
            writer.Write(width * height * 3);
            for (var i = 0; i < 4; i++) writer.Write(0);

            Tag("LIST"); writer.Write(0);
            moviStart = file.Position;
            Tag("movi");
            moviEnd = file.Position;
        }

        public bool HasRoom(int bytes) =>
            moviEnd + bytes + 9 + (offsets.Count + 1) * 16L + 8 < MaxBytes;

        public void Add(byte[] jpeg)
        {
            var offset = (uint)(moviEnd - moviStart);
            Tag("00dc");
            writer.Write(jpeg.Length);
            writer.Write(jpeg);
            if ((jpeg.Length & 1) != 0) writer.Write((byte)0);
            writer.Flush();
            moviEnd = file.Position;
            offsets.Add(offset);
            sizes.Add((uint)jpeg.Length);
            if (jpeg.Length > largest) largest = jpeg.Length;
        }

        /// <summary>
        /// Writes the index and patches the sizes. If the disk is full, the index is dropped
        /// and the header is still patched (that needs no new space); the error is then thrown.
        /// </summary>
        public void Close()
        {
            IOException failure = null;
            try
            {
                try
                {
                    file.Position = moviEnd;
                    Tag("idx1");
                    writer.Write(offsets.Count * 16);
                    for (var i = 0; i < offsets.Count; i++)
                    {
                        Tag("00dc");
                        writer.Write(0x10);                 // key frame
                        writer.Write(offsets[i]);
                        writer.Write(sizes[i]);
                    }
                    writer.Flush();
                }
                catch (IOException e)
                {
                    failure = e;
                    try { file.SetLength(moviEnd); }
                    catch (IOException) { } // the header can still be patched
                    Patch(flagsAt, 0);
                }

                var end = file.Length;
                Patch(4, (int)(end - 8));
                Patch(moviStart - 4, (int)(moviEnd - moviStart));
                Patch(totalFramesAt, offsets.Count);
                Patch(lengthAt, offsets.Count);
                Patch(mainBufferAt, largest + 8);
                Patch(streamBufferAt, largest + 8);
                Patch(rateAt, (int)System.Math.Min(int.MaxValue, (long)largest * fps));
            }
            finally
            {
                writer.Dispose();
            }
            if (failure != null) throw failure;
        }

        void Patch(long position, int value)
        {
            writer.Flush();
            file.Position = position;
            writer.Write(value);
            writer.Flush();
        }

        void Tag(string fourcc)
        {
            for (var i = 0; i < 4; i++) writer.Write((byte)fourcc[i]);
        }
    }
}
