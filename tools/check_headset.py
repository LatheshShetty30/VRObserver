#!/usr/bin/env python3
"""Check that headsets are reachable and speak the VR Observer protocol. Python 3.8+, no packages.

    python tools/check_headset.py                  search this PC and the local network
    python tools/check_headset.py --host 10.0.0.5  one headset by IP address

It finds headsets, joins each one, checks every signature and prints the video offer. It stops
before any video flows. Joining replaces the observer that is connected, which then reconnects,
so close the observer first. The pairing key is read from the observer app's settings on
Windows; elsewhere set VROBS_KEY or pass --key.
"""
import argparse, base64, hashlib, hmac, json, os, pathlib, socket, struct, sys, time

DISCOVERY_PORT, SIGNALING_PORT, PORT_RANGE = 47810, 47830, 8


def saved_key():
    file = pathlib.Path.home() / "AppData/LocalLow/VRObserver/VR Observer/observer.json"
    return json.loads(file.read_text(encoding="utf-8-sig"))["pairingKey"] if file.exists() else ""


def b64_hmac(key, text):
    return base64.b64encode(hmac.new(key.encode(), text.encode(), hashlib.sha256).digest()).decode()


def new_nonce():
    return base64.b64encode(os.urandom(16)).decode()


def discover(key, port, seconds=2.0):
    udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    udp.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
    udp.bind(("", 0))
    nonce = new_nonce()
    for target in ("127.0.0.1", "255.255.255.255"):
        for offset in range(PORT_RANGE):
            try:
                udp.sendto(("VROBS?1:" + nonce).encode(), (target, port + offset))
            except OSError:
                pass
    found, wrong_key, end = {}, set(), time.time() + seconds
    while time.time() < end:
        udp.settimeout(max(0.05, end - time.time()))
        try:
            data, sender = udp.recvfrom(512)
        except socket.timeout:
            break
        except OSError:  # Windows reports "port unreachable" from empty ports here
            continue
        text = data.decode("ascii", "replace")
        if not text.startswith("VROBS!1:"):
            continue
        parts = text[8:].split(":")
        if len(parts) != 4:
            continue
        tcp_port, device, name, proof = parts
        if proof != b64_hmac(key, "\n".join(["discovery", nonce, tcp_port, device, name])):
            wrong_key.add(sender[0])
            continue
        if device not in found or sender[0].startswith("127."):
            found[device] = (base64.b64decode(name).decode("utf-8", "replace"), sender[0], int(tcp_port))
    for address in wrong_key:
        print("FAIL  %s answered with a different pairing key" % address)
    return list(found.values())


def read_message(sock):
    def exactly(count):
        data = b""
        while len(data) < count:
            chunk = sock.recv(count - len(data))
            if not chunk:
                raise ConnectionError("the headset closed the connection (wrong key?)")
            data += chunk
        return data

    length = struct.unpack(">I", exactly(4))[0]
    if not 0 < length <= 65536:
        raise ConnectionError("bad message length %d" % length)
    return json.loads(exactly(length).decode("utf-8"))


def signature(key, sender_nonce, viewer_nonce, direction, sequence, message):
    fields = [sender_nonce, viewer_nonce, direction, str(sequence), message.get("type") or "",
              message.get("data") or "", message.get("mid") or "", str(message.get("mLine", 0))]
    # Lengths are counted in UTF-16 units, as C# strings are.
    return b64_hmac(key, "".join("%d:%s" % (len(f.encode("utf-16-le")) // 2, f) for f in fields))


def check(key, host, port):
    with socket.create_connection((host, port), timeout=5) as sock:
        hello = read_message(sock)
        if hello.get("type") != "hello" or not hello.get("nonce"):
            raise ConnectionError("expected hello, got %r" % hello.get("type"))
        print("ok    hello")

        sender_nonce, viewer_nonce = hello["nonce"], new_nonce()
        join = {"type": "join", "nonce": viewer_nonce, "data": "", "mid": "", "mLine": 0}
        join["mac"] = signature(key, sender_nonce, viewer_nonce, "V", 0, join)
        body = json.dumps(join).encode()
        sock.sendall(struct.pack(">I", len(body)) + body)
        print("ok    join sent")

        sequence = 0
        while True:
            message = read_message(sock)
            expected = signature(key, sender_nonce, viewer_nonce, "S", sequence, message)
            if not hmac.compare_digest(expected, message.get("mac") or ""):
                raise ConnectionError("bad signature on %r" % message.get("type"))
            sequence += 1
            print("ok    %s, signature verified" % message["type"])
            if message["type"] == "offer":
                codecs = [line.split(" ", 1)[1].split("/")[0] for line in message["data"].splitlines()
                          if line.startswith("a=rtpmap:")]
                video = [c for c in dict.fromkeys(codecs) if c not in ("rtx", "red", "ulpfec", "flexfec-03")]
                print("ok    offered video codecs: " + ", ".join(video))
                return


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--host", help="skip discovery and connect to this address")
    parser.add_argument("--port", type=int, default=SIGNALING_PORT, help="signaling port used with --host")
    parser.add_argument("--discovery-port", type=int, default=DISCOVERY_PORT)
    parser.add_argument("--key", default=os.environ.get("VROBS_KEY") or saved_key())
    args = parser.parse_args()
    if not args.key:
        sys.exit("No pairing key. Run the observer once, set VROBS_KEY or pass --key.")

    headsets = [(args.host, args.host, args.port)] if args.host else discover(args.key, args.discovery_port)
    if not headsets:
        sys.exit("FAIL  no headset answered. Is the game running, on the same network, with the same key?")

    failures = 0
    for name, host, port in headsets:
        print("\n%s  %s:%d" % (name, host, port))
        try:
            check(args.key, host, port)
        except (OSError, ValueError) as error:
            print("FAIL  %s" % error)
            failures += 1
    sys.exit(1 if failures else 0)


if __name__ == "__main__":
    main()
