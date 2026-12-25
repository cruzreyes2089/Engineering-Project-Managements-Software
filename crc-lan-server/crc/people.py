"""Dated pay rates, HR (checklists, training, emergency contact) and planned hours. Registered from app.create_app."""
import re
from datetime import date, timedelta
from flask import g, jsonify
from . import number as float

RATES = ("BillableRate", "CostRate")
# "title | days after the first (or last) day". A starting list for California (December 2026); the owner edits it in Settings.
HIRE = """Workers' compensation insurance covers this person | 0
Offer letter signed | 0
Form W-4, federal tax withholding | 0
Form DE 4, California tax withholding | 0
Wage notice, form DLSE-NTE (non-exempt staff) | 0
Workplace Know Your Rights notice given | 0
Workers' compensation pamphlet given | 0
Sexual harassment pamphlet given, CRD-185 | 0
Paid family leave pamphlet given, DE 2511 | 0
Disability insurance pamphlet given, DE 2515 | 5
Form I-9 completed | 3
Safety and workplace violence prevention training | 7
Added to payroll | 7
New employee report sent to EDD, DE 34 | 20
Added to CalSavers or your retirement plan | 30
Emergency contact entered | 0
Computer, keys and logins given | 0
Administration folder checked: this person cannot open it (Settings > Company) | 0"""
LEAVE = """Final pay given (Reports > Leave and final pay) | 0
Notice of change in relationship given | 0
Unemployment pamphlet given, DE 2320 (if you ended the job) | 0
Health coverage notices given, if on a health plan | 0
Login deactivated and shared passwords changed | 0
Computer, keys and files returned | 0
Projects and client contacts handed over | 1
Removed from payroll | 7"""
LISTS = {"Hire": ("HireChecklist", HIRE), "Leave": ("LeaveChecklist", LEAVE)}
WEEKS = 6


def rate_sql(col, emp="t.EmployeeID", on="t.WorkDate"):
    """The person's rate on a date. People whose rate never changed have no dated rows, and the rate on the staff record counts."""
    assert col in RATES
    return (f"(CASE WHEN EXISTS(SELECT 1 FROM EmployeeRates er WHERE er.EmployeeID={emp}) THEN (SELECT er.{col} FROM EmployeeRates er WHERE er.EmployeeID={emp} AND er.StartDate<={on} ORDER BY er.StartDate DESC LIMIT 1)"
            f" ELSE (SELECT ee.{col} FROM Employees ee WHERE ee.EmployeeID={emp}) END)")


