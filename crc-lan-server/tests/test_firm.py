"""Word letters, lead source, estimated hours, site visits, lessons, renewals, closed days, closeout."""
import io, json, sqlite3, zipfile
from datetime import date
from tests.test_net import env, make_user, setup, issue_accept   # noqa: F401
from tests.test_roles_permits import world, PM, E, FI

P = lambda *runs: "<w:p>" + "".join(f'<w:r><w:rPr><w:b/></w:rPr><w:t xml:space="preserve">{t}</w:t></w:r>' for t in runs) + "</w:p>"


def docx(body, footer="", extra=None):
    b = io.BytesIO(); z = zipfile.ZipFile(b, "w"); ns = 'xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"'
    z.writestr("[Content_Types].xml", "<Types/>"); z.writestr("word/document.xml", f"<w:document {ns}><w:body>{body}</w:body></w:document>"); z.writestr("word/footer1.xml", f"<w:ftr {ns}>{footer}</w:ftr>"); z.writestr("word/media/a.png", b"\x89PNG\x00\xff")
    if extra: z.writestr(extra, b"x")
    z.close(); return b.getvalue()


part = lambda data, n="word/document.xml": zipfile.ZipFile(io.BytesIO(data)).read(n).decode()
def upload(u, data, kind="Proposal", name="Std", fn="t.docx"): return u.c.post("/api/templates", data={"file": (io.BytesIO(data), fn), "kind": kind, "name": name}, headers=u.h(), content_type="multipart/form-data")


def test_letters_fill_split_fields_and_keep_the_rest():
    from crc import letters as L
    d = docx(P("No: [[CRC_PRO", "POSAL_", "NO]], to [[client name]] ok") + "<w:tbl><w:tc>" + P("Fee [[TOTAL_FEE]] / [[SCOPE]]") + "</w:tc></w:tbl>" + P("[[ODD_ONE]] 5 &lt; 6 &amp; [x]"), P("[[PROPOSAL_NO]]"))
    assert L.fields(d) == ["PROPOSAL_NO", "CLIENT_NAME", "TOTAL_FEE", "SCOPE", "ODD_ONE"]
    o, empty, unknown = L.fill(d, {"PROPOSAL_NO": "P27-0001", "CLIENT_NAME": "A & B <Co>\nSuite 2", "TOTAL_FEE": "$1", "SCOPE": None}); x = part(o)
    assert "P27-0001" in x and "to A &amp; B &lt;Co&gt;" in x and "<w:br/>" in x and "&lt;&lt;COMPLETE: SCOPE&gt;&gt;" in x and "[[ODD_ONE]] 5 &lt; 6 &amp; [x]" in x and x.count("<w:b/>") == part(d).count("<w:b/>") and x.count("<w:p>") == 3
    assert "P27-0001" in part(o, "word/footer1.xml") and empty == ["SCOPE"] and unknown == ["ODD_ONE"] and zipfile.ZipFile(io.BytesIO(o)).read("word/media/a.png") == b"\x89PNG\x00\xff"
    import xml.dom.minidom; xml.dom.minidom.parseString(x)


