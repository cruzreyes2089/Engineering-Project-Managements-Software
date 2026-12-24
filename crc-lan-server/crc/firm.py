"""Word letters (proposal, site visit report), site visits, lessons from plan check, company renewals, office closed days, estimated hours, lead source. Registered from app.create_app."""
import io, re
from datetime import date, timedelta
from pathlib import Path
from flask import g, jsonify, request
from . import letters

SOURCES = ["Past client", "Referred by a client", "Architect or designer", "Contractor", "Sign company", "Website or search", "Social media", "Other"]
RENEWALS = ["Professional liability insurance", "General liability insurance", "Workers' compensation insurance", "Commercial auto insurance", "City business license", "State corporation filing", "Website and email domain"]
KINDS = {"Proposal": "Proposal letter", "SiteVisit": "Site visit report"}
LESSON_DISC = ["General", "Structural", "Architectural"]
SEED = Path(__file__).parent / "seed" / "site-visit-report.docx"
long_date = lambda v: (lambda d: f"{d:%B} {d.day}, {d.year}")(date.fromisoformat(str(v)[:10])) if v else ""
usd = lambda n: f"${n:,.2f}"


def us_holidays(y):
    """The usual office holidays, moved to Friday or Monday when they fall on a weekend."""
    nth = lambda m, wd, n: (lambda f: f + timedelta(days=(wd - f.weekday()) % 7 + 7 * (n - 1)))(date(y, m, 1))
    may = date(y, 5, 31); obs = lambda d: d - timedelta(days=1) if d.weekday() == 5 else d + timedelta(days=1) if d.weekday() == 6 else d
    return [(obs(date(y, 1, 1)), "New Year's Day"), (may - timedelta(days=may.weekday()), "Memorial Day"), (obs(date(y, 7, 4)), "Independence Day"), (nth(9, 0, 1), "Labor Day"), (nth(11, 3, 4), "Thanksgiving Day"), (obs(date(y, 12, 25)), "Christmas Day")]


