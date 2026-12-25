"""Restricted agencies, folder access check, dated mileage, submittal checklists, proposal follow-up, project board and notes. Registered from app.create_app."""
import base64, json, os, platform, re, subprocess
from datetime import date, timedelta
from flask import g, jsonify
from . import number as float

LOST = ["Price", "Went with someone else", "Project cancelled", "No answer", "Timing", "Not our kind of work", "Other"]
STAGES = ["Not started", "In design", "Waiting on client", "Ready to submit", "In plan check", "Corrections", "Approved / construction"]
DISC = ["General", "Structural", "Architectural"]
R1, MF, CO, SG = "Residential (1-2 units)", "Multifamily (3+ units)", "Commercial", "Sign"
TYPES = [R1, MF, CO, SG]; BLD = [R1, MF, CO]
# Short starting lists from general practice, written for this app: (discipline, item, project types; none = every type). The firm edits them and adds what it learns.
DEFAULTS = {"Submittal": [
    ("General", "Address, parcel number and owner match on every sheet and on the application", []), ("General", "Scope of work is on the cover sheet", []),
    ("General", "Code edition, occupancy, construction type and floor areas are listed", []), ("General", "Every sheet is numbered and matches the sheet index", []),
    ("General", "Final sheets and calculations are stamped and signed", []), ("General", "Dimensions, grids and openings match between disciplines", []),
    ("General", "Every detail called out on a plan exists and matches", []), ("General", "Notes that do not apply were removed", []),
    ("General", "Every earlier plan check comment has a written answer and a sheet number", []), ("General", "Other approvals are listed, for example planning, fire or health department", [CO]),
    ("General", "Sign area, height and location match the planning approval", [SG]), ("General", "Electrical signs show the listing label and the disconnect", [SG]), ("General", "Clearance above walkways and driveways is dimensioned", [SG]),
    ("Structural", "Calculations cover every element shown on the plans", []), ("Structural", "Design loads, wind and seismic values are on the plans and match the calculations", []),
    ("Structural", "The load path is complete from roof to foundation", BLD), ("Structural", "Soils report recommendations are on the foundation plan, if there is a report", []), ("Structural", "Special inspections are listed", []),
    ("Structural", "Shear wall schedule matches the plan and the holdowns", BLD), ("Structural", "Equipment weights and anchorage are designed", [CO]),
    ("Structural", "Wind load, exposure and height used are stated", [SG]), ("Structural", "Existing wall or structure was checked for the new load", [SG]), ("Structural", "Anchors, embedment and base material are specified", [SG]), ("Structural", "Footing size, depth and soil values are shown", [SG]),
    ("Architectural", "Energy compliance forms are complete and on the plans", [R1, MF]), ("Architectural", "Energy forms for envelope, mechanical and lighting are complete", [CO]), ("Architectural", "Green building notes are included", BLD),
    ("Architectural", "Bedroom escape windows are sized and noted", [R1, MF]), ("Architectural", "Smoke and carbon monoxide alarms are shown", [R1, MF]), ("Architectural", "Stairs, handrails and guards are dimensioned", BLD), ("Architectural", "Garage separation is detailed", [R1, MF]),
    ("Architectural", "Fire-rated walls, floors and openings are shown and detailed", [MF, CO]), ("Architectural", "Exits, travel distances and exit widths are shown", [MF, CO]), ("Architectural", "Occupant load is shown for every room", [CO]),
    ("Architectural", "Accessible route, parking and restrooms are detailed", [CO]), ("Architectural", "Accessible and adaptable units are identified", [MF]), ("Architectural", "Sound rating of walls and floors between units is detailed", [MF]), ("Architectural", "Fire sprinkler and alarm scope is stated", [MF, CO])],
 "Feasibility": [
    ("General", "Zoning and overlay zones: the use is allowed on this lot", []), ("General", "Setbacks, height, lot coverage and floor area limits", BLD), ("General", "Easements, rights of way and property lines", []),
    ("General", "Parking required and parking available", BLD), ("General", "Flood, coastal, fire hazard, hillside or historic area", []), ("General", "Planning approval, design review or public hearing needed", []),
    ("General", "Open permits, code violations or unpermitted work on the property", []), ("General", "Homeowners association or landlord approval", []), ("General", "Water, sewer, gas and power are available and large enough", BLD),
    ("General", "Survey, as-built drawings and old permits are available", []), ("General", "Agency fees and review time are known", []), ("General", "The client's budget and schedule fit the scope", []), ("General", "Other specialists needed, for example survey, soils or energy", []),
    ("General", "Sign rules: number, area, height and lighting allowed", [SG]),
    ("Structural", "Condition, age and type of the existing structure", []), ("Structural", "Soils report needed", []), ("Structural", "The work could trigger an upgrade of the existing structure", BLD),
    ("Structural", "New loads the existing structure must carry", []), ("Structural", "Retaining walls, slopes or grading", BLD),
    ("Architectural", "Change of use or occupancy", BLD), ("Architectural", "Accessibility upgrades the work could trigger", [MF, CO]), ("Architectural", "Fire sprinklers or fire-rated construction the work could trigger", BLD),
    ("Architectural", "Exits and windows possible with this layout", BLD), ("Architectural", "Energy rules that affect the design", BLD)],
 "Closeout": [
    ("General", "Final stamped set and calculations are saved as PDF in the project folder", []), ("General", "Permit is approved, or the client was told what is still open", []), ("General", "All RFIs and submittals are answered", []),
    ("General", "Everything the client was promised was delivered", []), ("General", "All hours and expenses are entered and approved", []), ("General", "Scope changes are approved in writing", []),
    ("General", "Final invoice was sent from Manager.io", []), ("General", "Consultants delivered their work and sent their last bill", []), ("General", "Lessons from plan check were written down", []),
    ("General", "Sign is installed and the final photos are saved", [SG]), ("General", "The client was asked for a review or a referral", []), ("General", "Borrowed plans and documents were returned", []),
    ("Structural", "Site observation reports are finished, if they were required", []), ("Structural", "Changes made during construction are in the file", []),
    ("Architectural", "Record drawings were delivered, if they are in the contract", BLD), ("Architectural", "Energy and green building forms for the final inspection were given to the client", BLD)]}
