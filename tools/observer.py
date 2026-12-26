#!/usr/bin/env python3
"""A small VR Observer without Unity: watch, record and screenshot headsets.

    pip install -r tools/requirements.txt
    python tools/observer.py                  search, then one window per headset
    python tools/observer.py --host 10.0.0.5  one headset by IP address

In a video window: R starts or stops recording all headsets, S saves a screenshot, Q quits.
The pairing key is found as in check_headset.py (saved observer settings, VROBS_KEY or --key).
"""
import argparse, asyncio, json, os, pathlib, re, struct, sys, time
from concurrent.futures import ThreadPoolExecutor
from fractions import Fraction

import av
import cv2
from aiortc import RTCConfiguration, RTCPeerConnection, RTCRtpReceiver, RTCSessionDescription
from aiortc.sdp import candidate_from_sdp

from check_headset import DISCOVERY_PORT, SIGNALING_PORT, discover, new_nonce, saved_key, signature


class Recorder:
    """H.264 .mp4 with real frame times, so a slow network does not speed the video up."""

    def __init__(self, path, width, height):
        self.path, self.start, self.last = path, time.monotonic(), -1
        self.file = av.open(str(path), "w")
        self.stream = self.file.add_stream("libx264", rate=30, options={"preset": "ultrafast", "crf": "23"})
        codec = self.stream.codec_context
        codec.width, codec.height, codec.pix_fmt = width, height, "yuv420p"
        codec.time_base = Fraction(1, 1000)
        self.width, self.height = width, height
        self.worker = ThreadPoolExecutor(1)  # encoding must not hold up receiving
        self.frames = 0

    def write(self, image):
        milliseconds = int((time.monotonic() - self.start) * 1000)
        self.worker.submit(self.encode, image, milliseconds)

    def encode(self, image, milliseconds):
        frame = av.VideoFrame.from_ndarray(image, format="bgr24").reformat(
            width=self.width, height=self.height, format="yuv420p")
        self.last = max(self.last + 1, milliseconds)
        self.frames += 1
        frame.pts, frame.time_base = self.last, Fraction(1, 1000)
        for packet in self.stream.encode(frame):
            self.file.mux(packet)

    def close(self):
        self.worker.shutdown()
        for packet in self.stream.encode():
            self.file.mux(packet)
        self.file.close()


class Headset:
    def __init__(self, key, name, host, port, folder):
        self.key, self.name, self.host, self.port, self.folder = key, name, host, port, folder
        self.image = None
        self.recorder = None

    def file_name(self, extension):
        safe = re.sub(r"[^\w\- ]", "_", self.name)
        self.folder.mkdir(parents=True, exist_ok=True)
        return self.folder / ("%s_%s%s" % (safe, time.strftime("%Y%m%d_%H%M%S"), extension))

    def toggle_recording(self):
        if self.recorder:
            self.stop_recording()
        elif self.image is not None:
            height, width = self.image.shape[:2]
            self.recorder = Recorder(self.file_name(".mp4"), width & ~1, height & ~1)
            print("%s: recording" % self.name)

    def stop_recording(self):
        if self.recorder:
            self.recorder.close()
            print("%s: saved %s (%d frames)" % (self.name, self.recorder.path, self.recorder.frames))
            self.recorder = None

    def screenshot(self):
        if self.image is not None:
            path = self.file_name(".png")
            cv2.imencode(".png", self.image)[1].tofile(str(path))  # works with non-ASCII folders
            print("%s: saved %s" % (self.name, path))

    async def run(self):
        """Connect, and reconnect with a growing delay for as long as the program runs."""
        delay = 1
        while True:
            try:
                await self.session()
            except (OSError, asyncio.TimeoutError, asyncio.IncompleteReadError, ValueError) as error:
                print("%s: %s" % (self.name, str(error) or type(error).__name__))
            delay = 1 if self.image is not None else min(8, delay * 2)
            self.image = None
            await asyncio.sleep(delay)

    async def session(self):
        reader, writer = await asyncio.wait_for(asyncio.open_connection(self.host, self.port), 4)
        peer = RTCPeerConnection(RTCConfiguration(iceServers=[]))  # local network only
        nonces = {"headset": "", "mine": new_nonce()}
        sent = received = 0
        video = None

        def send(kind, data="", nonce=""):
            nonlocal sent
            message = {"type": kind, "nonce": nonce, "data": data, "mid": "", "mLine": 0}
            message["mac"] = signature(self.key, nonces["headset"], nonces["mine"], "V", sent, message)
            sent += 1
            body = json.dumps(message).encode()
            writer.write(struct.pack(">I", len(body)) + body)

        async def read():
            length = struct.unpack(">I", await reader.readexactly(4))[0]
            if not 0 < length <= 65536:
                raise ValueError("bad message length")
            return json.loads(await reader.readexactly(length))

        async def show(track):
            while True:
                frame = await asyncio.wait_for(track.recv(), 10)
                self.image = frame.to_ndarray(format="bgr24")
                if self.recorder:
                    self.recorder.write(self.image)

        @peer.on("track")
        def on_track(track):
            nonlocal video
            video = asyncio.ensure_future(show(track))
            # A stalled or ended video closes the socket, which ends this session.
            video.add_done_callback(lambda _: writer.close())

        try:
            hello = await asyncio.wait_for(read(), 5)
            if hello.get("type") != "hello":
                raise ValueError("this is not a VR Observer headset")
            nonces["headset"] = hello["nonce"]
            send("join", nonce=nonces["mine"])
            while True:
                message = await read()
                expected = signature(self.key, nonces["headset"], nonces["mine"], "S", received, message)
                if message.get("mac") != expected:
                    raise ValueError("bad signature (different pairing key?)")
                received += 1
                if message["type"] == "offer":
                    await peer.setRemoteDescription(RTCSessionDescription(message["data"], "offer"))
                    # Ask for VP8: aiortc received it far more smoothly than the other codecs.
                    vp8 = [c for c in RTCRtpReceiver.getCapabilities("video").codecs
                           if c.mimeType.lower() in ("video/vp8", "video/rtx")]
                    for transceiver in peer.getTransceivers():
                        transceiver.setCodecPreferences(vp8)
                    await peer.setLocalDescription(await peer.createAnswer())  # includes our candidates
                    send("answer", peer.localDescription.sdp)
                    send("quality", "high")
                elif message["type"] == "ice" and message["data"]:
                    candidate = candidate_from_sdp(message["data"].split(":", 1)[1])
                    candidate.sdpMid, candidate.sdpMLineIndex = message["mid"], message["mLine"]
                    await peer.addIceCandidate(candidate)
        finally:
            if video:
                video.cancel()
            writer.close()
            await peer.close()