def test_proposal_letter(env):
    adm, cid = setup(env); eng, _x = make_user(env, adm, "eee", E); fin, _x = make_user(env, adm, "fff", FI); adm.put(f"/api/clients/{cid}", {"CompanyName": "Harbor & Sons", "Address1": "1 Main St", "City": "Ventura", "State": "CA", "Zip": "93001", "Phone": "8055550100"})
    p = adm.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "Cafe", "ProjectLocationText": "5 Elm, Ventura", "Fee": 5000, "PropertyOwnerName": "Ann Lee"}).get_json()["ProposalID"]; U = f"/api/proposals/{p}/letter"
    assert adm.post(U, {}).status_code == 409 and upload(eng, docx(P("[[SCOPE]]"))).status_code == 403                       # no template yet; only an administrator adds one
    for bad, fn in ((b"hello", "a.docx"), (docx(P("nothing here")), "a.docx"), (docx(P("[[SCOPE]]"), extra="word/vbaProject.bin"), "a.docx")): assert upload(adm, bad, fn=fn).status_code == 400
    r = upload(adm, docx(P("DO NOT RELEASE") + P("[[CRC_PROPOSAL_NO]]|[[CRC_ISSUE_DATE]]|[[CRC_VALID_UNTIL]]|[[CRC_CLIENT_NAME]]|[[CRC_CLIENT_ADDRESS]]|[[CRC_CLIENT_PHONE]]|[[CRC_PROPERTY_OWNER]]|[[CRC_TOTAL_FEE]]|[[CRC_SCOPE]]|[[TYPO]]"))); assert r.status_code == 201 and r.get_json()["unknown"] == ["TYPO"]
    assert eng.post(U, {}).status_code == 403 and adm.post(U, {"LetterDate": "2027-01-04", "LetterValid": "2027-01-01"}).status_code == 400
    r = adm.post(U, {"LetterDate": "2027-01-04", "LetterValid": "2027-02-03"}); x = part(r.data); no = adm.get("/api/proposals").get_json()[0]["ProposalNo"]
    assert f"{no}|January 4, 2027|February 3, 2027|Harbor &amp; Sons|1 Main St, Ventura, CA 93001|(805)555-0100|Ann Lee|$5,000.00|&lt;&lt;COMPLETE: SCOPE&gt;&gt;|[[TYPO]]" in x and f"{no} Proposal.docx" in r.headers["Content-Disposition"]
    assert json.loads(r.headers["X-To-Complete"]) == ["scope", "typo"] and "DO NOT RELEASE" in r.headers["X-Letter-Flags"]; row = adm.get("/api/proposals").get_json()[0]; assert (row["LetterDate"], row["LetterValid"], row["Status"]) == ("2027-01-04", "2027-02-03", "Draft")
    adm.post("/api/settings/agencies", {"agencies": "City of Ventura"}); assert "City of Ventura" in adm.post(U, {}).headers["X-Letter-Flags"]
    adm.put(f"/api/proposals/{p}", {"FeeType": "NTE", "Fee": 9000, "HourlyRate": 180}); assert "Not to exceed $9,000.00 at $180.00 per hour" in part(adm.post(U, {}).data)
    adm.put(f"/api/proposals/{p}", {"PropertyOwnerName": "Same as client"}); adm.put(f"/api/clients/{cid}", {"CompanyName": "Renamed Co"}); r = adm.post(U, {}); assert part(r.data).count("Renamed Co") == 2 and r.headers["X-Marks"] == "1"                     # the owner follows the client
    b = upload(adm, docx(P("Building [[SCOPE]]")), name="Building design").get_json()["TemplateID"]; assert "Building" in part(adm.post(U, {"TemplateID": b}).data) and adm.delete(f"/api/templates/{b}").status_code == 200
    t = adm.get("/api/templates").get_json()["rows"]; assert len(t) == 1 and upload(adm, docx(P("[[SCOPE]]")), name="std").status_code == 201 and len(adm.get("/api/templates").get_json()["rows"]) == 1 and adm.delete(f"/api/templates/{t[0]['TemplateID']}").status_code == 200 and adm.post(U, {}).status_code == 409


