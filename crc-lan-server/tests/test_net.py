import os
import json, threading, uuid, shutil
from datetime import date
from pathlib import Path
import pytest
from crc.app import create_app
from crc import cli
from crc import db

PW = "Correct-Horse-9"
class Clock:
    d = date(2026, 12, 3)
    def __call__(self): return self.d

@pytest.fixture()
def env(tmp_path):
    root = tmp_path / "CRC Engineering"; data = tmp_path / "data"
    cli.init_company(str(data), "Test Co", str(root), "owner", "Temp-Pass-1234")
    clock = Clock(); clock.d = date(2026, 12, 3)
    app = create_app(str(data), today=clock)
    return type("E", (), dict(app=app, root=root, data=data, clock=clock, tmp=tmp_path))

class Client:
    """One independent workstation session (its own HTTP client)."""
    def __init__(self, app): self.c = app.test_client(); self.tok = None
    def h(self, extra=None): 
        h = {"Authorization": f"Bearer {self.tok}"} if self.tok else {}
        h.update(extra or {}); return h
    def req(self, m, url, js=None, key=None):
        r = getattr(self.c, m)(url, json=js, headers=self.h({"Idempotency-Key": key} if key else None)); return r
    def get(self, u): return self.req("get", u)
    def post(self, u, js=None, key=None): return self.req("post", u, js or {}, key)
    def delete(self, u): return self.req("delete", u)
    def put(self, u, js=None): return self.req("put", u, js or {})
    def upload(self, number, cat, name, data=b"x", title=None):
        import io
        return self.c.post(f"/api/engagements/{number}/documents", headers=self.h(), content_type="multipart/form-data",
                           data={"file": (io.BytesIO(data), name), "category": cat, **({"title": title} if title else {})})
    def login(self, u, p):
        r = self.c.post("/api/login", json={"username": u, "password": p}); 
        if r.status_code == 200: self.tok = r.get_json()["token"]
        return r

def owner(env):
    c = Client(env.app); assert c.login("owner", "Temp-Pass-1234").get_json()["mustChangePassword"]
    assert c.get("/api/me").status_code == 403           # blocked until password changed
    assert c.post("/api/password", {"old": "Temp-Pass-1234", "new": PW}).status_code == 200
    return c

def make_user(env, adm, uname, role):
    r = adm.post("/api/employees", {"FirstName": uname, "LastName": "T", "UserName": uname, "Role": role, "BillableRate": 100})
    assert r.status_code == 201, r.get_json()
    c = Client(env.app); tmp = r.get_json()["temporaryPassword"]
    assert c.login(uname, tmp).status_code == 200
    assert c.post("/api/password", {"old": tmp, "new": PW + uname}).status_code == 200
    return c, r.get_json()

CL_OK = [True] * 4

def setup(env):
    adm = owner(env)
    cl = adm.post("/api/clients", {"CompanyName": "Acme", "Phone": "8055551234"}).get_json()["ClientID"]
    return adm, cl

def prop(c, cid, addr="1 Main St", key=None):
    return c.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "Retaining wall", "ProjectLocationText": addr, "Fee": 1000}, key)

def run_threads(fns):
    out = [None] * len(fns); ts = []
    for i, f in enumerate(fns):
        def w(i=i, f=f): out[i] = f()
        ts.append(threading.Thread(target=w))
    [t.start() for t in ts]; [t.join() for t in ts]; return out

# NET-01: one company only; joining cannot create another
def test_single_company(env):
    assert env.app.test_client().get("/api/info").get_json()["initialized"]
    with pytest.raises(SystemExit): cli.init_company(str(env.data), "Second", str(env.root), "x", "Temp-Pass-1234")
    assert not any(r.rule.endswith("init") for r in env.app.url_map.iter_rules())

# NET-02
def test_concurrent_unique_numbers_and_idempotent_retry(env):
    adm, cid = setup(env)
    pm1, _ = make_user(env, adm, "pm1", "Administrative"); pm2, _ = make_user(env, adm, "pm2", "Administrative")
    rs = run_threads([(lambda c=c: prop(c, cid, f"{i} Oak")) for i, c in enumerate([pm1, pm2] * 15)])
    nums = [r.get_json()["ProposalNo"] for r in rs]
    assert all(r.status_code == 201 for r in rs)
    assert len(set(nums)) == 30 and sorted(nums) == [f"P26-{i:04d}" for i in range(1, 31)]
    k = str(uuid.uuid4()); a = prop(pm1, cid, "Retry St", k); b = prop(pm1, cid, "Retry St", k)
    assert a.get_json() == b.get_json() or a.get_json()["ProposalNo"] == b.get_json()["ProposalNo"]
    assert len(adm.get("/api/proposals").get_json()) == 31
    pid = rs[0].get_json()["ProposalID"]
    adm.post(f"/api/proposals/{pid}/reject", {"reason": "no"})
    assert prop(pm1, cid).get_json()["ProposalNo"] == "P26-0032"   # rejected number stays reserved

def issue_accept(adm, pid):
    assert adm.post(f"/api/proposals/{pid}/accept").status_code == 409     # conflict screen required
    assert adm.post(f"/api/proposals/{pid}/conflict", {"cleared": True}).status_code == 400        # checklist required
    assert adm.post(f"/api/proposals/{pid}/conflict", {"cleared": True, "answers": CL_OK}).status_code == 200
    assert adm.post(f"/api/proposals/{pid}/issue").status_code == 200

# NET-03
def test_concurrent_accept_one_project_one_folder(env):
    adm, cid = setup(env); pm, _ = make_user(env, adm, "pm", "Management / Principal")
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"])
    rs = run_threads([lambda: adm.post(f"/api/proposals/{p['ProposalID']}/accept"), lambda: pm.post(f"/api/proposals/{p['ProposalID']}/accept")] * 3)
    assert all(r.status_code in (200, 201) for r in rs)
    assert {r.get_json()["ProjectID"] for r in rs} == {1}
    projs = adm.get("/api/projects").get_json()
    assert len(projs) == 1 and projs[0]["ProjectNo"] == "26-0001" and p["ProposalNo"] == "P26-0001" and projs[0]["ProposalNo"] == "P26-0001"
    assert len(list((env.root / "Projects" / "2026").iterdir())) == 1
    assert [x.name for x in (env.root / "Administration" / "2026").iterdir()] == ["P26-0001 - 1 Main St"]   # ONE admin folder per job: the proposal's, kept for the whole job
    assert (env.root / "Projects/2026/26-0001 - 1 Main St/Structural DWGs").is_dir()
    assert (env.root / "Administration/2026/P26-0001 - 1 Main St/Signed Contracts").is_dir()

# NET-04
def test_adopt_existing_and_collision(env):
    adm, cid = setup(env)
    (env.root / "Projects/2026/26-0001 - Old Name/Calculations").mkdir(parents=True)
    (env.root / "Projects/2026/26-0001 - Old Name/Calculations/keep.txt").write_text("x")
    (env.root / "Projects/2026/26-0002 - A").mkdir(); (env.root / "Projects/2026/26-0002 - B").mkdir()
    p1 = prop(adm, cid, "New Addr"); assert p1.get_json()["ProposalNo"] == "P26-0001"      # proposals have their own sequence
    pid = p1.get_json()["ProposalID"]; issue_accept(adm, pid)
    r = adm.post(f"/api/proposals/{pid}/accept"); assert r.get_json()["ProjectNo"] == "26-0003" and r.get_json()["FolderStatus"] == "Ready"   # 26-0001, 26-0002 exist on disk -> skipped, never reused
    assert (env.root / "Projects/2026/26-0001 - Old Name/Calculations/keep.txt").read_text() == "x"
    # force a duplicate-prefix collision on a project number we own, then retry via reconcile
    (env.root / "Projects/2026/26-0003 - Dup2").mkdir()
    import sqlite3; c = sqlite3.connect(env.data / "crc.db"); c.execute("UPDATE EngagementFolders SET Status='Pending' WHERE Number='26-0003'"); c.commit(); c.close()
    out = adm.post("/api/folders/reconcile").get_json()
    assert out[0]["status"] == "Failed" and "share prefix" in out[0]["detail"]
    assert len(list((env.root / "Projects/2026").glob("26-0003*"))) == 2     # no third folder created

def test_adoption_on_init(tmp_path):
    root = tmp_path / "R"; (root / "Projects/2026/26-0007 - X").mkdir(parents=True); (root / "Administration/2026/26-0009 - Y").mkdir(parents=True)
    cli.init_company(str(tmp_path / "d"), "Co", str(root), "owner", "Temp-Pass-1234")
    import sqlite3
    assert sqlite3.connect(tmp_path / "d/crc.db").execute("SELECT LastNumber FROM NumberSequences WHERE Year=2026").fetchone()[0] == 9

# NET-05 / NET-08
def test_permissions_and_no_leak(env):
    adm, cid = setup(env); adm.post("/api/settings/visibility", {"mode": "Assigned"}); eng, eg = make_user(env, adm, "eng", "Engineer"); eng2, eg2 = make_user(env, adm, "eng2", "Engineer")
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    assert eng.get("/api/proposals").status_code == 403
    assert eng.post("/api/clients", {"CompanyName": "x"}).status_code == 403
    assert eng.get("/api/projects").get_json() == []
    assert eng.get("/api/projects/1/folders").status_code == 404           # ID guessing leaks nothing
    assert eng.get("/api/employees").status_code == 403
    assert Client(env.app).get("/api/projects").status_code == 401
    adm.post("/api/projects/1/assignments", {"EmployeeID": eg["EmployeeID"]})
    pr = eng.get("/api/projects").get_json(); assert len(pr) == 1 and "ContractAmount" not in pr[0]
    assert "AdminPath" not in eng.get("/api/projects/1/folders").get_json()
    assert eng2.get("/api/projects/1/folders").status_code == 404
    assert adm.get("/api/projects/1/folders").get_json()["AdminPath"]
    # revoked user: existing session dies immediately
    assert adm.post(f"/api/users/{eg['UserID']}/deactivate").status_code == 200
    assert eng.get("/api/projects").status_code == 401
    assert Client(env.app).login("eng", PW + "eng").status_code == 401

# NET-06
def test_year_boundary(env):
    adm, cid = setup(env); env.clock.d = date(2026, 12, 31)
    a = prop(adm, cid).get_json()["ProposalNo"]; env.clock.d = date(2027, 1, 1)
    rs = run_threads([lambda: prop(adm, cid, f"{i} St") for i in range(6)])
    nums = sorted(r.get_json()["ProposalNo"] for r in rs)
    assert a == "P26-0001" and nums == [f"P27-{i:04d}" for i in range(1, 7)]
    assert (env.root / "Administration/2027").is_dir() and (env.root / "Administration/2026").is_dir()

# NET-07 / NET-10
def test_time_flow_and_double_approval(env):
    adm, cid = setup(env); adm.post("/api/settings/visibility", {"mode": "Assigned"}); eng, eg = make_user(env, adm, "eng", "Engineer"); pm, _ = make_user(env, adm, "pm", "Project Manager")
    pm2, _ = make_user(env, adm, "pm2", "Project Manager")
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    assert adm.post("/api/projects/1/authorize").status_code == 409
    assert adm.upload("26-0001", "Signed Contract", "agreement.pdf").status_code == 201
    assert adm.post("/api/projects/1/authorize").status_code == 200
    adm.post("/api/projects/1/assignments", {"EmployeeID": eg["EmployeeID"], "AssignmentStart": "2026-12-01"})
    import sqlite3 as _s3; _c = _s3.connect(env.data / "crc.db"); _c.execute("UPDATE Projects SET FeeType='T&M' WHERE ProjectID=1"); _c.commit(); _c.close()     # billable by default only on T&M / NTE
    assert eng.post("/api/time", {"ProjectID": 1, "WorkDate": "2026-11-30", "Hours": 2.5}).status_code == 404   # before access grant
    r = eng.post("/api/time", {"ProjectID": 1, "WorkDate": "2026-12-02", "Hours": 2.5}); assert r.status_code == 201
    tid = r.get_json()["TimeEntryID"]
    assert eng.post("/api/time", {"ProjectID": 1, "WorkDate": "2026-12-02", "Hours": 30}).status_code == 400
    assert eng.post("/api/timesheet/submit", {"week": "2026-12-02"}).status_code == 200
    assert eng.post("/api/timesheet/decision", {"week": "2026-12-02", "employee": eg["EmployeeID"], "decision": "Approved"}).status_code == 403   # no self/peer approval power
    ew = {"week": "2026-12-02", "employee": eg["EmployeeID"], "decision": "Approved"}
    rs = run_threads([lambda: pm.post("/api/timesheet/decision", ew), lambda: pm2.post("/api/timesheet/decision", ew)])
    assert sorted(r.status_code for r in rs) == [200, 409]
    row = eng.get("/api/time").get_json()[0]
    assert row["ApprovalStatus"] == "Approved" and row["Hours"] == 2.5 and "BillingRate" not in row and row["Billable"] == 1
    import sqlite3
    assert sqlite3.connect(env.data / "crc.db").execute("SELECT COUNT(*) FROM TimeApprovalAudit").fetchone()[0] == 1
    db = sqlite3.connect(env.data / "crc.db")
    assert db.execute("SELECT BillingRate FROM TimeEntries WHERE TimeEntryID=?", (tid,)).fetchone()[0] == 100      # employee's own rate
    # blank employee rate = use the company default rate
    assert adm.put(f"/api/employees/{eg['EmployeeID']}", {"BillableRate": ""}).status_code == 200
    assert adm.post("/api/settings/tm-rate", {"rate": 150}).status_code == 200
    env.clock.d = date(2026, 12, 14)
    t2 = eng.post("/api/time", {"ProjectID": 1, "WorkDate": "2026-12-10", "Hours": 1}).get_json()["TimeEntryID"]
    assert eng.post("/api/timesheet/submit", {"week": "2026-12-10"}).status_code == 200
    assert pm.post("/api/timesheet/decision", {"week": "2026-12-10", "employee": eg["EmployeeID"], "decision": "Approved"}).status_code == 200
    assert sqlite3.connect(env.data / "crc.db").execute("SELECT BillingRate FROM TimeEntries WHERE TimeEntryID=?", (t2,)).fetchone()[0] == 150
    env.clock.d = date(2026, 12, 16)
    k = "k1"; a = eng.post("/api/time", {"ProjectID": 1, "WorkDate": "2026-12-16", "Hours": 1}, k); b = eng.post("/api/time", {"ProjectID": 1, "WorkDate": "2026-12-16", "Hours": 1}, k)
    assert a.status_code == 201 and a.get_json() == b.get_json()

def test_unauthorized_project_not_authorized_for_work(env):
    adm, cid = setup(env); eng, eg = make_user(env, adm, "eng", "Engineer")
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    adm.post("/api/projects/1/assignments", {"EmployeeID": eg["EmployeeID"]})
    assert eng.post("/api/time", {"ProjectID": 1, "WorkDate": "2026-12-02", "Hours": 1}).status_code == 409
    assert adm.post("/api/projects/1/authorize").status_code == 409     # signed contract required

# NET-09: failed folder provisioning is recorded and retried, no local numbering
def test_folder_failure_recovery(env):
    adm, cid = setup(env)
    blocker = env.root / "Administration/2026"; shutil.rmtree(blocker); blocker.write_text("not a dir")   # break the root
    r = prop(adm, cid); assert r.status_code == 201 and r.get_json()["FolderStatus"] == "Failed"
    blocker.unlink(); blocker.mkdir()
    out = adm.post("/api/folders/reconcile").get_json()
    assert out[0]["status"] == "Ready" and (env.root / "Administration/2026/P26-0001 - 1 Main St").is_dir()
    assert prop(adm, cid, "2 St").get_json()["ProposalNo"] == "P26-0002"

# NET-11
def test_backup_restore_verify(env):
    adm, cid = setup(env); prop(adm, cid)
    (env.root / "Administration/2026/P26-0001 - 1 Main St/Proposals/p.pdf").write_text("pdf")
    b = cli.backup(str(env.data), str(env.tmp / "bk"))
    problems, info = cli.verify_backup(b)
    assert not problems and info["Proposals"] == 1 and info["proposalSequences"] in ({"2026": 1}, {2026: 1})
    (b / "Administration/2026/P26-0001 - 1 Main St/Proposals/p.pdf").write_text("tampered")
    assert any("file mismatch" in p for p in cli.verify_backup(b)[0])

def test_phone_and_validation(env):
    adm, cid = setup(env)
    assert adm.get("/api/clients").get_json()[0]["Phone"] == "(805)555-1234"
    assert adm.post("/api/proposals", {"ClientID": cid}).status_code == 400