def register(app, x):
    conn, need, audit, Tx, ApiError, body = x.conn, x.need, x.audit, x.Tx, x.ApiError, x.body
    today = lambda: x.business_today().isoformat()
    text = lambda d, k, n: (str(d.get(k) or "")).strip()[:n] or None

    def day(v, label, must=False):
        if v in (None, ""):
            if must: raise ApiError(400, f"{label}: choose a date.")
            return None
        try: return date.fromisoformat(str(v)[:10]).isoformat()
        except ValueError: raise ApiError(400, f"{label} must look like 2026-12-23.")

    def row(sql, *a):
        r = conn().execute(sql, a).fetchone()
        if not r: raise ApiError(404, "Not found.")
        return r

    def company(): return conn().execute("SELECT Name FROM Company").fetchone()[0]

    def hours(v, label="Estimated hours"):
        if v in (None, ""): return None
        try: n = float(v)
        except (TypeError, ValueError): raise ApiError(400, f"{label} must be a number.")
        if not 0 < n <= 100000: raise ApiError(400, f"{label} must be more than 0.")
        return n

    def source(v):
        if v in (None, ""): return None
        if v not in SOURCES: raise ApiError(400, "Choose the lead source from the list.")
        return v
    x.hours, x.source = hours, source

    # ---------- Word templates ----------
    @app.get("/api/templates")
    @need("Proposals.View", "Projects.View", any_=True)
    def tpl_list():
        return jsonify(kinds=KINDS, rows=[dict(r) for r in conn().execute("SELECT TemplateID,Kind,Name,FileName,UpdatedAt,UpdatedBy FROM LetterTemplates ORDER BY Kind,Name")])

    @app.post("/api/templates")
    @need("Users.Admin")
    def tpl_add():
        f = request.files.get("file"); kind = request.form.get("kind"); name = (request.form.get("name") or "").strip()[:80]
        if kind not in KINDS: raise ApiError(400, "Choose what the template is for.")
        if not f or not f.filename: raise ApiError(400, "Choose a Word file.")
        data = f.stream.read(letters.MAX_FILE + 1); name = name or re.sub(r"\.docx$", "", re.split(r"[\\/]", f.filename)[-1], flags=re.I)[:80]
        try: found = letters.fields(data)
        except letters.BadTemplate as e: raise ApiError(400, str(e))
        except Exception: raise ApiError(400, "Word could not have written this file. Open it in Word, save it again and retry.")
        if not found: raise ApiError(400, "No fields found. Type fields such as [[CLIENT_NAME]] in the Word file where the app must write.")
        with Tx():
            old = conn().execute("SELECT TemplateID FROM LetterTemplates WHERE Kind=? AND Name=? COLLATE NOCASE", (kind, name)).fetchone(); v = (re.split(r"[\\/]", f.filename)[-1][:120], data, x.utcnow(), g.user["name"])
            if old: conn().execute("UPDATE LetterTemplates SET FileName=?,Data=?,UpdatedAt=?,UpdatedBy=? WHERE TemplateID=?", (*v, old[0])); tid = old[0]
            else: tid = conn().execute("INSERT INTO LetterTemplates(Kind,Name,FileName,Data,UpdatedAt,UpdatedBy) VALUES(?,?,?,?,?,?)", (kind, name, *v)).lastrowid
            audit("Save", "LetterTemplates", tid, f"{kind}: {name}")
        return jsonify(TemplateID=tid, fields=found, unknown=[k for k in found if k not in (PROPOSAL_FIELDS if kind == "Proposal" else VISIT_FIELDS)]), 201

    @app.delete("/api/templates/<int:tid>")
    @need("Users.Admin")
    def tpl_del(tid):
        with Tx(): r = row("SELECT Name FROM LetterTemplates WHERE TemplateID=?", tid); conn().execute("DELETE FROM LetterTemplates WHERE TemplateID=?", (tid,)); audit("Delete", "LetterTemplates", tid, r["Name"])
        return jsonify(ok=True)

    @app.get("/api/templates/<int:tid>/file")
    @need("Users.Admin")
    def tpl_file(tid):
        if tid == 0: return word(SEED.read_bytes(), "Site visit report (built in).docx")
        r = row("SELECT FileName,Data FROM LetterTemplates WHERE TemplateID=?", tid); return word(r["Data"], r["FileName"])

    PROPOSAL_FIELDS = ["PROPOSAL_NO", "ISSUE_DATE", "VALID_UNTIL", "CLIENT_NAME", "CLIENT_ADDRESS", "CLIENT_PHONE", "CLIENT_EMAIL", "CONTACT_NAME", "PROPERTY_OWNER", "DESIGN_COMPANY", "PROJECT_SUMMARY", "PROJECT_NAME", "PROJECT_LOCATION", "PROJECT_ADDRESS",
                       "DISCIPLINE", "PROJECT_TYPE", "TOTAL_FEE", "FEE_TYPE", "HOURLY_RATE", "PROJECT_DESCRIPTION", "SCOPE", "COMPANY_NAME"]
    VISIT_FIELDS = ["COMPANY_NAME", "PROJECT_NO", "PROJECT_NAME", "PROJECT_ADDRESS", "CLIENT_NAME", "PERMIT_NO", "AGENCY", "VISIT_NO", "VISIT_DATE", "VISITED_BY", "PEOPLE_PRESENT", "PURPOSE", "OBSERVATIONS", "FOLLOW_UP", "FOLLOW_UP_DATE", "REPORT_DATE"]

    @app.get("/api/templates/fields")
    @need("Users.Admin")
    def tpl_fields(): return jsonify(Proposal=PROPOSAL_FIELDS, SiteVisit=VISIT_FIELDS)

    def word(data, name):
        from flask import send_file
        r = send_file(io.BytesIO(data), as_attachment=True, download_name=re.sub(r'[<>:"/\\|?*\x00-\x1f]', " ", name).strip(), mimetype="application/vnd.openxmlformats-officedocument.wordprocessingml.document"); r.headers["X-Content-Type-Options"] = "nosniff"; r.headers["Cache-Control"] = "no-store"; return r

    def letter(tpl, values, name, extra=()):
        out, empty, unknown = letters.fill(tpl, values); r = word(out, name); flags = list(extra)
        if b"DO NOT RELEASE" in _plain(tpl).upper(): flags.append("The template itself says DO NOT RELEASE.")
        import json
        r.headers["X-To-Complete"] = json.dumps([k.replace("_", " ").lower() for k in empty + unknown]); r.headers["X-Letter-Flags"] = json.dumps(flags); r.headers["X-Marks"] = str(_plain(out).count(b"&lt;&lt;")); return r

    def _plain(data):
        import zipfile
        return re.sub(rb"<[^>]+>", b"", zipfile.ZipFile(io.BytesIO(data)).read("word/document.xml"))

    def pick(kind, tid):
        rows = conn().execute("SELECT * FROM LetterTemplates WHERE Kind=? AND (? IS NULL OR TemplateID=?) ORDER BY Name", (kind, tid, tid)).fetchall()
        return rows[0]["Data"] if rows else None

    def fee_text(p):
        fee, rate = p["Fee"] or 0, p["HourlyRate"]; at = f" at {usd(rate)} per hour" if rate else ", at our hourly rates"
        if p["FeeType"] == "T&M": return "Time and materials" + at + (f", estimated {usd(fee)}" if fee else "")
        return f"Not to exceed {usd(fee)}{at}" if p["FeeType"] == "NTE" else usd(fee)

    @app.post("/api/proposals/<int:pid>/letter")
    @need("Proposals.Edit")
    def proposal_letter(pid):
        """The filled Word letter. The date and 'valid until' typed here are kept, so issuing the proposal starts from the same date."""
        d = body(); p = row("SELECT * FROM Proposals WHERE ProposalID=?", pid); tid = d.get("TemplateID") or None
        if p["ProjectID"]: x.visible_project(p["ProjectID"])
        tpl = pick("Proposal", tid)
        if tpl is None: raise ApiError(409, "No proposal template yet. An administrator adds it in Settings > Company > Word templates.")
        a = day(d.get("LetterDate"), "Date on the letter") or p["IssueDate"] or today(); z = day(d.get("LetterValid"), "Valid until") or p["ValidUntil"] or (date.fromisoformat(a[:10]) + timedelta(days=30)).isoformat()
        if z < a: raise ApiError(400, "Valid until is before the date on the letter.")
        c = conn().execute("SELECT * FROM Clients WHERE ClientID=?", (p["ClientID"],)).fetchone(); k = conn().execute("SELECT * FROM Contacts WHERE ClientID=? ORDER BY IsPrimary DESC,ContactID LIMIT 1", (p["ClientID"],)).fetchone()
        full = lambda r: " ".join(v for v in (r["FirstName"], r["LastName"]) if v) if r else ""
        street = ", ".join(v for v in (c["Address1"], c["Address2"]) if v); town = " ".join(v for v in ((c["City"] + "," if c["City"] and c["State"] else c["City"]), c["State"], c["Zip"]) if v)
        v = {"PROPOSAL_NO": p["ProposalNo"], "ISSUE_DATE": long_date(a), "VALID_UNTIL": long_date(z), "CLIENT_NAME": c["CompanyName"] or full(c), "CLIENT_ADDRESS": ", ".join(q for q in (street, town) if q), "CLIENT_PHONE": c["Phone"] or (k and k["Phone"]), "CLIENT_EMAIL": c["Email"] or (k and k["Email"]),
             "CONTACT_NAME": full(k) or full(c), "PROPERTY_OWNER": (c["CompanyName"] or full(c)) if (p["PropertyOwnerName"] or "").strip().lower() == "same as client" else p["PropertyOwnerName"], "DESIGN_COMPANY": p["DesignCompanyName"], "PROJECT_SUMMARY": p["ProjectSummary"], "PROJECT_NAME": p["ProjectSummary"], "PROJECT_LOCATION": p["ProjectLocationText"], "PROJECT_ADDRESS": p["ProjectLocationText"],
             "DISCIPLINE": p["Discipline"], "PROJECT_TYPE": p["ProjectType"], "TOTAL_FEE": fee_text(p) if p["Fee"] or p["FeeType"] == "T&M" else "", "FEE_TYPE": {"Fixed": "Fixed fee", "T&M": "Time and materials", "NTE": "Not to exceed"}[p["FeeType"] or "Fixed"],
             "HOURLY_RATE": usd(p["HourlyRate"]) if p["HourlyRate"] else "", "PROJECT_DESCRIPTION": "", "SCOPE": "", "COMPANY_NAME": company()}
        hit = x.restricted_match(p["ProjectLocationText"], p["ProjectSummary"], c["CompanyName"], c["LastName"]); flags = [f"{hit} is on your restricted agency list. Read what the letter says about it before you send it."] if hit else []
        with Tx(): conn().execute("UPDATE Proposals SET LetterDate=?,LetterValid=? WHERE ProposalID=?", (a, z, pid)); audit("Letter", "Proposals", pid, p["ProposalNo"])
        return letter(tpl, v, f"{p['ProposalNo']} Proposal.docx", flags)

    # ---------- lead source and estimated hours ----------
    @app.get("/api/proposals/sources")
    @need("Proposals.View")
    def lead_stats():
        """Every proposal that got an answer, by where it came from."""
        out = {}
        for r in conn().execute("SELECT COALESCE(LeadSource,'Not recorded') s,Status,COUNT(*) n,COALESCE(SUM(Fee),0) f FROM Proposals WHERE Status<>'Closed' GROUP BY 1,2"):
            o = out.setdefault(r["s"], {"Source": r["s"], "Sent": 0, "Won": 0, "Lost": 0, "WonValue": 0}); o["Sent"] += r["n"] if r["Status"] != "Draft" else 0
            if r["Status"] == "Accepted": o["Won"] += r["n"]; o["WonValue"] += r["f"]
            if r["Status"] in ("Rejected", "Expired"): o["Lost"] += r["n"]
        rows = sorted((r for r in out.values() if r["Sent"]), key=lambda r: (r["Source"] == "Not recorded", -r["WonValue"], -r["Sent"]))
        for r in rows: n = r["Won"] + r["Lost"]; r["WinRate"] = round(100 * r["Won"] / n) if n else None
        return jsonify(rows=rows, sources=SOURCES)

    @app.get("/api/estimate-help")
    @need("Proposals.Edit")
    def estimate_help():
        """What similar finished projects really took."""
        q = request.args; ds, ty = q.get("discipline") or "", q.get("type") or ""
        if not ds and not ty: return jsonify(n=0)
        r = [dict(v) for v in conn().execute("""SELECT p.EstimatedHours est,(SELECT COALESCE(SUM(t.Hours),0) FROM TimeEntries t WHERE t.ProjectID=p.ProjectID AND t.ApprovalStatus='Approved') h FROM Projects p
            WHERE p.Status IN ('Completed','Closed') AND (?='' OR p.Discipline=?) AND (?='' OR p.ProjectType=?)""", (ds, ds, ty, ty)) if v["h"] > 0]
        both = [v for v in r if v["est"]]
        return jsonify(n=len(r), average=round(sum(v["h"] for v in r) / len(r), 1) if r else None, low=min((v["h"] for v in r), default=None), high=max((v["h"] for v in r), default=None), over=round(100 * sum(v["h"] for v in both) / sum(v["est"] for v in both) - 100) if both else None)

    # ---------- site visits ----------
    def visit_fields(d):
        f = {"VisitDate": day(d.get("VisitDate"), "Visit date", True), "EmployeeID": d.get("EmployeeID") or None, "Purpose": text(d, "Purpose", 200), "Present": text(d, "Present", 300), "Observed": text(d, "Observed", 8000), "FollowUp": text(d, "FollowUp", 2000), "FollowUpDate": day(d.get("FollowUpDate"), "Follow up by"), "FollowUpDone": 1 if str(d.get("FollowUpDone")) in ("1", "True", "true") else 0}
        if f["VisitDate"] > today(): raise ApiError(400, "The visit date is in the future.")
        if not f["Observed"]: raise ApiError(400, "Write what you saw.")
        if f["FollowUpDate"] and not f["FollowUp"]: raise ApiError(400, "Write what has to be followed up.")
        if f["EmployeeID"]: row("SELECT 1 FROM Employees WHERE EmployeeID=?", f["EmployeeID"])
        return f
    VQ = "SELECT v.*,(SELECT TRIM(COALESCE(e.FirstName,'')||' '||COALESCE(e.LastName,'')) FROM Employees e WHERE e.EmployeeID=v.EmployeeID) VisitedBy FROM SiteVisits v"

    @app.get("/api/projects/<int:pj>/visits")
    @need("Projects.View")
    def visits(pj):
        x.visible_project(pj)
        return jsonify(rows=[dict(r) for r in conn().execute(f"{VQ} WHERE v.ProjectID=? ORDER BY v.VisitNo DESC", (pj,))], people=[{"id": e[0], "name": e[1]} for e in conn().execute("SELECT EmployeeID,FirstName||' '||LastName FROM Employees WHERE Status='Active' ORDER BY 2")], me=g.user["emp"])

    @app.post("/api/projects/<int:pj>/visits")
    @need("Permits.Edit")
    def visit_add(pj):
        x.visible_project(pj); f = visit_fields(body())
        with Tx():
            n = conn().execute("SELECT COALESCE(MAX(VisitNo),0)+1 FROM SiteVisits WHERE ProjectID=?", (pj,)).fetchone()[0]
            vid = conn().execute(f"INSERT INTO SiteVisits(ProjectID,VisitNo,CreatedAt,CreatedBy,{','.join(f)}) VALUES(?,?,?,?,{','.join('?' * len(f))})", (pj, n, x.utcnow(), g.user["name"], *f.values())).lastrowid; audit("Create", "SiteVisits", vid, f["VisitDate"])
        return jsonify(VisitID=vid, VisitNo=n), 201

    @app.route("/api/visits/<int:vid>", methods=["PUT", "DELETE"])
    @need("Permits.Edit")
    def visit_edit(vid):
        r = row("SELECT * FROM SiteVisits WHERE VisitID=?", vid); x.visible_project(r["ProjectID"])
        with Tx():
            if request.method == "DELETE": conn().execute("DELETE FROM SiteVisits WHERE VisitID=?", (vid,)); audit("Delete", "SiteVisits", vid, f"{r['VisitDate']}: {(r['Observed'] or '')[:200]}")
            else: f = visit_fields({**dict(r), **body()}); conn().execute(f"UPDATE SiteVisits SET {','.join(k + '=?' for k in f)} WHERE VisitID=?", (*f.values(), vid)); audit("Edit", "SiteVisits", vid, f["VisitDate"])
        return jsonify(ok=True)

    @app.get("/api/visits/<int:vid>/report")
    @need("Projects.View")
    def visit_report(vid):
        r = row(f"{VQ} WHERE v.VisitID=?", vid); p = x.visible_project(r["ProjectID"]); m = conn().execute("SELECT Agency,PermitNo FROM Permits WHERE ProjectID=? AND Withdrawn=0 ORDER BY PermitID DESC LIMIT 1", (p["ProjectID"],)).fetchone()
        cl = conn().execute("SELECT COALESCE(NULLIF(CompanyName,''),TRIM(COALESCE(FirstName,'')||' '||COALESCE(LastName,''))) FROM Clients WHERE ClientID=?", (p["ClientID"],)).fetchone()
        v = {"COMPANY_NAME": company(), "PROJECT_NO": p["ProjectNo"], "PROJECT_NAME": p["ProjectName"], "PROJECT_ADDRESS": p["ProjectAddress"], "CLIENT_NAME": cl and cl[0], "PERMIT_NO": (m and m["PermitNo"]) or "Not recorded", "AGENCY": (m and m["Agency"]) or "Not recorded", "VISIT_NO": r["VisitNo"], "VISIT_DATE": long_date(r["VisitDate"]), "VISITED_BY": r["VisitedBy"],
             "PEOPLE_PRESENT": r["Present"] or "Not recorded", "PURPOSE": r["Purpose"], "OBSERVATIONS": r["Observed"], "FOLLOW_UP": r["FollowUp"] or "None", "FOLLOW_UP_DATE": long_date(r["FollowUpDate"]) or "Not set", "REPORT_DATE": long_date(today())}
        tid = request.args.get("template", type=int)                                # 0 = the simple built-in report, none = the first one of the firm
        tpl = None if tid == 0 else pick("SiteVisit", tid)
        if tpl is None and tid: raise ApiError(404, "That report template was deleted. Choose another one.")
        return letter(tpl or SEED.read_bytes(), v, f"{p['ProjectNo']} Site visit {r['VisitNo']}.docx")

    # ---------- lessons from plan check ----------
    def lesson_fields(d):
        f = {"Agency": text(d, "Agency", 120), "Discipline": d.get("Discipline") or "General", "ProjectType": text(d, "ProjectType", 60), "Lesson": text(d, "Lesson", 600)}
        if not f["Lesson"]: raise ApiError(400, "Write the lesson in one or two sentences.")
        if f["Discipline"] not in LESSON_DISC: raise ApiError(400, "Choose the discipline from the list.")
        return f

    @app.get("/api/lessons")
    @need("Projects.View")
    def lessons():
        cond, prm = x.project_visibility_cond(g.user); seen = {r[0]: r[1] for r in conn().execute(f"SELECT p.ProjectID,p.ProjectNo FROM Projects p WHERE {cond}", prm)}; ag = (request.args.get("agency") or "").strip().lower()
        rows = [dict(r) for r in conn().execute("SELECT * FROM Lessons ORDER BY LessonID DESC") if not ag or (r["Agency"] or "").strip().lower() == ag]
        for r in rows: r["ProjectNo"] = seen.get(r["ProjectID"], ""); r.pop("ProjectID")                       # the lesson is shared with everyone; the number of a restricted project is not
        return jsonify(rows=rows, disciplines=LESSON_DISC, agencies=sorted({r[0] for r in conn().execute("SELECT DISTINCT Agency FROM Lessons WHERE Agency IS NOT NULL UNION SELECT DISTINCT Agency FROM Permits")}))

    @app.post("/api/lessons")
    @need("Permits.Edit")
    def lesson_add():
        d = body(); f = lesson_fields(d); pj = d.get("ProjectID") or None
        if pj: x.visible_project(pj)
        with Tx(): lid = conn().execute("INSERT INTO Lessons(Agency,Discipline,ProjectType,Lesson,ProjectID,CreatedAt,CreatedBy) VALUES(?,?,?,?,?,?,?)", (*f.values(), pj, today(), g.user["name"])).lastrowid; audit("Create", "Lessons", lid, f["Lesson"][:120])
        return jsonify(LessonID=lid), 201

    @app.route("/api/lessons/<int:lid>", methods=["PUT", "DELETE"])
    @need("Permits.Edit")
    def lesson_edit(lid):
        r = row("SELECT * FROM Lessons WHERE LessonID=?", lid)
        with Tx():
            if request.method == "DELETE": conn().execute("DELETE FROM Lessons WHERE LessonID=?", (lid,)); audit("Delete", "Lessons", lid, r["Lesson"][:200])
            else: f = lesson_fields({**dict(r), **body()}); conn().execute("UPDATE Lessons SET Agency=?,Discipline=?,ProjectType=?,Lesson=? WHERE LessonID=?", (*f.values(), lid)); audit("Edit", "Lessons", lid, f["Lesson"][:120])
        return jsonify(ok=True)

    # ---------- company renewals ----------
    def renewal_fields(d):
        f = {"Name": text(d, "Name", 120), "Provider": text(d, "Provider", 120), "ExpiresDate": day(d.get("ExpiresDate"), "Expires on", True), "RemindDays": d.get("RemindDays") if d.get("RemindDays") not in (None, "") else 45, "Notes": text(d, "Notes", 500)}
        if not f["Name"]: raise ApiError(400, "Write what has to be renewed.")
        try: f["RemindDays"] = int(f["RemindDays"])
        except (TypeError, ValueError): raise ApiError(400, "Remind me must be a number of days.")
        if not 0 <= f["RemindDays"] <= 365: raise ApiError(400, "Remind me must be 0 to 365 days before.")
        return f

    @app.get("/api/renewals")
    @need("Users.Admin")
    def renewals():
        t = x.business_today(); rows = []
        for r in conn().execute("SELECT * FROM Renewals ORDER BY ExpiresDate"): left = (date.fromisoformat(r["ExpiresDate"]) - t).days; rows.append({**dict(r), "DaysLeft": left, "Due": left <= r["RemindDays"], "StatusText": "Expired" if left < 0 else "Renew soon" if left <= r["RemindDays"] else "OK"})
        return jsonify(rows=rows, suggestions=RENEWALS)

    @app.post("/api/renewals")
    @need("Users.Admin")
    def renewal_add():
        f = renewal_fields(body())
        with Tx(): rid = conn().execute("INSERT INTO Renewals(Name,Provider,ExpiresDate,RemindDays,Notes) VALUES(?,?,?,?,?)", tuple(f.values())).lastrowid; audit("Create", "Renewals", rid, f"{f['Name']} {f['ExpiresDate']}")
        return jsonify(RenewalID=rid), 201

    @app.route("/api/renewals/<int:rid>", methods=["PUT", "DELETE"])
    @need("Users.Admin")
    def renewal_edit(rid):
        r = row("SELECT * FROM Renewals WHERE RenewalID=?", rid)
        with Tx():
            if request.method == "DELETE": conn().execute("DELETE FROM Renewals WHERE RenewalID=?", (rid,)); audit("Delete", "Renewals", rid, r["Name"])
            else: f = renewal_fields({**dict(r), **body()}); conn().execute("UPDATE Renewals SET Name=?,Provider=?,ExpiresDate=?,RemindDays=?,Notes=? WHERE RenewalID=?", (*f.values(), rid)); audit("Edit", "Renewals", rid, f"{f['Name']} {r['ExpiresDate']} -> {f['ExpiresDate']}")
        return jsonify(ok=True)

    # ---------- office closed days: shown on the Time page and taken out of the workload; no effect on pay ----------
    @app.get("/api/closed-days")
    def closed_days():
        x.current(); return jsonify([dict(r) for r in conn().execute("SELECT Day,Name FROM ClosedDays ORDER BY Day")])

    @app.post("/api/closed-days")
    @need("Users.Admin")
    def closed_add():
        d = body(); y = d.get("Year")
        if y:
            try: rows = [(h.isoformat(), n) for h, n in us_holidays(int(y))] if 2020 <= int(y) <= 2100 else []
            except (TypeError, ValueError): rows = []
            if not rows: raise ApiError(400, "Choose a year.")
        else:
            rows = [(day(d.get("Day"), "Date", True), text(d, "Name", 80) or "Office closed")]
        with Tx():
            n = sum(conn().execute("INSERT OR IGNORE INTO ClosedDays(Day,Name) VALUES(?,?)", r).rowcount for r in rows); audit("Create", "ClosedDays", None, "; ".join(f"{a} {b}" for a, b in rows))
        if not n and not y: raise ApiError(409, "That day is already on the list.")
        return jsonify(added=n), 201

    @app.delete("/api/closed-days/<day_>")
    @need("Users.Admin")
    def closed_del(day_):
        with Tx(): conn().execute("DELETE FROM ClosedDays WHERE Day=?", (day_,)); audit("Delete", "ClosedDays", None, day_)
        return jsonify(ok=True)