def test_lead_source_and_estimated_hours(env):
    adm, cid = setup(env); mk = lambda **k: adm.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "Job", "ProjectLocationText": "5 Elm", "Fee": 1000, "Discipline": "Structural", "ProjectType": "Sign", **k})
    assert mk(LeadSource="Magic").status_code == 400 and mk(EstimatedHours="x").status_code == 400 and mk(EstimatedHours=-2).status_code == 400; a = mk(LeadSource="Contractor", ReferredBy="Joe", EstimatedHours=10).get_json()["ProposalID"]; b = mk(LeadSource="Contractor").get_json()["ProposalID"]
    issue_accept(adm, a); adm.post(f"/api/proposals/{a}/accept"); issue_accept(adm, b); adm.post(f"/api/proposals/{b}/reject", {"reason": "x"}); s = adm.get("/api/proposals/sources").get_json()["rows"]; assert s[0]["Source"] == "Contractor" and (s[0]["Sent"], s[0]["Won"], s[0]["Lost"], s[0]["WinRate"], s[0]["WonValue"]) == (2, 1, 1, 50, 1000)
    j = lambda: next(r for r in adm.get("/api/projects").get_json() if r["ProjectName"] == "Job"); q = lambda: next(r for r in adm.get("/api/proposals").get_json() if r["ProposalID"] == a); pj = j()["ProjectID"]; assert j()["EstimatedHours"] == 10
    assert adm.put(f"/api/projects/{pj}", {"EstimatedHours": 12}).status_code == 200 and q()["EstimatedHours"] == 12 and adm.put(f"/api/proposals/{a}", {"EstimatedHours": 20, "LeadSource": "Past client"}).status_code == 200 and j()["EstimatedHours"] == 20 and q()["LeadSource"] == "Past client"       # one fact on both sides, also after acceptance
    c = sqlite3.connect(env.data / "crc.db"); c.execute("UPDATE Projects SET Status='Active',WorkAuthorized=1 WHERE ProjectID=?", (pj,)); c.execute("INSERT INTO TimeEntries(EmployeeID,ProjectID,WorkDate,Hours,ApprovalStatus) VALUES(1,?,'2026-12-01',17,'Approved')", (pj,)); c.commit()
    assert j()["HoursUsed"] == 17 and any("17 of 20 estimated hours used (85%)" in d["What"] for d in adm.get("/api/deadlines").get_json()) and adm.get("/api/reports/project-summary").get_json()["rows"][0]["HoursPct"] == 85
    c.execute("INSERT INTO AdditionalServices(ProjectID,Status,EstimatedHours,Title) VALUES(?,'Approved',14,'More')", (pj,)); c.commit(); assert j()["HoursMore"] == 14 and adm.get("/api/reports/project-summary").get_json()["rows"][0]["HoursPct"] == 50 and not any("estimated hours" in d["What"] for d in adm.get("/api/deadlines").get_json())
    c.execute("UPDATE Projects SET Status='Completed' WHERE ProjectID=?", (pj,)); c.commit(); h = adm.get("/api/estimate-help?discipline=Structural&type=Sign").get_json(); assert (h["n"], h["average"], h["over"]) == (1, 17, -15) and adm.get("/api/estimate-help?type=Commercial").get_json()["n"] == 0


def test_site_visits(env):
    adm, _ = world(env); eng, r = make_user(env, adm, "eee", E); fin, _x = make_user(env, adm, "fff", FI); U = "/api/projects/1/visits"; t = date.fromisoformat(adm.get("/api/me").get_json()["businessDate"]); D = t.isoformat()
    assert eng.post(U, {"VisitDate": D}).status_code == 400 and eng.post(U, {"VisitDate": "2099-01-01", "Observed": "x"}).status_code == 400 and fin.post(U, {"VisitDate": D, "Observed": "x"}).status_code == 403
    v = eng.post(U, {"VisitDate": D, "EmployeeID": r["EmployeeID"], "Observed": "Rebar placed.\nTwo bars missing at grid B", "FollowUp": "Check grid B", "FollowUpDate": D}).get_json(); assert v["VisitNo"] == 1 and any("Site visit 1: Check grid B" in d["What"] for d in eng.get("/api/deadlines").get_json())
    f = eng.get(f"/api/visits/{v['VisitID']}/report"); x = part(f.data); assert "Rebar placed." in x and "<w:br/>" in x and "[[" not in x and "Two bars missing at grid B" in x and "purpose" in json.loads(f.headers["X-To-Complete"]) and "Site visit 1.docx" in f.headers["Content-Disposition"]
    assert upload(adm, docx(P("Mine [[OBSERVATIONS]]")), kind="SiteVisit").status_code == 201 and "Mine Rebar" in part(eng.get(f"/api/visits/{v['VisitID']}/report").data)
    s = upload(adm, docx(P("Sign type [[OBSERVATIONS]]")), kind="SiteVisit", name="Sign").get_json()["TemplateID"]; R = f"/api/visits/{v['VisitID']}/report?template="
    assert "Sign type Rebar" in part(eng.get(R + str(s)).data) and "What was observed" in part(eng.get(R + "0").data) and "[[OBSERVATIONS]]" in part(adm.get("/api/templates/0/file").data) and eng.get(R + "999").status_code == 404                     # several report types, and the built-in one
    assert eng.put(f"/api/visits/{v['VisitID']}", {"FollowUpDone": 1}).status_code == 200 and not any("Site visit" in d["What"] for d in eng.get("/api/deadlines").get_json()) and eng.get(U).get_json()["rows"][0]["Observed"].startswith("Rebar")
    adm.post("/api/projects/1/restricted", {"restricted": True}); assert eng.get(U).status_code in (403, 404) and eng.get(f"/api/visits/{v['VisitID']}/report").status_code in (403, 404) and eng.delete(f"/api/visits/{v['VisitID']}").status_code in (403, 404)