KINDS = list(DEFAULTS)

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

    # ---------- checklists: submittal (project) and feasibility (proposal, then its project) ----------
    def standard():
        """The firm's own lists. The first version kept text lists by project type: anything the firm added or removed there is carried over."""
        raw = setting("CheckItems")
        try: d = json.loads(raw) if raw else {}
        except ValueError: d = {}
        out = {k: d[k] if k in d else [{"d": a, "t": t, "types": list(ty)} for a, t, ty in v] for k, v in DEFAULTS.items()}
        old = setting("SubmittalLists") if "Submittal" not in d else ""
        if old:
            try: old = json.loads(old)
            except ValueError: old = {}
            have = {}; head = ""
            for k, text_ in old.items():
                for l in str(text_).splitlines():
                    if l.startswith("#"): head = l
                    elif l.strip(): have[l.strip()] = (k, head)
            new = {t for _, t, _ in DEFAULTS["Submittal"]}; renamed = {"Occupant load, exits and exit widths are shown", "Exits and travel distances are shown", "Fire-rated construction is shown and detailed"}
            if set(old) >= {"All projects", *TYPES}: out["Submittal"] = [i for i in out["Submittal"] if i["t"] in have or i["t"] in ("Occupant load is shown for every room", "Exits, travel distances and exit widths are shown")]
            out["Submittal"] += [{"d": "Structural" if "struct" in h.lower() else "General", "t": t, "types": [k] if k in TYPES else []} for t, (k, h) in have.items() if t not in new and t not in renamed]
        return out

    def clean_item(i):
        t = re.sub(r"\s+", " ", str(i.get("t") or "")).strip()[:250]; ty = i.get("types") or []
        if not t: raise ApiError(400, "An item has no text.")
        if i.get("d") not in DISC or not isinstance(ty, list) or any(k not in TYPES for k in ty): raise ApiError(400, "Choose the discipline and the project types from the lists.")
        return {"d": i["d"], "t": t, "types": [k for k in TYPES if k in ty] if set(ty) != set(TYPES) else []}

    def save_standard(kind, items):
        seen, out = set(), []
        for i in map(clean_item, items):
            if i["t"].lower() not in seen: seen.add(i["t"].lower()); out.append(i)
        cur = standard(); cur[kind] = sorted(out, key=lambda i: DISC.index(i["d"])); save_setting("CheckItems", json.dumps(cur)); audit("Setting", "Settings", "CheckItems", f"{kind}: {len(out)} items")

    @app.get("/api/settings/check-items")
    @need("Projects.View", "Proposals.View", any_=True)
    def items_get(): return jsonify(items=standard(), disciplines=DISC, types=TYPES)

    @app.post("/api/settings/check-items")
    @need("Projects.Edit")
    def items_set():
        d = body(); k = d.get("kind"); it = d.get("items")
        if k not in KINDS or not isinstance(it, list) or not all(isinstance(i, dict) for i in it): raise ApiError(400, "Nothing to save.")
        if len(it) > 400: raise ApiError(400, "Keep each list under 400 items.")
        with Tx(): save_standard(k, it)
        return jsonify(ok=True)

    def subject(scope, sid, kind, write=False):
        """The project or proposal a checklist belongs to: (discipline, type, where, parameters, project id, proposal id)."""
        if kind not in KINDS or (scope == "proposals" and kind != "Feasibility"): raise ApiError(404, "Not found.")
        u = x.current(); g.user = u; code = {"projects": ("Projects.View", "Permits.Edit"), "proposals": ("Proposals.View", "Proposals.Edit")}[scope][write]
        if code not in u["perms"]: raise ApiError(403, "Not permitted.")
        if scope == "projects": p = x.visible_project(sid); pj, pr = sid, p["ProposalID"]
        else:
            p = conn().execute("SELECT * FROM Proposals WHERE ProposalID=?", (sid,)).fetchone()
            if not p: raise ApiError(404, "Not found.")
            pj, pr = p["ProjectID"] or 0, sid
            if pj: x.visible_project(pj)
        w = f"Kind='{kind}' AND ProjectID=?" if kind != "Feasibility" else "Kind='Feasibility' AND ((ProjectID=? AND ProjectID<>0) OR (ProposalID IS NOT NULL AND ProposalID=?))"
        return p["Discipline"] or "", p["ProjectType"] or "", w, (pj,) if kind != "Feasibility" else (pj, pr), pj, pr

    def applies(kind, disc, typ):
        every = not any(k in disc for k in DISC)                             # no discipline chosen yet: show both
        return [i for i in standard()[kind] if (i["d"] == "General" or every or i["d"] in disc) and (not i["types"] or typ in i["types"])]

    def rows_of(w, prm): return [dict(r) for r in conn().execute(f"SELECT * FROM SubmittalChecks WHERE {w} ORDER BY CheckID", prm)]

    @app.get("/api/<any(projects,proposals):scope>/<int:sid>/checks")
    def checks(scope, sid):
        from flask import request
        kind = request.args.get("kind") or "Submittal"; disc, typ, w, prm, _, _ = subject(scope, sid, kind); rows = rows_of(w, prm); have = {r["Title"].lower() for r in rows}
        rows.sort(key=lambda r: DISC.index(r["Heading"]) if r["Heading"] in DISC else 9)
        return jsonify(rows=rows, type=typ, discipline=disc, open=sum(r["State"] == "open" for r in rows), problems=sum(r["State"] == "issue" for r in rows), missing=sum(i["t"].lower() not in have for i in applies(kind, disc, typ)), disciplines=DISC, types=TYPES)

    @app.post("/api/<any(projects,proposals):scope>/<int:sid>/checks/start")
    def checks_start(scope, sid):
        """Adds what is on the firm's list and not here yet. again=true also opens the ticked submittal items for the next round."""
        d = body(); kind = d.get("kind") or "Submittal"; disc, typ, w, prm, pj, pr = subject(scope, sid, kind, True)
        with Tx():
            have = {r["Title"].lower() for r in rows_of(w, prm)}
            if d.get("again") and kind == "Submittal": conn().execute(f"UPDATE SubmittalChecks SET State='open',DoneBy=NULL,DoneAt=NULL WHERE {w} AND State='ok'", prm)
            for i in applies(kind, disc, typ):
                if i["t"].lower() not in have: have.add(i["t"].lower()); conn().execute("INSERT INTO SubmittalChecks(ProjectID,ProposalID,Kind,Heading,Title,State) VALUES(?,?,?,?,?,'open')", (pj or 0, pr if kind == "Feasibility" else None, kind, i["d"], i["t"]))
            audit("Start", "SubmittalChecks", sid, f"{kind}, {len(have)} items")
        return jsonify(ok=True), 201

    @app.post("/api/<any(projects,proposals):scope>/<int:sid>/checks")
    def check_add(scope, sid):
        d = body(); kind = d.get("kind") or "Submittal"; _, _, w, prm, pj, pr = subject(scope, sid, kind, True); i = clean_item({"t": d.get("Title"), "d": d.get("Discipline") or "General", "types": d.get("Types")})
        if d.get("Standard") and "Projects.Edit" not in g.user["perms"]: raise ApiError(403, "You cannot change the firm's list.")
        with Tx():
            if i["t"].lower() in {r["Title"].lower() for r in rows_of(w, prm)}: raise ApiError(409, "That item is already here.")
            conn().execute("INSERT INTO SubmittalChecks(ProjectID,ProposalID,Kind,Heading,Title,State) VALUES(?,?,?,?,?,'open')", (pj or 0, pr if kind == "Feasibility" else None, kind, i["d"], i["t"])); audit("Create", "SubmittalChecks", sid, i["t"])
            if d.get("Standard"): save_standard(kind, standard()[kind] + [i])
        return jsonify(ok=True), 201

    @app.put("/api/checks/<int:cid>")
    @need("Permits.Edit", "Proposals.Edit", any_=True)
    def check_set(cid):
        r = conn().execute("SELECT * FROM SubmittalChecks WHERE CheckID=?", (cid,)).fetchone(); d = body(); s = d.get("State", r and r["State"])
        if not r: raise ApiError(404, "Not found.")
        if r["ProjectID"]: x.visible_project(r["ProjectID"])
        if ("Permits.Edit" if r["ProjectID"] else "Proposals.Edit") not in g.user["perms"] and not (r["Kind"] == "Feasibility" and "Proposals.Edit" in g.user["perms"]): raise ApiError(403, "Not permitted.")
        if s not in ("open", "ok", "na", "issue"): raise ApiError(400, "Choose done, open, problem or not needed.")
        note = text(d, "Note", 1000) if "Note" in d else r["Note"]
        with Tx(): conn().execute("UPDATE SubmittalChecks SET State=?,Note=?,DoneBy=?,DoneAt=? WHERE CheckID=?", (s, note, None if s == "open" else g.user["name"], None if s == "open" else today(), cid)); audit("Edit", "SubmittalChecks", cid, f"{r['Title'][:80]}: {s}")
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