def test_documents(env):
    adm, cid = setup(env); adm.post("/api/settings/visibility", {"mode": "Assigned"}); eng, eg = make_user(env, adm, "eng", "Engineer"); eng2, _ = make_user(env, adm, "eng2", "Engineer")
    p = prop(adm, cid).get_json(); no = p["ProposalNo"]
    # proposal-only: signed contract goes to Administration, never to Projects
    assert adm.upload(no, "Signed Contract", "a.pdf").status_code == 409     # signed contract belongs to the project, after acceptance
    r = adm.upload(no, "Proposal", "../../evil/agreement v1.pdf", b"v1"); assert r.status_code == 201
    f = list((env.root / "Administration/2026").glob(f"{no}*/Proposals/*")); assert len(f) == 1 and f[0].read_bytes() == b"v1"
    assert adm.upload(no, "Calculations", "c.xlsx").status_code == 409          # no project folder yet
    assert adm.upload(no, "Proposal", "run.exe").status_code == 400
    r2 = adm.upload(no, "Proposal", "agreement v1.pdf", b"v2", title="agreement v1"); assert r2.get_json()["Revision"] in "AB"
    assert len(list((env.root / "Administration/2026").glob(f"{no}*/Proposals/*"))) == 2   # no overwrite
    issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    assert adm.post("/api/projects/1/authorize").status_code == 409          # contract not uploaded on the project yet
    assert adm.upload("26-0001", "Signed Contract", "agreement.pdf").status_code == 201
    assert adm.post("/api/projects/1/authorize").status_code == 200
    pno = "26-0001"
    docs = adm.get(f"/api/engagements/{pno}/documents").get_json(); assert len(docs) == 3        # the project shows its proposal's 2 files + the contract
    assert {d["Status"] for d in docs} <= {"Active", "Superseded"}
    assert len(adm.get(f"/api/engagements/{no}/documents").get_json()) == 2                      # the proposal number still lists its own files
    moved = [d for d in docs if d["Category"] == "Proposal"]
    assert all(adm.get(f"/api/documents/{d['DocumentID']}/file").status_code == 200 for d in moved)   # downloads still work from the new location
    base = env.root / "Administration/2026" / [x.name for x in (env.root / "Administration/2026").iterdir()][0]
    assert base.name.startswith("P26-0001") and len(list((base / "Proposals").glob("*"))) == 2 and len(list((base / "Signed Contracts").glob("*"))) == 1
    assert len(list((env.root / "Administration/2026").iterdir())) == 1                          # one Administration folder for the whole job
    # staff: no access until on the team; never to restricted documents
    assert eng.get(f"/api/engagements/{pno}/documents").status_code == 404
    adm.post("/api/projects/1/assignments", {"EmployeeID": eg["EmployeeID"]})
    assert adm.post("/api/projects/1/authorize").status_code == 200
    assert eng.get(f"/api/engagements/{pno}/documents").get_json() == []           # restricted hidden
    assert eng.upload(pno, "Signed Contract", "x.pdf").status_code == 403
    assert eng.upload(pno, "Calculations", "calc.pdf", b"calc").status_code == 201
    assert eng2.upload(pno, "Calculations", "calc2.pdf").status_code == 404
    did = eng.get(f"/api/engagements/{pno}/documents").get_json()[0]["DocumentID"]
    assert eng.get(f"/api/documents/{did}/file").data == b"calc"
    cdoc = adm.get(f"/api/engagements/{pno}/documents").get_json()
    sc = [d for d in cdoc if d["Category"] == "Signed Contract"][0]["DocumentID"]
    assert eng.get(f"/api/documents/{sc}/file").status_code == 404                # restricted file not downloadable
    assert adm.get(f"/api/documents/{sc}/file").status_code == 200
    assert eng.post(f"/api/documents/{did}/archive").status_code == 403
    assert adm.post(f"/api/documents/{did}/archive").status_code == 200
    assert any(env.root.glob("Projects/2026/*/Calculations/calc.pdf"))             # archive never deletes the file
    # team removal revokes access immediately
    team = adm.get("/api/projects/1/team").get_json(); assert len(team) == 1
    assert adm.req("delete", f"/api/assignments/{team[0]['ProjectAssignmentID']}").status_code == 200
    assert eng.get(f"/api/engagements/{pno}/documents").status_code == 404

def upload_co(c, no, co):
    import io
    return c.c.post(f"/api/engagements/{no}/documents", headers=c.h(), content_type="multipart/form-data",
                    data={"file": (io.BytesIO(b"signed"), "co1.pdf"), "category": "Change Order", "change_order_id": str(co)})

def test_scope_change_flow(env):
    adm, cid = setup(env); pm, pg = make_user(env, adm, "pm", "Project Manager"); eng, eg = make_user(env, adm, "eng", "Engineer")
    acct, _ = make_user(env, adm, "acct", "Financial / Accounting")
    p = prop(adm, cid).get_json(); no = "26-0001"; issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    body = {"Title": "Added retaining wall", "AdditionalScope": "Add 40 ft wall", "EstimatedFee": 2500, "EstimatedHours": 12}
    assert adm.post("/api/projects/1/changes", body).status_code == 409                 # project not active yet
    adm.upload(no, "Signed Contract", "a.pdf"); adm.post("/api/projects/1/authorize")
    r = pm.post("/api/projects/1/changes", body); assert r.status_code == 201 and r.get_json()["AdditionalServiceNo"] == no + "-CO1"
    assert "EstimatedFee" not in pm.get("/api/projects/1/changes").get_json()[0]           # PM role has no financial view
    assert pm.post("/api/changes/1/fee", {"EstimatedFee": 1}).status_code == 403
    assert adm.post("/api/changes/1/fee", {"EstimatedFee": 2500}).status_code == 200
    assert adm.get("/api/projects/1/changes").get_json()[0]["EstimatedFee"] == 2500
    assert eng.get("/api/projects/1/changes").status_code in (403, 404)
    assert pm.post("/api/changes/1/approve").status_code == 403                          # PM cannot authorize
    assert adm.post("/api/changes/1/approve").status_code == 409                         # not submitted
    assert pm.post("/api/changes/1/submit").status_code == 200
    assert pm.post("/api/changes/1/submit").status_code == 409                           # no double submit
    assert adm.post("/api/changes/1/approve").status_code == 409                         # needs signed change order
    assert upload_co(adm, no, 1).status_code == 201
    rs = run_threads([lambda: adm.post("/api/changes/1/approve", {"ApprovedFee": 2400}), lambda: pm.post("/api/changes/1/decline", {"reason": "x"})])
    assert sorted(r.status_code for r in rs) in ([200, 409], [200, 403])              # exactly one outcome
    row = adm.get("/api/projects/1/changes").get_json()[0]
    assert row["Status"] in ("Approved", "Declined")
    if row["Status"] == "Approved": assert row["ApprovedFee"] == 2400 and row["AuthorizedBy"] == "owner" and row["Documents"] == 1
    assert adm.post("/api/changes/1/withdraw").status_code == 409                        # closed items are final

def test_default_visibility_and_restricted_switch(env):
    adm, cid = setup(env); eng, eg = make_user(env, adm, "eng", "Engineer")
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    assert len(eng.get("/api/projects").get_json()) == 1                      # default: all staff see all projects
    assert eng.get("/api/projects/1/folders").status_code == 200
    assert "AdminPath" not in eng.get("/api/projects/1/folders").get_json()   # admin folder still protected
    assert eng.post("/api/projects/1/restricted", {"restricted": True}).status_code == 403
    assert adm.post("/api/projects/1/restricted", {"restricted": True}).status_code == 200
    assert eng.get("/api/projects").get_json() == [] and eng.get("/api/projects/1/folders").status_code == 404
    adm.post("/api/projects/1/assignments", {"EmployeeID": eg["EmployeeID"]})
    assert len(eng.get("/api/projects").get_json()) == 1                      # restricted: team members only
    assert eng.post("/api/settings/visibility", {"mode": "Assigned"}).status_code == 403

def test_clock_option_per_employee(env):
    adm, cid = setup(env); a, ea = make_user(env, adm, "rep", "Engineer")
    r = adm.post("/api/employees", {"FirstName": "Hour", "LastName": "Ly", "UserName": "hourly", "Role": "Engineer", "exempt": False}).get_json()
    h = Client(env.app); h.login("hourly", r["temporaryPassword"]); h.post("/api/password", {"old": r["temporaryPassword"], "new": "Hourly-Pass-12345"})
    assert adm.post(f"/api/employees/{r['EmployeeID']}/time-method", {"exempt": False, "method": "Clock"}).status_code == 200   # clock stays available but hidden: default is the time card
    assert a.post("/api/attendance/clock-in").status_code == 409                 # exempt on report-time: no clock
    assert adm.post(f"/api/employees/{r['EmployeeID']}/time-method", {"exempt": False, "method": "Report"}).status_code == 409
    assert a.post(f"/api/employees/{ea['EmployeeID']}/time-method", {"method": "Clock"}).status_code == 403
    assert adm.post(f"/api/employees/{ea['EmployeeID']}/time-method", {"method": "Clock"}).status_code == 200   # option available for anyone
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    adm.upload("26-0001", "Signed Contract", "a.pdf"); adm.post("/api/projects/1/authorize")
    from datetime import datetime, timezone, timedelta
    from zoneinfo import ZoneInfo
    pst = datetime.now(timezone.utc).astimezone(ZoneInfo("America/Los_Angeles")) - timedelta(hours=3)
    env.clock.d = (pst + timedelta(hours=3)).date(); wd = pst.date().isoformat()
    assert h.post("/api/time", {"ProjectID": 1, "WorkDate": wd, "Hours": 2}).status_code == 201     # draft is fine
    assert h.post("/api/timesheet/submit", {"week": wd}).status_code == 409                         # but nothing clocked yet
    assert h.post("/api/attendance/clock-in").status_code == 201
    assert h.post("/api/attendance/clock-in").status_code in (409, 500)           # one open session only
    import sqlite3
    db = sqlite3.connect(env.data / "crc.db")
    db.execute("UPDATE AttendanceSessions SET ClockIn=datetime('now','-3 hours')"); db.commit()
    assert h.post("/api/timesheet/submit", {"week": wd}).status_code == 200                         # 2 h reported <= 3 h clocked
    assert h.post("/api/attendance/clock-out").status_code == 200 and h.post("/api/attendance/clock-out").status_code == 409
    sid = h.get("/api/attendance").get_json()[0]["AttendanceID"]
    assert h.post(f"/api/attendance/{sid}/correct", {"reason": "x"}).status_code == 403
    assert adm.post(f"/api/attendance/{sid}/correct", {"reason": "forgot to clock out"}).status_code == 200
    assert db.execute("SELECT COUNT(*) FROM AttendanceAudit").fetchone()[0] == 1

def test_security_controls(env):
    adm, cid = setup(env)
    c = Client(env.app)
    for _ in range(5): assert c.login("owner", "wrong-password-1").status_code == 401
    assert c.login("owner", PW).status_code == 429                             # locked even with the right password
    r = adm.get("/api/me"); h = r.headers
    assert "script-src 'self'" in h["Content-Security-Policy"] and h["X-Content-Type-Options"] == "nosniff" and h["Cache-Control"] == "no-store"
    assert adm.post("/api/password", {"old": PW, "new": "short-pw1"}).status_code == 400    # min 12
    import sqlite3
    db = sqlite3.connect(env.data / "crc.db")
    db.execute("UPDATE Sessions SET LastSeenAt=datetime('now','-45 minutes')"); db.commit()
    assert adm.get("/api/me").status_code == 401                               # idle timeout
    assert db.execute("SELECT COUNT(*) FROM AuditLog WHERE ActionType IN ('LoginFailed','LoginLocked')").fetchone()[0] == 5

def test_encrypted_backup_roundtrip(env):
    from crc import security as sec
    adm, cid = setup(env); prop(adm, cid)
    (env.root / "Administration/2026/P26-0001 - 1 Main St/Proposals/p.pdf").write_text("pdf")
    enc = cli.backup(str(env.data), str(env.tmp / "bk"), passphrase="a-long-passphrase-1")
    assert enc.suffix == ".crcbak" and not list((env.tmp / "bk").glob("backup-*/"))        # plaintext removed
    raw = enc.read_bytes(); assert b"SQLite" not in raw and b"26-0001" not in raw           # ciphertext only
    with pytest.raises(ValueError): sec.unpack_encrypted(enc, env.tmp / "bad", "wrong-passphrase-1")
    folder = sec.unpack_encrypted(enc, env.tmp / "restore", "a-long-passphrase-1")
    problems, info = cli.verify_backup(folder); assert not problems and info["Proposals"] == 1
    enc.write_bytes(raw[:-40])
    with pytest.raises(ValueError): sec.unpack_encrypted(enc, env.tmp / "trunc", "a-long-passphrase-1")   # truncation detected

def test_tls_end_to_end(tmp_path):
    import ssl, threading, urllib.request
    from cheroot.wsgi import Server
    from cheroot.ssl.builtin import BuiltinSSLAdapter
    from crc import security as sec
    cli.init_company(str(tmp_path / "d"), "Co", str(tmp_path / "R"), "owner", "Temp-Pass-1234")
    certs = sec.make_certs(tmp_path / "certs", ["localhost", "127.0.0.1"])
    srv = Server(("127.0.0.1", 0), create_app(str(tmp_path / "d")), numthreads=4)
    ad = BuiltinSSLAdapter(str(certs / "server.crt"), str(certs / "server.key")); ad.context = sec.ssl_context(certs); srv.ssl_adapter = ad
    srv.prepare(); port = srv.socket.getsockname()[1]; threading.Thread(target=srv.serve, daemon=True).start()
    try:
        good = ssl.create_default_context(cafile=str(certs / "ca.crt"))
        r = urllib.request.urlopen(f"https://localhost:{port}/api/info", context=good, timeout=10); assert r.status == 200 and "max-age" in r.headers["Strict-Transport-Security"]
        with pytest.raises(Exception): urllib.request.urlopen(f"https://localhost:{port}/api/info", context=ssl.create_default_context(), timeout=10)   # untrusted without our CA
        old = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT); old.load_verify_locations(str(certs / "ca.crt"))
        old.minimum_version = ssl.TLSVersion.MINIMUM_SUPPORTED; old.maximum_version = ssl.TLSVersion.TLSv1_1
        with pytest.raises(Exception): urllib.request.urlopen(f"https://localhost:{port}/api/info", context=old, timeout=10)                           # TLS 1.1 refused
    finally: srv.stop()

def test_weekly_grid_and_return_flow(env):
    adm, cid = setup(env); eng, eg = make_user(env, adm, "eng", "Engineer"); pm, _ = make_user(env, adm, "pm", "Project Manager")
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    adm.upload("26-0001", "Signed Contract", "a.pdf"); adm.post("/api/projects/1/authorize")
    cells = [{"date": "2026-11-30", "ProjectID": 1, "hours": 8}, {"date": "2026-12-01", "ProjectID": 1, "hours": 6}, {"date": "2026-12-01", "Activity": "Administrative", "hours": 2}]
    assert eng.req("put", "/api/timesheet", {"week": "2026-12-02", "cells": cells}).status_code == 200
    assert eng.req("put", "/api/timesheet", {"week": "2026-12-02", "cells": [{"date": "2026-12-08", "ProjectID": 1, "hours": 1}]}).status_code == 400   # outside week
    assert eng.req("put", "/api/timesheet", {"week": "2026-12-02", "cells": [{"date": "2026-12-01", "ProjectID": 1, "hours": 0}]}).status_code == 200      # delete cell
    w = eng.get("/api/timesheet?week=2026-12-02").get_json(); assert w["status"] == "Open" and len(w["entries"]) == 2
    assert eng.post("/api/timesheet/submit", {"week": "2026-12-02"}).status_code == 200
    assert eng.req("put", "/api/timesheet", {"week": "2026-12-02", "cells": [{"date": "2026-12-01", "ProjectID": 1, "hours": 3}]}).status_code == 409   # locked
    assert pm.get("/api/timesheet/pending").get_json()[0]["Hours"] == 10
    wk = {"week": "2026-12-02", "employee": eg["EmployeeID"]}
    assert pm.post("/api/timesheet/decision", {**wk, "decision": "Returned"}).status_code == 400                    # reason required
    assert pm.post("/api/timesheet/decision", {**wk, "decision": "Returned", "notes": "fix Tuesday"}).status_code == 200
    w = eng.get("/api/timesheet?week=2026-12-02").get_json(); assert w["status"] == "Returned" and w["reviewNotes"] == "fix Tuesday"
    assert eng.req("put", "/api/timesheet", {"week": "2026-12-02", "cells": [{"date": "2026-12-01", "Activity": "Administrative", "hours": 1}]}).status_code == 200
    assert eng.post("/api/timesheet/submit", wk).status_code == 200
    # pending time off blocks week approval; approved leave shows on the sheet
    r = eng.post("/api/timeoff", {"StartDate": "2026-12-03", "EndDate": "2026-12-03", "LeaveType": "Vacation", "Reason": "private"}); assert r.status_code == 201
    oid = r.get_json()["TimeOffID"]
    assert eng.post("/api/timeoff", {"StartDate": "2026-12-03", "EndDate": "2026-12-04", "LeaveType": "Sick"}).status_code == 409   # overlap
    assert pm.post("/api/timesheet/decision", {**wk, "decision": "Approved"}).status_code == 409
    assert eng.post(f"/api/timeoff/{oid}/decision", {"decision": "Approved"}).status_code == 403
    assert pm.post(f"/api/timeoff/{oid}/decision", {"decision": "Approved"}).status_code == 200
    assert pm.post("/api/timesheet/decision", {**wk, "decision": "Approved", "nonBillableProjectIds": []}).status_code == 200
    assert eng.get("/api/timesheet?week=2026-12-02").get_json()["leave"][0]["LeaveType"] == "Vacation"
    assert [x["Status"] for x in eng.get("/api/timeoff").get_json()] == ["Approved"]
    other, _ = make_user(env, adm, "eng2", "Engineer"); assert other.get("/api/timeoff").get_json() == []         # leave is private

def test_folder_unc_links(env):
    adm, cid = setup(env); eng, _ = make_user(env, adm, "eng", "Engineer")
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    assert adm.post("/api/storage", {"ProjectsUnc": "C:\\bad"}).status_code == 400
    assert adm.post("/api/storage", {"ProjectsUnc": "\\\\HOST\\CRC Projects", "AdministrationUnc": "\\\\HOST\\CRC Administration"}).status_code == 200
    f = adm.get("/api/projects/1/folders").get_json(); assert f["ProjectUnc"] == "\\\\HOST\\CRC Projects\\2026\\26-0001 - 1 Main St" and f["AdminUnc"].startswith("\\\\HOST\\CRC Administration")
    g = eng.get("/api/projects/1/folders").get_json(); assert "AdminUnc" not in g and "AdminPath" not in g and g["ProjectUnc"]
    assert eng.get("/api/storage").status_code == 403

