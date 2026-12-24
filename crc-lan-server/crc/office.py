"""Restricted agencies, folder access check, dated mileage, submittal checklists, proposal follow-up, project board and notes. Registered from app.create_app."""
import base64, json, os, platform, re, subprocess
from datetime import date, timedelta
from flask import g, jsonify

LOST = ["Price", "Went with someone else", "Project cancelled", "No answer", "Timing", "Not our kind of work", "Other"]
STAGES = ["Not started", "In design", "Waiting on client", "Ready to submit", "In plan check", "Corrections", "Approved / construction"]
ALL = "All projects"
# A short starting list from general practice, written for this app. The firm edits it and adds what it learns. Lines that start with # are headings.
SUBMITTAL = {ALL: """# Sheets and forms
Address, parcel number and owner match on every sheet and on the application
Scope of work is on the cover sheet
Code edition, occupancy, construction type and floor areas are listed
Every sheet is numbered and matches the sheet index
Final sheets and calculations are stamped and signed
# Coordination
Dimensions, grids and openings match between disciplines
Every detail called out on a plan exists and matches
Notes that do not apply were removed
# Structural
Calculations cover every element shown on the plans
Design loads, wind and seismic values are on the plans and match the calculations
The load path is complete from roof to foundation
Soils report recommendations are on the foundation plan, if there is a report
Special inspections are listed
# Earlier comments
Every earlier plan check comment has a written answer and a sheet number""",
 "Residential (1-2 units)": """# Residential
Energy compliance forms are complete and on the plans
Green building notes are included
Bedroom escape windows are sized and noted
Smoke and carbon monoxide alarms are shown
Stairs, handrails and guards are dimensioned
Garage separation is detailed
Shear wall schedule matches the plan and the holdowns""",
 "Multifamily (3+ units)": """# Multifamily
Fire-rated walls, floors and openings are shown and detailed
Exits and travel distances are shown
Accessible and adaptable units are identified
Sound rating of walls and floors between units is detailed
Fire sprinkler and alarm scope is stated
Energy compliance forms are complete and on the plans""",
 "Commercial": """# Commercial
Occupant load, exits and exit widths are shown
Accessible route, parking and restrooms are detailed
Fire-rated construction is shown and detailed
Equipment weights and anchorage are designed
Energy forms for envelope, mechanical and lighting are complete
Other approvals are listed, for example planning, fire or health department""",
 "Sign": """# Sign
Sign area, height and location match the planning approval
Wind load, exposure and height used are stated
Existing wall or structure was checked for the new load
Anchors, embedment and base material are specified
Footing size, depth and soil values are shown
Electrical signs show the listing label and the disconnect
Clearance above walkways and driveways is dimensioned"""}


