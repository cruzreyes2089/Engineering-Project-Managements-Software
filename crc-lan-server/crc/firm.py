"""Word letters (proposal, site visit report), site visits, lessons from plan check, company renewals, office closed days, estimated hours, lead source. Registered from app.create_app."""
import io, re
from datetime import date, timedelta
from pathlib import Path
from flask import g, jsonify, request
from . import letters
from . import number as float

SOURCES = ["Past client", "Referred by a client", "Architect or designer", "Contractor", "Sign company", "Website or search", "Social media", "Other"]
RENEWALS = ["Professional liability insurance", "General liability insurance", "Workers' compensation insurance", "Commercial auto insurance", "City business license", "State corporation filing", "Website and email domain"]
KINDS = {"Proposal": "Proposal letter", "SiteVisit": "Site visit report"}
FIELD_KINDS = ["Text", "Long text", "Number", "Date", "Yes or No", "List"]
OPTIONAL = {"Proposal": {"LeadSource": "Lead source", "EstimatedHours": "Estimated hours", "PropertyOwnerName": "Property owner", "DesignCompanyName": "Design company", "ReferredBy": "Referred by"}, "SiteVisit": {"Purpose": "Purpose", "Present": "People present"}}      # built-in fields a firm may hide; the rest of the app needs the others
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

    # ---------- the firm's own fields on the proposal and site visit forms ----------
    def own_fields(form, active=True): return [dict(r) for r in conn().execute(f"SELECT * FROM CustomFields WHERE Form=?{' AND Active=1' if active else ''} ORDER BY SortNo,FieldID", (form,))]

    def field_values(form):
        out = {}
        for r in conn().execute("SELECT v.FieldID,v.RecordID,v.Value FROM CustomValues v JOIN CustomFields f ON f.FieldID=v.FieldID WHERE f.Form=?", (form,)): out.setdefault(r[1], {})[str(r[0])] = r[2]
        return out

    def save_fields(form, rid, values):
        """Called inside the transaction that saves the proposal or the visit."""
        if values is None: return
        if not isinstance(values, dict): raise ApiError(400, "Invalid fields.")
        have = {str(f["FieldID"]): f for f in own_fields(form)}
        for k, v in values.items():
            f = have.get(str(k)); v = str(v if v is not None else "").strip()
            if not f: continue                                             # removed while the form was open: nothing to save
            if v:
                if f["Kind"] == "Number":
                    try: v = f"{float(v.replace(',', '')):.6f}".rstrip("0").rstrip("."); assert v not in ("nan", "inf", "-inf")
                    except (ValueError, AssertionError): raise ApiError(400, f"{f['Label']} must be a number.")
                elif f["Kind"] == "Date": v = day(v, f["Label"])
                elif f["Kind"] == "Yes or No" and v not in ("Yes", "No"): raise ApiError(400, f"{f['Label']}: choose Yes or No.")
                conn().execute("INSERT INTO CustomValues(FieldID,RecordID,Value) VALUES(?,?,?) ON CONFLICT(FieldID,RecordID) DO UPDATE SET Value=excluded.Value", (f["FieldID"], rid, v[:4000]))
            else: conn().execute("DELETE FROM CustomValues WHERE FieldID=? AND RecordID=?", (f["FieldID"], rid))
    x.save_fields, x.field_values = save_fields, field_values

    def word_values(form, rid):
        """{CODE: text} for a letter. A removed field only counts when this record has an answer."""
        have = field_values(form).get(rid, {}); out = {}
        for f in own_fields(form, False):
            v = have.get(str(f["FieldID"]))
            if f["Active"] or v: out[f["Code"]] = long_date(v) if v and f["Kind"] == "Date" else v
        return out

    def hidden():
        import json
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='HiddenFields'").fetchone()
        try: d = json.loads(r[0]) if r and r[0] else {}
        except ValueError: d = {}
        return {k: [v for v in d.get(k, []) if v in OPTIONAL[k]] for k in OPTIONAL}

    @app.get("/api/fields")
    @need("Proposals.View", "Projects.View", any_=True)
    def fields_get(): return jsonify(fields={k: own_fields(k) for k in OPTIONAL}, optional=OPTIONAL, hidden=hidden(), kinds=FIELD_KINDS)

    def field_def(d):
        lab = text(d, "Label", 60); kind = d.get("Kind"); ch = [c.strip()[:80] for c in str(d.get("Choices") or "").replace("\n", ",").split(",") if c.strip()]
        if not lab: raise ApiError(400, "Write the name of the field.")
        if kind not in FIELD_KINDS: raise ApiError(400, "Choose what kind of answer it takes.")
        if kind == "List" and len(ch) < 2: raise ApiError(400, "A list needs at least two choices, separated by commas.")
        if (d.get("Discipline") or "") not in ("", "Structural", "Architectural"): raise ApiError(400, "Choose the discipline from the list.")
        return lab, kind, ", ".join(dict.fromkeys(ch)) if kind == "List" else None, d.get("Discipline") or None

    @app.post("/api/fields")
    @need("Users.Admin")
    def field_add():
        import unicodedata
        d = body(); form = d.get("Form"); lab, kind, ch, disc = field_def(d)
        if form not in OPTIONAL: raise ApiError(400, "Choose the form.")
        code = letters.key(re.sub(r"[^A-Za-z0-9]+", "_", unicodedata.normalize("NFKD", lab).encode("ascii", "ignore").decode()).strip("_"))[:40].strip("_")
        if len(code) < 2: raise ApiError(400, "Use a name with at least two letters.")
        if code in (PROPOSAL_FIELDS if form == "Proposal" else VISIT_FIELDS): raise ApiError(409, f"The app already has {code.replace('_', ' ').lower()}. Use that one.")
        with Tx():
            old = conn().execute("SELECT * FROM CustomFields WHERE Form=? AND Code=?", (form, code)).fetchone(); n = conn().execute("SELECT COALESCE(MAX(SortNo),0)+1 FROM CustomFields WHERE Form=?", (form,)).fetchone()[0]
            if old and old["Active"]: raise ApiError(409, "You already have a field with that name.")
            if len(own_fields(form)) >= 30: raise ApiError(400, "Keep each form under 30 of your own fields.")
            if old and old["Kind"] != kind: raise ApiError(409, f"You removed a field with this name before, and it took {old['Kind'].lower()}. Add it back as {old['Kind']}, or use another name.")
            if old: conn().execute("UPDATE CustomFields SET Label=?,Choices=?,Discipline=?,SortNo=?,Active=1 WHERE FieldID=?", (lab, ch, disc, n, old["FieldID"])); fid = old["FieldID"]
            else: fid = conn().execute("INSERT INTO CustomFields(Form,Label,Code,Kind,Choices,Discipline,SortNo) VALUES(?,?,?,?,?,?,?)", (form, lab, code, kind, ch, disc, n)).lastrowid
            audit("Create", "CustomFields", fid, f"{form}: {lab}")
        return jsonify(FieldID=fid, Code=code, restored=bool(old)), 201

    @app.route("/api/fields/<int:fid>", methods=["PUT", "DELETE"])
    @need("Users.Admin")
    def field_edit(fid):
        f = row("SELECT * FROM CustomFields WHERE FieldID=? AND Active=1", fid); d = body() if request.method == "PUT" else {}
        with Tx():
            if request.method == "DELETE":                                # the answers stay; adding the field again brings them back
                used = conn().execute("SELECT COUNT(*) FROM CustomValues WHERE FieldID=?", (fid,)).fetchone()[0]
                conn().execute("UPDATE CustomFields SET Active=0 WHERE FieldID=?" if used else "DELETE FROM CustomFields WHERE FieldID=?", (fid,)); audit("Delete", "CustomFields", fid, f["Label"])
            elif d.get("up"):
                ids = [v["FieldID"] for v in own_fields(f["Form"])]; i = ids.index(fid)
                if i: ids[i - 1], ids[i] = ids[i], ids[i - 1]
                for n, v in enumerate(ids, 1): conn().execute("UPDATE CustomFields SET SortNo=? WHERE FieldID=?", (n, v))
            else:
                lab, kind, ch, disc = field_def({**dict(f), **d})
                if kind != f["Kind"] and conn().execute("SELECT 1 FROM CustomValues WHERE FieldID=?", (fid,)).fetchone(): raise ApiError(409, "This field already has answers, so its kind cannot change. Add a new field instead.")
                conn().execute("UPDATE CustomFields SET Label=?,Kind=?,Choices=?,Discipline=? WHERE FieldID=?", (lab, kind, ch, disc, fid)); audit("Edit", "CustomFields", fid, f"{f['Label']} -> {lab}")
        return jsonify(ok=True)

    @app.post("/api/fields/hide")
    @need("Users.Admin")
    def field_hide():
        import json
        d = body(); form, k = d.get("Form"), d.get("Key")
        if form not in OPTIONAL or k not in OPTIONAL[form]: raise ApiError(400, "This field cannot be hidden.")
        with Tx():
            h = hidden(); h[form] = [v for v in h[form] if v != k] + ([k] if d.get("hide") else [])
            conn().execute("INSERT INTO Settings VALUES('HiddenFields',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (json.dumps(h),)); audit("Setting", "Settings", "HiddenFields", f"{form} {k}: {'hidden' if d.get('hide') else 'shown'}")
        return jsonify(ok=True)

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
        return jsonify(TemplateID=tid, fields=found, unknown=[k for k in found if k not in (PROPOSAL_FIELDS if kind == "Proposal" else VISIT_FIELDS) + [f["Code"] for f in own_fields(kind)]]), 201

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
    def tpl_fields(): return jsonify(Proposal=PROPOSAL_FIELDS + [f["Code"] for f in own_fields("Proposal")], SiteVisit=VISIT_FIELDS + [f["Code"] for f in own_fields("SiteVisit")])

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
             "HOURLY_RATE": usd(p["HourlyRate"]) if p["HourlyRate"] else "", "PROJECT_DESCRIPTION": "", "SCOPE": "", "COMPANY_NAME": company(), **word_values("Proposal", pid)}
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
        cv = field_values("SiteVisit"); return jsonify(discipline=x.visible_project(pj)["Discipline"] or "", rows=[{**dict(r), "Custom": cv.get(r["VisitID"], {})} for r in conn().execute(f"{VQ} WHERE v.ProjectID=? ORDER BY v.VisitNo DESC", (pj,))], people=[{"id": e[0], "name": e[1]} for e in conn().execute("SELECT EmployeeID,FirstName||' '||LastName FROM Employees WHERE Status='Active' ORDER BY 2")], me=g.user["emp"])

    @app.post("/api/projects/<int:pj>/visits")
    @need("Permits.Edit")
    def visit_add(pj):
        x.visible_project(pj); f = visit_fields(body())
        with Tx():
            n = conn().execute("SELECT COALESCE(MAX(VisitNo),0)+1 FROM SiteVisits WHERE ProjectID=?", (pj,)).fetchone()[0]
            vid = conn().execute(f"INSERT INTO SiteVisits(ProjectID,VisitNo,CreatedAt,CreatedBy,{','.join(f)}) VALUES(?,?,?,?,{','.join('?' * len(f))})", (pj, n, x.utcnow(), g.user["name"], *f.values())).lastrowid; save_fields("SiteVisit", vid, body().get("Custom")); audit("Create", "SiteVisits", vid, f["VisitDate"])
        return jsonify(VisitID=vid, VisitNo=n), 201

    @app.route("/api/visits/<int:vid>", methods=["PUT", "DELETE"])
    @need("Permits.Edit")
    def visit_edit(vid):
        r = row("SELECT * FROM SiteVisits WHERE VisitID=?", vid); x.visible_project(r["ProjectID"])
        with Tx():
            if request.method == "DELETE": conn().execute("DELETE FROM CustomValues WHERE RecordID=? AND FieldID IN (SELECT FieldID FROM CustomFields WHERE Form='SiteVisit')", (vid,)); conn().execute("DELETE FROM SiteVisits WHERE VisitID=?", (vid,)); audit("Delete", "SiteVisits", vid, f"{r['VisitDate']}: {(r['Observed'] or '')[:200]}")
            else: f = visit_fields({**dict(r), **body()}); conn().execute(f"UPDATE SiteVisits SET {','.join(k + '=?' for k in f)} WHERE VisitID=?", (*f.values(), vid)); save_fields("SiteVisit", vid, body().get("Custom")); audit("Edit", "SiteVisits", vid, f["VisitDate"])
        return jsonify(ok=True)

    @app.get("/api/visits/<int:vid>/report")
    @need("Projects.View")
    def visit_report(vid):
        r = row(f"{VQ} WHERE v.VisitID=?", vid); p = x.visible_project(r["ProjectID"]); m = conn().execute("SELECT Agency,PermitNo FROM Permits WHERE ProjectID=? AND Withdrawn=0 ORDER BY PermitID DESC LIMIT 1", (p["ProjectID"],)).fetchone()
        cl = conn().execute("SELECT COALESCE(NULLIF(CompanyName,''),TRIM(COALESCE(FirstName,'')||' '||COALESCE(LastName,''))) FROM Clients WHERE ClientID=?", (p["ClientID"],)).fetchone()
        v = {"COMPANY_NAME": company(), "PROJECT_NO": p["ProjectNo"], "PROJECT_NAME": p["ProjectName"], "PROJECT_ADDRESS": p["ProjectAddress"], "CLIENT_NAME": cl and cl[0], "PERMIT_NO": (m and m["PermitNo"]) or "Not recorded", "AGENCY": (m and m["Agency"]) or "Not recorded", "VISIT_NO": r["VisitNo"], "VISIT_DATE": long_date(r["VisitDate"]), "VISITED_BY": r["VisitedBy"],
             "PEOPLE_PRESENT": r["Present"] or "Not recorded", "PURPOSE": r["Purpose"], "OBSERVATIONS": r["Observed"], "FOLLOW_UP": r["FollowUp"] or "None", "FOLLOW_UP_DATE": long_date(r["FollowUpDate"]) or "Not set", "REPORT_DATE": long_date(today()), **word_values("SiteVisit", vid)}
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