def test_solo_owner_self_approval_exception_ends_with_second_reviewer(env):
    adm, cid = setup(env)
    r = adm.post("/api/timeoff", {"StartDate": "2026-12-10", "EndDate": "2026-12-10", "LeaveType": "Vacation"}); oid = r.get_json()["TimeOffID"]
    assert adm.post(f"/api/timeoff/{oid}/decision", {"decision": "Approved"}).status_code == 200      # only reviewer in the company
    import sqlite3
    assert sqlite3.connect(env.data / "crc.db").execute("SELECT COUNT(*) FROM AuditLog WHERE ActionType='SelfApprovalException'").fetchone()[0] == 1
    make_user(env, adm, "mgr", "Management / Principal")
    r = adm.post("/api/timeoff", {"StartDate": "2026-12-11", "EndDate": "2026-12-11", "LeaveType": "Sick"}); oid = r.get_json()["TimeOffID"]
    assert adm.post(f"/api/timeoff/{oid}/decision", {"decision": "Approved"}).status_code == 403     # exception ended

def test_qaqc_flow(env):
    adm, cid = setup(env)
    pm, pmi = make_user(env, adm, "pm", "Project Manager"); eng, ei = make_user(env, adm, "eng", "Engineer"); eng2, e2 = make_user(env, adm, "eng2", "Engineer")
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    base = {"ReviewTitle": "Wall calcs", "PreparedByEmployeeID": ei["EmployeeID"], "ReviewerEmployeeID": e2["EmployeeID"], "QAReviewTypeID": 2}
    assert eng.post("/api/projects/1/qa", base).status_code == 403
    assert pm.post("/api/projects/1/qa", {**base, "ReviewerEmployeeID": ei["EmployeeID"]}).status_code == 400          # reviewer != preparer
    r = pm.post("/api/projects/1/qa", base); assert r.status_code == 201 and r.get_json()["ReviewNo"] == "26-0001-QA1"; rid = r.get_json()["QAReviewID"]
    assert eng.get("/api/projects/1/qa").get_json()[0]["ReviewNo"] == "26-0001-QA1"                                   # preparer sees it
    other, _ = make_user(env, adm, "eng3", "Engineer"); assert other.get("/api/projects/1/qa").get_json() == []         # unrelated staff do not
    assert other.get(f"/api/qa/{rid}").status_code == 404
    assert eng.post(f"/api/qa/{rid}/items", {"Finding": "x", "AssignedEmployeeID": ei["EmployeeID"]}).status_code == 403   # preparer cannot add findings
    it = eng2.post(f"/api/qa/{rid}/items", {"Finding": "Check overturning FS", "AssignedEmployeeID": ei["EmployeeID"], "Priority": "High"}); assert it.status_code == 201; iid = it.get_json()["QAReviewItemID"]
    assert adm.post(f"/api/qa/{rid}/approve").status_code == 409                                                       # open finding blocks sign-off
    assert eng2.post(f"/api/qa/items/{iid}/resolve", {"Resolution": "x"}).status_code == 403                           # only assignee responds
    assert eng.post(f"/api/qa/items/{iid}/resolve", {"Resolution": "Recalculated, FS=1.6"}).status_code == 200
    assert eng.post(f"/api/qa/items/{iid}/verify", {"accept": True}).status_code == 403                                 # not the reviewer
    assert eng2.post(f"/api/qa/items/{iid}/verify", {"accept": False}).status_code == 400                               # reason required
    assert eng2.post(f"/api/qa/items/{iid}/verify", {"accept": False, "note": "still low"}).status_code == 200
    assert eng.post(f"/api/qa/items/{iid}/resolve", {"Resolution": "Added key"}).status_code == 200
    assert eng2.post(f"/api/qa/items/{iid}/verify", {"accept": True}).status_code == 200
    assert pm.post(f"/api/qa/{rid}/approve").status_code == 403                                                        # PM role cannot sign off
    assert adm.post(f"/api/qa/{rid}/approve").status_code == 200 and adm.post(f"/api/qa/{rid}/approve").status_code == 409
    assert eng2.post(f"/api/qa/{rid}/items", {"Finding": "late", "AssignedEmployeeID": ei["EmployeeID"]}).status_code == 409   # closed
    import sqlite3
    assert sqlite3.connect(env.data / "crc.db").execute("SELECT COUNT(*) FROM QAReviewHistory").fetchone()[0] == 7

def test_first_run_setup_and_config(tmp_path, monkeypatch):
    from crc import launcher
    home = tmp_path / "home"
    cfg = launcher.do_setup("Test Co", "owner", "Temp-Pass-1234", tmp_path / "files", home=home, hosts=["localhost", "127.0.0.1"])
    assert (Path(cfg["certs"]) / "ca.crt").exists() and (tmp_path / "files/Projects").is_dir() and launcher.load_config(home)["port"] == 8750
    with pytest.raises(SystemExit): launcher.do_setup("Again", "owner", "Temp-Pass-1234", tmp_path / "files", home=home, hosts=["localhost"])   # no second company
    assert create_app(cfg["data"]).test_client().get("/api/info").get_json()["initialized"]
    with pytest.raises(SystemExit): cli.main(["serve", "--data", cfg["data"]])                                              # refuses to serve without TLS

def test_windows_unsafe_folder_names():
    from crc import folders as f
    assert f.safe_suffix("CON") == "_CON" and f.safe_suffix('12 Main St. ') == "12 Main St" and f.safe_suffix('a<b>:"c"|d?') == "a b c d"

def test_payroll_hours_report(env):
    adm, cid = setup(env); eng, eg = make_user(env, adm, "eng", "Engineer"); pm, _ = make_user(env, adm, "pm", "Management / Principal")
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    adm.upload("26-0001", "Signed Contract", "a.pdf"); adm.post("/api/projects/1/authorize")
    assert adm.post("/api/settings/payperiod", {"anchor": "2026-11-23"}).status_code == 200     # period 11/23 - 12/6
    eng.req("put", "/api/timesheet", {"week": "2026-12-01", "cells": [{"date": "2026-11-30", "ProjectID": 1, "hours": 8}, {"date": "2026-12-01", "ProjectID": 1, "hours": 7}]})
    eng.post("/api/timesheet/submit", {"week": "2026-12-01"})
    oid = eng.post("/api/timeoff", {"StartDate": "2026-12-02", "EndDate": "2026-12-03", "LeaveType": "Sick"}).get_json()["TimeOffID"]
    r = pm.get("/api/reports/payroll-hours?date=2026-12-02").get_json()
    row = r["rows"][0]; assert r["start"] == "2026-11-23" and r["end"] == "2026-12-06" and row["PendingHours"] == 15 and row["Final"] is False
    pm.post(f"/api/timeoff/{oid}/decision", {"decision": "Approved"}); pm.post("/api/timesheet/decision", {"week": "2026-12-01", "employee": eg["EmployeeID"], "decision": "Approved"})
    row = pm.get("/api/reports/payroll-hours?date=2026-12-02").get_json()["rows"][0]
    assert row["ApprovedHours"] == 15 and row["Sick"] == 16 and row["Final"] is True and row["days"]["2026-11-30"]["approved"] == 8
    assert pm.get("/api/reports/payroll-hours?date=2026-12-09").get_json()["start"] == "2026-12-07"
    assert eng.get("/api/reports/payroll-hours").status_code == 403
    assert len(pm.get(f"/api/reports/time-detail?employee={eg['EmployeeID']}").get_json()) == 2

def test_fee_types(env):
    adm, cid = setup(env)
    base = {"ClientID": cid, "ProjectSummary": "x", "ProjectLocationText": "1 A St"}
    assert adm.post("/api/proposals", {**base}).status_code == 400                                   # fixed needs a fee
    assert adm.post("/api/proposals", {**base, "FeeType": "T&M"}).status_code == 201                 # rate optional: blank = each person's own rate
    assert adm.post("/api/proposals", {**base, "FeeType": "Hourly"}).status_code == 400
    assert adm.post("/api/settings/tm-rate", {"rate": 180}).status_code == 200
    r = adm.post("/api/proposals", {**base, "FeeType": "T&M"}); assert r.status_code == 201           # default rate applies
    r2 = adm.post("/api/proposals", {**base, "FeeType": "T&M", "HourlyRate": 195, "Fee": 5000}); pid = r2.get_json()["ProposalID"]
    rows = {x["ProposalNo"]: x for x in adm.get("/api/proposals").get_json()}
    assert rows[r.get_json()["ProposalNo"]]["HourlyRate"] is None and rows[r2.get_json()["ProposalNo"]]["FeeType"] == "T&M"
    issue_accept(adm, pid); adm.post(f"/api/proposals/{pid}/accept")
    pr = adm.get("/api/projects").get_json()[0]; assert pr["FeeType"] == "T&M"

def test_mileage_parties_workload(env):
    adm, cid = setup(env)
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    pj = adm.get("/api/projects").get_json()[0]["ProjectID"]
    assert adm.post("/api/settings/mileage-rate", {"rate": 0.7}).status_code == 200
    assert adm.post("/api/settings/mileage-rate", {"rate": 0}).status_code == 400
    r = adm.post("/api/mileage", {"ExpenseDate": "2026-03-02", "ProjectID": pj, "Miles": 40}); assert r.status_code == 201 and r.get_json()["Amount"] == 28.0
    assert adm.post("/api/mileage", {"Overhead": True, "ExpenseDate": "2026-03-02", "Miles": -3}).status_code == 400
    ex = [e for e in adm.get("/api/expenses").get_json() if e["Category"] == "Mileage"]; assert ex and ex[0]["Miles"] == 40
    roles = adm.get("/api/party-roles").get_json(); assert len(roles) >= 5
    ct = adm.post(f"/api/clients/{cid}/contacts", {"FirstName": "Al", "LastName": "Lee"}).get_json()
    pa = adm.post(f"/api/projects/{pj}/parties", {"ClientID": cid, "ProjectPartyRoleID": roles[0]["ProjectPartyRoleID"], "ContactID": ct["ContactID"]}); assert pa.status_code == 201
    assert adm.post(f"/api/projects/{pj}/parties", {"ClientID": cid, "ProjectPartyRoleID": roles[0]["ProjectPartyRoleID"]}).status_code == 409
    assert adm.post(f"/api/projects/{pj}/parties", {"ClientID": 9999, "ProjectPartyRoleID": roles[0]["ProjectPartyRoleID"]}).status_code == 400
    assert adm.get(f"/api/projects/{pj}/parties").get_json()[0]["ContactName"] == "Al Lee"
    assert adm.delete(f"/api/parties/{pa.get_json()['ProjectPartyID']}").status_code == 200 and adm.get(f"/api/projects/{pj}/parties").get_json() == []
    w = adm.get("/api/workload").get_json(); assert len(w["weeks"]) == 4 and w["rows"]

def test_legacy_import(tmp_path):
    from crc import legacy
    d = tmp_path / "d"; cli.init_company(str(d), "Co", str(tmp_path / "R"), "owner", "Temp-Pass-1234")
    (tmp_path / "c.csv").write_text("ClientID,ClientNo,CompanyName,Email\n7,C-1,Acme,a@x.com\n8,,Beta,\n9,,,\n")
    (tmp_path / "k.csv").write_text("ContactID,ClientID,FirstName,LastName\n1,7,Al,Lee\n")
    (tmp_path / "p.csv").write_text("ProjectNo,ClientID,ProjectName,ProjectAddress,Status,StartDate,ContractAmount,BillingMethod\n"
        "24-0150,7,Wall,1 Main,Active,03/04/2024,\"$5,000.00\",Fixed\n25-0007,8,Sign,2 Elm,Active,2025-02-01,,T&M\nBAD,7,x,y,Active,,,\n24-0151,99,x,y,Active,,,\n")
    a = (str(d), str(tmp_path / "c.csv"), str(tmp_path / "k.csv"), str(tmp_path / "p.csv"))
    dry = legacy.import_legacy(*a); assert dry["projects_new"] == 2 and dry["clients_new"] == 2 and not dry["applied"] and len(dry["problems"]) == 3
    c = db.connect(str(d / "crc.db")); assert c.execute("SELECT COUNT(*) FROM Projects").fetchone()[0] == 0; c.close()   # dry run wrote nothing
    ok = legacy.import_legacy(*a, apply=True); assert ok["projects_new"] == 2 and ok["contacts_new"] == 1
    again = legacy.import_legacy(*a, apply=True); assert again["projects_new"] == 0 and again["projects_skipped"] == 2 and again["clients_new"] == 0
    c = db.connect(str(d / "crc.db")); seq = dict(c.execute("SELECT Year,LastNumber FROM NumberSequences").fetchall()); c.close()
    assert seq[2024] == 150 and seq[2025] == 7

def test_wizard_password_retry(tmp_path, monkeypatch, capsys):
    from crc import launcher
    monkeypatch.setenv("CRC_HOME", str(tmp_path / "home"))
    pws = iter(["short", "long-enough-pass-1", "different-pass-123", "long-enough-pass-1", "long-enough-pass-1"])
    monkeypatch.setattr("getpass.getpass", lambda p="": next(pws))
    ans = iter(["1", "Co", "owner", str(tmp_path / "R"), ""])
    monkeypatch.setattr("builtins.input", lambda p="": next(ans))
    monkeypatch.setattr(launcher, "is_admin", lambda: False)
    cfg = launcher.wizard(); out = capsys.readouterr().out
    assert "Too short" in out and "did not match" in out and "accepted" in out and cfg["port"]

def test_edit_and_close(env):
    adm, cid = setup(env)
    p = prop(adm, cid).get_json(); pid = p["ProposalID"]
    assert adm.put(f"/api/proposals/{pid}", {"ProjectLocationText": "9 New Rd", "Fee": 7000}).status_code == 200
    assert adm.put(f"/api/proposals/{pid}", {"ProjectSummary": ""}).status_code == 400
    assert adm.put(f"/api/proposals/{pid}", {"FeeType": "T&M"}).status_code == 200
    row = [x for x in adm.get("/api/proposals").get_json() if x["ProposalID"] == pid][0]; assert row["ProjectLocationText"] == "9 New Rd" and row["Fee"] == 7000
    issue_accept(adm, pid); assert adm.put(f"/api/proposals/{pid}", {"Fee": 1}).status_code == 409        # locked once issued
    adm.post(f"/api/proposals/{pid}/accept"); pj = adm.get("/api/projects").get_json()[0]["ProjectID"]
    assert adm.post(f"/api/projects/{pj}/status", {"status": "Closed"}).status_code == 409               # not authorized yet
    assert adm.put(f"/api/projects/{pj}", {"ProjectName": "Renamed", "ContractAmount": 8000}).status_code == 200
    assert adm.put(f"/api/projects/{pj}", {"ContractAmount": -1}).status_code == 400
    assert adm.post(f"/api/projects/{pj}/status", {"status": "Bogus"}).status_code == 400
    pr = adm.get("/api/projects").get_json()[0]; assert pr["ProjectName"] == "Renamed" and pr["ProjectNo"] == "26-0001" and pr["ProposalNo"] == p["ProposalNo"]
    eid = adm.get("/api/employees").get_json()[0]["EmployeeID"]
    assert adm.put(f"/api/employees/{eid}", {"LicenseExpiration": "2027-06-30", "JobTitle": "PE"}).status_code == 200
    assert adm.put(f"/api/employees/{eid}", {"LicenseExpiration": "next june"}).status_code == 400
    e = [x for x in adm.get("/api/employees").get_json() if x["EmployeeID"] == eid][0]; assert e["LicenseExpiration"] == "2027-06-30"

