"""Roles screen, permit and plan check tracker, RFI and submittal log, disciplines, app name. Registered from app.create_app."""
import re
from datetime import date, timedelta
from flask import g, jsonify

DISCIPLINES = ["Structural", "Architectural", "Structural + Architectural", "Other"]
RESULTS = {"RFI": ["Answered"], "Submittal": ["No exceptions taken", "Make corrections noted", "Revise and resubmit", "Rejected"]}

# What a role can do, in plain words. Each line is a bundle of the permissions the server checks. (key, group, label, what it means, permissions, needs)
CAPS = [
    ("own_time", "Everyone", "Enter own time and time off", "Weekly hours, time card or clock, vacation and sick requests", ["TimeEntries.View", "TimeEntries.Edit", "Attendance.ViewOwn", "Attendance.Clock"], None),
    ("own_expenses", "Everyone", "Enter own expenses and mileage", "Only their own", ["Expenses.View", "Expenses.Edit"], None),
    ("projects_view", "Projects", "See projects", "Project list, documents, tasks, permits, RFIs. No fees", ["Projects.View", "Documents.View", "ProjectParties.View", "Tasks.View", "QAQC.View", "QAQC.Respond"], None),
    ("docs_add", "Projects", "Add documents", "Upload files to a project", ["Documents.Add"], "projects_view"),
    ("permits", "Projects", "Update permits, RFIs and submittals", "Add and edit plan check rounds, RFIs and submittals", ["Permits.Edit"], "projects_view"),
    ("projects_manage", "Projects", "Manage projects", "Edit projects, teams, tasks, QA/QC and scope changes. Sees every project", ["Projects.Edit", "ProjectAssignments.Edit", "Tasks.Edit", "ProjectParties.Edit", "Documents.Edit", "QAQC.ViewAll", "QAQC.Manage", "ScopeChange.View", "ScopeChange.ViewAll", "ScopeChange.Manage"], "projects_view"),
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
    ("staff_records", "People", "See and edit staff records", "Names, titles, licenses and license reminders. No pay rates", ["Employees.View", "Employees.Edit", "LicenseAlerts.View"], None),
    ("pay_rates", "People", "See and edit pay and billing rates", "Cost rates, billing rates, leave hours. Marks final pay", ["Employees.Admin"], "staff_records"),
]
CAP = {c[0]: c for c in CAPS}
LABELS = {"Engineer": "Staff (engineer, architect, drafter)", "Management / Principal": "Manager / principal", "Administrative": "Office administrator", "Financial / Accounting": "Bookkeeper / accounting", "HR": "HR"}
BUILTIN = ["Administrator", "Management / Principal", "Project Manager", "Engineer", "Administrative", "Financial / Accounting", "HR"]


