"""Roles (each built-in role checked against what it should and should not reach), role editing, preview, permits, RFI log, disciplines, app name."""
import re, sqlite3
from tests.test_net import env, Client, owner, make_user, setup, prop, issue_accept   # noqa: F401 (env is a fixture)

E, PM, MG, AD, FI, HR = "Engineer", "Project Manager", "Management / Principal", "Administrative", "Financial / Accounting", "HR"
ALL = {E, PM, MG, AD, FI, HR}
# what each role must reach, written out by hand (the firm's original role table plus the December 2026 repairs), NOT read from the code that sets the permissions
EXPECT = [
    ("GET", "/api/timesheet?week=2026-11-30", ALL), ("POST", "/api/timeoff", ALL), ("GET", "/api/expenses", ALL), ("GET", "/api/deadlines", ALL - {HR}),
    ("GET", "/api/projects", ALL - {HR}), ("GET", "/api/projects/1/permits", ALL - {HR}), ("POST", "/api/projects/1/permits", {E, PM, MG, AD}), ("POST", "/api/projects/1/log", {E, PM, MG, AD}),
    ("PUT", "/api/projects/1", {PM, MG}), ("POST", "/api/projects/1/status", {MG}), ("POST", "/api/projects/1/restricted", {MG}),
    ("GET", "/api/consultants", ALL - {HR}), ("POST", "/api/consultants", {PM, MG, AD}), ("POST", "/api/projects/1/consultants", {PM, MG, AD}), ("POST", "/api/settings/company-name", set()), ("POST", "/api/roles/2/reset", set()), ("GET", "/api/clients", ALL - {HR}), ("GET", "/api/proposals", {MG, AD}),
    ("GET", "/api/reports/payroll-hours", {MG, PM, HR, FI}), ("GET", "/api/finance/status", {FI}), ("POST", "/api/finance/export", {FI}), ("GET", "/api/finance/manager-setup", {FI}),
    ("POST", "/api/employees", set()), ("GET", "/api/users", set()), ("POST", "/api/users/1/role", set()), ("POST", "/api/users/1/reset-password", set()), ("GET", "/api/audit", set()), ("GET", "/api/backup", set()),
    ("POST", "/api/backup/run", set()), ("POST", "/api/manager/config", set()), ("POST", "/api/settings/visibility", set()), ("POST", "/api/settings/app-name", set()), ("GET", "/api/roles", set()), ("POST", "/api/roles", set()), ("POST", "/api/roles/preview", set()),
]


def world(env):
    adm, cid = setup(env); p = prop(adm, cid).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    adm.upload("26-0001", "Signed Contract", "a.pdf"); assert adm.post("/api/projects/1/authorize").status_code == 200
    return adm, cid


def test_each_builtin_role_reaches_exactly_what_it_should(env):
    adm, _ = world(env); wrong = []
    for i, role in enumerate(sorted(ALL)):
        u, _x = make_user(env, adm, f"role{i}", role)
        for m, url, who in EXPECT:
            s = u.req(m.lower(), url, {} if m != "GET" else None).status_code
            if (s != 403) != (role in who) or s >= 500: wrong.append((role, m, url, s))
        # everyone can report hours and see their own
        assert u.post("/api/timesheet", {"week": "2026-11-30", "entries": []}).status_code != 403, role
        money = "ContractAmount" in (u.get("/api/projects").get_json() or [{}])[0] if role != HR else False
        assert money == (role in {MG, FI}), (role, money)            # only these two see project fees
    assert not wrong, "\n".join(map(str, wrong))