def test_lessons(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); fin, _x = make_user(env, adm, "fff", FI); L = "/api/lessons"
    assert eng.post(L, {"Lesson": ""}).status_code == 400 and fin.post(L, {"Lesson": "x"}).status_code == 403 and eng.post(L, {"Lesson": "Show anchor edge distance", "Agency": "City of Oakville", "Discipline": "Structural", "ProjectID": 1}).status_code == 201
    assert eng.get(L + "?agency=city of oakville").get_json()["rows"][0]["ProjectNo"] and eng.get(L + "?agency=Other").get_json()["rows"] == []; adm.post("/api/projects/1/restricted", {"restricted": True})
    r = eng.get(L).get_json()["rows"][0]; assert r["Lesson"].startswith("Show") and r["ProjectNo"] == "" and "ProjectID" not in r                                                   # the lesson is shared, the restricted project number is not
    assert eng.put(f"{L}/{r['LessonID']}", {"Lesson": "Show edge distance"}).status_code == 200 and eng.get(L).get_json()["rows"][0]["Agency"] == "City of Oakville" and eng.delete(f"{L}/{r['LessonID']}").status_code == 200


def test_renewals_and_closed_days(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); R = "/api/renewals"; assert eng.get(R).status_code == 403 and adm.post(R, {"Name": "Liability"}).status_code == 400
    t = date.fromisoformat(adm.get("/api/me").get_json()["businessDate"]); from datetime import timedelta as td
    for n, d in (("Past", -1), ("Soon", 40), ("Later", 200)): assert adm.post(R, {"Name": n, "ExpiresDate": (t + td(days=d)).isoformat()}).status_code == 201
    r = adm.get(R).get_json()["rows"]; assert [(x["Name"], x["StatusText"], x["Due"]) for x in r] == [("Past", "Expired", True), ("Soon", "Renew soon", True), ("Later", "OK", False)] and adm.put(f"{R}/{r[0]['RenewalID']}", {"ExpiresDate": "2099-01-01"}).status_code == 200 and adm.get(R).get_json()["rows"][-1]["Name"] == "Past"
    from crc.firm import us_holidays
    assert [d.isoformat() for d, _n in us_holidays(2027)] == ["2027-01-01", "2027-05-31", "2027-07-05", "2027-09-06", "2027-11-25", "2027-12-24"]
    C = "/api/closed-days"; assert eng.post(C, {"Day": "2027-01-01"}).status_code == 403 and adm.post(C, {"Year": 2027}).get_json()["added"] == 6 and adm.post(C, {"Year": 2027}).get_json()["added"] == 0 and len(eng.get(C).get_json()) == 6
    p = adm.get("/api/plan").get_json(); w = p["weeks"][1]; free = p["rows"][0]["cells"][w]["free"]; m = (date.fromisoformat(w) + td(days=1)).isoformat(); adm.post(C, {"Day": m, "Name": "Closed"}); assert adm.get("/api/plan").get_json()["rows"][0]["cells"][w]["free"] == free - 8 and adm.post(C, {"Day": m}).status_code == 409 and adm.delete(f"{C}/{m}").status_code == 200


def test_closeout_checklist(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); K = "/api/projects/1/checks"; adm.put("/api/projects/1", {"Discipline": "Structural", "ProjectType": "Sign"})
    assert eng.post(K + "/start", {"kind": "Closeout"}).status_code == 201; r = eng.get(K + "?kind=Closeout").get_json(); t = [x["Title"] for x in r["rows"]]; assert any("Final invoice" in x for x in t) and any("Sign is installed" in x for x in t) and not any("Record drawings" in x for x in t) and eng.get(K).get_json()["rows"] == []
    assert "Closeout" in adm.get("/api/settings/check-items").get_json()["items"] and eng.get("/api/proposals/1/checks?kind=Closeout").status_code == 404