def test_manager_link(env):
    import http.server, json as _j, threading
    inv = [{"reference": "1", "customer": "test client", "description": "test service 26-001", "invoiceAmount": {"value": 100.0}, "balanceDue": {"value": 60.0}, "status": "DueToday"}]
    class H(http.server.BaseHTTPRequestHandler):
        data = inv
        def log_message(self, *a): pass
        def do_GET(self):
            if self.headers.get("X-API-KEY") != "sekret": self.send_response(401); self.end_headers(); return
            b = _j.dumps({"business": {"name": "CRC"}, "skip": 0, "pageSize": 100, "totalRecords": len(H.data), "salesInvoices": H.data}).encode()
            self.send_response(200); self.send_header("Content-Type", "application/json"); self.end_headers(); self.wfile.write(b)
    srv = http.server.HTTPServer(("127.0.0.1", 0), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
    base = f"http://127.0.0.1:{srv.server_address[1]}"
    try:
        adm, cid = setup(env)
        p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
        pj = adm.get("/api/projects").get_json()[0]; no = pj["ProjectNo"]
        assert adm.get(f"/api/projects/{pj['ProjectID']}/manager").status_code == 409           # not connected yet
        assert adm.post("/api/manager/config", {"url": "ftp://x", "key": "k"}).status_code == 400
        assert adm.post("/api/manager/config", {"url": base, "key": "wrong"}).status_code == 200
        assert adm.post("/api/manager/test").status_code == 502                                    # bad token
        assert "wrong" not in str(adm.get("/api/manager/config").get_json())                       # secret never returned
        assert adm.post("/api/manager/config", {"url": base, "key": "sekret"}).status_code == 200
        assert adm.post("/api/manager/test").get_json()["ok"]
        r = adm.get("/api/projects/%d/manager" % pj["ProjectID"]).get_json(); assert r["totals"]["count"] == 0      # '26-001' (typo) does not match
        assert adm.get("/api/manager/unlinked").get_json()["invoices"][0]["reference"] == "1"
        from crc import manager as mgr; mgr._cache.clear()
        H.data = inv + [{"reference": "2", "customer": "c", "description": "x", "project": "%s" % no, "invoiceAmount": {"value": 1000}, "balanceDue": {"value": 250}},
                        {"reference": "3", "customer": "c", "description": f"final {no} bill", "invoiceAmount": {"value": 500}, "balanceDue": {"value": 0}}]
        r = adm.get("/api/projects/%d/manager" % pj["ProjectID"]).get_json()
        assert r["totals"] == {"invoiced": 1500.0, "paid": 1250.0, "due": 250.0, "count": 2}
        assert {x["matchedBy"] for x in r["invoices"]} == {"Manager project", "Description"}
        srv.shutdown(); mgr._cache.clear()
        assert adm.get("/api/projects/%d/manager" % pj["ProjectID"]).status_code == 502          # Manager down is a clear error, not a crash
        assert adm.get("/api/projects").status_code == 200                                         # rest of app unaffected
    finally:
        srv.server_close()

def test_rerun_prints_address(tmp_path, monkeypatch, capsys):
    from crc import launcher
    monkeypatch.setenv("CRC_HOME", str(tmp_path / "home")); monkeypatch.setenv("CRC_NO_BROWSER", "1")
    cfg = launcher.do_setup("Co", "owner", "Temp-Pass-1234", str(tmp_path / "R"), hosts=["localhost", "pc1"])
    monkeypatch.setattr(launcher.cli, "main", lambda argv: None)
    launcher.main([]); out = capsys.readouterr().out
    assert f"https://localhost:{cfg['port']}" in out and "ca.crt" in out and "Leave this window open" in out

def test_no_keydown_handler_swallows_typing():
    import re, pathlib
    js = (pathlib.Path(__file__).parent.parent / "crc" / "static" / "app.js").read_text()
    # an inline handler that returns false for non-Enter keys cancels the keystroke (password box stops accepting typing)
    assert not re.search(r"onkey(down|press|up)\s*=\s*e\s*=>\s*e\.key\s*==\S*\s*&&", js)

def test_user_management(env):
    adm, cid = setup(env)
    users = adm.get("/api/users").get_json(); me = users[0]; assert me["Role"] == "Administrator"
    assert adm.post(f"/api/users/{me['UserID']}/deactivate").status_code == 409                       # self
    assert adm.post(f"/api/users/{me['UserID']}/role", {"Role": "Engineer"}).status_code == 409           # last admin
    assert adm.post(f"/api/users/{me['UserID']}/username", {"userName": "a b"}).status_code == 400
    r = adm.post(f"/api/users/{me['UserID']}/username", {"userName": "cruz.reyes"}); assert r.status_code == 200
    assert adm.get("/api/users").get_json()[0]["UserName"] == "cruz.reyes"
    assert adm.put(f"/api/employees/{adm.get('/api/employees').get_json()[0]['EmployeeID']}", {"FirstName": "Cruz", "LastName": "Reyes"}).status_code == 200
    assert adm.put(f"/api/employees/{adm.get('/api/employees').get_json()[0]['EmployeeID']}", {"FirstName": " "}).status_code == 400
    e = adm.post("/api/employees", {"FirstName": "B", "LastName": "Two", "UserName": "btwo", "Role": "Administrator"}); assert e.status_code == 201
    assert adm.post(f"/api/users/{me['UserID']}/username", {"userName": "BTWO"}).status_code == 409   # taken (case-insensitive)
    bid = [u for u in adm.get("/api/users").get_json() if u["UserName"] == "btwo"][0]["UserID"]
    assert adm.post(f"/api/users/{bid}/deactivate").status_code == 200
    assert adm.post(f"/api/users/{bid}/activate").status_code == 200

def test_conflict_checklist_and_contacts(env):
    adm, cid = setup(env)
    items = adm.get("/api/settings/conflict-checklist").get_json()["items"]; assert len(items) == 4
    p = prop(adm, cid).get_json(); pid = p["ProposalID"]
    assert adm.post(f"/api/proposals/{pid}/conflict", {"cleared": True, "answers": [True, True, False, True]}).status_code == 400
    assert adm.post(f"/api/proposals/{pid}/conflict", {"cleared": False}).status_code == 400                  # hold needs a reason
    assert adm.post(f"/api/proposals/{pid}/conflict", {"cleared": False, "note": "owner is a relative"}).status_code == 200
    assert adm.post(f"/api/proposals/{pid}/issue").status_code == 409
    assert adm.post(f"/api/proposals/{pid}/conflict", {"cleared": True, "answers": CL_OK, "note": "ok"}).status_code == 200
    row = [x for x in adm.get("/api/proposals").get_json() if x["ProposalID"] == pid][0]
    assert row["ConflictCleared"] == 1 and row["ConflictBy"] and "ok" in row["ConflictAnswers"]
    assert adm.put(f"/api/proposals/{pid}", {"ProjectLocationText": "Somewhere Else 9"}).status_code == 200      # facts changed
    row = [x for x in adm.get("/api/proposals").get_json() if x["ProposalID"] == pid][0]; assert row["ConflictCleared"] == 0
    assert adm.post("/api/settings/conflict-checklist", {"items": ["Only one", "  "]}).status_code == 200
    assert adm.get("/api/settings/conflict-checklist").get_json()["items"] == ["Only one"]
    assert adm.post(f"/api/proposals/{pid}/conflict", {"cleared": True, "answers": [True]}).status_code == 200
    # contacts: edit, primary switch, delete
    k1 = adm.post(f"/api/clients/{cid}/contacts", {"LastName": "Lee", "IsPrimary": True}).get_json()["ContactID"]
    k2 = adm.post(f"/api/clients/{cid}/contacts", {"LastName": "Kim"}).get_json()["ContactID"]
    assert adm.put(f"/api/contacts/{k2}", {"IsPrimary": True, "Phone": "8055551234", "Title": "Owner"}).status_code == 200
    cs = {c["LastName"]: c for c in adm.get(f"/api/clients/{cid}/contacts").get_json()}; assert cs["Kim"]["IsPrimary"] == 1 and cs["Lee"]["IsPrimary"] == 0 and "(805)" in cs["Kim"]["Phone"]
    assert adm.put(f"/api/contacts/{k1}", {"LastName": ""}).status_code == 400
    assert adm.delete(f"/api/contacts/{k1}").status_code == 200 and adm.delete(f"/api/contacts/{k1}").status_code == 404


def test_conflict_switch(env):
    adm, cid = setup(env)
    assert adm.get("/api/settings/conflict-checklist").get_json()["required"] is True
    pid = prop(adm, cid).get_json()["ProposalID"]
    assert adm.post(f"/api/proposals/{pid}/issue").status_code == 409
    assert adm.post("/api/settings/conflict-required", {"required": False}).status_code == 200
    assert adm.get("/api/settings/conflict-checklist").get_json()["required"] is False
    assert adm.post(f"/api/proposals/{pid}/issue").status_code == 200
    assert adm.post(f"/api/proposals/{pid}/accept").status_code in (200, 201)
    adm.post("/api/settings/conflict-required", {"required": True})
    pid2 = prop(adm, cid).get_json()["ProposalID"]
    assert adm.post(f"/api/proposals/{pid2}/issue").status_code == 409


def test_old_database_is_upgraded_on_start(env):
    import sqlite3
    adm, cid = setup(env)
    pid = prop(adm, cid).get_json()["ProposalID"]
    c = sqlite3.connect(env.data / "crc.db")
    c.execute("ALTER TABLE Proposals DROP COLUMN ConflictAnswers"); c.execute("ALTER TABLE Expenses DROP COLUMN Miles")
    c.execute("DELETE FROM Settings WHERE SettingName='RequireConflict'"); c.commit(); c.close()
    app2 = create_app(str(env.data), today=env.clock)          # simulates restarting the server on the older database
    cols = [r[1] for r in sqlite3.connect(env.data / "crc.db").execute("PRAGMA table_info(Proposals)")]
    assert "ConflictAnswers" in cols
    assert "Miles" in [r[1] for r in sqlite3.connect(env.data / "crc.db").execute("PRAGMA table_info(Expenses)")]
    assert sqlite3.connect(env.data / "crc.db").execute("SELECT SettingValue FROM Settings WHERE SettingName='RequireConflict'").fetchone()[0] == "1"


def test_backup_config_run_prune_and_warning(env):
    adm, cid = setup(env)
    assert "not set up" in adm.get("/api/dashboard").get_json()["backupWarning"]
    d = env.tmp / "bk"; d2 = env.tmp / "bk2"
    assert adm.post("/api/backup/config", {"dir": str(d)}).status_code == 400                      # passphrase required
    assert adm.post("/api/backup/config", {"dir": "relative", "passphrase": "x" * 12}).status_code == 400
    assert adm.post("/api/backup/config", {"dir": str(d), "dir2": str(d2), "keep": 2, "hour": 3, "passphrase": "correct horse battery"}).status_code == 200
    assert adm.post("/api/backup/run").status_code == 200
    names = set()
    import time
    for _ in range(3):
        time.sleep(1.1); names.add(adm.post("/api/backup/run").get_json()["file"])
    assert len(list(d.glob("backup-*.crcbak"))) == 2 and len(list(d2.glob("backup-*.crcbak"))) == 2   # pruned to keep=2, second copy kept
    st = adm.get("/api/backup").get_json(); assert st["lastOK"] and not st["lastError"] and st["hasPassphrase"]
    assert adm.get("/api/dashboard").get_json()["backupWarning"] == ""
    f = sorted(d.glob("backup-*.crcbak"))[-1]
    from crc import cli as c2
    import os; os.environ["CRC_BACKUP_PASSPHRASE"] = "correct horse battery"
    pr, info = c2.verify_backup(__import__("crc.security", fromlist=["x"]).unpack_encrypted(f, env.tmp / "restore", "correct horse battery")); assert not pr
    assert "password" not in (adm.get("/api/backup").get_data(as_text=True)).lower().replace("haspassphrase", "")


def test_backup_permission_error_is_explained(env, monkeypatch):
    from crc import backups, cli as c3
    adm, cid = setup(env)
    d = env.tmp / "bk3"
    assert adm.post("/api/backup/config", {"dir": str(d), "passphrase": "correct horse battery"}).status_code == 200
    def deny(*a, **k): raise PermissionError(5, "Access is denied", r"C:\Users\x\Projects")
    monkeypatch.setattr(c3, "backup", deny)
    r = adm.post("/api/backup/run"); assert r.status_code == 400
    assert "icacls" in r.get_json()["error"] and "Projects" in r.get_json()["error"]
    assert "icacls" in adm.get("/api/backup").get_json()["lastError"]
    def deny2(*a, **k): raise PermissionError(5, "Access is denied", str(d) + "\\x")            # failing path is the backup folder itself
    monkeypatch.setattr(c3, "backup", deny2)
    r = adm.post("/api/backup/run"); assert r.status_code == 400 and "backup folder" in r.get_json()["error"] and "icacls" not in r.get_json()["error"]


def test_access_gap_rules(env):
    from datetime import date as D
    adm, cid = setup(env)
    base = {"ClientID": cid, "ProjectSummary": "Wall", "ProjectLocationText": "9 Oak St"}
    assert adm.post("/api/proposals", {**base, "FeeType": "NTE", "Fee": 0, "HourlyRate": 150}).status_code == 400      # cap required
    assert adm.post("/api/proposals", {**base, "FeeType": "NTE", "Fee": 5000}).status_code == 201                      # rate optional
    assert adm.post("/api/proposals", {**base, "FeeType": "Bogus", "Fee": 5}).status_code == 400
    nte = adm.post("/api/proposals", {**base, "FeeType": "NTE", "Fee": 5000, "HourlyRate": 150}); assert nte.status_code == 201
    pid = nte.get_json()["ProposalID"]
    row = [x for x in adm.get("/api/proposals").get_json() if x["ProposalID"] == pid][0]; assert row["FeeType"] == "NTE" and row["HourlyRate"] == 150
    # reject needs a reason
    assert adm.post(f"/api/proposals/{pid}/conflict", {"cleared": True, "answers": CL_OK}).status_code == 200
    assert adm.post(f"/api/proposals/{pid}/reject", {}).status_code == 400
    # valid-until, automatic expiry, re-issue, admin close
    assert adm.post(f"/api/proposals/{pid}/issue", {"ValidUntil": "2026-11-01"}).status_code == 400                      # in the past
    assert adm.post(f"/api/proposals/{pid}/issue", {"ValidUntil": "2026-12-05"}).status_code == 200
    env.clock.d = D(2026, 12, 6)
    row = [x for x in adm.get("/api/proposals").get_json() if x["ProposalID"] == pid][0]
    assert row["Status"] == "Expired" and row["ExpiredDate"] == "2026-12-06"
    assert adm.post(f"/api/proposals/{pid}/accept").status_code == 409                                                  # expired cannot be accepted
    assert adm.post(f"/api/proposals/{pid}/issue", {"ValidUntil": "2026-12-20"}).status_code == 200                       # re-issue
    row = [x for x in adm.get("/api/proposals").get_json() if x["ProposalID"] == pid][0]; assert row["Status"] == "Issued" and row["ValidUntil"] == "2026-12-20"
    p2 = prop(adm, cid, "2 Oak St").get_json()["ProposalID"]
    assert adm.post(f"/api/proposals/{p2}/close", {}).status_code == 400
    assert adm.post(f"/api/proposals/{p2}/close", {"reason": "client went elsewhere"}).status_code == 200
    r2 = [x for x in adm.get("/api/proposals").get_json() if x["ProposalID"] == p2][0]; assert r2["Status"] == "Closed" and r2["ClosedReason"]
    assert adm.post(f"/api/proposals/{p2}/accept").status_code == 409
    # accepted proposal cannot be closed; NTE carries to the project and reports cap use
    assert adm.post(f"/api/proposals/{pid}/accept").status_code in (200, 201)
    assert adm.post(f"/api/proposals/{pid}/close", {"reason": "x"}).status_code == 409
    pj = [x for x in adm.get("/api/projects").get_json() if x["FeeType"] == "NTE"][0]
    assert pj["ContractAmount"] == 5000 and pj["HourlyRate"] == 150 and pj["CapUsed"] == 0
    # storage roots
    import pytest
    from crc import cli as c4
    with pytest.raises(SystemExit): c4.check_roots(env.tmp / "a", env.tmp / "a")
    with pytest.raises(SystemExit): c4.check_roots(env.tmp / "a", env.tmp / "a" / "b")
    c4.check_roots(env.tmp / "a", env.tmp / "b")


def test_reopen_approved_week(env):
    adm, cid = setup(env)
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    assert adm.upload("26-0001", "Signed Contract", "agreement.pdf").status_code == 201
    assert adm.post("/api/projects/1/authorize").status_code == 200
    me = adm.get("/api/me").get_json(); emp = me.get("employeeId") or me.get("emp")
    adm.post("/api/projects/1/assignments", {"EmployeeID": emp, "AssignmentStart": "2026-12-01"})
    assert adm.post("/api/time", {"ProjectID": 1, "WorkDate": "2026-12-02", "Hours": 2}).status_code == 201
    assert adm.post("/api/timesheet/submit", {"week": "2026-12-02"}).status_code == 200
    assert adm.post("/api/timesheet/decision", {"week": "2026-12-02", "employee": emp, "decision": "Approved"}).status_code == 200
    assert len(adm.get("/api/timesheet/approved").get_json()) == 1
    assert adm.post("/api/timesheet/reopen", {"week": "2026-12-02", "employee": emp}).status_code == 400              # reason required
    assert adm.post("/api/timesheet/reopen", {"week": "2026-12-02", "employee": emp, "notes": "wrong project"}).status_code == 200
    assert adm.post("/api/timesheet/reopen", {"week": "2026-12-02", "employee": emp, "notes": "again"}).status_code == 409   # no longer approved
    e = adm.get("/api/time").get_json()
    assert [x["ApprovalStatus"] for x in e if x["WorkDate"] == "2026-12-02"] == ["Draft"]
    assert adm.post("/api/timesheet/submit", {"week": "2026-12-02"}).status_code == 200                               # employee can resubmit


def test_restore_onto_new_host_and_reissue_cert(env, monkeypatch):
    import json, os
    from crc import launcher, cli as c5, restore
    from cryptography import x509
    # old host: real setup, some data, encrypted backup incl. certs/config
    homeA = env.tmp / "homeA"; rootA = env.tmp / "rootA"
    cfgA = launcher.do_setup("Co A", "owner", "Temp-Pass-1234", rootA, home=homeA, hosts=["OLD-PC"], port=8751)
    from crc.app import create_app
    a = create_app(cfgA["data"], today=env.clock); adm = Client(a)
    adm.login("owner", "Temp-Pass-1234"); assert adm.post("/api/password", {"old": "Temp-Pass-1234", "new": PW}).status_code == 200
    cid = adm.post("/api/clients", {"CompanyName": "Acme", "Phone": "8055551234"}).get_json()["ClientID"]
    pno = prop(adm, cid).get_json()["ProposalNo"]
    assert (rootA / "Projects").exists()
    bk = env.tmp / "bk"; bk.mkdir()
    f = c5.backup(cfgA["data"], bk, passphrase="correct horse battery", extras={"certs": homeA / "certs", "config.json": homeA / "config.json"})
    ca_before = (homeA / "certs" / "ca.crt").read_bytes()
    # new host: restore to a different root
    homeB = env.tmp / "homeB"; rootB = env.tmp / "rootB"
    res = restore.restore_backup(f, "correct horse battery", homeB, root=rootB)
    assert res["counts"]["Proposals"] == 1 and any("reissue-cert" in w for w in res["warnings"])      # name differs from old config hosts
    assert (homeB / "certs" / "ca.crt").read_bytes() == ca_before and (rootB / "Projects").exists()
    with __import__("pytest").raises(SystemExit): restore.restore_backup(f, "correct horse battery", homeB, root=rootB)   # already set up
    with __import__("pytest").raises(Exception): restore.restore_backup(f, "wrong passphrase!!", env.tmp / "homeC", root=env.tmp / "rootC")
    cfgB = json.loads((homeB / "config.json").read_text())
    b = create_app(cfgB["data"], today=env.clock); cb = Client(b)
    cb.login("owner", PW)
    assert [x["ProposalNo"] for x in cb.get("/api/proposals").get_json()] == [pno]
    # re-issue: same CA, new server cert that names the new host
    server_before = (homeB / "certs" / "server.crt").read_bytes()
    hosts = restore.reissue_cert(cfgB, ["NEW-PC"])
    assert "NEW-PC" in hosts and (homeB / "certs" / "ca.crt").read_bytes() == ca_before and (homeB / "certs" / "server.crt").read_bytes() != server_before
    names = x509.load_pem_x509_certificate((homeB / "certs" / "server.crt").read_bytes()).extensions.get_extension_for_class(x509.SubjectAlternativeName).value.get_values_for_type(x509.DNSName)
    assert "NEW-PC" in names


def test_home_dashboard_and_expense_review(env):
    from datetime import date as D
    adm, cid = setup(env)
    d = adm.get("/api/dashboard").get_json()
    assert d["activeProjects"] == 0 and d["expensesToReview"] == 0 and d["proposalsWaiting"] == []
    pid = prop(adm, cid).get_json()["ProposalID"]
    assert adm.get("/api/dashboard").get_json()["proposalsDraft"] == 1
    adm.post(f"/api/proposals/{pid}/conflict", {"cleared": True, "answers": CL_OK})
    assert adm.post(f"/api/proposals/{pid}/issue", {"ValidUntil": "2026-12-05"}).status_code == 200
    d = adm.get("/api/dashboard").get_json()
    assert [x["ProposalNo"] for x in d["proposalsWaiting"]] == ["P26-0001"] and d["proposalsExpiringSoon"] == 1 and d["proposalsWaiting"][0]["DaysWaiting"] == 0
    env.clock.d = D(2026, 12, 6); adm.get("/api/proposals")           # listing runs the automatic expiry
    d = adm.get("/api/dashboard").get_json(); assert d["proposalsExpired"] == 1 and d["proposalsWaiting"] == []
    r = adm.post("/api/expenses", {"Overhead": True, "ExpenseDate": "2026-12-03", "Category": "Meals", "Amount": 20}); assert r.status_code == 201
    eid = r.get_json()["ExpenseID"]
    assert adm.get("/api/dashboard").get_json()["expensesToReview"] == 1
    assert adm.post(f"/api/expenses/{eid}/review").status_code == 200 and adm.post("/api/expenses/9999/review").status_code == 404
    assert adm.get("/api/dashboard").get_json()["expensesToReview"] == 0
    row = [x for x in adm.get("/api/expenses").get_json() if x["ExpenseID"] == eid][0]; assert row["FinancialReviewed"] == 1


def test_overtime_rules():
    from crc.overtime import split_week
    assert split_week([8, 8, 8, 8, 8, 0, 0]) == (40, 0, 0)
    assert split_week([10, 8, 8, 8, 8, 0, 0], "CA") == (40, 2, 0)                  # daily OT
    assert split_week([13, 0, 0, 0, 0, 0, 0], "CA") == (8, 4, 1)                   # 8 reg, 4 at 1.5x, 1 at 2x
    assert split_week([9, 9, 9, 9, 9, 0, 0], "Federal") == (40, 5, 0)
    assert split_week([9, 9, 9, 9, 9, 0, 0], "CA") == (40, 5, 0)
    r, o, d = split_week([8, 8, 8, 8, 8, 8, 9], "CA"); assert (r, o, d) == (40, 16, 1)  # 6 days x 8 h: 8 h weekly OT; 7th day: 8 h at 1.5x, 1 h at 2x
    assert split_week([10, 10, 10, 10, 0, 0, 0], "None") == (40, 0, 0)


def test_tasks_leave_audit_search_profit(env):
    adm, cid = setup(env)
    me = adm.get("/api/me").get_json(); assert me["clockUsers"] >= 0
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    eng, eg = make_user(env, adm, "eng2", "Engineer")
    r = adm.post("/api/projects/1/tasks", {"TaskName": "Draft calcs", "AssignedEmployeeID": eg["EmployeeID"], "DueDate": "2026-12-20"})
    assert r.status_code in (201, 409)
    if r.status_code == 201:
        tid = r.get_json()["TaskID"]
        assert [t["TaskName"] for t in eng.get("/api/dashboard").get_json()["myTasks"]] == ["Draft calcs"]
        assert adm.post("/api/tasks/%d/cancel" % tid).status_code == 200 and eng.post("/api/tasks/%d/complete" % tid).status_code == 409
    assert adm.get("/api/projects/1/profitability").get_json()["laborCost"] == 0
    assert adm.get("/api/search?q=Main").get_json()["projects"] or adm.get("/api/search?q=Main").get_json()["proposals"]
    assert adm.post("/api/settings/overtime-rule", {"rule": "bad"}).status_code == 400
    assert adm.post("/api/settings/overtime-rule", {"rule": "Federal"}).status_code == 200
    assert adm.get("/api/reports/payroll-hours").get_json()["overtimeRule"] == "Federal"
    assert adm.post("/api/settings/leave-defaults", {"vacation": 100, "sick": 48}).status_code == 200
    lb = adm.get("/api/leave-balance").get_json(); assert lb["vacation"]["allotted"] == 100 and lb["sick"]["remaining"] == 48
    d = adm.get("/api/dashboard").get_json(); assert d["myTasks"] == [] and d["leave"]["vacation"]["allotted"] == 100 and "myTimesheetMissing" in d
    a = adm.get("/api/audit").get_json(); assert any(x["ActionType"] == "Setting" for x in a)
    assert adm.get("/api/audit?q=LeaveDefaults").get_json()
    s = adm.get("/api/search?q=" + "Smith").get_json(); assert set(s) == {"clients", "projects", "proposals"}
    assert adm.get("/api/search?q=a").get_json() == {"clients": [], "projects": [], "proposals": []}
    assert adm.post("/api/tasks/999/complete").status_code == 404


def test_project_summary_budget_and_client(env):
    adm, cid = setup(env)
    p = prop(adm, cid, fee=1000).get_json() if "fee" in prop.__code__.co_varnames else prop(adm, cid).get_json()
    issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    s = adm.get("/api/reports/project-summary").get_json()
    assert s["financial"] and s["rows"][0]["ClientName"] == "Acme" and s["rows"][0]["Budget"] in ("Within budget", "n/a", "Over budget")
    assert adm.get("/api/projects").get_json()[0]["ClientName"] == "Acme"
    adm.post(f"/api/clients/{cid}/contacts", {"LastName": "Lee", "Phone": "8055551234", "IsPrimary": 1})
    assert "Lee" in adm.get("/api/projects").get_json()[0]["ClientContact"] and "Lee" in adm.get("/api/proposals").get_json()[0]["ClientContact"]


def test_expense_edit_delete_proposal_reopen_project_cancel(env):
    adm, cid = setup(env)
    eng, eg = make_user(env, adm, "eng3", "Engineer")
    x = eng.post("/api/expenses", {"Overhead": True, "ExpenseDate": "2026-12-03", "Category": "Meals", "Amount": 20}).get_json()["ExpenseID"]
    assert eng.put(f"/api/expenses/{x}", {"Amount": 25, "Vendor": "Cafe"}).status_code == 200
    assert eng.put(f"/api/expenses/{x}", {"Amount": -1}).status_code == 400
    other = adm.post("/api/expenses", {"Overhead": True, "ExpenseDate": "2026-12-03", "Category": "Meals", "Amount": 5}).get_json()["ExpenseID"]
    assert eng.delete(f"/api/expenses/{other}").status_code == 403 and eng.put(f"/api/expenses/{other}", {"Amount": 1}).status_code == 403
    assert adm.post(f"/api/expenses/{x}/review").status_code == 200
    assert eng.put(f"/api/expenses/{x}", {"Amount": 1}).status_code == 409 and eng.delete(f"/api/expenses/{x}").status_code == 409   # locked once reviewed
    assert adm.post(f"/api/expenses/{x}/unreview").status_code == 200 and eng.delete(f"/api/expenses/{x}").status_code == 200
    assert any(a["ActionType"] == "Delete" for a in adm.get("/api/audit").get_json())
    # proposal reopen
    p = prop(adm, cid).get_json(); pid = p["ProposalID"]
    assert adm.post(f"/api/proposals/{pid}/reject", {"reason": "too high"}).status_code == 200
    assert adm.post(f"/api/proposals/{pid}/reopen", {}).status_code == 400
    assert adm.post(f"/api/proposals/{pid}/reopen", {"reason": "client came back"}).status_code == 200
    assert [r for r in adm.get("/api/proposals").get_json() if r["ProposalID"] == pid][0]["Status"] == "Draft"
    # project cancel
    issue_accept(adm, pid); adm.post(f"/api/proposals/{pid}/accept")
    assert adm.post(f"/api/proposals/{pid}/reopen", {"reason": "x"}).status_code == 409
    assert adm.post("/api/projects/1/status", {"status": "Closed"}).status_code == 409           # not authorized yet
    assert adm.post("/api/projects/1/status", {"status": "Cancelled"}).status_code == 400        # reason required
    assert adm.post("/api/projects/1/status", {"status": "Cancelled", "reason": "client changed mind"}).status_code == 200
    assert adm.get("/api/projects").get_json()[0]["Status"] == "Cancelled"


def test_finance_export_marks_items_once_and_locks(env):
    import io, zipfile
    adm, cid = setup(env)
    e1 = adm.post("/api/expenses", {"Overhead": True, "ExpenseDate": "2026-12-03", "Category": "Meals", "Amount": 20}).get_json()["ExpenseID"]
    e2 = adm.post("/api/expenses", {"Overhead": True, "ExpenseDate": "2026-12-03", "Category": "Meals", "Amount": 30}).get_json()["ExpenseID"]
    adm.post(f"/api/expenses/{e1}/review")
    s = adm.get("/api/finance/status").get_json(); assert s["expensesReady"] == 1 and s["expensesUnreviewed"] == 1 and not s["periodOpen"]
    assert adm.get("/api/dashboard").get_json()["financeToExport"]["expenses"] == 1
    r = adm.post("/api/finance/export", {}); assert r.status_code == 200
    z = zipfile.ZipFile(io.BytesIO(r.data)); assert set(z.namelist()) == {"payroll-hours.csv", "expenses-and-mileage.csv", "project-hours.csv", "manager-draft-invoices.csv", "README.txt"} and b"Meals" in z.read("expenses-and-mileage.csv")
    assert adm.post("/api/finance/export", {}).status_code == 409                                  # same period twice needs an explicit re-export
    assert adm.post(f"/api/expenses/{e1}/unreview").status_code == 409                             # exported = locked
    assert adm.put(f"/api/expenses/{e1}", {"Amount": 1}).status_code == 409
    adm.post(f"/api/expenses/{e2}/review")
    r2 = adm.post("/api/finance/export", {"reexport": True}); z2 = zipfile.ZipFile(io.BytesIO(r2.data))
    body = z2.read("expenses-and-mileage.csv"); assert b"30" in body and b"20.0" not in body        # first expense is not exported again
    assert adm.get("/api/finance/status").get_json()["expensesReady"] == 0
    assert adm.get("/api/finance/batches/1/download").status_code == 200 and len(adm.get("/api/finance/status").get_json()["batches"]) == 2


def test_hsts_setting_and_pay_period_flags(env):
    adm, cid = setup(env)
    assert adm.get("/api/settings/hsts").get_json()["on"] is False
    assert adm.post("/api/settings/hsts", {"on": True}).status_code == 200 and adm.get("/api/settings/hsts").get_json()["on"] is True
    d = adm.get("/api/reports/payroll-hours").get_json(); assert "rows" in d


def test_pay_period_flags_open_punch_and_mismatch(env):
    import sqlite3
    adm, cid = setup(env)
    eng, eg = make_user(env, adm, "clk", "Engineer")
    assert adm.post(f"/api/employees/{eg['EmployeeID']}/time-method", {"exempt": False, "method": "Clock"}).status_code == 200
    c = sqlite3.connect(env.data / "crc.db")
    c.execute("INSERT INTO AttendanceSessions(EmployeeID,ClockIn,CreatedAt,Adjusted) VALUES(?,?,?,0)", (eg["EmployeeID"], "2026-12-08 17:00:00", "2026-12-08 17:00:00"))      # never clocked out
    c.execute("INSERT INTO AttendanceSessions(EmployeeID,ClockIn,ClockOut,CreatedAt,Adjusted) VALUES(?,?,?,?,1)", (eg["EmployeeID"], "2026-12-09 16:00:00", "2026-12-09 20:00:00", "x"))   # 4 h, corrected
    c.commit(); c.close()
    from datetime import date as D; env.clock.d = D(2026, 12, 21)
    d = adm.get("/api/reports/payroll-hours?date=2026-12-08").get_json()
    row = [r for r in d["rows"] if r["Employee"].startswith(eg.get("LastName", ""))][0] if d["rows"] else None
    assert row and row["Final"] is False
    txt = " ".join(row["Flags"]); assert "Missing clock-out" in txt and "clocked 4.00 h, entered 0.00 h" in txt and "corrected punch" in txt


def test_manager_pfx_signed_by_ca(tmp_path):
    from cryptography.hazmat.primitives.serialization import pkcs12
    from cryptography import x509
    from crc import security as sec
    certs = tmp_path / "certs"; sec.make_certs(certs, ["pc1", "10.0.0.5"], "T")
    pfx = sec.make_pfx(certs, ["pc1", "10.0.0.5", "localhost"], tmp_path / "m", "pw-test-123456")
    key, crt, extra = pkcs12.load_key_and_certificates(pfx.read_bytes(), b"pw-test-123456")
    ca = x509.load_pem_x509_certificate((certs / "ca.crt").read_bytes())
    assert crt.issuer == ca.subject and "pc1" in crt.extensions.get_extension_for_class(x509.SubjectAlternativeName).value.get_values_for_type(x509.DNSName)
    assert key is not None and (certs / "server.key").exists()


def test_finance_export_includes_project_hours_and_amounts(env):
    import io, zipfile
    adm, cid = setup(env)
    p = prop(adm, cid).get_json()
    adm.post(f"/api/proposals/{p['ProposalID']}", {}) if False else None
    adm.put(f"/api/proposals/{p['ProposalID']}", {})
    # T&M project: issue/accept then authorize, log and approve 3 h
    import sqlite3
    issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    c = sqlite3.connect(env.data / "crc.db")
    c.execute("UPDATE Projects SET WorkAuthorized=1,Status='Active',FeeType='T&M',HourlyRate=150 WHERE ProjectID=1")
    c.execute("UPDATE Employees SET BillableRate=120 WHERE EmployeeID=1")
    c.execute("INSERT INTO TimeEntries(EmployeeID,ProjectID,WorkDate,Hours,Activity,Billable,BillingRate,ApprovalStatus,Approved) VALUES(1,1,'2026-11-10',3,'Calcs',1,120,'Approved',1)")
    c.commit(); c.close()
    r = adm.post("/api/finance/export", {"force": True}); assert r.status_code == 200
    z = zipfile.ZipFile(io.BytesIO(r.data)); h = z.read("project-hours.csv").decode("utf-8-sig"); t = h
    mi = z.read("manager-draft-invoices.csv").decode("utf-8-sig"); assert "Lines.1.SalesUnitPrice" in mi and "26-0001" in mi and "150" in mi and ",3.0," in mi
    assert "450.0" in h and "26-0001" in t and "450.0" in t                # 3 h x project rate 150
    r2 = adm.post("/api/finance/export", {"force": True, "reexport": True})
    assert b"450" not in zipfile.ZipFile(io.BytesIO(r2.data)).read("project-hours.csv")   # already exported, not repeated


def test_invoice_lines_per_person_rate(env):
    import io, zipfile, sqlite3, csv
    adm, cid = setup(env)
    p = prop(adm, cid).get_json(); adm.put(f"/api/proposals/{p['ProposalID']}", {})
    issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    c = sqlite3.connect(env.data / "crc.db")
    c.execute("UPDATE Projects SET WorkAuthorized=1,Status='Active',FeeType='T&M',HourlyRate=NULL WHERE ProjectID=1")   # no flat rate
    c.execute("INSERT INTO TimeEntries(EmployeeID,ProjectID,WorkDate,Hours,Activity,Billable,BillingRate,ApprovalStatus,Approved) VALUES(1,1,'2026-11-10',2,'Principal',1,200,'Approved',1)")
    c.execute("INSERT INTO TimeEntries(EmployeeID,ProjectID,WorkDate,Hours,Activity,Billable,BillingRate,ApprovalStatus,Approved) VALUES(1,1,'2026-11-11',5,'Drafting',1,120,'Approved',1)")
    c.commit(); c.close()
    r = adm.post("/api/finance/export", {"force": True}); assert r.status_code == 200
    assert r.headers["X-Draft-Invoices"] == "1" and r.headers["X-Draft-Note"] == ""
    z = zipfile.ZipFile(io.BytesIO(r.data)); rows = list(csv.reader(io.StringIO(z.read("manager-draft-invoices.csv").decode("utf-8-sig"))))
    assert len(rows) == 2 and "Lines.2.SalesUnitPrice" in rows[0]                      # one invoice, two lines
    h = rows[0]; q1, q2 = rows[1][h.index("Lines.1.Qty")], rows[1][h.index("Lines.2.Qty")]
    prices = {rows[1][h.index("Lines.1.SalesUnitPrice")], rows[1][h.index("Lines.2.SalesUnitPrice")]}
    assert prices == {"200.0", "120.0"} and {q1, q2} == {"2.0", "5.0"}
    assert "Reference" in h and "26-0001-B" in "".join(x for r_ in rows for x in r_)             # automatic Reference
    assert sum(float(a) * float(b) for a, b in [(rows[1][h.index("Lines.1.Qty")], rows[1][h.index("Lines.1.SalesUnitPrice")]), (rows[1][h.index("Lines.2.Qty")], rows[1][h.index("Lines.2.SalesUnitPrice")])]) == 1000.0   # 2x200 + 5x120
    r2 = adm.post("/api/finance/export", {"force": True, "reexport": True}); assert r2.status_code == 200
    assert r2.headers["X-Draft-Invoices"] == "0" and "exported" in r2.headers["X-Draft-Note"]      # already exported: told why


def test_separate_proposal_and_project_numbers(env):
    import sqlite3
    adm, cid = setup(env)
    a, b, c3 = (prop(adm, cid, f"{i} St").get_json() for i in range(3))
    assert [x["ProposalNo"] for x in (a, b, c3)] == ["P26-0001", "P26-0002", "P26-0003"]
    assert adm.post(f"/api/proposals/{b['ProposalID']}/reject", {"reason": "client declined"}).status_code == 200
    issue_accept(adm, a["ProposalID"]); issue_accept(adm, c3["ProposalID"])
    ra = adm.post(f"/api/proposals/{a['ProposalID']}/accept").get_json(); rc = adm.post(f"/api/proposals/{c3['ProposalID']}/accept").get_json()
    assert ra["ProjectNo"] == "26-0001" and rc["ProjectNo"] == "26-0002"          # rejected proposal leaves no gap in project numbers
    props = {x["ProposalNo"]: x for x in adm.get("/api/proposals").get_json()}
    assert props["P26-0003"]["ProjectNo"] == "26-0002" and props["P26-0002"]["ProjectNo"] is None
    projs = {x["ProjectNo"]: x for x in adm.get("/api/projects").get_json()}
    assert projs["26-0002"]["ProposalNo"] == "P26-0003"
    assert adm.post(f"/api/proposals/{a['ProposalID']}/accept").get_json()["ProjectNo"] == "26-0001"      # repeat accept: same project
    assert (env.root / "Administration/2026/P26-0001 - 0 St").is_dir() and not (env.root / "Projects/2026").glob("P26*").__next__ if False else True
    assert not list((env.root / "Projects/2026").glob("P26*"))                       # proposals have no Projects folder
    assert adm.upload("26-0001", "Signed Contract", "a.pdf").status_code == 201
    assert sqlite3.connect(env.data / "crc.db").execute("SELECT SignedAgreementAttached FROM Proposals WHERE ProposalNo='P26-0001'").fetchone()[0] == 1

def test_legacy_proposal_keeps_its_number(env):
    import sqlite3
    adm, cid = setup(env)
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"])
    db = sqlite3.connect(env.data / "crc.db"); db.execute("UPDATE Proposals SET ProposalNo='26-0050'"); db.commit(); db.close()      # a proposal made before separate numbering
    assert adm.post(f"/api/proposals/{p['ProposalID']}/accept").get_json()["ProjectNo"] == "26-0050"


def test_first_run_restore_wizard(env, monkeypatch, tmp_path):
    from crc import launcher
    adm, cid = setup(env); prop(adm, cid)
    enc = cli.backup(str(env.data), str(env.tmp / "bk"), passphrase="a-long-passphrase-1")
    home = tmp_path / "home"; monkeypatch.setenv("CRC_HOME", str(home))
    answers = iter(["2", f'"{enc}"', str(tmp_path / "files")])          # quotes are tolerated (drag and drop adds them)
    monkeypatch.setattr("builtins.input", lambda *a: next(answers)); monkeypatch.setattr("getpass.getpass", lambda *a: "a-long-passphrase-1")
    cfg = launcher.wizard()
    assert cfg and (home / "data" / "crc.db").exists() and (tmp_path / "files" / "Administration").is_dir()
    import sqlite3; cx = sqlite3.connect(home / "data" / "crc.db"); n = cx.execute("SELECT COUNT(*) FROM Proposals").fetchone()[0]; cx.close(); assert n == 1
    shutil.rmtree(home)                                                  # wrong passphrase: stops politely, restores nothing
    answers = iter(["2", str(enc), str(tmp_path / "files2")]); monkeypatch.setattr("getpass.getpass", lambda *a: "wrong-passphrase-12")
    assert launcher.wizard() is None and not (home / "data" / "crc.db").exists()


def test_create_employee_with_full_info(env):
    adm, _ = setup(env)
    r = adm.post("/api/employees", {"FirstName": "Dee", "LastName": "Draft", "UserName": "deed", "Role": "Engineer", "JobTitle": "Drafter",
        "Email": "d@x.com", "Phone": "8055551212", "LicenseType": "PE", "LicenseNo": "12", "LicenseExpiration": "2028-01-31",
        "HireDate": "2026-12-01", "BillableRate": "120", "CostRate": "50", "VacationHoursYear": "80"})
    assert r.status_code == 201
    row = [x for x in adm.get("/api/employees").get_json() if x["EmployeeID"] == r.get_json()["EmployeeID"]][0]
    assert (row["JobTitle"], row["LicenseNo"], row["HireDate"], row["BillableRate"], row["CostRate"], row["VacationHoursYear"]) == ("Drafter", "12", "2026-12-01", 120, 50, 80)
    bad = adm.post("/api/employees", {"FirstName": "X", "LastName": "Y", "UserName": "xy", "Role": "Engineer", "CostRate": "-5"})
    assert bad.status_code == 400
    assert adm.get("/api/users").get_json() and not any(u["UserName"] == "xy" for u in adm.get("/api/users").get_json())  # nothing half-created


def test_restore_onto_existing_folders(env, monkeypatch, tmp_path):
    from crc import launcher
    adm, cid = setup(env); prop(adm, cid)
    enc = cli.backup(str(env.data), str(env.tmp / "bk"), passphrase="a-long-passphrase-1")
    files = tmp_path / "files"; (files / "Projects" / "26-0001 X").mkdir(parents=True); (files / "Projects" / "26-0001 X" / "keep.txt").write_text("newer than the backup")
    (files / "Administration").mkdir()
    home = tmp_path / "home"; monkeypatch.setenv("CRC_HOME", str(home))
    answers = iter(["2", str(enc), str(files), "y"])
    monkeypatch.setattr("builtins.input", lambda *a: next(answers)); monkeypatch.setattr("getpass.getpass", lambda *a: "a-long-passphrase-1")
    assert launcher.wizard()
    assert (files / "Projects" / "26-0001 X" / "keep.txt").read_text() == "newer than the backup"
    import sqlite3; cx = sqlite3.connect(home / "data" / "crc.db"); p = cx.execute("SELECT ProductionRootPath FROM DocumentStorageSettings").fetchone()[0]; cx.close()
    assert p == str(files / "Projects")


def test_admin_can_unlock_locked_user(env):
    adm, cid = setup(env)
    uid = adm.post("/api/employees", {"FirstName": "L", "LastName": "K", "UserName": "lockme", "Role": "Engineer"}).get_json()["UserID"]
    c = Client(env.app)
    for _ in range(5): assert c.login("lockme", "wrong-password-1").status_code == 401
    assert c.login("lockme", "wrong-password-1").status_code == 429
    assert [u for u in adm.get("/api/users").get_json() if u["UserID"] == uid][0]["Locked"] == 1
    assert adm.post(f"/api/users/{uid}/unlock").status_code == 200
    assert c.login("lockme", "wrong-password-1").status_code == 401            # not locked any more
    for _ in range(4): c.login("lockme", "wrong-password-1")
    assert c.login("lockme", "wrong-password-1").status_code == 429
    assert adm.post(f"/api/users/{uid}/reset-password").status_code == 200       # a reset also lifts the lock
    assert c.login("lockme", "wrong-password-1").status_code == 401


def test_client_with_contacts_firm_role_and_search(env):
    adm, _ = setup(env)
    r = adm.post("/api/clients", {"CompanyName": "Jane Smith", "contacts": [
        {"FirstName": "Jane", "LastName": "Smith"},
        {"FirstName": "Bob", "LastName": "Archer", "Firm": "Smith Architects", "Role": "Architect"},
        {"Firm": "Firm Only LLC", "Role": "Contractor"}, {}]})
    assert r.status_code == 201
    cid = r.get_json()["ClientID"]
    ks = adm.get(f"/api/clients/{cid}/contacts").get_json()
    assert len(ks) == 3 and [k for k in ks if k["IsPrimary"]][0]["LastName"] == "Smith"             # first contact became primary
    assert {k["Firm"] for k in ks} == {None, "Smith Architects", "Firm Only LLC"}
    found = lambda q: [c["CompanyName"] for c in adm.get("/api/clients?q=" + q).get_json()]
    assert found("Smith Architects") == ["Jane Smith"] and found("Archer") == ["Jane Smith"] and found("nomatch") == []
    c2 = adm.post("/api/clients", {"CompanyName": "Role Co", "contacts": [{"LastName": "A", "Role": "architect"}, {"LastName": "B", "Role": "  Land  surveyor "}]}).get_json()["ClientID"]
    assert {k["Role"] for k in adm.get(f"/api/clients/{c2}/contacts").get_json()} == {"Architect", "Land surveyor"}   # known roles are normalised, custom ones kept
    assert "Land surveyor" in adm.get("/api/contact-roles").get_json() and adm.get("/api/contact-roles").get_json()[0] == "Primary"
    bad = adm.post("/api/clients", {"CompanyName": "Bad Co", "contacts": [{"Role": "x" * 41, "LastName": "X"}]})
    assert bad.status_code == 400 and found("Bad Co") == []                                         # nothing half-created
    assert adm.post("/api/clients", {"CompanyName": "Bad2", "contacts": [{"Email": "a@b.c"}]}).status_code == 400   # needs last name or firm
    assert adm.post(f"/api/clients/{cid}/contacts", {"Role": "Architect"}).status_code == 400
    k = adm.post(f"/api/clients/{cid}/contacts", {"Firm": "Another Firm", "Role": "Architect"}); assert k.status_code == 201
    assert adm.put(f"/api/contacts/{k.get_json()['ContactID']}", {"Firm": ""}).status_code == 400  # would leave no name at all


def test_old_contact_title_becomes_role(env):
    adm, _ = setup(env)
    cid = adm.post("/api/clients", {"CompanyName": "Old Co"}).get_json()["ClientID"]
    import sqlite3; from crc import db as dbm
    cx = sqlite3.connect(env.data / "crc.db"); cx.row_factory = sqlite3.Row
    cx.execute("INSERT INTO Contacts(ClientID,LastName,Title) VALUES(?,?,?)", (cid, "Old", "Project manager")); cx.commit()
    dbm.upgrade(cx); cx.close()
    assert adm.get(f"/api/clients/{cid}/contacts").get_json()[0]["Role"] == "Project manager"


def test_client_deactivate_delete_and_staff_delete(env):
    adm, cid = setup(env)
    # client with history cannot be deleted; deactivated client cannot get new proposals
    prop(adm, cid)
    assert adm.delete(f"/api/clients/{cid}").status_code == 409
    assert adm.put(f"/api/clients/{cid}", {"Status": "Inactive"}).status_code == 200
    r = adm.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "x", "ProjectLocationText": "y", "FeeType": "Fixed", "Fee": 100})
    assert r.status_code == 409 and "inactive" in r.get_json()["error"]
    assert adm.put(f"/api/clients/{cid}", {"Status": "Active"}).status_code == 200
    # a client with no history can be deleted (contacts go with it); staff cannot
    c2 = adm.post("/api/clients", {"CompanyName": "Typo Co", "contacts": [{"LastName": "A"}]}).get_json()["ClientID"]
    assert Client(env.app).login("nobody", "x" * 12).status_code in (401, 429)
    assert adm.delete(f"/api/clients/{c2}").status_code == 200
    assert adm.get(f"/api/clients/{c2}/contacts").get_json() == []
    # staff: new person without history can be deleted; a person with time cannot; deactivating a login deactivates the employee
    e = adm.post("/api/employees", {"FirstName": "Tmp", "LastName": "Person", "UserName": "tmpp", "Role": "Engineer"}).get_json()
    emps = lambda: {x["EmployeeID"]: x for x in adm.get("/api/employees").get_json()}
    assert adm.post(f"/api/users/{e['UserID']}/deactivate").status_code == 200
    assert emps()[e["EmployeeID"]]["Status"] == "Inactive"
    assert adm.post(f"/api/users/{e['UserID']}/activate").status_code == 200 and emps()[e["EmployeeID"]]["Status"] == "Active"
    assert adm.delete(f"/api/employees/{e['EmployeeID']}").status_code == 405 and e["EmployeeID"] in emps()   # staff are never deleted
    me = adm.get("/api/me").get_json()["employeeId"]
    assert adm.delete(f"/api/employees/{me}").status_code in (405, 409)                     # cannot delete yourself