async def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--host", help="skip discovery and connect to this address")
    parser.add_argument("--port", type=int, default=SIGNALING_PORT)
    parser.add_argument("--key", default=os.environ.get("VROBS_KEY") or saved_key())
    parser.add_argument("--out", type=pathlib.Path, default=pathlib.Path.home() / "Videos" / "VRObserver")
    parser.add_argument("--auto", type=float, metavar="SECONDS",
                        help="no windows: record for this long, take a screenshot, quit")
    args = parser.parse_args()
    if not args.key:
        sys.exit("No pairing key. Run the Unity observer once, set VROBS_KEY or pass --key.")

    found = [(args.host, args.host, args.port)] if args.host else discover(args.key, DISCOVERY_PORT)
    if not found:
        sys.exit("No headset answered. Run tools/check_headset.py, or use --host.")
    headsets = [Headset(args.key, name, host, port, args.out) for name, host, port in found]
    tasks = [asyncio.ensure_future(h.run()) for h in headsets]

    try:
        if args.auto:
            for _ in range(200):  # up to 20 s for the first pictures
                if all(h.image is not None for h in headsets):
                    break
                await asyncio.sleep(0.1)
            await asyncio.sleep(3)  # let full quality arrive
            for h in headsets:
                h.toggle_recording()
            await asyncio.sleep(args.auto)
            for h in headsets:
                h.screenshot()
                print("%s: %s" % (h.name, "no video" if h.image is None
                                  else "%d x %d" % (h.image.shape[1], h.image.shape[0])))
            if any(h.image is None for h in headsets):
                sys.exit(1)
            return

        titles = ["%s (%s)" % (h.name, h.host) for h in headsets]
        shown = set()
        while True:
            for h, title in zip(headsets, titles):
                if h.image is None:
                    continue
                if title not in shown:
                    cv2.namedWindow(title, cv2.WINDOW_NORMAL)
                    cv2.resizeWindow(title, 960, 540)
                    shown.add(title)
                picture = h.image
                if h.recorder:
                    picture = picture.copy()  # the marker must not end up in the file
                    cv2.putText(picture, "REC", (20, 50), cv2.FONT_HERSHEY_SIMPLEX, 1.4, (0, 0, 255), 3)
                cv2.imshow(title, picture)
            key = cv2.waitKey(1) & 0xFF
            if key == ord("q"):
                return
            if key == ord("r"):
                # All start together or all stop together.
                stop = any(h.recorder for h in headsets)
                for h in headsets:
                    h.stop_recording() if stop else h.toggle_recording()
            if key == ord("s"):
                for h in headsets:
                    h.screenshot()
            await asyncio.sleep(0.01)
    finally:
        for h in headsets:
            h.stop_recording()
        for task in tasks:
            task.cancel()
        await asyncio.gather(*tasks, return_exceptions=True)
        cv2.destroyAllWindows()


if __name__ == "__main__":
    try:
        asyncio.run(main())
    except KeyboardInterrupt:
        pass