def test_upgrade_repairs_roles_in_an_existing_company(env):
    from crc import db
    c = sqlite3.connect(env.data / "crc.db"); c.row_factory = sqlite3.Row
    c.execute("DELETE FROM RolePermissions WHERE PermissionID IN (SELECT PermissionID FROM Permissions WHERE PermissionCode IN ('TimeEntries.Edit','Permits.Edit'))"); c.execute("DELETE FROM Permissions WHERE PermissionCode='Permits.Edit'"); c.commit(); c.close()
    from crc.app import create_app
    env.app = create_app(str(env.data), today=env.clock); create_app(str(env.data), today=env.clock)      # twice: no duplicates
    adm = owner(env); u, _ = make_user(env, adm, "bk", FI); p = u.get("/api/me").get_json()["permissions"]
    assert "TimeEntries.Edit" in p and "Permits.Edit" not in p and len(p) == len(set(p))
    c = sqlite3.connect(env.data / "crc.db"); assert c.execute("SELECT COUNT(*) FROM Permissions WHERE PermissionCode='Permits.Edit'").fetchone()[0] == 1


def test_custom_role_add_edit_delete(env):
    adm, _ = world(env); r = adm.get("/api/roles").get_json(); assert len(r["roles"]) == 7 and all(x["builtin"] for x in r["roles"])
    assert adm.post("/api/roles", {"name": "Drafter", "caps": []}).status_code == 400
    assert adm.post("/api/roles", {"name": "Drafter", "caps": ["Users.Admin"]}).status_code == 400       # permission codes are never accepted
    assert adm.post("/api/roles", {"name": "administrator", "caps": ["own_time"]}).status_code == 409 and adm.post("/api/roles", {"name": "<b>x</b>", "caps": ["own_time"]}).status_code == 400
    rid = adm.post("/api/roles", {"name": "Drafter", "caps": ["own_time", "permits"]}).get_json()["id"]
    d = next(x for x in adm.get("/api/roles").get_json()["roles"] if x["id"] == rid); assert d["caps"]["projects_view"] == "yes" and d["caps"]["money"] == "no" and not d["builtin"]      # permits brought "see projects" along
    u, _x = make_user(env, adm, "dra", "Drafter"); assert u.get("/api/projects").status_code == 200 and u.get("/api/clients").status_code == 403 and "ContractAmount" not in u.get("/api/projects").get_json()[0]
    assert adm.put(f"/api/roles/{rid}", {"name": "CAD Drafter", "caps": ["own_time", "clients_view"]}).status_code == 200
    assert u.get("/api/clients").status_code == 200 and u.get("/api/projects").status_code == 403 and u.get("/api/me").get_json()["role"] == "CAD Drafter"     # works at once, no new sign-in
    assert adm.delete(f"/api/roles/{rid}").status_code == 409                                       # in use
    uid = next(x for x in adm.get("/api/users").get_json() if x["UserName"] == "dra")["UserID"]; adm.post(f"/api/users/{uid}/role", {"Role": "Engineer"})
    assert adm.delete(f"/api/roles/{rid}").status_code == 200
    for b in adm.get("/api/roles").get_json()["roles"]: assert adm.delete(f"/api/roles/{b['id']}").status_code == 409        # built-in roles cannot be deleted
    from crc.extras import CAPS
    assert not {p for c in CAPS for p in c[4] if p.startswith(("Users.", "DocumentStorage."))}       # no custom role can ever manage logins, roles or settings


def test_preview_shows_the_role_and_saves_nothing(env):
    adm, _ = world(env)
    for role in sorted(ALL):
        assert adm.post("/api/roles/preview", {"role": role}).status_code == 200
        me = adm.get("/api/me").get_json(); assert me["preview"] == role and "Users.Admin" not in me["permissions"]
        for m, url, who in EXPECT:
            if m == "GET": assert (adm.get(url).status_code != 403) == (role in who or url == "/api/roles"), (role, url)
        assert adm.post("/api/clients", {"CompanyName": "No"}).status_code == 409 and adm.delete("/api/assignments/1").status_code == 409 and adm.put("/api/projects/1", {"ProjectName": "x"}).status_code == 409
        assert adm.upload("26-0001", "Calculations", "b.pdf").status_code == 409
    second = Client(env.app); second.login("owner", "Correct-Horse-9"); assert second.get("/api/me").get_json()["preview"] is None        # only this browser tab
    assert adm.post("/api/roles/preview", {"role": None}).status_code == 200 and "Users.Admin" in adm.get("/api/me").get_json()["permissions"]
    assert adm.post("/api/roles/preview", {"role": "Nope"}).status_code == 404
    eng, _x = make_user(env, adm, "eee", E); assert eng.post("/api/roles/preview", {"role": MG}).status_code == 403


