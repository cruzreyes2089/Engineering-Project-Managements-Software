"""Roles screen, permit and plan check tracker, RFI and submittal log, disciplines, app name. Registered from app.create_app."""
import re
from datetime import date, timedelta
from flask import g, jsonify
from . import number as float
from . import db as dbm

PROJECT_TYPES = ["Residential (1-2 units)", "Multifamily (3+ units)", "Commercial", "Sign", "Other"]
DISCIPLINES = ["Structural", "Architectural", "Structural + Architectural", "Other"]
RESULTS = {"RFI": ["Answered"], "Submittal": ["No exceptions taken", "Make corrections noted", "Revise and resubmit", "Rejected"]}

# What a role can do, in plain words. Each line is a bundle of the permissions the server checks. (key, group, label, what it means, permissions, needs)
CAPS = [
    ("own_time", "Everyone", "Enter own time and time off", "Weekly hours, time card or clock, vacation and sick requests", ["TimeEntries.View", "TimeEntries.Edit", "Attendance.ViewOwn", "Attendance.Clock"], None),
    ("own_expenses", "Everyone", "Enter own expenses and mileage", "Only their own", ["Expenses.View", "Expenses.Edit"], None),
    ("projects_view", "Projects", "See projects", "Project list, documents, tasks, permits, RFIs. No fees", ["Projects.View", "Documents.View", "ProjectParties.View", "Tasks.View", "QAQC.View", "QAQC.Respond"], None),
    ("docs_add", "Projects", "Add documents", "Upload files to a project", ["Documents.Add"], "projects_view"),
    ("permits", "Projects", "Update permits, RFIs and submittals", "Add and edit plan check rounds, RFIs and submittals", ["Permits.Edit"], "projects_view"),
    ("consultants", "Projects", "Manage consultants", "Consultant list, agreements, due dates and insurance dates", ["Consultants.Edit"], "projects_view"),
    ("projects_manage", "Projects", "Manage projects", "Edit projects, due dates, teams, planned hours, tasks, QA/QC and scope changes. Sees every project", ["Projects.Edit", "ProjectAssignments.Edit", "Tasks.Edit", "ProjectParties.Edit", "Documents.Edit", "QAQC.ViewAll", "QAQC.Manage", "ScopeChange.View", "ScopeChange.ViewAll", "ScopeChange.Manage"], "projects_view"),
    ("projects_control", "Projects", "Authorize work and sign off", "Authorize, cancel or restrict a project, approve change orders, sign off QA/QC. Sees fees", ["Projects.Admin", "QAQC.Approve", "ScopeChange.Authorize"], "projects_manage"),
    ("clients_view", "Clients and proposals", "See clients and contacts", "", ["Clients.View", "Contacts.View"], None),
    ("clients_edit", "Clients and proposals", "Add and edit clients", "", ["Clients.Edit", "Contacts.Edit"], "clients_view"),
    ("proposals_view", "Clients and proposals", "See proposals", "Includes proposed fees", ["Proposals.View"], "clients_view"),
    ("proposals_edit", "Clients and proposals", "Create and send proposals", "Create, issue, accept or reject", ["Proposals.Edit"], "proposals_view"),
    ("contracts", "Clients and proposals", "See contract documents", "Signed contracts and the Administration folder", ["Documents.RestrictedView", "Documents.RestrictedAdd", "ProjectFolders.Provision"], "projects_view"),
    ("reports", "Money and reports", "See the project summary report", "Hours and status. Money shows only with the next line", ["Reports.ProjectSummary"], "projects_view"),
    ("money", "Money and reports", "See fees, costs and profit", "Project accounting, invoices read from Manager.io, change order fees", ["ProjectPlanning.Financial", "Reports.ProjectFinancial", "ProjectProfitability.View", "Invoices.View", "ScopeChange.Financial"], "projects_view"),
    ("finance_export", "Money and reports", "Run payroll and the finance export", "Everyone's hours, late hours, final pay and invoice files", ["Reports.EmployeeTime", "Expenses.Admin"], None),
    ("approve_time", "People", "Approve time and time off", "Also enters or corrects time for others", ["TimeApproval.View", "TimeApproval.Edit", "TimeEntries.EnterForOthers", "TimeEntries.UseUnassignedProject", "Attendance.Manage"], "own_time"),
    ("approve_expenses", "People", "Approve expenses", "Decides what is billed to the client", ["Expenses.Approve", "Expenses.View", "Expenses.EnterForOthers"], None),
    ("staff_records", "People", "See and edit staff records", "Names, licenses, hiring checklists, training and emergency contacts. No pay rates", ["Employees.View", "Employees.Edit", "LicenseAlerts.View"], None),
    ("pay_rates", "People", "See and edit pay and billing rates", "Cost rates, billing rates, leave hours. Marks final pay", ["Employees.Admin"], "staff_records"),
]
CAP = {c[0]: c for c in CAPS}
LABELS = {"Engineer": "Staff (engineer, architect, drafter)", "Management / Principal": "Manager / principal", "Administrative": "Office administrator", "Financial / Accounting": "Bookkeeper / accounting", "HR": "HR"}
BUILTIN = ["Administrator", "Management / Principal", "Project Manager", "Engineer", "Administrative", "Financial / Accounting", "HR"]