def register(app, x):
    conn, need, audit, Tx, ApiError, body = x.conn, x.need, x.audit, x.Tx, x.ApiError, x.body
    today = lambda: x.business_today().isoformat()
    text = lambda d, k, n: (str(d.get(k) or "")).strip()[:n] or None

    def person(eid):
        r = conn().execute("SELECT * FROM Employees WHERE EmployeeID=?", (eid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        return r

    def day(v, label, required=False):
        if v in (None, ""):
            if required: raise ApiError(400, f"Enter the date: {label}.")
            return None
        try: return date.fromisoformat(str(v)[:10]).isoformat()
        except ValueError: raise ApiError(400, "Dates must look like 2026-12-23.")

    def number(v, label, hi):
        if v in (None, ""): return None
        try: n = float(v); assert 0 <= n <= hi
        except (TypeError, ValueError, AssertionError): raise ApiError(400, f"{label} must be a number from 0 to {hi}.")
        return n

    # ---------- dated rates ----------
    START = "0001-01-01"

    def sync_rate(eid):
        """Keep the staff record showing today's rate (the previous version of the app reads it from there)."""
        r = conn().execute("SELECT BillableRate,CostRate FROM EmployeeRates WHERE EmployeeID=? AND StartDate<=? ORDER BY StartDate DESC LIMIT 1", (eid, today())).fetchone()
        if r: conn().execute("UPDATE Employees SET BillableRate=?,CostRate=? WHERE EmployeeID=?", (r[0], r[1], eid))

    def rate_fields(d): return {"BillableRate": number(d.get("BillableRate"), "The billing rate", 5000), "CostRate": number(d.get("CostRate"), "The cost rate", 5000), "Reason": text(d, "Reason", 200)}

    @app.get("/api/employees/<int:eid>/rates")
    @need("Employees.Admin")
    def rates(eid):
        e = person(eid); rows = [dict(r) for r in conn().execute("SELECT * FROM EmployeeRates WHERE EmployeeID=? ORDER BY StartDate DESC", (eid,))] or [{"RateID": None, "StartDate": START, "BillableRate": e["BillableRate"], "CostRate": e["CostRate"], "Reason": None}]
        now = next((r for r in rows if r["StartDate"] <= today()), None)
        for r in rows: r["Now"] = r is now; r["First"] = r["StartDate"] == START; r["Future"] = r["StartDate"] > today()
        d = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='DefaultTMRate'").fetchone()
        return jsonify(rows=rows, defaultRate=float(d[0]) if d and d[0] else None)

    @app.post("/api/employees/<int:eid>/rates")
    @need("Employees.Admin")
    def rate_add(eid):
        d = body(); s = day(d.get("StartDate"), "starts on", True); f = rate_fields(d)
        with Tx():
            e = person(eid)
            if conn().execute("SELECT 1 FROM EmployeeRates WHERE EmployeeID=? AND StartDate=?", (eid, s)).fetchone(): raise ApiError(409, "There is already a rate that starts that day. Edit that one.")
            if not conn().execute("SELECT 1 FROM EmployeeRates WHERE EmployeeID=?", (eid,)).fetchone():       # first change: the old rate becomes the one before
                conn().execute("INSERT INTO EmployeeRates(EmployeeID,StartDate,BillableRate,CostRate,CreatedAt,CreatedBy) VALUES(?,?,?,?,?,?)", (eid, START, e["BillableRate"], e["CostRate"], x.utcnow(), g.user["name"]))
            rid = conn().execute("INSERT INTO EmployeeRates(EmployeeID,StartDate,BillableRate,CostRate,Reason,CreatedAt,CreatedBy) VALUES(?,?,?,?,?,?,?)", (eid, s, *f.values(), x.utcnow(), g.user["name"])).lastrowid
            sync_rate(eid); audit("Create", "EmployeeRates", rid, f"employee {eid} from {s}")               # amounts stay out of the activity log
            n = conn().execute("SELECT COALESCE(SUM(Hours),0) FROM TimeEntries WHERE EmployeeID=? AND WorkDate>=? AND ProjectID IS NOT NULL", (eid, s)).fetchone()[0]
        return jsonify(RateID=rid, hoursAffected=n), 201

    def one_rate(rid):
        r = conn().execute("SELECT * FROM EmployeeRates WHERE RateID=?", (rid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        return r

    @app.put("/api/rates/<int:rid>")
    @need("Employees.Admin")
    def rate_edit(rid):
        d = body(); f = rate_fields(d)
        with Tx():
            r = one_rate(rid); s = START if r["StartDate"] == START else day(d.get("StartDate") or r["StartDate"], "starts on")
            if s != r["StartDate"] and conn().execute("SELECT 1 FROM EmployeeRates WHERE EmployeeID=? AND StartDate=?", (r["EmployeeID"], s)).fetchone(): raise ApiError(409, "There is already a rate that starts that day.")
            conn().execute("UPDATE EmployeeRates SET BillableRate=?,CostRate=?,Reason=?,StartDate=? WHERE RateID=?", (*f.values(), s, rid)); sync_rate(r["EmployeeID"]); audit("Edit", "EmployeeRates", rid, f"employee {r['EmployeeID']} from {s}")
        return jsonify(ok=True)

    @app.delete("/api/rates/<int:rid>")
    @need("Employees.Admin")
    def rate_delete(rid):
        with Tx():
            r = one_rate(rid)
            if r["StartDate"] == START: raise ApiError(409, "The first rate cannot be removed. Edit it instead.")
            conn().execute("DELETE FROM EmployeeRates WHERE RateID=?", (rid,)); sync_rate(r["EmployeeID"]); audit("Delete", "EmployeeRates", rid, f"employee {r['EmployeeID']} from {r['StartDate']}")
        return jsonify(ok=True)

    # ---------- HR: checklists, training, emergency contact ----------
    def template(kind):
        key, default = LISTS[kind]; r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName=?", (key,)).fetchone(); return r[0] if r and r[0] else default

    def parse(t):
        out = []
        for line in str(t or "").splitlines():
            if not line.strip(): continue
            m = re.fullmatch(r"(.*?)(?:\|\s*(\d{1,3})\s*)?", line.strip()); title = m.group(1).strip()
            if not title or "|" in title: raise ApiError(400, f"Check this line: {line.strip()[:80]}. Write the item, then | and the number of days.")
            out.append((title[:200], int(m.group(2) or 0)))
        return out

    @app.get("/api/settings/hr-checklists")
    @need("Users.Admin")
    def hr_lists(): return jsonify(hire=template("Hire"), leave=template("Leave"))

    @app.post("/api/settings/hr-checklists")
    @need("Users.Admin")
    def hr_lists_set():
        d = body()
        with Tx():
            for kind, k in (("Hire", "hire"), ("Leave", "leave")):
                if k not in d: continue
                rows = parse(d[k])
                if not 1 <= len(rows) <= 60: raise ApiError(400, "Keep 1 to 60 items in each checklist.")
                conn().execute("INSERT INTO Settings VALUES(?,?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (LISTS[kind][0], "\n".join(f"{t} | {n}" for t, n in rows))); audit("Setting", "Settings", LISTS[kind][0], f"{len(rows)} items")
        return jsonify(ok=True)

    @app.get("/api/employees/<int:eid>/hr")
    @need("Employees.Edit")
    def hr(eid):
        e = person(eid); t = today(); items = [dict(r) for r in conn().execute("SELECT * FROM HRItems WHERE EmployeeID=? ORDER BY List,ItemID", (eid,))]; tr = [dict(r) for r in conn().execute("SELECT * FROM Training WHERE EmployeeID=? ORDER BY COALESCE(NextDue,CompletedDate) DESC", (eid,))]
        for i in items: i["Late"] = not i["DoneDate"] and not i["NotNeeded"] and bool(i["DueDate"]) and i["DueDate"] < t
        for r in tr: r["Late"] = bool(r["NextDue"]) and r["NextDue"] < t and not renewed(tr, r)
        return jsonify(name=f"{e['FirstName']} {e['LastName']}", status=e["Status"], hireDate=e["HireDate"], endDate=e["EndDate"], emergency={k: e[k] for k in ("EmergencyName", "EmergencyPhone", "EmergencyRelation")}, items=items, training=tr)

    def renewed(rows, r): return any(o["TrainingID"] != r["TrainingID"] and o["Course"].strip().lower() == r["Course"].strip().lower() and (o["CompletedDate"] or "") > (r["CompletedDate"] or "") for o in rows)

    @app.put("/api/employees/<int:eid>/emergency")
    @need("Employees.Edit")
    def emergency(eid):
        d = body(); person(eid)
        with Tx(): conn().execute("UPDATE Employees SET EmergencyName=?,EmergencyPhone=?,EmergencyRelation=? WHERE EmployeeID=?", (text(d, "EmergencyName", 100), x.fmt_phone(text(d, "EmergencyPhone", 40)) or None, text(d, "EmergencyRelation", 60), eid)); audit("Edit", "Employees", eid, "emergency contact")
        return jsonify(ok=True)

    @app.post("/api/employees/<int:eid>/checklist")
    @need("Employees.Edit")
    def checklist_start(eid):
        kind = body().get("List")
        if kind not in LISTS: raise ApiError(400, "Choose the hiring or the leaving checklist.")
        with Tx():
            e = person(eid)
            if conn().execute("SELECT 1 FROM HRItems WHERE EmployeeID=? AND List=? AND DoneDate IS NULL AND NotNeeded=0", (eid, kind)).fetchone(): raise ApiError(409, "This checklist is already open.")
            base = date.fromisoformat(((e["HireDate"] if kind == "Hire" else e["EndDate"]) or today())[:10])
            for t, n in parse(template(kind)): conn().execute("INSERT INTO HRItems(EmployeeID,List,Title,DueDate) VALUES(?,?,?,?)", (eid, kind, t, (base + timedelta(days=n)).isoformat()))
            audit("Create", "HRItems", eid, f"{kind} checklist")
        return jsonify(ok=True), 201

    @app.post("/api/employees/<int:eid>/items")
    @need("Employees.Edit")
    def item_add(eid):
        d = body(); person(eid); t = text(d, "Title", 200)
        if d.get("List") not in LISTS or not t: raise ApiError(400, "Enter the item.")
        with Tx(): iid = conn().execute("INSERT INTO HRItems(EmployeeID,List,Title,DueDate) VALUES(?,?,?,?)", (eid, d["List"], t, day(d.get("DueDate"), "due"))).lastrowid; audit("Create", "HRItems", iid, t)
        return jsonify(ItemID=iid), 201

    @app.put("/api/hr-items/<int:iid>")
    @need("Employees.Edit")
    def item_edit(iid):
        d = body(); st = d.get("State")
        if st not in ("done", "open", "skip"): raise ApiError(400, "Choose done, open or not needed.")
        with Tx():
            i = conn().execute("SELECT * FROM HRItems WHERE ItemID=?", (iid,)).fetchone()
            if not i: raise ApiError(404, "Not found.")
            conn().execute("UPDATE HRItems SET DoneDate=?,DoneBy=?,NotNeeded=? WHERE ItemID=?", (today() if st == "done" else None, g.user["name"] if st != "open" else None, 1 if st == "skip" else 0, iid)); audit("Edit", "HRItems", iid, f"{i['Title']}: {st}")
        return jsonify(ok=True)

    def training_fields(d):
        c = text(d, "Course", 120); f = {"Course": c, "CompletedDate": day(d.get("CompletedDate"), "completed"), "NextDue": day(d.get("NextDue"), "next due"), "Notes": text(d, "Notes", 300)}
        if not c: raise ApiError(400, "Enter the training.")
        if not f["CompletedDate"] and not f["NextDue"]: raise ApiError(400, "Enter when it was completed or when it is due.")
        if f["CompletedDate"] and f["NextDue"] and f["NextDue"] <= f["CompletedDate"]: raise ApiError(400, "The next due date must be after the completed date.")
        return f

    @app.post("/api/employees/<int:eid>/training")
    @need("Employees.Edit")
    def training_add(eid):
        person(eid); f = training_fields(body())
        with Tx(): tid = conn().execute("INSERT INTO Training(EmployeeID,Course,CompletedDate,NextDue,Notes) VALUES(?,?,?,?,?)", (eid, *f.values())).lastrowid; audit("Create", "Training", tid, f["Course"])
        return jsonify(TrainingID=tid), 201

    @app.route("/api/training/<int:tid>", methods=["PUT", "DELETE"])
    @need("Employees.Edit")
    def training_edit(tid):
        from flask import request
        r = conn().execute("SELECT * FROM Training WHERE TrainingID=?", (tid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        with Tx():
            if request.method == "DELETE": conn().execute("DELETE FROM Training WHERE TrainingID=?", (tid,)); audit("Delete", "Training", tid, r["Course"])
            else: f = training_fields(body()); conn().execute("UPDATE Training SET Course=?,CompletedDate=?,NextDue=?,Notes=? WHERE TrainingID=?", (*f.values(), tid)); audit("Edit", "Training", tid, f["Course"])
        return jsonify(ok=True)

    # ---------- planned hours ----------
    LIVE = "p.Status NOT IN ('Cancelled','Completed','Closed')"

    def weeks(n=WEEKS):
        t = x.business_today(); m = t - timedelta(days=t.weekday()); return [(m + timedelta(days=7 * i)).isoformat() for i in range(n)]

    def plan_rows(ws, only=None):
        out = []
        for e in conn().execute("SELECT EmployeeID,FirstName,LastName,COALESCE(WeeklyHours,40) Cap FROM Employees WHERE Status='Active'" + (" AND EmployeeID=?" if only is not None else " AND COALESCE(TimeMethod,'Report')<>'None'") + " ORDER BY LastName,FirstName", (only,) if only is not None else ()):
            cells = {w: {"planned": 0, "free": e["Cap"], "off": 0} for w in ws}
            for r in conn().execute(f"SELECT h.WeekStart,SUM(h.Hours) n FROM PlannedHours h JOIN Projects p ON p.ProjectID=h.ProjectID WHERE h.EmployeeID=? AND h.WeekStart BETWEEN ? AND ? AND {LIVE} GROUP BY h.WeekStart", (e["EmployeeID"], ws[0], ws[-1])):
                if r["WeekStart"] in cells: cells[r["WeekStart"]]["planned"] = r["n"]
            last = (date.fromisoformat(ws[-1]) + timedelta(days=6)).isoformat()
            closed = {r[0] for r in conn().execute("SELECT Day FROM ClosedDays WHERE Day BETWEEN ? AND ?", (ws[0], last))}
            for h in map(date.fromisoformat, closed):
                if h.weekday() < 5: cells[(h - timedelta(days=h.weekday())).isoformat()]["off"] += e["Cap"] / 5
            for o in conn().execute("SELECT StartDate,EndDate,HoursPerDay FROM TimeOff WHERE EmployeeID=? AND Status='Approved' AND StartDate<=? AND EndDate>=?", (e["EmployeeID"], last, ws[0])):
                d, z = max(date.fromisoformat(o["StartDate"]), date.fromisoformat(ws[0])), min(date.fromisoformat(o["EndDate"]), date.fromisoformat(last))
                while d <= z:
                    if d.weekday() < 5 and d.isoformat() not in closed: cells[(d - timedelta(days=d.weekday())).isoformat()]["off"] += o["HoursPerDay"] or 8
                    d += timedelta(days=1)
            for c in cells.values(): c["free"] = max(0, round(e["Cap"] - c["off"], 2)); c["over"] = c["planned"] > c["free"]
            out.append({"EmployeeID": e["EmployeeID"], "Employee": f"{e['LastName']}, {e['FirstName']}", "First": e["FirstName"], "Week": e["Cap"], "cells": cells})
        return out

    everyone = lambda u: bool({"Projects.Edit", "Reports.EmployeeTime"} & u["perms"])

    @app.get("/api/plan")
    @need("Projects.View")
    def plan():
        ws = weeks(); return jsonify(weeks=ws, rows=plan_rows(ws, None if everyone(g.user) else g.user["emp"]), all=everyone(g.user), edit="Projects.Edit" in g.user["perms"])

    @app.get("/api/plan/<int:eid>")
    @need("Projects.View")
    def plan_person(eid):
        if eid != g.user["emp"] and not everyone(g.user): raise ApiError(403, "Not permitted.")
        person(eid); ws = weeks(); rows = {}
        for r in conn().execute(f"SELECT h.ProjectID,p.ProjectNo,p.ProjectName,p.TargetDate,h.WeekStart,h.Hours FROM PlannedHours h JOIN Projects p ON p.ProjectID=h.ProjectID WHERE h.EmployeeID=? AND h.WeekStart BETWEEN ? AND ? AND {LIVE} ORDER BY p.ProjectNo", (eid, ws[0], ws[-1])):
            rows.setdefault(r["ProjectID"], {"ProjectID": r["ProjectID"], "ProjectNo": r["ProjectNo"], "ProjectName": r["ProjectName"], "DueDate": r["TargetDate"], "h": {}})["h"][r["WeekStart"]] = r["Hours"]
        return jsonify(weeks=ws, person=plan_rows(ws, eid)[0] if conn().execute("SELECT 1 FROM Employees WHERE EmployeeID=? AND Status='Active'", (eid,)).fetchone() else None, projects=list(rows.values()))

    @app.put("/api/plan/<int:eid>")
    @need("Projects.Edit")
    def plan_save(eid):
        d = body(); cells = d.get("cells"); ws = set(weeks())
        if person(eid)["Status"] != "Active": raise ApiError(409, "This person is not active.")
        if not isinstance(cells, list) or len(cells) > 600: raise ApiError(400, "Nothing to save.")
        with Tx():
            for c in cells:
                if not isinstance(c, dict) or c.get("week") not in ws: raise ApiError(409, "The weeks on this page are old. Open the plan again.")
                h = number(c.get("hours"), "Hours", 100) or 0; x.visible_project(c.get("ProjectID"))
                if h: conn().execute("INSERT INTO PlannedHours(ProjectID,EmployeeID,WeekStart,Hours) VALUES(?,?,?,?) ON CONFLICT(ProjectID,EmployeeID,WeekStart) DO UPDATE SET Hours=excluded.Hours", (c["ProjectID"], eid, c["week"], h))
                else: conn().execute("DELETE FROM PlannedHours WHERE ProjectID=? AND EmployeeID=? AND WeekStart=?", (c["ProjectID"], eid, c["week"]))
            audit("Edit", "PlannedHours", eid, f"{len(cells)} weeks")
        return jsonify(ok=True)

    # ---------- Home ----------
    @app.get("/api/people/reminders")
    def people_reminders():
        u = x.current(); g.user = u; t = today(); soon = (x.business_today() + timedelta(days=30)).isoformat(); out = []
        if "Employees.Edit" in u["perms"]:
            for r in conn().execute("""SELECT i.EmployeeID,i.List,e.FirstName||' '||e.LastName Name,COUNT(*) n,SUM(CASE WHEN i.DueDate<? THEN 1 ELSE 0 END) late FROM HRItems i JOIN Employees e ON e.EmployeeID=i.EmployeeID
                     WHERE i.DoneDate IS NULL AND i.NotNeeded=0 AND (i.List='Hire')=(e.Status='Active') GROUP BY i.EmployeeID,i.List ORDER BY e.LastName""", (t,)):
                out.append({"Kind": "HR", "EmployeeID": r["EmployeeID"], "What": f"{'Hiring' if r['List'] == 'Hire' else 'Leaving'} checklist: {r['Name']}", "Sub": f"{r['n']} left" + (f", {r['late']} late" if r["late"] else ""), "Overdue": bool(r["late"])})
            tr = [dict(r) for r in conn().execute("SELECT t.*,e.FirstName||' '||e.LastName Name FROM Training t JOIN Employees e ON e.EmployeeID=t.EmployeeID WHERE e.Status='Active' ORDER BY t.NextDue")]
            for r in tr:
                if r["NextDue"] and r["NextDue"] <= soon and not renewed([o for o in tr if o["EmployeeID"] == r["EmployeeID"]], r): out.append({"Kind": "HR", "EmployeeID": r["EmployeeID"], "What": f"{r['Name']}: {r['Course']}" + ("" if "training" in r["Course"].lower() else " training"), "Sub": ("was due " if r["NextDue"] < t else "due ") + r["NextDue"], "Overdue": r["NextDue"] < t})
        if "Projects.Edit" in u["perms"]:
            ws = weeks(4)
            for p in plan_rows(ws):
                w = next((w for w in ws if p["cells"][w]["over"]), None)
                if w: c = p["cells"][w]; out.append({"Kind": "Plan", "EmployeeID": p["EmployeeID"], "What": f"{p['First']} has too much planned", "Sub": f"{c['planned']:g} h planned, {c['free']:g} h available, week of {w}", "Overdue": False})
        return jsonify(out)