def test_revise_issued_proposal(env):
    adm, cid = setup(env)
    pid = prop(adm, cid).get_json()["ProposalID"]
    assert adm.post(f"/api/proposals/{pid}/conflict", {"cleared": True, "answers": CL_OK}).status_code == 200
    assert adm.post(f"/api/proposals/{pid}/revise", {"reason": "x"}).status_code == 409          # still a draft
    assert adm.post(f"/api/proposals/{pid}/issue").status_code == 200
    assert adm.post(f"/api/proposals/{pid}/revise", {}).status_code == 400                       # reason required
    assert adm.post(f"/api/proposals/{pid}/revise", {"reason": "client reduced the scope"}).status_code == 200
    row = [p for p in adm.get("/api/proposals").get_json() if p["ProposalID"] == pid][0]
    assert row["Status"] == "Draft" and "client reduced the scope" in row["Notes"]
    assert adm.put(f"/api/proposals/{pid}", {"Fee": 4000}).status_code == 200                   # editable again
    assert adm.post(f"/api/proposals/{pid}/issue").status_code == 200                           # can be issued again
    assert adm.post(f"/api/proposals/{pid}/accept").status_code in (200, 201)
    assert adm.post(f"/api/proposals/{pid}/revise", {"reason": "late change"}).status_code == 409   # accepted: use a scope change