def register(app, x):
    app.config["OFFICE"] = x
    conn, need, audit, Tx, ApiError, body = x.conn, x.need, x.audit, x.Tx, x.ApiError, x.body
    today = lambda: x.business_today().isoformat()
    text = lambda d, k, n: (str(d.get(k) or "")).strip()[:n] or None

    def setting(k, default=""):
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName=?", (k,)).fetchone(); return r[0] if r and r[0] is not None else default

    def save_setting(k, v): conn().execute("INSERT INTO Settings VALUES(?,?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (k, v))

    def day(v, label):
        if v in (None, ""): return None
        try: return date.fromisoformat(str(v)[:10]).isoformat()
        except ValueError: raise ApiError(400, f"{label} must look like 2026-12-23.")

    def lines(t, most, longest): return list(dict.fromkeys(re.sub(r"\s+", " ", l).strip()[:longest] for l in str(t or "").splitlines() if l.strip()))[:most]

    # ---------- restricted agencies ----------
    @app.get("/api/settings/agencies")
    @need("Projects.View", "Proposals.View", any_=True)
    def agencies_get(): return jsonify(agencies=lines(setting("RestrictedAgencies"), 50, 80))

    @app.post("/api/settings/agencies")
    @need("Users.Admin")
    def agencies_set():
        v = lines(body().get("agencies"), 50, 80)
        if any(len(re.sub(r"\W", "", a)) < 3 for a in v): raise ApiError(400, "Each agency needs at least 3 letters.")
        with Tx(): save_setting("RestrictedAgencies", "\n".join(v)); audit("Setting", "Settings", "RestrictedAgencies", "; ".join(v) or "none")
        return jsonify(ok=True)

    # ---------- can everyone in the office open the Administration folder? ----------
    PS = r"""$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; $p=$env:CRC_CHECK_PATH; $w=@('S-1-1-0','S-1-5-11','S-1-5-32-545','S-1-5-32-546','S-1-5-7')
function Sid($a){ try{ (New-Object Security.Principal.NTAccount([string]$a)).Translate([Security.Principal.SecurityIdentifier]).Value }catch{ '' } }
$n=@(); foreach($a in (Get-Acl -LiteralPath $p).Access){ if($a.AccessControlType -eq 'Allow' -and ($w -contains (Sid $a.IdentityReference))){ $n+=[string]$a.IdentityReference } }
$known=$true; $sh=@(); $wide=@()
try{ foreach($q in Get-SmbShare){ if($q.Path -and -not $q.Special -and ($p.TrimEnd('\')+'\').StartsWith($q.Path.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)){ $sh+=[string]$q.Name
  foreach($a in Get-SmbShareAccess -Name $q.Name){ if([string]$a.AccessControlType -eq 'Allow' -and ($w -contains (Sid $a.AccountName))){ $wide+=[string]$q.Name } } } } }catch{ $known=$false }
ConvertTo-Json -Compress @{folder=@($n|Select-Object -Unique);shares=@($sh);wide=@($wide|Select-Object -Unique);known=$known}"""

    def windows(script, **extra):
        """Runs a fixed script in Windows PowerShell. PSModulePath is left out: one inherited from PowerShell 7 hides Get-Acl from Windows PowerShell."""
        exe = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "WindowsPowerShell", "v1.0", "powershell.exe"); envir = {k: v for k, v in os.environ.items() if k.upper() != "PSMODULEPATH"}
        return subprocess.run([exe, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", base64.b64encode(script.encode("utf-16-le")).decode()], capture_output=True, text=True, timeout=60, env={**envir, **extra}, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    x.windows = windows

    def folder_check(path):
        if platform.system() != "Windows": return {"state": "unknown", "message": "This check works only on the Windows server PC."}
        try:
            r = windows(PS, CRC_CHECK_PATH=str(path))
            d = json.loads(r.stdout.strip().splitlines()[-1])
        except Exception as e: print("Folder check failed:", repr(e), getattr(locals().get("r"), "stderr", "")[-1500:], flush=True); return {"state": "unknown", "message": "Windows did not answer the check. Look by hand: right-click the folder, Properties, Security."}
        lst = lambda k: [d[k]] if isinstance(d.get(k), str) else [v for v in (d.get(k) or []) if v]
        who, shares, wide = lst("folder"), lst("shares"), lst("wide"); base = {"who": who, "shares": shares}
        if not who: return {**base, "state": "ok", "message": "Only the Windows users named on the folder can open it."}
        if d.get("known") and not shares: return {**base, "state": "ok", "message": "The folder is not shared, so other PCs cannot open it. Anyone who signs in to Windows on this PC still can."}
        if d.get("known") and not wide: return {**base, "state": "ok", "message": "The share lets in only the Windows users you named."}
        return {**base, "state": "open", "message": "Anyone with a Windows sign-in on this PC can open signed contracts and fees from another PC, even though the app hides them."}

    @app.post("/api/storage/check")
    @need("DocumentStorage.Configure")
    def storage_check():
        p = conn().execute("SELECT RestrictedRootPath FROM DocumentStorageSettings").fetchone(); r = folder_check(p[0]) if p and p[0] else {"state": "unknown", "message": "No Administration folder is set."}
        with Tx(): save_setting("FolderCheck", json.dumps({"state": r["state"], "date": today()})); audit("Check", "Settings", "Administration folder", r["state"])
        return jsonify({**r, "path": p[0] if p else ""})

    # ---------- mileage rate with start dates ----------
    BASE = "0001-01-01"

    def mileage_rows(): return [dict(r) for r in conn().execute("SELECT StartDate,Rate FROM MileageRates ORDER BY StartDate DESC")]

    @app.post("/api/settings/mileage-rates")
    @need("Users.Admin")
    def mileage_add():
        d = body(); s = day(d.get("StartDate"), "The start date")
        if not s: raise ApiError(400, "Enter the day the new rate starts.")
        try: r = float(d.get("Rate")); assert 0 < r <= 10
        except (TypeError, ValueError, AssertionError): raise ApiError(400, "The rate must be dollars per mile, for example 0.76.")
        with Tx():
            if not mileage_rows(): conn().execute("INSERT INTO MileageRates VALUES(?,?)", (BASE, x.mileage_rate()))
            conn().execute("INSERT INTO MileageRates VALUES(?,?) ON CONFLICT(StartDate) DO UPDATE SET Rate=excluded.Rate", (s, r)); save_setting("MileageRate", str(x.mileage_rate(today()))); audit("Setting", "Settings", "MileageRate", f"{r} from {s}")
        return jsonify(ok=True), 201

    @app.delete("/api/settings/mileage-rates/<start>")
    @need("Users.Admin")
    def mileage_del(start):
        if start == BASE: raise ApiError(409, "The first rate cannot be removed.")
        with Tx():
            if not conn().execute("DELETE FROM MileageRates WHERE StartDate=?", (start,)).rowcount: raise ApiError(404, "Not found.")
            save_setting("MileageRate", str(x.mileage_rate(today()))); audit("Delete", "Settings", "MileageRate", start)
        return jsonify(ok=True)

    # ---------- submittal checklists ----------
    def lists():
        try: d = json.loads(setting("SubmittalLists") or "{}")
        except ValueError: d = {}
        return {k: d.get(k, v) for k, v in SUBMITTAL.items()}

    def parse(t):
        out, head = [], ""
        for l in str(t or "").splitlines():
            l = re.sub(r"\s+", " ", l).strip()
            if l.startswith("#"): head = l.lstrip("# ").strip()[:60]
            elif l: out.append((head, l[:250]))
        return out

    @app.get("/api/settings/submittal-lists")
    @need("Projects.View")
    def sub_lists(): return jsonify(lists())

    @app.post("/api/settings/submittal-lists")
    @need("Projects.Edit")
    def sub_lists_set():
        d = body(); cur = lists()
        with Tx():
            for k, v in d.items():
                if k not in SUBMITTAL: raise ApiError(400, "Unknown list.")
                if len(parse(v)) > 150: raise ApiError(400, "Keep each list under 150 items.")
                cur[k] = "\n".join(l.strip() for l in str(v or "").splitlines() if l.strip())
            save_setting("SubmittalLists", json.dumps(cur)); audit("Setting", "Settings", "SubmittalLists", ", ".join(d))
        return jsonify(ok=True)

    def check(cid):
        r = conn().execute("SELECT * FROM SubmittalChecks WHERE CheckID=?", (cid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        x.visible_project(r["ProjectID"]); return r

    @app.get("/api/projects/<int:pj>/checks")
    @need("Projects.View")
    def checks(pj):
        p = x.visible_project(pj); rows = [dict(r) for r in conn().execute("SELECT * FROM SubmittalChecks WHERE ProjectID=? ORDER BY CheckID", (pj,))]
        return jsonify(rows=rows, type=p["ProjectType"], open=sum(r["State"] == "open" for r in rows))

    @app.post("/api/projects/<int:pj>/checks/start")
    @need("Permits.Edit")
    def checks_start(pj):
        """First time: copies the firm's lists. Later: opens every item again for the next round and adds what is new on the lists."""
        p = x.visible_project(pj); L = lists(); want = parse(L[ALL]) + (parse(L[p["ProjectType"]]) if p["ProjectType"] in L and p["ProjectType"] != ALL else [])
        with Tx():
            have = {r[0] for r in conn().execute("SELECT Title FROM SubmittalChecks WHERE ProjectID=?", (pj,))}; conn().execute("UPDATE SubmittalChecks SET State='open',DoneBy=NULL,DoneAt=NULL WHERE ProjectID=? AND State='ok'", (pj,))
            for h, t in want:
                if t not in have: have.add(t); conn().execute("INSERT INTO SubmittalChecks(ProjectID,Heading,Title,State) VALUES(?,?,?,'open')", (pj, h, t))
            audit("Start", "SubmittalChecks", pj, f"{len(have)} items")
        return jsonify(ok=True), 201

    @app.post("/api/projects/<int:pj>/checks")
    @need("Permits.Edit")
    def check_add(pj):
        x.visible_project(pj); d = body(); t = text(d, "Title", 250); L = d.get("List")
        if not t: raise ApiError(400, "Enter the item.")
        if L and (L not in SUBMITTAL or "Projects.Edit" not in g.user["perms"]): raise ApiError(403, "You cannot change the firm's list.")
        with Tx():
            conn().execute("INSERT INTO SubmittalChecks(ProjectID,Heading,Title,State) VALUES(?,?,?,'open')", (pj, "Added", t)); audit("Create", "SubmittalChecks", pj, t)
            if L and t not in [i for _, i in parse(lists()[L])]: cur = lists(); cur[L] = cur[L].rstrip() + ("" if "# Learned from plan check" in cur[L] else "\n# Learned from plan check") + "\n" + t; save_setting("SubmittalLists", json.dumps(cur)); audit("Setting", "Settings", "SubmittalLists", f"{L}: {t}")
        return jsonify(ok=True), 201

    @app.put("/api/checks/<int:cid>")
    @need("Permits.Edit")
    def check_set(cid):
        r = check(cid); s = body().get("State")
        if s not in ("open", "ok", "na"): raise ApiError(400, "Choose done, open or not needed.")
        with Tx(): conn().execute("UPDATE SubmittalChecks SET State=?,DoneBy=?,DoneAt=? WHERE CheckID=?", (s, None if s == "open" else g.user["name"], None if s == "open" else today(), cid)); audit("Edit", "SubmittalChecks", cid, f"{r['Title'][:80]}: {s}")
        return jsonify(ok=True)

    # ---------- proposals: follow-up and win rate ----------
    @app.get("/api/proposals/stats")
    @need("Proposals.View")
    def prop_stats():
        t = x.business_today(); since = (t - timedelta(days=365)).isoformat(); c = conn()
        op = c.execute("SELECT COUNT(*),COALESCE(SUM(Fee),0),SUM(CASE WHEN COALESCE(Fee,0)=0 THEN 1 ELSE 0 END) FROM Proposals WHERE Status='Issued'").fetchone()
        won = c.execute("SELECT COUNT(*),COALESCE(SUM(Fee),0) FROM Proposals WHERE Status='Accepted' AND AcceptedDate>=?", (since,)).fetchone(); lost = c.execute("SELECT COUNT(*),COALESCE(SUM(Fee),0) FROM Proposals WHERE (Status='Rejected' AND RejectedDate>=?) OR (Status='Expired' AND ValidUntil>=?)", (since, since)).fetchone()
        why = [dict(r) for r in c.execute("SELECT COALESCE(LostCategory,'Not recorded') Reason,COUNT(*) n FROM Proposals WHERE Status='Rejected' AND RejectedDate>=? GROUP BY 1 ORDER BY n DESC", (since,))]
        n = won[0] + lost[0]; return jsonify(open=op[0], openValue=op[1], openNoAmount=op[2] or 0, won=won[0], wonValue=won[1], lost=lost[0], lostValue=lost[1], winRate=round(100 * won[0] / n) if n else None, why=why, reasons=LOST)

    @app.post("/api/proposals/<int:pid>/followup")
    @need("Proposals.Edit")
    def follow_up(pid):
        d = body(); n = text(d, "Text", 1000); nx = day(d.get("NextDate"), "The next follow-up")
        if nx and nx < today(): raise ApiError(400, "The next follow-up cannot be in the past.")
        with Tx():
            p = conn().execute("SELECT * FROM Proposals WHERE ProposalID=?", (pid,)).fetchone()
            if not p: raise ApiError(404, "Not found.")
            if p["Status"] != "Issued": raise ApiError(409, "Only a proposal that is out can be followed up.")
            if not n and not nx: raise ApiError(400, "Write what happened or choose the next date.")
            conn().execute("UPDATE Proposals SET FollowUpDate=? WHERE ProposalID=?", (nx, pid))
            if n: conn().execute("INSERT INTO Updates(ProposalID,Text,CreatedAt,CreatedBy,UserID) VALUES(?,?,?,?,?)", (pid, n, x.utcnow(), g.user["name"], g.user["id"]))
            audit("Follow up", "Proposals", pid, f"next {nx or 'none'}")
        return jsonify(ok=True)

    @app.get("/api/proposals/<int:pid>/updates")
    @need("Proposals.View")
    def prop_updates(pid): return jsonify([dict(r) for r in conn().execute("SELECT * FROM Updates WHERE ProposalID=? ORDER BY UpdateID DESC", (pid,))])

    # ---------- project notes ----------
    def may_write():
        if not {"Projects.Edit", "Documents.Add", "Permits.Edit"} & g.user["perms"]: raise ApiError(403, "Not permitted.")

    @app.get("/api/projects/<int:pj>/updates")
    @need("Projects.View")
    def notes(pj):
        x.visible_project(pj); mine = g.user["id"]; mgr = "Projects.Edit" in g.user["perms"]
        return jsonify([{**dict(r), "Mine": r["UserID"] == mine or mgr} for r in conn().execute("SELECT * FROM Updates WHERE ProjectID=? ORDER BY UpdateID DESC LIMIT 200", (pj,))])

    @app.post("/api/projects/<int:pj>/updates")
    @need("Projects.View")
    def note_add(pj):
        may_write(); x.visible_project(pj); t = text(body(), "Text", 2000)
        if not t: raise ApiError(400, "Write a note first.")
        with Tx(): nid = conn().execute("INSERT INTO Updates(ProjectID,Text,CreatedAt,CreatedBy,UserID) VALUES(?,?,?,?,?)", (pj, t, x.utcnow(), g.user["name"], g.user["id"])).lastrowid; audit("Create", "Updates", nid, f"project {pj}")
        return jsonify(UpdateID=nid), 201

    @app.delete("/api/updates/<int:nid>")
    @need("Projects.View")
    def note_delete(nid):
        r = conn().execute("SELECT * FROM Updates WHERE UpdateID=? AND ProjectID IS NOT NULL", (nid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        x.visible_project(r["ProjectID"])
        if r["UserID"] != g.user["id"] and "Projects.Edit" not in g.user["perms"]: raise ApiError(403, "You can remove only your own notes.")
        with Tx(): conn().execute("DELETE FROM Updates WHERE UpdateID=?", (nid,)); audit("Delete", "Updates", nid, r["Text"][:200])
        return jsonify(ok=True)

    # ---------- project board ----------
    stages = lambda: lines(setting("Stages"), 12, 40) or STAGES

    @app.get("/api/board")
    @need("Projects.View")
    def board():
        cond, prm = x.project_visibility_cond(g.user); st = stages(); t = today(); out = []
        for r in conn().execute(f"""SELECT p.ProjectID,p.ProjectNo,p.ProjectName,p.Status,p.Stage,p.StageSince,p.TargetDate DueDate,p.Discipline,p.ProjectType,(SELECT COALESCE(NULLIF(c.CompanyName,''),c.LastName) FROM Clients c WHERE c.ClientID=p.ClientID) ClientName,
              (SELECT COUNT(*) FROM ProjectLog l WHERE l.ProjectID=p.ProjectID AND l.AnsweredDate IS NULL) OpenItems,(SELECT u.Text FROM Updates u WHERE u.ProjectID=p.ProjectID ORDER BY u.UpdateID DESC LIMIT 1) LastNote
              FROM Projects p WHERE {cond} AND p.Status IN ('Active','On Hold','Pending Authorization') ORDER BY COALESCE(p.TargetDate,'9999'),p.ProjectNo""", prm):
            d = dict(r); d["Stage"] = r["Stage"] if r["Stage"] in st else st[0]; d["Late"] = bool(r["DueDate"] and r["DueDate"] < t)
            d["Days"] = (x.business_today() - date.fromisoformat(r["StageSince"])).days if r["StageSince"] else None; out.append(d)
        return jsonify(stages=st, projects=out, edit=bool({"Projects.Edit", "Permits.Edit"} & g.user["perms"]), auto=setting("StageAuto", "1") == "1")

    def move(pj, to, why=""):
        r = conn().execute("SELECT Stage FROM Projects WHERE ProjectID=?", (pj,)).fetchone()
        if r and r["Stage"] != to: conn().execute("UPDATE Projects SET Stage=?,StageSince=? WHERE ProjectID=?", (to, today(), pj)); audit("Stage", "Projects", pj, f"{r['Stage'] or '-'} -> {to}{why}")

    def auto_stage(pj, to):
        """Called inside a transaction when a permit changes. Does nothing if the firm renamed that column or turned this off."""
        if setting("StageAuto", "1") == "1" and to in stages(): move(pj, to, " (permit)")
    x.auto_stage = auto_stage

    @app.post("/api/projects/<int:pj>/stage")
    @need("Projects.Edit", "Permits.Edit", any_=True)
    def stage_set(pj):
        to = body().get("Stage"); x.visible_project(pj)
        if to not in stages(): raise ApiError(400, "Choose a column from the board.")
        with Tx(): move(pj, to)
        return jsonify(ok=True)

    @app.post("/api/settings/stages")
    @need("Users.Admin")
    def stages_set():
        d = body(); v = lines(d.get("stages"), 12, 40)
        if not 2 <= len(v): raise ApiError(400, "The board needs 2 to 12 columns.")
        with Tx():
            if d.get("rename"):                                                      # same number of lines: a changed line is a renamed column, so its cards follow
                for a, b in zip(stages(), v):
                    if len(stages()) == len(v) and a not in v: conn().execute("UPDATE Projects SET Stage=? WHERE Stage=?", (b, a))
            save_setting("Stages", "\n".join(v)); save_setting("StageAuto", "1" if d.get("auto") else "0"); audit("Setting", "Settings", "Stages", ", ".join(v))
        return jsonify(ok=True)
