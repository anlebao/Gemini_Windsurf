#!/usr/bin/env python3
"""provision-stub.py — PA-1 test stub mimicking Gateway CellsController PA-2 endpoints.

Endpoints:
  POST /api/v1/cells/announce                    → 202 {fingerprint, provisionState}
  GET  /api/v1/cells/announce/{fp}/status        → {provisionState} — "Pending" for the
                                                   first --pending-polls polls, then "Approved"
  POST /api/v1/cells/announce/{fp}/claim         → bundle JSON once, then 404

Usage: provision-stub.py --port 18777 [--pending-polls 1]
State is in-memory; single test process.
"""
import argparse, json, re
from http.server import BaseHTTPRequestHandler, HTTPServer

PENDING_POLLS = 1
state = {"polls": {}, "claimed": set()}

BUNDLE = {
    "cellCode": "cell-stub-01",
    "cellId": "11111111-1111-1111-1111-111111111111",
    "shopInstanceId": "22222222-2222-2222-2222-222222222222",
    "wgTunnelIp": "10.99.0.11/24",
    "allowedIps": "10.99.0.0/24",
    "hubEndpoint": "34.101.99.143:51820",
    "hubPublicKey": "STUBHUBPUBLICKEYSTUBHUBPUBLICKEYSTUBHUBP=",
    "natsLeafHub": "nats://10.99.0.1:7422",
    "env": {"CELL_ID": "11111111-1111-1111-1111-111111111111",
            "CELL_CODE": "cell-stub-01",
            "SHOP_INSTANCE_ID": "22222222-2222-2222-2222-222222222222"},
    "resticRepository": "gs:vanan-edge-lab-backup:/restic/cell-stub-01",
    "secrets": {"resticPassword": "stub-restic-pw-0123456789",
                "jwtSecretKey": "stub-jwt-secret",
                "saJson": "{\"type\":\"service_account\",\"stub\":true}"},
}


class H(BaseHTTPRequestHandler):
    def _json(self, code, obj):
        body = json.dumps(obj).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *a):
        pass  # quiet — agent log carries the evidence

    def do_POST(self):
        if self.path == "/api/v1/cells/announce":
            n = int(self.headers.get("Content-Length", 0))
            body = json.loads(self.rfile.read(n) or b"{}")
            fp = body.get("fingerprint", "")
            self._json(202, {"fingerprint": fp, "provisionState": "Pending"})
            return
        m = re.match(r"^/api/v1/cells/announce/([^/]+)/claim$", self.path)
        if m:
            fp = m.group(1)
            if fp in state["claimed"]:
                self._json(404, {"error": "already claimed"})
            else:
                state["claimed"].add(fp)
                self._json(200, BUNDLE)
            return
        self._json(404, {"error": "not found"})

    def do_GET(self):
        m = re.match(r"^/api/v1/cells/announce/([^/]+)/status$", self.path)
        if m:
            fp = m.group(1)
            polls = state["polls"].get(fp, 0)
            state["polls"][fp] = polls + 1
            if polls < PENDING_POLLS:
                self._json(200, {"fingerprint": fp, "provisionState": "Pending", "cellCode": None})
            else:
                self._json(200, {"fingerprint": fp, "provisionState": "Approved",
                                 "cellCode": "cell-stub-01"})
            return
        self._json(404, {"error": "not found"})


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=18777)
    ap.add_argument("--pending-polls", type=int, default=1)
    args = ap.parse_args()
    PENDING_POLLS = args.pending_polls
    print(f"[stub] listening :{args.port} (approve after {PENDING_POLLS} status polls)")
    HTTPServer(("127.0.0.1", args.port), H).serve_forever()