def test_permit_rounds_and_home_deadlines(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); J = "/api/projects/1/permits"
    assert eng.post(J, {}).status_code == 400
    pid = eng.post(J, {"Agency": "City of Ventura", "PermitType": "Building", "PermitNo": "B26-1"}).get_json()["PermitID"]; get = lambda: eng.get(J).get_json()[0]; R = f"/api/permits/{pid}/rounds"
    assert get()["StatusText"] == "Not submitted"
    r1 = eng.post(R, {"SubmittedDate": "2026-11-01", "ExpectedDate": "2026-11-20"}).get_json()["RoundID"]; assert get()["StatusText"] == "In review"
    d = eng.get("/api/deadlines").get_json(); assert len(d) == 1 and d[0]["Overdue"] and "agency is late" in d[0]["What"]
    assert eng.post(R, {"SubmittedDate": "2026-12-01"}).status_code == 409                          # round 1 has no comments yet
    assert eng.put(f"/api/rounds/{r1}", {"SubmittedDate": "2026-11-01", "CommentsDate": "2026-10-01"}).status_code == 400
    assert eng.put(f"/api/rounds/{r1}", {"SubmittedDate": "2026-11-01", "ExpectedDate": "2026-11-20", "CommentsDate": "2026-11-25", "ResponseDue": "2026-12-10"}).status_code == 200
    p = get(); assert p["StatusText"] == "Comments to answer" and p["rounds"][0]["AgencyDays"] == 24
    d = eng.get("/api/deadlines").get_json(); assert d[0]["Date"] == "2026-12-10" and not d[0]["Overdue"]
    assert eng.post(R, {"SubmittedDate": "2026-11-24"}).status_code == 400                          # before the comments arrived
    r2 = eng.post(R, {"SubmittedDate": "2026-12-02"}).get_json(); assert r2["RoundNo"] == 2 and get()["rounds"][0]["OurDays"] == 7 and eng.get("/api/deadlines").get_json() == []
    assert eng.delete(f"/api/rounds/{r1}").status_code == 409 and eng.delete(f"/api/permits/{pid}").status_code == 409
    ap = {"Agency": "City of Ventura", "ApprovedDate": "2026-12-03", "ExpiresDate": "2026-12-20"}
    assert eng.put(f"/api/permits/{pid}", {**ap, "ApprovedDate": "2026-12-01"}).status_code == 400 and eng.put(f"/api/permits/{pid}", ap).status_code == 200
    assert get()["StatusText"] == "Approved" and "expires soon" in eng.get("/api/deadlines").get_json()[0]["What"] and eng.post(R, {"SubmittedDate": "2026-12-03"}).status_code == 409
    adm.post("/api/projects/1/restricted", {"restricted": True})                                      # restricted: not on the team, so nothing leaks
    assert eng.get(J).status_code in (403, 404) and eng.put(f"/api/permits/{pid}", ap).status_code in (403, 404) and eng.get("/api/deadlines").get_json() == [] and len(adm.get("/api/deadlines").get_json()) == 1