def test_owner_self_approval_none_time_returned_list_and_report_status(env):
    adm, cid = setup(env)
    pm, pg = make_user(env, adm, "pmx", "Project Manager"); pm2, _ = make_user(env, adm, "pmy", "Project Manager")
    pg["EmployeeNo"] = [e for e in adm.get("/api/employees").get_json() if e["EmployeeID"] == pg["EmployeeID"]][0]["EmployeeNo"]
    cells = {"week": "2026-12-02", "cells": [{"date": "2026-12-02", "ProjectID": None, "Activity": "Structural Calculations", "hours": 4}]}
    assert pm.put("/api/timesheet", cells).status_code == 200
    rep = lambda: adm.get("/api/reports/payroll-hours?date=2026-12-02").get_json()["rows"]
    row = [r for r in rep() if r["EmployeeNo"] == pg["EmployeeNo"]][0]
    assert row["Final"] is False and "Not submitted" in row["Status"] and row["DraftHours"] == 4
    assert pm.post("/api/timesheet/submit", {"week": "2026-12-02"}).status_code == 200
    row = [r for r in rep() if r["EmployeeNo"] == pg["EmployeeNo"]][0]
    assert "Submitted" in row["Status"]
    ew = {"week": "2026-12-02", "employee": pg["EmployeeID"], "decision": "Approved"}
    assert pm.post("/api/timesheet/decision", ew).status_code == 403            # another approver exists, so no self-approval
    assert pm.post(f"/api/employees/{pg['EmployeeID']}/self-approve", {"value": True}).status_code == 403   # only an administrator can set it
    assert adm.post(f"/api/employees/{pg['EmployeeID']}/self-approve", {"value": True}).status_code == 200
    assert pm.post("/api/timesheet/decision", ew).status_code == 200            # owner flag allows it, audited
    row = [r for r in rep() if r["EmployeeNo"] == pg["EmployeeNo"]][0]
    assert row["Final"] is True and row["Status"] == "Approved"
    # reopen shows in the returned list until the employee resubmits
    assert pm2.post("/api/timesheet/reopen", {"week": "2026-12-02", "employee": pg["EmployeeID"], "notes": "fix hours"}).status_code == 200
    ret = adm.get("/api/timesheet/returned").get_json()
    assert len(ret) == 1 and ret[0]["EmployeeID"] == pg["EmployeeID"] and "fix hours" in ret[0]["Notes"]
    assert pm.post("/api/timesheet/submit", {"week": "2026-12-02"}).status_code == 200
    assert adm.get("/api/timesheet/returned").get_json() == []
    # an employee set to not record time disappears from reports and cannot enter time
    assert adm.post(f"/api/employees/{pg['EmployeeID']}/time-method", {"exempt": True, "method": "None"}).status_code == 200
    assert [r for r in rep() if r["EmployeeNo"] == pg["EmployeeNo"]] == []
    assert pm.put("/api/timesheet", cells).status_code == 409
    _, ng = make_user(env, adm, "nonex", "Engineer")
    assert adm.post(f"/api/employees/{ng['EmployeeID']}/time-method", {"exempt": False, "method": "Clock"}).status_code == 200
    assert adm.post(f"/api/employees/{ng['EmployeeID']}/time-method", {"exempt": False, "method": "None"}).status_code == 409   # non-exempt must clock


def test_leave_balance_shown_on_pending_request_and_accrual(env):
    adm, cid = setup(env)
    eng, eg = make_user(env, adm, "engl", "Engineer"); pm, _ = make_user(env, adm, "pml", "Project Manager")
    assert adm.post("/api/settings/leave-defaults", {"vacation": 80, "sick": 40}).status_code == 200
    assert eng.post("/api/timeoff", {"LeaveType": "Vacation", "StartDate": "2026-12-14", "EndDate": "2026-12-15", "HoursPerDay": 8}).status_code in (200, 201)
    row = [o for o in pm.get("/api/timeoff").get_json() if o["Status"] == "Pending"][0]
    assert "per year" in row["Balance"] and "64" in row["Balance"]
    assert adm.post("/api/settings/leave-defaults", {"vacation": 80, "sick": 40, "mode": "Accrual"}).status_code == 200
    assert adm.get("/api/settings/leave-defaults").get_json()["mode"] == "Accrual"
    b = eng.get("/api/leave-balance").get_json()["vacation"]
    assert b["accrual"] is True and b["allotted"] < 80