def register(app, x):
    conn, need, audit, Tx, ApiError, body = x.conn, x.need, x.audit, x.Tx, x.ApiError, x.body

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
            out.append({"id": r["RoleID"], "name": r["RoleName"], "label": LABELS.get(r["RoleName"], r["RoleName"]), "builtin": r["RoleName"] in BUILTIN, "admin": r["RoleName"] == "Administrator", "description": r["Description"] or "",
                        "logins": n[0], "activeLogins": n[1], "caps": cap_state(role_codes(r["RoleID"])) if r["RoleName"] != "Administrator" else {c[0]: "yes" for c in CAPS}})
        out.sort(key=lambda r: (BUILTIN.index(r["name"]) if r["builtin"] else 99, r["name"].lower()))
        return jsonify(roles=out, caps=[{"key": c[0], "group": c[1], "label": c[2], "help": c[3], "needs": c[5]} for c in CAPS])

    def clean_role_body(rid=None):
        d = body(); n = re.sub(r"\s+", " ", str(d.get("name") or "")).strip(); caps = d.get("caps")
        if not re.fullmatch(r"[\w][\w /&+().,'-]{2,39}", n): raise ApiError(400, "Give the role a name of 3 to 40 letters or numbers.")
        if n.lower() in {b.lower() for b in BUILTIN} | {v.lower() for v in LABELS.values()} or conn().execute("SELECT 1 FROM Roles WHERE LOWER(RoleName)=? AND RoleID<>?", (n.lower(), rid or 0)).fetchone(): raise ApiError(409, "There is already a role with that name.")
        if not isinstance(caps, list) or not caps or any(c not in CAP for c in caps): raise ApiError(400, "Choose at least one thing this role can do.")
        caps = set(caps)
        for c in list(caps):                                             # a line that needs another line brings it along
            while CAP[c][5]: c = CAP[c][5]; caps.add(c)
        return n, caps

    def write_caps(rid, caps):
        conn().execute("DELETE FROM RolePermissions WHERE RoleID=?", (rid,))
        for code in sorted({p for c in caps for p in CAP[c][4]}):
            conn().execute("INSERT INTO RolePermissions(RoleID,PermissionID,Allowed) SELECT ?,PermissionID,1 FROM Permissions WHERE PermissionCode=?", (rid, code))

    @app.post("/api/roles")
    def role_add():
        real_admin()
        with Tx():
            n, caps = clean_role_body(); rid = conn().execute("INSERT INTO Roles(RoleName,Description) VALUES(?,?)", (n, "Custom role")).lastrowid
            write_caps(rid, caps); audit("Create", "Roles", rid, f"{n}: {', '.join(sorted(caps))}")
        return jsonify(id=rid), 201

    def custom_role(rid):
        r = conn().execute("SELECT * FROM Roles WHERE RoleID=?", (rid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        if r["RoleName"] in BUILTIN: raise ApiError(409, "The built-in roles cannot be changed, so there is always a safe one to go back to. Copy it and change the copy.")
        return r

    @app.put("/api/roles/<int:rid>")
    def role_edit(rid):
        real_admin()
        with Tx():
            r = custom_role(rid); n, caps = clean_role_body(rid)
            conn().execute("UPDATE Roles SET RoleName=? WHERE RoleID=?", (n, rid)); conn().execute("UPDATE Users SET Role=? WHERE Role=?", (n, r["RoleName"])); conn().execute("DELETE FROM SessionViews WHERE ViewRole=?", (r["RoleName"],))
            write_caps(rid, caps); audit("Edit", "Roles", rid, f"{r['RoleName']} -> {n}: {', '.join(sorted(caps))}")
        return jsonify(ok=True)

    @app.delete("/api/roles/<int:rid>")
    def role_delete(rid):
        real_admin()
        with Tx():
            r = custom_role(rid); n = conn().execute("SELECT COUNT(*) FROM Users WHERE Role=?", (r["RoleName"],)).fetchone()[0]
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
        x.visible_project(pj); f = permit_fields(body())
        with Tx():
            pid = conn().execute(f"INSERT INTO Permits(ProjectID,CreatedAt,CreatedBy,{','.join(f)}) VALUES(?,?,?,{','.join('?' * len(f))})", [pj, x.utcnow(), g.user["name"], *f.values()]).lastrowid; audit("Create", "Permits", pid, f["Agency"])
        return jsonify(PermitID=pid), 201

    @app.put("/api/permits/<int:pmid>")
    @need("Permits.Edit")
    def permit_edit(pmid):
        permit_for(pmid); f = permit_fields(body()); last = conn().execute("SELECT MAX(SubmittedDate) FROM PlanCheckRounds WHERE PermitID=?", (pmid,)).fetchone()[0]
        if f["ApprovedDate"] and last and f["ApprovedDate"] < last: raise ApiError(400, "The approval date is before the last submittal.")
        with Tx(): conn().execute(f"UPDATE Permits SET {','.join(k + '=?' for k in f)} WHERE PermitID=?", [*f.values(), pmid]); audit("Edit", "Permits", pmid, permit_status(f, []) if f["ApprovedDate"] or f["Withdrawn"] else "details")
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
            rid = conn().execute(f"INSERT INTO PlanCheckRounds(PermitID,RoundNo,{','.join(f)}) VALUES(?,?,{','.join('?' * len(f))})", [pmid, n, *f.values()]).lastrowid; audit("Create", "PlanCheckRounds", rid, f"round {n} submitted {f['SubmittedDate']}")
        return jsonify(RoundID=rid, RoundNo=n), 201

    @app.put("/api/rounds/<int:rid>")
    @need("Permits.Edit")
    def round_edit(rid):
        r = conn().execute("SELECT * FROM PlanCheckRounds WHERE RoundID=?", (rid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        permit_for(r["PermitID"]); q = "SELECT * FROM PlanCheckRounds WHERE PermitID=? AND RoundNo=?"
        prev, nxt = conn().execute(q, (r["PermitID"], r["RoundNo"] - 1)).fetchone(), conn().execute(q, (r["PermitID"], r["RoundNo"] + 1)).fetchone(); f = round_fields(body(), prev)
        if nxt and (not f["CommentsDate"] or f["CommentsDate"] > nxt["SubmittedDate"]): raise ApiError(400, "The next round was already submitted, so this round needs a comments date before it.")
        with Tx(): conn().execute(f"UPDATE PlanCheckRounds SET {','.join(k + '=?' for k in f)} WHERE RoundID=?", [*f.values(), rid]); audit("Edit", "PlanCheckRounds", rid, f"round {r['RoundNo']}")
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
        return jsonify(sorted(out, key=lambda r: (not r["Overdue"], r["Date"] or "9999", r["ProjectNo"]))[:60])