def test_rfi_and_submittal_log(env):
    adm, _ = world(env); eng, x = make_user(env, adm, "eee", E); J = "/api/projects/1/log"; me = eng.get("/api/me").get_json()["employeeId"]
    a = {"Kind": "RFI", "Title": "Footing depth", "ReceivedDate": "2026-11-28", "DueDate": "2026-12-01", "FromParty": "GC", "AssignedEmployeeID": me}
    assert eng.post(J, {**a, "Kind": "Memo"}).status_code == 400 and eng.post(J, {**a, "DueDate": "2026-11-01"}).status_code == 400 and eng.post(J, {**a, "Title": " "}).status_code == 400
    r = eng.post(J, a).get_json(); assert r["LogNo"] == "RFI-001" and eng.post(J, {**a, "DueDate": None}).get_json()["LogNo"] == "RFI-002"
    s = eng.post(J, {"Kind": "Submittal", "Title": "Steel shop drawings", "ReceivedDate": "2026-12-01", "DueDate": "2027-01-15"}).get_json(); assert s["LogNo"] == "SUB-001"
    rows = {q["LogNo"]: q for q in eng.get(J).get_json()["rows"]}; assert rows["RFI-001"]["StatusText"] == "Overdue" and rows["RFI-002"]["StatusText"] == "Open"
    d = eng.get("/api/deadlines").get_json(); assert [q["What"][:7] for q in d] == ["RFI-001", "RFI-002"] and d[0]["Overdue"]        # the submittal is weeks away and not mine
    assert eng.put(f"/api/log/{s['LogID']}", {"Title": "Steel", "ReceivedDate": "2026-12-01", "AnsweredDate": "2026-12-02"}).status_code == 400        # a submittal needs a result
    assert eng.put(f"/api/log/{s['LogID']}", {"Title": "Steel", "ReceivedDate": "2026-12-01", "AnsweredDate": "2026-12-02", "Result": "Answered"}).status_code == 400
    assert eng.put(f"/api/log/{s['LogID']}", {"Title": "Steel", "ReceivedDate": "2026-12-01", "AnsweredDate": "2026-12-02", "Result": "Revise and resubmit"}).status_code == 200
    assert eng.put(f"/api/log/{r['LogID']}", {**a, "AnsweredDate": "2026-12-03"}).status_code == 200 and len(eng.get("/api/deadlines").get_json()) == 1
    adm.post("/api/projects/1/restricted", {"restricted": True}); assert eng.get(J).status_code in (403, 404) and eng.put(f"/api/log/{r['LogID']}", a).status_code in (403, 404)


def test_discipline_and_hidden_fee_is_never_overwritten(env):
    adm, cid = setup(env); b = {"ClientID": cid, "ProjectSummary": "House", "ProjectLocationText": "2 Elm", "Fee": 1000, "Discipline": "Architectural"}
    assert adm.post("/api/proposals", {**b, "Discipline": "Plumbing"}).status_code == 400
    p = adm.post("/api/proposals", b).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept")
    assert adm.get("/api/projects").get_json()[0]["Discipline"] == "Architectural" and adm.get("/api/reports/project-summary").get_json()["rows"][0]["Discipline"] == "Architectural"
    rid = adm.post("/api/roles", {"name": "Coordinator", "caps": ["projects_manage"]}).get_json()["id"]; assert rid; u, _ = make_user(env, adm, "coo", "Coordinator")
    assert set(u.get("/api/employees").get_json()[0]) == {"EmployeeID", "EmployeeNo", "FirstName", "LastName", "JobTitle", "Status"}      # names for the team list, no phone, license or pay
    assert u.put("/api/projects/1", {"ProjectName": "House 2", "Discipline": "Structural + Architectural", "ContractAmount": 1, "FeeType": "T&M"}).status_code == 200
    j = adm.get("/api/projects").get_json()[0]; assert (j["ProjectName"], j["Discipline"], j["ContractAmount"], j["FeeType"]) == ("House 2", "Structural + Architectural", 1000, "Fixed")


def test_app_name_and_version_notice(env):
    adm = owner(env); i = adm.get("/api/info"); v = i.get_json()["version"]; assert "CRC" not in i.get_json()["appName"] and i.headers["X-App-Version"] == v
    page = adm.c.get("/").get_data(as_text=True); assert f'content="{v}"' in page and page.count(f"?v={v}") == 7 and "{" not in page
    assert adm.post("/api/settings/app-name", {"name": "x"}).status_code == 400 and adm.post("/api/settings/app-name", {"name": 'A <b>"Desk"'}).status_code == 200
    assert "<title>A &lt;b&gt;&quot;Desk&quot;</title>" in adm.c.get("/").get_data(as_text=True)