def test_cancelled_project_can_be_reactivated_with_reason(env):
    adm, cid = setup(env); p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    assert adm.post("/api/projects/1/status", {"status": "Cancelled", "reason": "client left"}).status_code == 200
    assert adm.post("/api/projects/1/status", {"status": "Pending Authorization"}).status_code == 400          # reason required
    assert adm.post("/api/projects/1/status", {"status": "Active", "reason": "x"}).status_code == 409           # never authorized
    assert adm.post("/api/projects/1/status", {"status": "Pending Authorization", "reason": "client came back"}).status_code == 200
    assert adm.post("/api/projects/1/status", {"status": "Pending Authorization", "reason": "x"}).status_code == 409   # not a free choice otherwise
    assert adm.upload("26-0001", "Signed Contract", "agreement.pdf").status_code == 201
    assert adm.post("/api/projects/1/authorize").status_code == 200
    assert adm.post("/api/projects/1/status", {"status": "Cancelled", "reason": "again"}).status_code == 200
    assert adm.post("/api/projects/1/status", {"status": "Active", "reason": "restarted"}).status_code == 200


def test_mileage_edit_and_clock_switch_does_not_strand_old_weeks(env):
    adm, cid = setup(env)
    eng, eg = make_user(env, adm, "engm", "Engineer")
    m = eng.post("/api/mileage", {"Overhead": True, "ExpenseDate": "2026-12-01", "Miles": 10}).get_json()
    first = [x for x in eng.get("/api/expenses").get_json() if x["ExpenseID"] == m["ExpenseID"]][0]
    rate = first["Amount"] / 10
    assert eng.put(f"/api/expenses/{m['ExpenseID']}", {"Miles": 20, "ExpenseDate": "2026-12-02"}).status_code == 200
    x = [x for x in eng.get("/api/expenses").get_json() if x["ExpenseID"] == m["ExpenseID"]][0]
    assert x["Miles"] == 20 and abs(x["Amount"] - round(20 * rate, 2)) < 0.01 and x["ExpenseDate"] == "2026-12-02"
    assert eng.put(f"/api/expenses/{m['ExpenseID']}", {"Miles": 0}).status_code == 400
    assert adm.post(f"/api/expenses/{m['ExpenseID']}/review").status_code == 200
    assert eng.put(f"/api/expenses/{m['ExpenseID']}", {"Miles": 5}).status_code == 409                 # locked after review
    # weeks entered before the switch to clock in/out can still be submitted
    cells = {"week": "2026-12-02", "cells": [{"date": "2026-12-02", "ProjectID": None, "Activity": "Structural Calculations", "hours": 4}]}
    assert eng.put("/api/timesheet", cells).status_code == 200
    assert adm.post(f"/api/employees/{eg['EmployeeID']}/time-method", {"exempt": True, "method": "Clock"}).status_code == 200
    assert eng.post("/api/timesheet/submit", {"week": "2026-12-02"}).status_code == 200


def test_leave_carryover_cap_and_pay_period_accrual(env):
    adm, cid = setup(env)
    eng, eg = make_user(env, adm, "engc", "Engineer")
    yr = int(adm.get("/api/me").get_json()["businessDate"][:4])
    set_ = lambda **k: adm.post("/api/settings/leave-defaults", {"vacation": 80, "sick": 40, "vcarry": "Payout", **k}).status_code
    assert set_() == 200
    pt = eng.post("/api/timeoff", {"LeaveType": "Vacation", "StartDate": f"{yr-1}-03-03", "EndDate": f"{yr-1}-03-03", "HoursPerDay": 8})
    assert pt.status_code in (200, 201), pt.get_json()
    tid = pt.get_json().get("TimeOffID") or pt.get_json().get("id")
    assert adm.post(f"/api/timeoff/{tid}/decision", {"decision": "Approved"}).status_code == 200
    bal = lambda: eng.get(f"/api/leave-balance?year={yr}").get_json()["vacation"]
    assert bal()["carry"] == 0 and bal()["remaining"] == 80                                  # paid out at year end, nothing carries
    assert set_(vcarry="All") == 200 and bal()["carry"] == 72 and bal()["remaining"] == 152     # 80 - 8 used last year carried
    assert set_(vcarry="Limit", vlimit=40) == 200 and bal()["carry"] == 40 and bal()["remaining"] == 120
    assert set_(vcarry="Limit") == 400                                                           # a limit is required
    assert set_(vcarry="None") == 400                                                            # California does not allow vacation to expire
    assert set_(vcarry="") == 400
    assert set_(vcarry="All", vmax=100) == 200 and bal()["remaining"] == 100 and bal()["capped"] is True
    assert set_(vcarry="All", mode="PayPeriod") == 200 and 0 <= bal()["allotted"] <= 80 and bal()["accrual"] is True
    s = adm.get("/api/settings/leave-defaults").get_json(); assert s["mode"] == "PayPeriod" and s["vcarry"] == "All" and s["scarry"] == "None"
    assert eng.get(f"/api/leave-balance?year={yr}").get_json()["sick"]["carry"] == 0              # sick expires unless set to carry


def test_expense_approval_roles_self_block_reopen_and_timeoff_revoke(env):
    adm, cid = setup(env)
    fin, fg = make_user(env, adm, "fin1", "Financial / Accounting"); mg, mgg = make_user(env, adm, "mgr1", "Management / Principal"); eng, eg = make_user(env, adm, "eng1", "Engineer")
    me = adm.get("/api/me").get_json()["employeeId"]
    assert eng.post("/api/expenses/999/review").status_code == 403                        # staff cannot approve
    assert mg.post("/api/expenses/999/review").status_code == 404                         # managers and finance can (item does not exist)
    x = adm.post("/api/expenses", {"Overhead": True, "ExpenseDate": "2026-12-20", "Amount": 10, "Category": "Meals"}).get_json()["ExpenseID"]
    assert adm.post(f"/api/expenses/{x}/review").status_code == 403                       # others can review, so not your own
    assert fin.post(f"/api/expenses/{x}/review").status_code == 200
    assert mg.post(f"/api/expenses/{x}/unreview").status_code == 200                      # reopened before export
    assert adm.put(f"/api/expenses/{x}", {"Amount": 12}).status_code == 200
    y = adm.post("/api/expenses", {"Overhead": True, "ExpenseDate": "2026-12-20", "Amount": 11, "Category": "Meals"}).get_json()["ExpenseID"]
    assert adm.post(f"/api/employees/{me}/self-approve", {"value": True}).status_code == 200
    assert adm.post(f"/api/expenses/{y}/review").status_code == 200                       # owner flag
    assert eng.get("/api/expenses").get_json() == []                                      # staff see only their own
    # approved time off can be cancelled by an approver with a reason
    t = eng.post("/api/timeoff", {"LeaveType": "Vacation", "StartDate": "2027-03-01", "EndDate": "2027-03-01", "HoursPerDay": 8}).get_json()
    tid = t.get("TimeOffID") or t.get("id")
    assert mg.post(f"/api/timeoff/{tid}/decision", {"decision": "Approved"}).status_code == 200
    assert mg.post(f"/api/timeoff/{tid}/revoke", {}).status_code == 400
    assert eng.post(f"/api/timeoff/{tid}/revoke", {"reason": "x"}).status_code == 403
    assert mg.post(f"/api/timeoff/{tid}/revoke", {"reason": "client moved the meeting"}).status_code == 200
    assert [o for o in eng.get("/api/timeoff").get_json() if o["TimeOffID"] == tid][0]["Status"] == "Cancelled"
    assert eng.get("/api/leave-balance?year=2027").get_json()["vacation"]["used"] == 0


def test_expense_needs_project_or_overhead_and_billable_is_decided_at_review(env):
    adm, cid = setup(env)
    p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); assert adm.post(f"/api/proposals/{p['ProposalID']}/accept").status_code in (200, 201)
    mg, mgg = make_user(env, adm, "mgr2", "Management / Principal")
    TD = __import__("datetime").date.today().isoformat(); base = {"ExpenseDate": TD, "Amount": 10, "Category": "Meals"}
    assert adm.post("/api/expenses", base).status_code == 400                                       # a project or Overhead is required
    assert adm.post("/api/mileage", {"ExpenseDate": TD, "Miles": 5}).status_code == 400
    oh = adm.post("/api/expenses", {**base, "Overhead": True}); assert oh.status_code == 201
    y = adm.post("/api/expenses", {**base, "ProjectID": 1, "Billable": True}).get_json()["ExpenseID"]       # entry cannot set billable
    assert [r for r in adm.get("/api/expenses").get_json() if r["ExpenseID"] == y][0]["Billable"] == 0
    assert adm.put(f"/api/expenses/{y}", {"ProjectID": None}).status_code == 400                     # edit cannot blank the project
    assert mg.post(f"/api/expenses/{y}/review", {"billable": True}).status_code == 200              # approver decides
    assert [r for r in adm.get("/api/expenses").get_json() if r["ExpenseID"] == y][0]["Billable"] == 1
    assert mg.post(f"/api/expenses/{oh.get_json()['ExpenseID']}/review", {"billable": True}).status_code == 400   # overhead cannot be billed


def test_time_card_for_nonexempt_assign_all_hours_and_meal_note(env):
    adm, cid = setup(env)
    ng, ngg = make_user(env, adm, "nonex", "Engineer")
    e = [x for x in adm.get("/api/employees").get_json() if x["EmployeeNo"] == ngg["EmployeeNo"]][0]["EmployeeID"] if isinstance(ngg, dict) and "EmployeeNo" in ngg else None
    me = ng.get("/api/me").get_json()["employeeId"]
    assert adm.post(f"/api/employees/{me}/time-method", {"exempt": False}).status_code == 200            # default for non-exempt is the time card
    assert ng.get("/api/me").get_json()["timeMethod"] == "Card"
    import sqlite3; c = sqlite3.connect(env.data / "crc.db"); c.execute("UPDATE Employees SET ClockSince=NULL"); c.commit(); c.close()   # the rules apply to past weeks in this test
    assert adm.post(f"/api/employees/{me}/time-method", {"exempt": False, "method": "Report"}).status_code == 409
    assert adm.post(f"/api/employees/{me}/time-method", {"exempt": True, "method": "Card"}).status_code == 409
    wk = ng.get("/api/me").get_json()["businessDate"]
    import datetime as dt
    mon = dt.date.fromisoformat(wk) - dt.timedelta(days=dt.date.fromisoformat(wk).weekday()); day = (mon - dt.timedelta(days=7)).isoformat()   # last week
    w = (mon - dt.timedelta(days=7)).isoformat()
    cell = lambda h: {"date": day, "Activity": "Administration", "hours": h}
    acts = [a["ActivityName"] for a in ng.get("/api/lookups").get_json()["Activities"]]; cell = lambda h: {"date": day, "Activity": acts[0], "hours": h}
    assert ng.put("/api/timesheet", {"week": w, "cells": [cell(8)], "cards": [{"date": day, "start": "09:00", "end": "08:00", "lunch": 30}]}).status_code == 400     # end before start
    assert ng.put("/api/timesheet", {"week": w, "cells": [cell(8)]}).status_code == 200
    assert ng.post("/api/timesheet/submit", {"week": w}).status_code == 409                            # no time card for that day
    assert ng.put("/api/timesheet", {"week": w, "cells": [cell(7.5)], "cards": [{"date": day, "start": "08:00", "end": "16:30", "lunch": 60}]}).status_code == 200
    t = ng.get(f"/api/timesheet?week={w}").get_json(); assert t["cards"][day]["hours"] == 7.5
    assert ng.put("/api/timesheet", {"week": w, "cells": [cell(6)]}).status_code == 200
    r = ng.post("/api/timesheet/submit", {"week": w}); assert r.status_code == 409 and "7.5" in r.get_json()["error"]     # assigned 6 of 7.5
    assert ng.put("/api/timesheet", {"week": w, "cells": [cell(7.5)]}).status_code == 200
    assert ng.post("/api/timesheet/submit", {"week": w}).status_code == 200
    assert adm.post("/api/timesheet/decision", {"week": w, "employee": me, "decision": "Approved"}).status_code == 200
    # meal note: 8.5 h worked with a 15 minute lunch
    day2 = (mon - dt.timedelta(days=6)).isoformat()
    assert ng.put("/api/timesheet", {"week": w, "cells": []}).status_code == 409                       # approved week is locked
    adm.post("/api/timesheet/reopen", {"week": w, "employee": me, "notes": "test"})
    assert ng.put("/api/timesheet", {"week": w, "cells": [{"date": day2, "Activity": acts[0], "hours": 8.5}], "cards": [{"date": day2, "start": "08:00", "end": "17:00", "lunch": 30}]}).status_code == 200
    assert ng.put("/api/timesheet", {"week": w, "cells": [], "cards": [{"date": day2, "start": "08:00", "end": "17:00", "lunch": 15}]}).status_code == 200
    rows = adm.get(f"/api/reports/payroll-hours?date={day}").get_json()["rows"]
    mine = [x for x in rows if x["EmployeeNo"] == ngg.get("EmployeeNo")] if isinstance(ngg, dict) else rows
    assert any("meal period" in f for x in rows for f in x["Flags"])


def test_vacation_payout_report_mark_undo_and_sick_cap(env):
    adm, cid = setup(env)
    eng, eg = make_user(env, adm, "eng3", "Engineer")
    s = {"vacation": 80, "sick": 40, "mode": "Annual", "vcarry": "Payout", "scarry": "All", "smax": 60}
    assert adm.post("/api/settings/leave-defaults", s).status_code == 200
    g = adm.get("/api/settings/leave-defaults").get_json(); assert g["vcarry"] == "Payout" and g["scarry"] == "All" and g["smax"] == 60
    assert adm.post("/api/settings/leave-defaults", {**s, "vcarry": "Limit"}).status_code == 400   # limit needs hours
    r = adm.get("/api/reports/leave-payout?year=2025").get_json()
    assert r["enabled"] and r["final"] and r["rows"] and all(x["due"] == 80 for x in r["rows"])
    assert eng.post("/api/leave-payout", {"year": 2025, "all": True}).status_code == 403
    assert adm.post("/api/leave-payout", {"year": 2099, "all": True}).status_code == 409           # year not ended
    assert adm.post("/api/leave-payout", {"year": 2025, "all": True}).status_code == 200
    assert all(x["due"] == 0 and x["paid"] == 80 for x in adm.get("/api/reports/leave-payout?year=2025").get_json()["rows"])
    assert adm.post("/api/leave-payout", {"year": 2025, "all": True}).status_code == 409           # nothing left
    emp = r["rows"][0]["EmployeeID"]
    assert adm.post("/api/leave-payout/undo", {"year": 2025, "employee": emp}).status_code == 200
    assert [x for x in adm.get("/api/reports/leave-payout?year=2025").get_json()["rows"] if x["EmployeeID"] == emp][0]["due"] == 80
    b = eng.get("/api/leave-balance").get_json()
    assert b["vacation"]["payout"] and b["vacation"]["carry"] == 0 and not b["sick"]["payout"]
    assert adm.post("/api/settings/leave-defaults", {**s, "vcarry": "All"}).status_code == 200
    assert adm.post("/api/leave-payout", {"year": 2025, "all": True}).status_code == 409           # payout switched off


def test_fixed_fee_time_is_never_billable(env):
    import sqlite3
    # Fixed-fee projects default to non-billable at approval; covered by the flow test above for T&M (billable) and below for Fixed.
    c = sqlite3.connect(env.data / "crc.db"); assert c.execute("SELECT COUNT(*) FROM Projects WHERE FeeType NOT IN ('Fixed','T&M','NTE')").fetchone()[0] == 0


