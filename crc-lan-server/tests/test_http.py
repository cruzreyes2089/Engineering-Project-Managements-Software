"""Real HTTP: waitress serving, two independent client processes' worth of connections racing."""
import socket, threading, json, urllib.request
from datetime import date
from waitress import create_server
from crc import cli
from crc.app import create_app

def call(base, m, u, js=None, tok=None):
    r = urllib.request.Request(base + u, method=m, data=json.dumps(js).encode() if js is not None else None,
        headers={"Content-Type": "application/json", **({"Authorization": "Bearer " + tok} if tok else {})})
    try:
        with urllib.request.urlopen(r) as x: return x.status, json.load(x)
    except urllib.error.HTTPError as e: return e.code, json.load(e)

def test_real_server_two_workstations(tmp_path):
    cli.init_company(str(tmp_path / "d"), "Co", str(tmp_path / "R"), "owner", "Temp-Pass-1234")
    srv = create_server(create_app(str(tmp_path / "d")), host="127.0.0.1", port=0, threads=8)
    base = f"http://127.0.0.1:{srv.effective_port}"; threading.Thread(target=srv.run, daemon=True).start()
    s, r = call(base, "POST", "/api/login", {"username": "owner", "password": "Temp-Pass-1234"}); tok = r["token"]
    assert call(base, "POST", "/api/password", {"old": "Temp-Pass-1234", "new": "Another-Pass-77"}, tok)[0] == 200
    cid = call(base, "POST", "/api/clients", {"CompanyName": "A"}, tok)[1]["ClientID"]
    out = []
    def w(): out.append(call(base, "POST", "/api/proposals", {"ClientID": cid, "ProjectSummary": "x", "ProjectLocationText": "y", "Fee": 1000}, tok))
    ts = [threading.Thread(target=w) for _ in range(24)]; [t.start() for t in ts]; [t.join() for t in ts]
    nums = [b["ProposalNo"] for s, b in out]; assert all(s == 201 for s, b in out) and len(set(nums)) == 24
    srv.close()