def test_previous_version_can_still_sign_in_after_going_back(env):
    """'Go back to previous version' runs the old program on the new database. It inserts 5 values into Sessions, so that table must not grow."""
    c = sqlite3.connect(env.data / "crc.db"); assert len(c.execute("PRAGMA table_info(Sessions)").fetchall()) == 5


def test_screen_files_do_not_declare_the_same_name():
    """Both files share one page: a name declared twice stops the whole app from loading."""
    from pathlib import Path
    import crc
    d = Path(crc.__file__).parent / "static"; names = lambda f: set(re.findall(r"^(?:async )?(?:function|let|const) ([A-Za-z0-9_$]+)", (d / f).read_text(encoding="utf-8"), re.M))
    every = [n for f in ("app.js", "extra.js", "people.js", "office.js", "firm.js", "files.js") for n in names(f)]; assert len(every) == len(set(every))


def test_builtin_role_can_be_changed_and_put_back(env):
    from crc.app import create_app
    adm, _ = world(env); roles = lambda: {r["name"]: r for r in adm.get("/api/roles").get_json()["roles"]}; codes = lambda u: set(u.get("/api/me").get_json()["permissions"])
    eng, _x = make_user(env, adm, "eee", E); fin, _x = make_user(env, adm, "fff", FI); e0, f0 = codes(eng), codes(fin); R = roles()
    assert adm.put(f"/api/roles/{R['Administrator']['id']}", {"caps": ["own_time"]}).status_code == 409                         # nobody can lock the owner out
    yes = [k for k, v in R[E]["caps"].items() if v == "yes"]; part = [k for k, v in R[E]["caps"].items() if v == "part"]
    assert adm.put(f"/api/roles/{R[E]['id']}", {"caps": yes, "keep": part}).status_code == 200 and codes(eng) == e0              # saving without a change changes nothing
    r = roles()[E]; assert r["edited"] and r["label"].startswith("Staff")
    assert adm.put(f"/api/roles/{R[E]['id']}", {"caps": [c for c in yes if c != "permits"] + ["proposals_edit"], "keep": part}).status_code == 200
    assert eng.get("/api/proposals").status_code == 200 and eng.post("/api/projects/1/permits", {"Agency": "x"}).status_code == 403          # works at once
    env.app = create_app(str(env.data), today=env.clock); eng.c = env.app.test_client(); adm.c = env.app.test_client()
    assert "Permits.Edit" not in codes(eng) and "Proposals.Edit" in codes(eng)                                                   # a restart (or an update) does not undo it
    part_f = [k for k, v in R[FI]["caps"].items() if v == "part"]; yes_f = [k for k, v in R[FI]["caps"].items() if v == "yes"]; assert part_f
    fin.c = env.app.test_client(); assert adm.put(f"/api/roles/{R[FI]['id']}", {"caps": yes_f, "keep": part_f}).status_code == 200 and codes(fin) == f0      # "partly" stays exactly as it was
    for n, u, was in ((E, eng, e0), (FI, fin, f0)): assert adm.post(f"/api/roles/{R[n]['id']}/reset").status_code == 200 and codes(u) == was and not roles()[n]["edited"]
    for n in ALL: b = roles()[n]["caps"]; assert adm.post(f"/api/roles/{R[n]['id']}/reset").status_code == 200 and roles()[n]["caps"] == b, n
    assert eng.put(f"/api/roles/{R[E]['id']}", {"caps": ["money"]}).status_code == 403
    assert "Removed: Permits.Edit" in str(adm.get("/api/audit?q=Roles").get_json())