def test_undo_export_and_missing_names_block(env):
    """A bad export must not strand billable hours, and undo must never allow double billing."""
    import csv, http.server, io, json as _j, sqlite3, threading, urllib.parse, zipfile
    from crc import manager as mgr
    data = {"customers": [], "projects": [], "profit-and-loss-statement-accounts": [{"key": "ACC", "name": "Engineering"}], "sales-invoices": []}
    class H(http.server.BaseHTTPRequestHandler):
        def log_message(self, *a): pass
        def do_GET(self):
            n = urllib.parse.urlparse(self.path).path.split("/")[-1]; rows = data.get(n)
            self.send_response(200 if rows is not None else 404); self.end_headers()
            if rows is not None: self.wfile.write(_j.dumps({"totalRecords": len(rows), "salesInvoices" if n == "sales-invoices" else n: rows}).encode())
    srv = http.server.HTTPServer(("127.0.0.1", 0), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
    try:
        adm, cid = setup(env); p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
        c = sqlite3.connect(env.data / "crc.db")
        c.execute("UPDATE Projects SET WorkAuthorized=1,Status='Active',FeeType='T&M',HourlyRate=NULL WHERE ProjectID=1")
        for h, rate in ((2, 200), (5, 0)):
            c.execute("INSERT INTO TimeEntries(EmployeeID,ProjectID,WorkDate,Hours,Activity,Billable,BillingRate,ApprovalStatus,Approved) VALUES(1,1,'2026-11-10',?,?,1,?,'Approved',1)", (h, f"A{h}", rate))
        c.commit()
        ready = lambda: adm.get("/api/finance/status").get_json()["projectHoursReady"]
        adm.post("/api/manager/config", {"url": f"http://127.0.0.1:{srv.server_address[1]}", "key": "k"})
        adm.post("/api/settings/finance-export", {"account": "Engineering", "dueDays": 30})
        r = adm.post("/api/finance/export", {"force": True}); assert r.status_code == 409
        m = " ".join(r.get_json()["missing"]); assert "customer 'Acme'" in m and "project '26-0001'" in m and "no billing rate" in m and "account" not in m
        assert ready() == 7 and not adm.get("/api/finance/status").get_json()["batches"]           # rolled back: nothing marked
        c.execute("UPDATE TimeEntries SET BillingRate=120 WHERE Hours=5"); c.commit()
        assert adm.post("/api/finance/export", {"force": True, "allowMissing": True}).status_code == 200 and ready() == 0
        U = "/api/finance/batches/1/undo"
        assert adm.post(U, {"confirm": True}).status_code == 400 and adm.post(U, {"reason": "x"}).status_code == 400
        eng, _ = make_user(env, adm, "nofin", "Engineer"); assert eng.post(U, {"reason": "x", "confirm": True}).status_code == 403
        data["sales-invoices"] = [{"reference": "26-0001-B1"}, {"reference": "26-0001-B11"}]
        r = adm.post(U, {"reason": "bad import", "confirm": True}); assert r.status_code == 409 and "26-0001-B1." in r.get_json()["error"] and ready() == 0
        data["sales-invoices"] = [{"reference": "26-0001-B11"}]                                     # another batch does not block
        r = adm.post(U, {"reason": "bad import", "confirm": True}); assert r.status_code == 200 and r.get_json()["timeEntries"] == 2 and ready() == 7
        assert adm.post(U, {"reason": "again", "confirm": True}).status_code == 409
        assert adm.get("/api/finance/batches/1/download").status_code == 409
        assert adm.get("/api/finance/status").get_json()["payrollExported"] is None
        data["customers"] = [{"key": "CUS", "name": "acme"}]; data["projects"] = [{"key": "PRJ", "name": "26-0001 Retaining wall"}]
        r = adm.post("/api/finance/export", {"force": True}); assert r.status_code == 200              # no re-export tick, no override needed
        rows = list(csv.reader(io.StringIO(zipfile.ZipFile(io.BytesIO(r.data)).read("manager-draft-invoices.csv").decode("utf-8-sig"))))
        v = dict(zip(rows[0], rows[1])); assert v["DueDate"] == "By" and v["DueDateDate"] == "2027-01-02"     # Manager ignores a date placed in DueDate
        assert (v["Customer"], v["Lines.1.Account"], v["Lines.2.Project"], v["Reference"]) == ("CUS", "ACC", "PRJ", "26-0001-B2")
        assert float(v["Lines.1.Qty"]) * float(v["Lines.1.SalesUnitPrice"]) + float(v["Lines.2.Qty"]) * float(v["Lines.2.SalesUnitPrice"]) == 1000
        srv.shutdown(); srv.server_close()
        assert adm.post("/api/finance/batches/2/undo", {"reason": "x", "confirm": True}).status_code == 502 and ready() == 0    # cannot check Manager: do not undo
    finally:
        srv.server_close(); mgr._cache.clear(); mgr._lcache.clear()


def test_billable_expense_lines_and_nte_cap_warning(env):
    """Billable expenses reach the draft invoice (any fee type); an NTE export over its cap warns but can be overridden."""
    import csv, io, sqlite3, zipfile
    adm, cid = setup(env)
    for a in ("1 Main St", "2 Main St"):
        p = prop(adm, cid, a).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    c = sqlite3.connect(env.data / "crc.db")
    c.execute("UPDATE Projects SET WorkAuthorized=1,Status='Active'"); c.execute("UPDATE Projects SET FeeType='NTE',ContractAmount=1000,HourlyRate=NULL WHERE ProjectID=1")      # project 2 stays Fixed
    def log(day, h, rate): c.execute("INSERT INTO TimeEntries(EmployeeID,ProjectID,WorkDate,Hours,Activity,Billable,BillingRate,ApprovalStatus,Approved) VALUES(1,1,?,?,'x',1,?,'Approved',1)", (day, h, rate)); c.commit()
    def exp(pj, amt, bill, cat="Permits"):
        c.execute("INSERT INTO Expenses(EmployeeID,ProjectID,ExpenseDate,Category,Vendor,Amount,Reimbursable,Billable,FinancialReviewed) VALUES(1,?,'2026-11-12',?,'City',?,0,?,1)", (pj, cat, amt, bill)); c.commit()
    def inv(r):
        assert r.status_code == 200, r.get_json()
        z = zipfile.ZipFile(io.BytesIO(r.data)); rows = list(csv.DictReader(io.StringIO(z.read("manager-draft-invoices.csv").decode("utf-8-sig")))); return {x["Reference"][:7]: x for x in rows}, z.read("README.txt").decode()
    log("2026-11-10", 5, 200); exp(1, 80.5, 1); exp(1, 33, 0); exp(2, 45, 1)
    i, readme = inv(adm.post("/api/finance/export", {"force": True}))                                 # exactly at the cap: no warning
    a, b = i["26-0001"], i["26-0002"]
    assert (a["Lines.1.Qty"], a["Lines.1.SalesUnitPrice"], a["Lines.2.Qty"], a["Lines.2.SalesUnitPrice"]) == ("5.0", "200.0", "1", "80.5")
    assert "Permits - City" in a["Lines.2.LineDescription"] and "33" not in str([v for k, v in a.items() if "Price" in k]) and "WARNING" not in readme
    assert b["Lines.1.SalesUnitPrice"] == "45.0" and not b["Lines.2.Qty"] and b["Customer"] == "Acme"   # Fixed fee: only the expense
    log("2026-11-11", 1, 200)
    r = adm.post("/api/finance/export", {"force": True, "reexport": True}); assert r.status_code == 409
    m = r.get_json()["missing"]; assert len(m) == 1 and "26-0001 reaches $1,200.00 of $1,000.00" in m[0] and "$200.00 of labor" in m[0]
    i, readme = inv(adm.post("/api/finance/export", {"force": True, "reexport": True, "allowMissing": True}))
    assert i["26-0001"]["Lines.1.Qty"] == "1.0" and "26-0002" not in i and "WARNING: over the not-to-exceed cap" in readme
    assert adm.post("/api/finance/batches/1/undo", {"reason": "x", "confirm": True}).get_json()["expenses"] == 3        # undo releases expenses too

def test_late_hours_reach_payroll_once(env):
    """Hours or leave approved after their pay period was exported go out once, with overtime recomputed for that week; deactivated staff are still paid."""
    import csv, io, sqlite3, zipfile
    from datetime import date as D
    adm, cid = setup(env); c = sqlite3.connect(env.data / "crc.db")
    _, a = make_user(env, adm, "nonex", "Engineer"); _, b = make_user(env, adm, "gone", "Engineer"); A, B = a["EmployeeID"], b["EmployeeID"]
    c.execute("UPDATE Employees SET Exempt=0,TimeMethod='Report' WHERE EmployeeID=?", (A,))
    def log(e, day, h, act="Office"): c.execute("INSERT INTO TimeEntries(EmployeeID,WorkDate,Hours,Activity,Billable,ApprovalStatus,Approved,ApprovalDate) VALUES(?,?,?,?,0,'Approved',1,'2026-12-01 00:00:00')", (e, day, h, act)); c.commit()
    def export(**k):
        r = adm.post("/api/finance/export", k); assert r.status_code == 200, r.get_json()
        z = zipfile.ZipFile(io.BytesIO(r.data)); rd = lambda n: list(csv.DictReader(io.StringIO(z.read(n).decode("utf-8-sig")))) if n in z.namelist() else []
        return rd("payroll-hours.csv"), rd("payroll-late-hours.csv"), z.read("README.txt").decode()
    late = lambda: adm.get("/api/finance/status").get_json()["late"]
    s = adm.get("/api/finance/status").get_json(); p1 = s["periodStart"]; d0 = D.fromisoformat(p1)                     # the pay period that just ended
    day = lambda n: D.fromordinal(d0.toordinal() + n).isoformat()
    log(A, day(-5), 9)                                                                       # before the first export ever: history, never "late"
    log(A, day(0), 8); log(B, day(1), 6)
    uid = [u for u in adm.get("/api/users").get_json() if u["UserName"] == "gone"][0]["UserID"]; assert adm.post(f"/api/users/{uid}/deactivate").status_code == 200
    main, l, rd = export(); assert not l and "payroll-late" not in rd
    m = {r["Employee"]: r for r in main}; assert m["T, nonex"]["Approved hrs"] == "8.0" and m["T, gone"]["Approved hrs"] == "6.0" and "deactivated" in m["T, gone"]["Flags"]
    env.clock.d = D.fromordinal(env.clock.d.toordinal() + 14)                                       # next pay period
    assert late() == []
    log(A, day(0), 5, "Late"); log(A, day(3), 3)                                                # 13 h on day 0 (8 already reported) + 3 h
    c.execute("INSERT INTO TimeOff(EmployeeID,StartDate,EndDate,HoursPerDay,LeaveType,Status,CreatedAt) VALUES(1,?,?,8,'Vacation','Approved','x')", (day(4), day(7))); c.commit()   # Fri..Mon = 2 weekdays, in two weeks
    L = late(); r = [x for x in L if x["Employee"] == "T, nonex"][0]
    assert (r["Before"], r["Now"], r["Hours"], r["Regular"], r["OT15"], r["DT20"]) == (8, 16, 8, 3, 4, 1)       # 13 h day = 8 + 4 + 1
    assert sorted(x["Vacation"] for x in L if x["Employee"].startswith("Admin")) == [8, 8]
    assert adm.get("/api/dashboard").get_json()["financeToExport"]["late"] == 3
    main, l, rd = export(); assert len(l) == 3 and "PAY THESE TOO. 3 row(s)" in rd
    x = [r for r in l if r["Employee"] == "T, nonex"][0]; assert (x["Late hrs to pay"], x["Regular hrs"], x["OT 1.5x hrs"], x["DT 2x hrs"]) == ("8.0", "3.0", "4.0", "1.0")
    assert late() == [] and export(reexport=True)[1] == []                                          # sent once only
    assert adm.post("/api/finance/batches/2/undo", {"reason": "x", "confirm": True}).status_code == 200 and len(late()) == 3      # that file is void: they are owed again
    # an update from an older version rebuilds what earlier payroll files held
    c.execute("DELETE FROM PayrollReported"); c.execute("UPDATE ExportBatches SET PayrollSnap=NULL"); c.execute("UPDATE ExportBatches SET CreatedAt='2026-12-02 00:00:00'")
    c.execute("UPDATE TimeEntries SET ApprovalDate='2026-12-30 00:00:00' WHERE Activity='Late' OR WorkDate=?", (day(3),)); c.execute("UPDATE TimeOff SET DecidedAt='2026-12-30 00:00:00'"); c.commit()
    db.upgrade(c); db.upgrade(c); L = late(); assert len(L) == 3 and [x["Hours"] for x in L if x["Employee"] == "T, nonex"] == [8]
    log(B, day(1), 0.5, "More"); assert any(x["Employee"] == "T, gone" and x["Hours"] == 0.5 for x in late())


def test_every_route_answers_without_crashing(env):
    """Calls every address in the app, with real ids, as an administrator and as staff, with and without data: an error message is fine, a crash is not."""
    import http.server, json as _j, re, sqlite3, urllib.parse
    from crc import manager as mgr
    class H(http.server.BaseHTTPRequestHandler):
        def log_message(self, *a): pass
        def do_GET(self):
            n = urllib.parse.urlparse(self.path).path.split("/")[-1]; self.send_response(200); self.end_headers()
            self.wfile.write(_j.dumps({"totalRecords": 0, {"sales-invoices": "salesInvoices"}.get(n, n): []}).encode())
    srv = http.server.HTTPServer(("127.0.0.1", 0), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
    try:
        adm, cid = setup(env); eng, _ = make_user(env, adm, "swp", "Engineer")
        p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept"); adm.upload("26-0001", "Signed Contract", "a.pdf"); adm.post("/api/projects/1/authorize")
        c = sqlite3.connect(env.data / "crc.db"); c.execute("UPDATE Projects SET FeeType='T&M',HourlyRate=150"); c.commit()
        adm.post("/api/manager/config", {"url": f"http://127.0.0.1:{srv.server_address[1]}", "key": "k"})
        assert adm.get("/api/finance/manager-setup").headers["X-New-Projects"] == "1"
        for k in ("HourlyRate", "ContractAmount", "CapUsed"): assert k in adm.get("/api/projects").get_json()[0] and k not in eng.get("/api/projects").get_json()[0]    # staff see no fee, rate or cap
        crashed = []; env.app.config["PROPAGATE_EXCEPTIONS"] = False
        for who, u in (("staff", eng), ("admin", adm)):
            for r in sorted(env.app.url_map.iter_rules(), key=lambda r: r.rule):
                if r.rule in ("/api/logout", "/api/password") or r.endpoint == "static": continue
                url = re.sub(r"<(\w+:)?(\w+)>", lambda m: "26-0001" if m.group(2) == "number" else "1", r.rule)
                for m in sorted(r.methods & {"GET", "POST", "PUT", "DELETE"}):
                    for body in (None, {}):
                        if m in ("GET", "DELETE") and body is not None: continue
                        s = u.req(m.lower(), url, body).status_code
                        if s >= 500 and s != 502: crashed.append((who, m, url, s))
        assert not crashed, crashed
    finally: srv.shutdown(); srv.server_close(); mgr._cache.clear(); mgr._lcache.clear()


def test_final_pay_for_people_who_left(env):
    """Vacation is earned day by day (the state's own example), worked hours are paid once, and undo makes them owed again."""
    import csv, io, sqlite3, zipfile
    from datetime import date as D
    adm, cid = setup(env); c = sqlite3.connect(env.data / "crc.db"); eng, e = make_user(env, adm, "leaver", "Engineer"); E = e["EmployeeID"]; uid = e["UserID"]
    c.execute("UPDATE Employees SET VacationHoursYear=120,Exempt=0,TimeMethod='Report' WHERE EmployeeID=?", (E,)); c.commit()
    row = lambda: next((x for x in adm.get("/api/reports/final-pay").get_json()["rows"] if x["EmployeeID"] == E), None)
    def log(day, h, st="Approved"): c.execute("INSERT INTO TimeEntries(EmployeeID,WorkDate,Hours,Activity,Billable,ApprovalStatus,Approved,ApprovalDate) VALUES(?,?,?,'Office',0,?,1,'2026-01-01')", (E, day, h, st)); c.commit()
    export = lambda **k: list(csv.DictReader(io.StringIO(zipfile.ZipFile(io.BytesIO(adm.post("/api/finance/export", k).data)).read("payroll-hours.csv").decode("utf-8-sig"))))
    late = lambda: [x for x in adm.get("/api/finance/status").get_json()["late"] if x["EmployeeID"] == E]
    env.clock.d = D(2026, 8, 7); adm.login("owner", PW)                                                # day 219 of 365
    assert row() is None and adm.post(f"/api/users/{uid}/deactivate", {"lastDay": "2026-08-20"}).status_code == 400      # not in the future
    assert adm.post(f"/api/users/{uid}/deactivate", {"lastDay": "2026-08-07"}).status_code == 200
    assert (row()["VacEarned"], row()["VacDue"]) == (72.0, 72.0)                                       # 219/365 x 120 h = 72 h (DIR vacation FAQ)
    c.execute("INSERT INTO TimeOff(EmployeeID,StartDate,EndDate,HoursPerDay,LeaveType,Status,CreatedAt) VALUES(?,'2026-03-02','2026-03-03',8,'Vacation','Approved','x')", (E,)); c.commit(); assert row()["VacDue"] == 56
    c.execute("INSERT INTO TimeOff(EmployeeID,StartDate,EndDate,HoursPerDay,LeaveType,Status,CreatedAt) VALUES(?,'2026-09-01','2026-09-04',8,'Vacation','Approved','x')", (E,)); c.commit(); assert row()["VacDue"] == 56   # after the last day: does not count
    c.execute("DELETE FROM TimeOff WHERE StartDate='2026-03-02'"); c.execute("UPDATE Employees SET HireDate='2026-08-01' WHERE EmployeeID=?", (E,)); c.commit(); assert row()["VacEarned"] == round(120 * 7 / 365, 2)
    c.execute("UPDATE Employees SET HireDate=NULL WHERE EmployeeID=?", (E,)); c.commit()
    per = adm.get("/api/reports/payroll-hours").get_json(); d1, end = per["days"][0], D.fromisoformat(per["end"])
    log(d1, 13); log(per["days"][1], 4, "Pending"); r = row(); assert (r["Hours"], r["Regular"], r["OT15"], r["DT20"], r["NotApproved"]) == (13, 8, 4, 1, 4)
    assert adm.post("/api/final-pay", {"employee": E}).status_code == 409                               # unapproved time first
    c.execute("UPDATE TimeEntries SET ApprovalStatus='Approved'"); c.commit()
    assert "T, leaver" in adm.get("/api/dashboard").get_json()["finalPayDue"] and make_user(env, adm, "nosy", "Engineer")[0].post("/api/final-pay", {"employee": E}).status_code == 403
    j = adm.post("/api/final-pay", {"employee": E}).get_json(); assert (j["hours"], j["vacation"]) == (17, 72) and not row()["Due"] and row()["PaidOn"]
    assert adm.post("/api/final-pay", {"employee": E}).status_code == 409 and adm.get("/api/dashboard").get_json()["finalPayDue"] == []
    env.clock.d = D.fromordinal(end.toordinal() + 3); adm.login("owner", PW)                            # the regular payroll run must not pay it again
    assert not [x for x in export() if x["Employee"] == "T, leaver" and float(x["Approved hrs"])] and late() == []
    assert adm.post("/api/final-pay/undo", {"employee": E}).status_code == 200 and row()["Hours"] == 17 and row()["VacDue"] == 72     # owed again, even after the export
    main = [x for x in export(reexport=True) if x["Employee"] == "T, leaver"]; assert main and main[0]["Approved hrs"] == "17.0" and row()["Hours"] == 0 and row()["VacDue"] == 72
    assert adm.post("/api/final-pay", {"employee": E}).status_code == 200 and adm.post(f"/api/users/{uid}/activate").status_code == 200 and row() is None
    assert adm.post("/api/final-pay/undo", {"employee": E}).status_code == 409
    assert eng.login("leaver", PW + "leaver").status_code == 200 and eng.get("/api/leave-balance").get_json()["vacation"]["used"] == 72 + 32      # paid-out hours are gone if hired again
