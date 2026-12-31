"""SignalR JSON protocol over authenticated long polling, isolated loopback harness only."""
from contextlib import contextmanager
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
import threading
import time
import urllib.parse
import urllib.request


@contextmanager
def metric_receiver(reader):
    # Aspire CLI archives omit metrics. Inspect names on the OTLP wire without saving payloads.
    received = threading.Event()
    leaked = threading.Event()

    class Receiver(BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def do_POST(self):
            self.connection.settimeout(5)
            size = int(self.headers.get("Content-Length", "0"))
            if not 0 < size <= 4_194_304:
                self.send_error(413)
                return
            payload = self.rfile.read(size)
            if reader.encode() in payload:
                leaked.set()
            if self.path == "/v1/metrics" and b"brewiot.device.reports" in payload and b"brewiot.device.lag" in payload:
                received.set()
            self.send_response(200)
            self.send_header("Content-Type", "application/x-protobuf")
            self.send_header("Content-Length", "0")
            self.end_headers()

    with HTTPServer(("127.0.0.1", 0), Receiver) as receiver:
        thread = threading.Thread(target=receiver.serve_forever)
        thread.start()
        try:
            yield receiver.server_port, received
        finally:
            receiver.shutdown()
            thread.join()
            if leaked.is_set():
                raise RuntimeError("Reader credential appeared in metrics")


class Monitor:
    def __init__(self, api, reader, device):
        self.base = api + "/api/v1/"
        self.headers = {"Authorization": "Bearer " + reader}
        self.device = device
        negotiation = json.loads(self.request("live/negotiate?negotiateVersion=1", "POST", b""))
        self.path = "live?" + urllib.parse.urlencode({"id": negotiation["connectionToken"]})
        self.request(self.path)
        self.send({"protocol": "json", "version": 1})
        assert self.request(self.path).startswith(b"{}\x1e")
        self.send({"type": 4, "invocationId": "1", "target": "Watch", "arguments": [device]})

    def request(self, path, method="GET", data=None):
        req = urllib.request.Request(self.base + path, data, self.headers, method=method)
        with urllib.request.urlopen(req, timeout=12) as response:
            return response.read()

    def send(self, value):
        self.request(self.path, "POST", (json.dumps(value) + "\x1e").encode())

    def snapshot(self, ready):
        deadline = time.monotonic() + 20
        while time.monotonic() < deadline:
            for packet in self.request(self.path).split(b"\x1e"):
                if not packet:
                    continue
                frame = json.loads(packet)
                if frame["type"] == 2 and ready(frame["item"]):
                    assert frame["item"]["deviceId"] == self.device
                    return frame["item"]
                if frame["type"] in (3, 7):
                    raise RuntimeError("Live stream closed unexpectedly")
        raise RuntimeError("Expected live device snapshot missing")

    def verify_history(self, snapshot):
        from datetime import datetime, timedelta
        sample = datetime.fromisoformat(snapshot["latest"]["sampledUtc"][:19])
        period = urllib.parse.urlencode({"from": (sample - timedelta(minutes=1)).isoformat() + "Z",
                                         "to": (sample + timedelta(minutes=1)).isoformat() + "Z"})
        device = "devices/" + self.device
        samples = json.loads(self.request(device + "/readings?" + period))
        assert len(samples) == 1 and samples[0]["liquidC"] == 19
        buckets = json.loads(self.request(device + "/buckets?" + period + "&minutes=5"))
        assert len(buckets) == 1 and buckets[0]["meanC"] == 19
        events = json.loads(self.request("jobs/" + snapshot["activeJobId"] + "/events"))
        assert len(events) == 1 and events[0]["eventType"] == "started"

    def close(self):
        self.request(self.path, "DELETE")