def register(app, x):
    conn, need, audit, Tx, ApiError, body = x.conn, x.need, x.audit, x.Tx, x.ApiError, x.body

    def setting(k): r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName=?", (k,)).fetchone(); return r[0] if r else ""

    def real_admin():
        u = x.current(); g.user = u
        if u["realRole"] != "Administrator": raise ApiError(403, "Only an administrator can do this.")
        return u

    # ---------- app name ----------
    @app.post("/api/settings/app-name")
    @need("Users.Admin")
    def app_name_set():
        n = re.sub(r"\s+", " ", str(body().get("name") or "")).strip()
        if not 2 <= len(n) <= 40: raise ApiError(400, "The app name must be 2 to 40 characters.")
        with Tx(): conn().execute("INSERT INTO Settings VALUES('AppName',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (n,)); audit("Setting", "Settings", "AppName", n)
        return jsonify(ok=True, name=n)

    @app.post("/api/settings/company-name")
    @need("Users.Admin")
    def company_name_set():
        n = re.sub(r"\s+", " ", str(body().get("name") or "")).strip()
        if not 2 <= len(n) <= 80: raise ApiError(400, "The company name must be 2 to 80 characters.")
        with Tx(): conn().execute("UPDATE Company SET Name=?", (n,)); audit("Setting", "Company", "Name", n)
        return jsonify(ok=True, name=n)

    # ---------- roles ----------
    def role_codes(rid): return {r[0] for r in conn().execute("SELECT p.PermissionCode FROM RolePermissions rp JOIN Permissions p ON p.PermissionID=rp.PermissionID WHERE rp.RoleID=? AND rp.Allowed<>0", (rid,))}

    def cap_state(codes):
        return {c[0]: "yes" if set(c[4]) <= codes else "part" if (set(c[4]) - {"Expenses.View", "QAQC.View"}) & codes else "no" for c in CAPS}

    @app.get("/api/roles")
    def roles_list():
        u = x.current(); g.user = u
        if not ({"Users.View", "Users.Edit"} & u["perms"]) and u["realRole"] != "Administrator": raise ApiError(403, "Not permitted.")
        out = []
        for r in conn().execute("SELECT RoleID,RoleName,Description FROM Roles"):
            n = conn().execute("SELECT COUNT(*),COALESCE(SUM(IsActive),0) FROM Users WHERE Role=?", (r["RoleName"],)).fetchone()
            out.append({"id": r["RoleID"], "name": r["RoleName"], "label": LABELS.get(r["RoleName"], r["RoleName"]), "builtin": r["RoleName"] in BUILTIN, "edited": bool(setting("RoleEdited:" + r["RoleName"])), "admin": r["RoleName"] == "Administrator", "description": r["Description"] or "",
                        "logins": n[0], "activeLogins": n[1], "caps": cap_state(role_codes(r["RoleID"])) if r["RoleName"] != "Administrator" else {c[0]: "yes" for c in CAPS}})
        out.sort(key=lambda r: (BUILTIN.index(r["name"]) if r["builtin"] else 99, r["name"].lower()))
        return jsonify(roles=out, caps=[{"key": c[0], "group": c[1], "label": c[2], "help": c[3], "needs": c[5]} for c in CAPS])

    def clean_role_body(rid=None, name=None):
        d = body(); n = name or re.sub(r"\s+", " ", str(d.get("name") or "")).strip(); caps, keep = d.get("caps"), d.get("keep") or []
        if not name:
            if not re.fullmatch(r"[\w][\w /&+().,'-]{2,39}", n): raise ApiError(400, "Give the role a name of 3 to 40 letters or numbers.")
            if n.lower() in {b.lower() for b in BUILTIN} | {v.lower() for v in LABELS.values()} or conn().execute("SELECT 1 FROM Roles WHERE LOWER(RoleName)=? AND RoleID<>?", (n.lower(), rid or 0)).fetchone(): raise ApiError(409, "There is already a role with that name.")
        if not isinstance(caps, list) or not isinstance(keep, list) or not caps + keep or any(not isinstance(c, str) or c not in CAP for c in caps + keep): raise ApiError(400, "Choose at least one thing this role can do.")
        caps, keep = set(caps), set(keep) - set(caps)
        for c in list(caps):                                             # a line that needs another line brings it along
            while CAP[c][5]:
                c = CAP[c][5]
                if c not in keep: caps.add(c)
        return n, caps, keep

    def write_caps(rid, caps, keep=()):
        """keep = lines the role has only partly and the administrator left alone: those stay exactly as they were."""
        now = role_codes(rid); want = (now - {p for c in CAPS for p in c[4]}) | {p for c in caps for p in CAP[c][4]} | {p for c in keep for p in CAP[c][4] if p in now}
        for code in now | want: dbm.set_permission(conn(), rid, code, 1 if code in want else 0)

    @app.post("/api/roles")
    def role_add():
        real_admin()
        with Tx():
            n, caps, _ = clean_role_body(); rid = conn().execute("INSERT INTO Roles(RoleName,Description) VALUES(?,?)", (n, "Custom role")).lastrowid
            write_caps(rid, caps); audit("Create", "Roles", rid, f"{n}: {', '.join(sorted(caps))}")
        return jsonify(id=rid), 201

    def one_role(rid, custom=False):
        r = conn().execute("SELECT * FROM Roles WHERE RoleID=?", (rid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        if r["RoleName"] == "Administrator": raise ApiError(409, "The Administrator role always has everything, so nobody can be locked out of the settings.")
        if custom and r["RoleName"] in BUILTIN: raise ApiError(409, "A built-in role cannot be deleted. You can change what it can do.")
        return r

    @app.put("/api/roles/<int:rid>")
    def role_edit(rid):
        real_admin()
        with Tx():
            r = one_role(rid); old = r["RoleName"]; n, caps, keep = clean_role_body(rid, old if old in BUILTIN else None); before = role_codes(rid)
            if n != old:
                conn().execute("UPDATE Roles SET RoleName=? WHERE RoleID=?", (n, rid)); conn().execute("UPDATE Users SET Role=? WHERE Role=?", (n, old)); conn().execute("DELETE FROM SessionViews WHERE ViewRole=?", (old,))
            write_caps(rid, caps, keep); after = role_codes(rid)
            if old in BUILTIN: conn().execute("INSERT INTO Settings VALUES(?,'1') ON CONFLICT(SettingName) DO UPDATE SET SettingValue='1'", ("RoleEdited:" + old,))
            audit("Edit", "Roles", rid, f"{old}{' -> ' + n if n != old else ''}. Added: {', '.join(sorted(after - before)) or 'nothing'}. Removed: {', '.join(sorted(before - after)) or 'nothing'}")
        return jsonify(ok=True)

    @app.post("/api/roles/<int:rid>/reset")
    def role_reset(rid):
        real_admin()
        with Tx():
            r = one_role(rid)
            if r["RoleName"] not in BUILTIN: raise ApiError(409, "Only a built-in role has an original version.")
            dbm.reset_role(conn(), r["RoleName"]); audit("Reset", "Roles", rid, r["RoleName"])
        return jsonify(ok=True)

    @app.delete("/api/roles/<int:rid>")
    def role_delete(rid):
        real_admin()
        with Tx():
            r = one_role(rid, custom=True); n = conn().execute("SELECT COUNT(*) FROM Users WHERE Role=?", (r["RoleName"],)).fetchone()[0]
            if n: raise ApiError(409, f"{n} login(s) use this role, counting deactivated people. Give them another role first.")
            conn().execute("DELETE FROM RolePermissions WHERE RoleID=?", (rid,)); conn().execute("DELETE FROM Roles WHERE RoleID=?", (rid,)); conn().execute("DELETE FROM SessionViews WHERE ViewRole=?", (r["RoleName"],))
            audit("Delete", "Roles", rid, r["RoleName"])
        return jsonify(ok=True)

    @app.post("/api/roles/preview")
    def role_preview():
        """An administrator looks at the app as another role, in this browser tab only. Nothing can be saved meanwhile (enforced in current())."""
        u = real_admin(); name = body().get("role") or None
        if name and (name == "Administrator" or not conn().execute("SELECT 1 FROM Roles WHERE RoleName=?", (name,)).fetchone()): raise ApiError(404, "Unknown role.")
        with Tx():
            conn().execute("DELETE FROM SessionViews WHERE TokenHash=? OR TokenHash NOT IN (SELECT TokenHash FROM Sessions)", (u["session"],))
            if name: conn().execute("INSERT INTO SessionViews VALUES(?,?)", (u["session"], name))
            audit("Preview", "Roles", name or "-", "viewing the app as this role" if name else "preview ended")
        return jsonify(ok=True)

    # ---------- permits and plan check rounds ----------
    def day(d, k, required=False):
        v = d.get(k) or None
        if not v:
            if required: raise ApiError(400, f"Enter the date: {k}.")
            return None
        try: return date.fromisoformat(str(v)[:10]).isoformat()
        except ValueError: raise ApiError(400, "Dates must look like 2026-12-23.")

    def permit_status(p, rounds):
        if p["Withdrawn"]: return "Withdrawn"
        if p["ApprovedDate"]: return "Approved"
        if not rounds: return "Not submitted"
        return "Comments to answer" if rounds[-1]["CommentsDate"] else "In review"

    def permits_of(where, prm):
        ps = [dict(r) for r in conn().execute(f"SELECT pm.*,p.ProjectNo,p.ProjectName,p.ProjectAddress,p.Status ProjectStatus FROM Permits pm JOIN Projects p ON p.ProjectID=pm.ProjectID WHERE {where} ORDER BY pm.PermitID", prm)]
        for p in ps:
            p["rounds"] = [dict(r) for r in conn().execute("SELECT * FROM PlanCheckRounds WHERE PermitID=? ORDER BY RoundNo", (p["PermitID"],))]
            for i, r in enumerate(p["rounds"]):
                a, b = date.fromisoformat(r["SubmittedDate"]), r["CommentsDate"] or (p["ApprovedDate"] if i == len(p["rounds"]) - 1 else None)
                r["AgencyDays"] = (date.fromisoformat(b) - a).days if b else None
                nx = p["rounds"][i + 1]["SubmittedDate"] if i + 1 < len(p["rounds"]) else None
                r["OurDays"] = (date.fromisoformat(nx) - date.fromisoformat(r["CommentsDate"])).days if nx and r["CommentsDate"] else None
            p["StatusText"] = permit_status(p, p["rounds"])
        return ps

    def permit_for(pmid):
        p = conn().execute("SELECT * FROM Permits WHERE PermitID=?", (pmid,)).fetchone()
        if not p: raise ApiError(404, "Not found.")
        x.visible_project(p["ProjectID"]); return p

    def permit_fields(d):
        ag = (d.get("Agency") or "").strip()
        if not ag: raise ApiError(400, "Enter the agency, for example City of Ventura.")
        f = {"Agency": ag[:100], "PermitType": (d.get("PermitType") or "").strip()[:60] or None, "PermitNo": (d.get("PermitNo") or "").strip()[:60] or None, "ApprovedDate": day(d, "ApprovedDate"), "ExpiresDate": day(d, "ExpiresDate"),
             "Withdrawn": 1 if d.get("Withdrawn") in (True, 1, "1", "Yes") else 0, "Notes": (d.get("Notes") or "").strip()[:500] or None}
        if f["ApprovedDate"] and f["ExpiresDate"] and f["ExpiresDate"] < f["ApprovedDate"]: raise ApiError(400, "The permit cannot expire before it was approved.")
        return f

    @app.get("/api/projects/<int:pj>/permits")
    @need("Projects.View")
    def permits_list(pj): x.visible_project(pj); return jsonify(permits_of("pm.ProjectID=?", (pj,)))

    @app.post("/api/projects/<int:pj>/permits")
    @need("Permits.Edit")
    def permit_add(pj):
        x.visible_project(pj); d = body(); f = permit_fields(d); a = x.restricted_match(f["Agency"])
        if a and len(f["Notes"] or "") < 10: raise ApiError(409, f"{a} is on your restricted agency list. Write in Notes why you may work on this permit.")
        with Tx():
            pid = conn().execute(f"INSERT INTO Permits(ProjectID,CreatedAt,CreatedBy,{','.join(f)}) VALUES(?,?,?,{','.join('?' * len(f))})", [pj, x.utcnow(), g.user["name"], *f.values()]).lastrowid; audit("Create", "Permits", pid, f["Agency"])
        return jsonify(PermitID=pid), 201

    @app.put("/api/permits/<int:pmid>")
    @need("Permits.Edit")
    def permit_edit(pmid):
        old = permit_for(pmid); f = permit_fields(body()); last = conn().execute("SELECT MAX(SubmittedDate) FROM PlanCheckRounds WHERE PermitID=?", (pmid,)).fetchone()[0]
        a = x.restricted_match(f["Agency"])
        if a and a != x.restricted_match(old["Agency"]) and len(f["Notes"] or "") < 10: raise ApiError(409, f"{a} is on your restricted agency list. Write in Notes why you may work on this permit.")
        if f["ApprovedDate"] and last and f["ApprovedDate"] < last: raise ApiError(400, "The approval date is before the last submittal.")
        with Tx(): conn().execute(f"UPDATE Permits SET {','.join(k + '=?' for k in f)} WHERE PermitID=?", [*f.values(), pmid]); audit("Edit", "Permits", pmid, permit_status(f, []) if f["ApprovedDate"] or f["Withdrawn"] else "details"); (x.auto_stage(old["ProjectID"], "Approved / construction") if f["ApprovedDate"] and not old["ApprovedDate"] else None)
        return jsonify(ok=True)

    @app.delete("/api/permits/<int:pmid>")
    @need("Permits.Edit")
    def permit_delete(pmid):
        p = permit_for(pmid)
        if conn().execute("SELECT 1 FROM PlanCheckRounds WHERE PermitID=?", (pmid,)).fetchone(): raise ApiError(409, "This permit has a submittal history. Mark it Withdrawn instead.")
        with Tx(): conn().execute("DELETE FROM Permits WHERE PermitID=?", (pmid,)); audit("Delete", "Permits", pmid, p["Agency"])
        return jsonify(ok=True)

    def round_fields(d, prev):
        f = {"SubmittedDate": day(d, "SubmittedDate", True), "ExpectedDate": day(d, "ExpectedDate"), "CommentsDate": day(d, "CommentsDate"), "ResponseDue": day(d, "ResponseDue"), "Notes": (d.get("Notes") or "").strip()[:500] or None}
        if prev and prev["CommentsDate"] and f["SubmittedDate"] < prev["CommentsDate"]: raise ApiError(400, "This round cannot be submitted before the last comments arrived.")
        if any(f[k] and f[k] < f["SubmittedDate"] for k in ("ExpectedDate", "CommentsDate")) or (f["CommentsDate"] and f["ResponseDue"] and f["ResponseDue"] < f["CommentsDate"]): raise ApiError(400, "Check the dates: a later step has an earlier date.")
        return f

    @app.post("/api/permits/<int:pmid>/rounds")
    @need("Permits.Edit")
    def round_add(pmid):
        p = permit_for(pmid)
        with Tx():
            prev = conn().execute("SELECT * FROM PlanCheckRounds WHERE PermitID=? ORDER BY RoundNo DESC LIMIT 1", (pmid,)).fetchone()
            if p["ApprovedDate"] or p["Withdrawn"]: raise ApiError(409, "This permit is closed. Edit it first if that is wrong.")
            if prev and not prev["CommentsDate"]: raise ApiError(409, f"Round {prev['RoundNo']} is still in review. Record when the comments arrived first.")
            f = round_fields(body(), prev); n = (prev["RoundNo"] if prev else 0) + 1
            rid = conn().execute(f"INSERT INTO PlanCheckRounds(PermitID,RoundNo,{','.join(f)}) VALUES(?,?,{','.join('?' * len(f))})", [pmid, n, *f.values()]).lastrowid; audit("Create", "PlanCheckRounds", rid, f"round {n} submitted {f['SubmittedDate']}"); x.auto_stage(p["ProjectID"], "Corrections" if f["CommentsDate"] else "In plan check")
        return jsonify(RoundID=rid, RoundNo=n), 201

    @app.put("/api/rounds/<int:rid>")
    @need("Permits.Edit")
    def round_edit(rid):
        r = conn().execute("SELECT * FROM PlanCheckRounds WHERE RoundID=?", (rid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        pj = permit_for(r["PermitID"])["ProjectID"]; q = "SELECT * FROM PlanCheckRounds WHERE PermitID=? AND RoundNo=?"
        prev, nxt = conn().execute(q, (r["PermitID"], r["RoundNo"] - 1)).fetchone(), conn().execute(q, (r["PermitID"], r["RoundNo"] + 1)).fetchone(); f = round_fields(body(), prev)
        if nxt and (not f["CommentsDate"] or f["CommentsDate"] > nxt["SubmittedDate"]): raise ApiError(400, "The next round was already submitted, so this round needs a comments date before it.")
        with Tx(): conn().execute(f"UPDATE PlanCheckRounds SET {','.join(k + '=?' for k in f)} WHERE RoundID=?", [*f.values(), rid]); audit("Edit", "PlanCheckRounds", rid, f"round {r['RoundNo']}"); (x.auto_stage(pj, "Corrections") if f["CommentsDate"] and not r["CommentsDate"] and not nxt else None)
        return jsonify(ok=True)

    @app.delete("/api/rounds/<int:rid>")
    @need("Permits.Edit")
    def round_delete(rid):
        r = conn().execute("SELECT * FROM PlanCheckRounds WHERE RoundID=?", (rid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        permit_for(r["PermitID"])
        if conn().execute("SELECT 1 FROM PlanCheckRounds WHERE PermitID=? AND RoundNo>?", (r["PermitID"], r["RoundNo"])).fetchone(): raise ApiError(409, "Only the last round can be removed.")
        with Tx(): conn().execute("DELETE FROM PlanCheckRounds WHERE RoundID=?", (rid,)); audit("Delete", "PlanCheckRounds", rid, f"round {r['RoundNo']}")
        return jsonify(ok=True)

    # ---------- RFIs and submittals ----------
    LOGQ = """SELECT l.*,p.ProjectNo,p.ProjectName,e.LastName||', '||e.FirstName AssignedTo FROM ProjectLog l JOIN Projects p ON p.ProjectID=l.ProjectID LEFT JOIN Employees e ON e.EmployeeID=l.AssignedEmployeeID"""

    def log_fields(d, kind):
        t = (d.get("Title") or "").strip()
        if not t: raise ApiError(400, "Enter the subject.")
        emp = d.get("AssignedEmployeeID") or None
        if emp and not conn().execute("SELECT 1 FROM Employees WHERE EmployeeID=?", (emp,)).fetchone(): raise ApiError(400, "Unknown employee.")
        f = {"Title": t[:200], "RefNo": (d.get("RefNo") or "").strip()[:40] or None, "FromParty": (d.get("FromParty") or "").strip()[:100] or None, "ReceivedDate": day(d, "ReceivedDate", True), "DueDate": day(d, "DueDate"),
             "AssignedEmployeeID": int(emp) if emp else None, "AnsweredDate": day(d, "AnsweredDate"), "Result": d.get("Result") or None, "Notes": (d.get("Notes") or "").strip()[:1000] or None}
        if any(f[k] and f[k] < f["ReceivedDate"] for k in ("DueDate", "AnsweredDate")): raise ApiError(400, "The due or answered date is before it was received.")
        if f["Result"] and f["Result"] not in RESULTS[kind]: raise ApiError(400, "Choose a result from the list.")
        if f["AnsweredDate"] and not f["Result"]:
            if kind == "Submittal": raise ApiError(400, "Choose the result of the submittal review.")
            f["Result"] = "Answered"
        if f["Result"] and not f["AnsweredDate"]: raise ApiError(400, "Enter the date it was answered.")
        return f

    @app.get("/api/projects/<int:pj>/log")
    @need("Projects.View")
    def log_list(pj):
        x.visible_project(pj); t = x.business_today().isoformat(); rows = [dict(r) for r in conn().execute(LOGQ + " WHERE l.ProjectID=? ORDER BY l.Kind,l.LogID DESC", (pj,))]
        for r in rows: r["StatusText"] = r["Result"] if r["AnsweredDate"] else "Overdue" if r["DueDate"] and r["DueDate"] < t else "Open"
        return jsonify(rows=rows, results=RESULTS, people=[dict(e) for e in conn().execute("SELECT EmployeeID id,LastName||', '||FirstName name FROM Employees WHERE Status='Active' ORDER BY LastName")])

    @app.post("/api/projects/<int:pj>/log")
    @need("Permits.Edit")
    def log_add(pj):
        x.visible_project(pj); d = body(); kind = d.get("Kind")
        if kind not in RESULTS: raise ApiError(400, "Choose RFI or Submittal.")
        f = log_fields(d, kind)
        with Tx():
            n = conn().execute("SELECT COALESCE(MAX(Seq),0)+1 FROM ProjectLog WHERE ProjectID=? AND Kind=?", (pj, kind)).fetchone()[0]; no = f"{'RFI' if kind == 'RFI' else 'SUB'}-{n:03d}"
            lid = conn().execute(f"INSERT INTO ProjectLog(ProjectID,Kind,Seq,LogNo,CreatedAt,CreatedBy,{','.join(f)}) VALUES(?,?,?,?,?,?,{','.join('?' * len(f))})", [pj, kind, n, no, x.utcnow(), g.user["name"], *f.values()]).lastrowid; audit("Create", "ProjectLog", lid, f"{no} {f['Title']}")
        return jsonify(LogID=lid, LogNo=no), 201

    @app.put("/api/log/<int:lid>")
    @need("Permits.Edit")
    def log_edit(lid):
        l = conn().execute("SELECT * FROM ProjectLog WHERE LogID=?", (lid,)).fetchone()
        if not l: raise ApiError(404, "Not found.")
        x.visible_project(l["ProjectID"]); f = log_fields(body(), l["Kind"])
        with Tx(): conn().execute(f"UPDATE ProjectLog SET {','.join(k + '=?' for k in f)} WHERE LogID=?", [*f.values(), lid]); audit("Edit", "ProjectLog", lid, f"{l['LogNo']} {f['Result'] or 'open'}")
        return jsonify(ok=True)

    # ---------- consultants ----------
    INSURANCE = (("ProfessionalExpires", "professional liability insurance"), ("GeneralExpires", "general liability insurance"), ("WorkersExpires", "workers' compensation insurance"), ("LicenseExpires", "license"))
    sees_fee = lambda: bool({"ProjectPlanning.Financial", "Reports.ProjectFinancial"} & g.user["perms"])

    def text(d, k, n): return (str(d.get(k) or "")).strip()[:n] or None

    def expired(r, by): return [f"{t} {'expired' if r[k] < x.business_today().isoformat() else 'expires'} {r[k]}" for k, t in INSURANCE if r[k] and r[k] <= by]

    def consultant_fields(d):
        n = text(d, "CompanyName", 120)
        if not n: raise ApiError(400, "Enter the consultant's company or name.")
        flag = lambda k: 1 if d.get(k) in (True, 1, "1", "Yes") else 0
        return {"CompanyName": n, "Service": text(d, "Service", 80), "ContactName": text(d, "ContactName", 100), "Phone": x.fmt_phone(text(d, "Phone", 40)), "Email": text(d, "Email", 120), "LicenseNo": text(d, "LicenseNo", 60),
                **{k: day(d, k) for k, _ in INSURANCE}, "W9": flag("W9"), "Inactive": flag("Inactive"), "Notes": text(d, "Notes", 500)}

    @app.get("/api/consultants")
    @need("Projects.View")
    def consultants():
        soon = (x.business_today() + timedelta(days=30)).isoformat(); cond, prm = x.project_visibility_cond(g.user)
        rows = [dict(r) for r in conn().execute(f"""SELECT c.*,(SELECT COUNT(DISTINCT a.ProjectID) FROM ProjectConsultants a JOIN Projects p ON p.ProjectID=a.ProjectID WHERE a.ConsultantID=c.ConsultantID AND a.Cancelled=0 AND {cond}
                  AND p.Status NOT IN ('Cancelled','Completed','Closed')) OpenProjects FROM Consultants c ORDER BY c.Inactive,LOWER(c.CompanyName)""", prm)]
        for r in rows: r["Warnings"] = expired(r, soon)
        return jsonify(rows)

    @app.post("/api/consultants")
    @need("Consultants.Edit")
    def consultant_add():
        with Tx():
            f = consultant_fields(body())
            if conn().execute("SELECT 1 FROM Consultants WHERE LOWER(CompanyName)=LOWER(?)", (f["CompanyName"],)).fetchone(): raise ApiError(409, "That consultant is already on the list.")
            cid = conn().execute(f"INSERT INTO Consultants(CreatedAt,CreatedBy,{','.join(f)}) VALUES(?,?,{','.join('?' * len(f))})", [x.utcnow(), g.user["name"], *f.values()]).lastrowid; audit("Create", "Consultants", cid, f["CompanyName"])
        return jsonify(ConsultantID=cid), 201

    @app.put("/api/consultants/<int:cid>")
    @need("Consultants.Edit")
    def consultant_edit(cid):
        with Tx():
            if not conn().execute("SELECT 1 FROM Consultants WHERE ConsultantID=?", (cid,)).fetchone(): raise ApiError(404, "Not found.")
            f = consultant_fields(body())
            if conn().execute("SELECT 1 FROM Consultants WHERE LOWER(CompanyName)=LOWER(?) AND ConsultantID<>?", (f["CompanyName"], cid)).fetchone(): raise ApiError(409, "That consultant is already on the list.")
            conn().execute(f"UPDATE Consultants SET {','.join(k + '=?' for k in f)} WHERE ConsultantID=?", [*f.values(), cid]); audit("Edit", "Consultants", cid, f["CompanyName"])
        return jsonify(ok=True)

    @app.delete("/api/consultants/<int:cid>")
    @need("Consultants.Edit")
    def consultant_delete(cid):
        with Tx():
            r = conn().execute("SELECT CompanyName FROM Consultants WHERE ConsultantID=?", (cid,)).fetchone()
            if not r: raise ApiError(404, "Not found.")
            if conn().execute("SELECT 1 FROM ProjectConsultants WHERE ConsultantID=?", (cid,)).fetchone(): raise ApiError(409, "This consultant is on a project. Edit it and set Inactive to Yes instead.")
            conn().execute("DELETE FROM Consultants WHERE ConsultantID=?", (cid,)); audit("Delete", "Consultants", cid, r["CompanyName"])
        return jsonify(ok=True)

    AGQ = """SELECT a.*,c.CompanyName,c.Service,c.ContactName,c.Phone,c.Email,c.LicenseExpires,c.ProfessionalExpires,c.GeneralExpires,c.WorkersExpires,p.ProjectNo,p.ProjectName
             FROM ProjectConsultants a JOIN Consultants c ON c.ConsultantID=a.ConsultantID JOIN Projects p ON p.ProjectID=a.ProjectID"""

    def agreement_state(r):
        if r["Cancelled"]: return "Cancelled"
        if r["ReceivedDate"]: return "Work received"
        if not r["SignedDate"]: return "Agreement not signed"
        return "Overdue" if r["DueDate"] and r["DueDate"] < x.business_today().isoformat() else "In progress"

    def agreement_fields(d):
        s = text(d, "Scope", 300)
        if not s: raise ApiError(400, "Enter what the consultant will do.")
        f = {"Scope": s, "SignedDate": day(d, "SignedDate"), "DueDate": day(d, "DueDate"), "ReceivedDate": day(d, "ReceivedDate"), "Cancelled": 1 if d.get("Cancelled") in (True, 1, "1", "Yes") else 0, "Notes": text(d, "Notes", 500)}
        if sees_fee() and "Fee" in d:                                      # someone who cannot see fees must not overwrite one
            try: f["Fee"] = float(d["Fee"]) if d["Fee"] not in (None, "") else None
            except (TypeError, ValueError): raise ApiError(400, "The agreed fee must be a number.")
            if f["Fee"] is not None and not 0 <= f["Fee"] < 1e9: raise ApiError(400, "The agreed fee must be a positive number.")
        return f

    @app.get("/api/projects/<int:pj>/consultants")
    @need("Projects.View")
    def agreements(pj):
        x.visible_project(pj); rows = [dict(r) for r in conn().execute(AGQ + " WHERE a.ProjectID=? ORDER BY a.Cancelled,a.ProjectConsultantID", (pj,))]; soon = (x.business_today() + timedelta(days=30)).isoformat()
        for r in rows:
            r["StatusText"] = agreement_state(r); r["Warnings"] = expired(r, soon) if r["StatusText"] not in ("Cancelled", "Work received") else []
            if not sees_fee(): r.pop("Fee")
        return jsonify(rows=rows, fee=sees_fee(), consultants=[dict(r) for r in conn().execute("SELECT ConsultantID,CompanyName,Service FROM Consultants WHERE Inactive=0 ORDER BY LOWER(CompanyName)")])

    @app.post("/api/projects/<int:pj>/consultants")
    @need("Consultants.Edit")
    def agreement_add(pj):
        x.visible_project(pj)
        with Tx():
            d = body(); c = conn().execute("SELECT * FROM Consultants WHERE ConsultantID=? AND Inactive=0", (d.get("ConsultantID"),)).fetchone()
            if not c: raise ApiError(400, "Choose a consultant from the list.")
            f = agreement_fields(d); aid = conn().execute(f"INSERT INTO ProjectConsultants(ProjectID,ConsultantID,CreatedAt,CreatedBy,{','.join(f)}) VALUES(?,?,?,?,{','.join('?' * len(f))})", [pj, c["ConsultantID"], x.utcnow(), g.user["name"], *f.values()]).lastrowid
            audit("Create", "ProjectConsultants", aid, f"{c['CompanyName']}: {f['Scope']}")
        return jsonify(ProjectConsultantID=aid), 201

    @app.put("/api/agreements/<int:aid>")
    @need("Consultants.Edit")
    def agreement_edit(aid):
        a = conn().execute("SELECT * FROM ProjectConsultants WHERE ProjectConsultantID=?", (aid,)).fetchone()
        if not a: raise ApiError(404, "Not found.")
        x.visible_project(a["ProjectID"]); f = agreement_fields(body())
        with Tx(): conn().execute(f"UPDATE ProjectConsultants SET {','.join(k + '=?' for k in f)} WHERE ProjectConsultantID=?", [*f.values(), aid]); audit("Edit", "ProjectConsultants", aid, "cancelled" if f["Cancelled"] else "details")
        return jsonify(ok=True)

    # ---------- what needs attention (Home) ----------
    @app.get("/api/deadlines")
    @need("Projects.View")
    def deadlines():
        cond, prm = x.project_visibility_cond(g.user); t = x.business_today(); today = t.isoformat(); soon = (t + timedelta(days=7)).isoformat(); out = []
        live = f"{cond} AND p.Status NOT IN ('Cancelled','Completed','Closed')"
        add = lambda r, kind, what, when, bad: out.append({"ProjectID": r["ProjectID"], "ProjectNo": r["ProjectNo"], "ProjectName": r["ProjectName"], "Kind": kind, "What": what, "Date": when, "Overdue": bad})
        for p in permits_of(live, prm):
            nm = " ".join(v for v in (p["Agency"], p["PermitNo"] or p["PermitType"]) if v); st = p["StatusText"]; r = p["rounds"][-1] if p["rounds"] else None
            if st == "Comments to answer": add(p, "Permit", f"{nm}: answer round {r['RoundNo']} comments", r["ResponseDue"], bool(r["ResponseDue"] and r["ResponseDue"] < today))
            elif st == "In review" and r["ExpectedDate"] and r["ExpectedDate"] < today: add(p, "Permit", f"{nm}: agency is late, follow up on round {r['RoundNo']}", r["ExpectedDate"], True)
            elif st == "Approved" and p["ExpiresDate"] and p["ExpiresDate"] <= (t + timedelta(days=30)).isoformat(): add(p, "Permit", f"{nm}: permit {'expired' if p['ExpiresDate'] < today else 'expires soon'}", p["ExpiresDate"], p["ExpiresDate"] < today)
        for l in conn().execute(f"{LOGQ} WHERE l.AnsweredDate IS NULL AND {live}", prm):
            if l["AssignedEmployeeID"] == g.user["emp"] or (l["DueDate"] and l["DueDate"] <= soon): add(l, l["Kind"], f"{l['LogNo']} {l['Title']}" + (f" ({l['AssignedTo']})" if l["AssignedTo"] else ""), l["DueDate"], bool(l["DueDate"] and l["DueDate"] < today))
        for p in conn().execute(f"SELECT p.ProjectID,p.ProjectNo,p.ProjectName,p.TargetDate FROM Projects p WHERE p.TargetDate<=? AND {live}", [(t + timedelta(days=14)).isoformat(), *prm]): add(p, "Project", "Project due", p["TargetDate"], p["TargetDate"] < today)
        if "Projects.Edit" in g.user["perms"]:
            for p in conn().execute(f"SELECT p.* FROM Projects p WHERE {live}", prm):
                hit, why = x.project_agency(p)
                if hit and not why: add(p, "Project", f"Restricted agency: {hit}. Write why this is allowed", None, True)
        used, more = x.hours_sql
        if {"Projects.Edit", "Reports.EmployeeTime"} & g.user["perms"]:
            for p in conn().execute(f"SELECT p.ProjectID,p.ProjectNo,p.ProjectName,p.EstimatedHours+{more} est,{used} done FROM Projects p WHERE p.EstimatedHours>0 AND {live}", prm):
                if p["done"] >= .8 * p["est"]: add(p, "Hours", f"{p['done']:g} of {p['est']:g} estimated hours used ({100 * p['done'] / p['est']:.0f}%)", None, p["done"] > p["est"])
        for v in conn().execute(f"SELECT p.ProjectID,p.ProjectNo,p.ProjectName,v.VisitNo,v.EmployeeID,v.FollowUp,v.FollowUpDate FROM SiteVisits v JOIN Projects p ON p.ProjectID=v.ProjectID WHERE v.FollowUpDone=0 AND v.FollowUpDate<=? AND {live}", [soon, *prm]):
            if v["EmployeeID"] in (None, g.user["emp"]) or "Projects.Edit" in g.user["perms"]: add(v, "Visit", f"Site visit {v['VisitNo']}: {v['FollowUp'][:80]}", v["FollowUpDate"], v["FollowUpDate"] < today)
        seen = set()
        for a in conn().execute(f"{AGQ} WHERE a.Cancelled=0 AND a.ReceivedDate IS NULL AND {live}", prm):
            if not a["SignedDate"]: add(a, "Consultant", f"{a['CompanyName']}: agreement not signed", None, False)
            if a["DueDate"] and a["DueDate"] <= soon: add(a, "Consultant", f"{a['CompanyName']}: {a['Scope']}", a["DueDate"], a["DueDate"] < today)
            for k, t_ in INSURANCE:                                       # once per consultant, even on several projects
                if a[k] and a[k] <= (t + timedelta(days=30)).isoformat() and (a["ConsultantID"], k) not in seen: seen.add((a["ConsultantID"], k)); add(a, "Consultant", f"{a['CompanyName']}: {t_} {'expired' if a[k] < today else 'expires soon'}", a[k], a[k] < today)
        return jsonify(sorted(out, key=lambda r: (not r["Overdue"], r["Date"] or "9999", r["ProjectNo"]))[:60])