def test_consultants_agreements_and_reminders(env):
    adm, _ = world(env); pm, _x = make_user(env, adm, "ppp", PM); eng, _x = make_user(env, adm, "eee", E); J = "/api/projects/1/consultants"
    assert pm.post("/api/consultants", {}).status_code == 400
    c = {"CompanyName": "GeoTech Inc", "Service": "Geotechnical", "Phone": "8055551234", "ProfessionalExpires": "2026-12-20", "GeneralExpires": "2027-06-01"}
    cid = pm.post("/api/consultants", c).get_json()["ConsultantID"]; assert pm.post("/api/consultants", {"CompanyName": "geotech inc"}).status_code == 409
    row = eng.get("/api/consultants").get_json()[0]; assert row["Phone"] == "(805)555-1234" and row["Warnings"] == ["professional liability insurance expires 2026-12-20"] and eng.post("/api/consultants", c).status_code == 403
    assert eng.get("/api/deadlines").get_json() == []                                                  # not on any project: no reminder
    assert adm.post(J, {"ConsultantID": 99, "Scope": "x"}).status_code == 400 and adm.post(J, {"ConsultantID": cid, "Scope": "x", "Fee": "abc"}).status_code == 400 and adm.post(J, {"ConsultantID": cid, "Scope": "x", "Fee": -5}).status_code == 400
    aid = adm.post(J, {"ConsultantID": cid, "Scope": "Soils report", "Fee": 3500, "DueDate": "2026-12-01"}).get_json()["ProjectConsultantID"]
    d = [(q["What"], q["Overdue"]) for q in eng.get("/api/deadlines").get_json()]; assert d == [("GeoTech Inc: Soils report", True), ("GeoTech Inc: professional liability insurance expires soon", False), ("GeoTech Inc: agreement not signed", False)]
    a = pm.get(J).get_json(); assert not a["fee"] and "Fee" not in a["rows"][0] and a["rows"][0]["StatusText"] == "Agreement not signed" and "Fee" not in eng.get(J).get_json()["rows"][0]
    assert pm.put(f"/api/agreements/{aid}", {"Scope": "Soils report", "SignedDate": "2026-11-20", "DueDate": "2026-12-01", "Fee": 1}).status_code == 200
    r = adm.get(J).get_json()["rows"][0]; assert r["Fee"] == 3500 and r["StatusText"] == "Overdue"                                   # a hidden fee is never overwritten
    p = adm.get("/api/projects/1/profitability").get_json(); assert p["consultants"] == 3500 and p["totalCost"] == 0
    assert adm.put(f"/api/agreements/{aid}", {"Scope": "Soils report", "SignedDate": "2026-11-20", "ReceivedDate": "2026-12-02"}).status_code == 200 and eng.get("/api/deadlines").get_json() == [] and adm.get(J).get_json()["rows"][0]["Fee"] == 3500
    assert adm.delete(f"/api/consultants/{cid}").status_code == 409 and pm.put(f"/api/consultants/{cid}", {**c, "Inactive": "1"}).status_code == 200 and adm.post(J, {"ConsultantID": cid, "Scope": "x"}).status_code == 400
    adm.post("/api/projects/1/restricted", {"restricted": True}); assert eng.get(J).status_code in (403, 404) and eng.get("/api/consultants").get_json()[0]["OpenProjects"] == 0


def test_company_name_and_home_counts(env):
    adm, _ = world(env); assert adm.post("/api/settings/company-name", {"name": " "}).status_code == 400 and adm.post("/api/settings/company-name", {"name": "CRC Engineering"}).status_code == 200
    me = adm.get("/api/me").get_json(); assert me["company"] == "CRC Engineering" == adm.get("/api/info").get_json()["company"]["Name"] and me["firstName"]
    c = sqlite3.connect(env.data / "crc.db"); e = me["employeeId"]
    for d in ("2026-11-23", "2026-11-29", "2026-11-30"): c.execute("INSERT INTO TimeEntries(EmployeeID,WorkDate,Hours,ApprovalStatus) VALUES(?,?,8,'Pending')", (e, d))
    c.commit(); assert adm.get("/api/dashboard").get_json()["pendingWeeks"] == 2                          # Monday to Sunday is one timesheet
