"""Restricted agencies, dated mileage, submittal checklists, follow-up and win rate, board, notes, folder check, solo approval."""
import platform, sqlite3, subprocess
import pytest
from tests.test_net import env, make_user, setup, prop, issue_accept, CL_OK   # noqa: F401
from tests.test_roles_permits import world, PM, MG, FI, E, HR


def test_restricted_agency_needs_a_written_reason(env):
    adm, cid = setup(env); eng, _ = make_user(env, adm, "eee", E)
    assert adm.post("/api/settings/agencies", {"agencies": "City of Oakville\n\ncity of Oakville "}).status_code == 200 and eng.post("/api/settings/agencies", {"agencies": ""}).status_code == 403 and adm.post("/api/settings/agencies", {"agencies": "ab"}).status_code == 400
    mk = lambda addr: adm.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "Wall", "ProjectLocationText": addr, "Fee": 10}).get_json()["ProposalID"]; row = lambda i: next(p for p in adm.get("/api/proposals").get_json() if p["ProposalID"] == i)
    free = mk("9 Oakvillette Rd, Ventura"); hit = mk("12 Main St, OAKVILLE, CA"); assert row(free)["Agency"] is None and row(hit)["Agency"] == "City of Oakville"
    clear = lambda i, **k: adm.post(f"/api/proposals/{i}/conflict", {"cleared": True, "answers": CL_OK, **k}); assert clear(free).status_code == 200 and adm.post(f"/api/proposals/{free}/issue").status_code == 200
    r = clear(hit); assert r.status_code == 400 and "Oakville" in r.get_json()["error"] and clear(hit, note="County project, City has no review").status_code == 200 and adm.post(f"/api/proposals/{hit}/issue").status_code == 200
    late = mk("1 Elm, Ventura"); clear(late); adm.put(f"/api/proposals/{late}", {"ProjectLocationText": "1 Elm, Oakville"})                       # the address changed after the screen
    assert adm.post(f"/api/proposals/{late}/issue").status_code == 409 and adm.post(f"/api/proposals/{late}/accept").status_code == 409
    adm.post("/api/settings/conflict-required", {"required": False}); n = mk("2 Elm, Oakville"); assert adm.post(f"/api/proposals/{n}/issue").status_code == 409      # also when the conflict screen is turned off
    adm.post(f"/api/proposals/{free}/accept"); pm = {"Agency": "Oakville Building Division"}; assert adm.post("/api/projects/1/permits", pm).status_code == 409 and adm.post("/api/projects/1/permits", {**pm, "Notes": "Approved by my supervisor"}).status_code == 201


def test_mileage_uses_the_rate_of_the_day_driven(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); adm.post("/api/settings/mileage-rate", {"rate": 0.70}); trip = lambda d: eng.post("/api/mileage", {"ExpenseDate": d, "Miles": 100, "ProjectID": 1}).get_json()
    a = trip("2026-12-01"); assert a["Amount"] == 70 and adm.post("/api/settings/mileage-rates", {"StartDate": "2027-01-01", "Rate": 0.8}).status_code == 201 and eng.post("/api/settings/mileage-rates", {"StartDate": "2027-01-01", "Rate": 1}).status_code == 403
    env.clock.d = __import__("datetime").date(2027, 1, 5); assert trip("2026-12-30")["Amount"] == 70 and trip("2027-01-02")["Amount"] == 80 and adm.get("/api/settings/mileage-rate").get_json()["rate"] == 0.8
    amt = lambda: next(x["Amount"] for x in eng.get("/api/expenses").get_json() if x["ExpenseID"] == a["ExpenseID"]); eng.put(f"/api/expenses/{a['ExpenseID']}", {"Miles": 50}); assert amt() == 35
    eng.put(f"/api/expenses/{a['ExpenseID']}", {"ExpenseDate": "2027-01-03"}); assert amt() == 40                                                # moved to a day with the new rate
    assert adm.delete("/api/settings/mileage-rates/2027-01-01").status_code == 200 and adm.get("/api/settings/mileage-rate").get_json()["rate"] == 0.7 and adm.delete("/api/settings/mileage-rates/0001-01-01").status_code == 409
    for bad in ({"Rate": 1}, {"StartDate": "2027-01-01", "Rate": 0}, {"StartDate": "x", "Rate": 1}): assert adm.post("/api/settings/mileage-rates", bad).status_code == 400


def test_submittal_checklist_by_discipline_and_type(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); fin, _x = make_user(env, adm, "fff", FI); J = "/api/projects/1/checks"; L = "/api/settings/check-items"; adm.put("/api/projects/1", {"ProjectType": "Sign", "Discipline": "Structural"})
    assert fin.post(J + "/start").status_code == 403 and eng.get(J).get_json()["missing"] > 10 and eng.post(J + "/start").status_code == 201; d = eng.get(J).get_json(); t = [r["Title"] for r in d["rows"]]
    assert d["missing"] == 0 and {r["Heading"] for r in d["rows"]} == {"General", "Structural"} and any("Wind load, exposure" in x for x in t) and not any("Shear wall" in x or "Bedroom" in x for x in t)                       # sign: no shear walls; structural only: nothing architectural
    adm.put("/api/projects/1", {"ProjectType": "Residential (1-2 units)", "Discipline": "Structural + Architectural"}); assert eng.get(J).get_json()["missing"] > 5
    a, b = d["rows"][0]["CheckID"], d["rows"][1]["CheckID"]; eng.put(f"/api/checks/{a}", {"State": "ok"}); eng.put(f"/api/checks/{b}", {"State": "na", "Note": "No old comments"}); assert eng.put(f"/api/checks/{a}", {"State": "x"}).status_code == 400
    eng.post(J + "/start"); s = {r["CheckID"]: (r["State"], r["Note"]) for r in eng.get(J).get_json()["rows"]}; assert s[a] == ("ok", None) and s[b] == ("na", "No old comments") and any("Bedroom" in r["Title"] for r in eng.get(J).get_json()["rows"])      # adding the new ones keeps the ticks
    eng.post(J + "/start", {"again": True}); s = {r["CheckID"]: r["State"] for r in eng.get(J).get_json()["rows"]}; assert s[a] == "open" and s[b] == "na"                                                                # next round
    new = {"Title": "Pole base plate grout", "Discipline": "Structural", "Types": ["Sign"], "Standard": True}; assert eng.post(J, new).status_code == 403 and adm.post(J, new).status_code == 201 and adm.post(J, new).status_code == 409 and eng.post(J, {"Title": "One time only"}).status_code == 201
    I = adm.get(L).get_json()["items"]["Submittal"]; assert {"d": "Structural", "t": "Pole base plate grout", "types": ["Sign"]} in I and "One time only" not in str(I)
    assert eng.post(L, {"kind": "Submittal", "items": []}).status_code == 403 and adm.post(L, {"kind": "Submittal", "items": [{"d": "Magic", "t": "x"}]}).status_code == 400 and adm.post(L, {"kind": "Submittal", "items": [{"d": "General", "t": "Only this"}, {"d": "General", "t": "only THIS"}]}).status_code == 200 and len(adm.get(L).get_json()["items"]["Submittal"]) == 1 and len(adm.get(L).get_json()["items"]["Feasibility"]) > 15
    adm.post("/api/projects/1/restricted", {"restricted": True}); assert eng.get(J).status_code in (403, 404) and eng.put(f"/api/checks/{a}", {"State": "ok"}).status_code in (403, 404)


def test_lists_edited_in_the_first_version_are_carried_over(env):
    import json
    from crc.office import TYPES
    adm, _ = world(env); c = sqlite3.connect(env.data / "crc.db"); old = {"All projects": "# Sheets and forms\nScope of work is on the cover sheet\n# Structural\nOur own structural item", **{t: "" for t in TYPES}}; old["Sign"] = "# Learned from plan check\nPole paint"
    c.execute("INSERT INTO Settings VALUES('SubmittalLists',?)", (json.dumps(old),)); c.commit(); I = adm.get("/api/settings/check-items").get_json()["items"]["Submittal"]; by = {i["t"]: i for i in I}
    assert by["Our own structural item"] == {"d": "Structural", "t": "Our own structural item", "types": []} and by["Pole paint"]["types"] == ["Sign"] and "Scope of work is on the cover sheet" in by and "Special inspections are listed" not in by          # removed by the firm: stays removed


def test_feasibility_starts_on_the_proposal_and_follows_the_project(env):
    adm, cid = setup(env); eng, _x = make_user(env, adm, "eee", E); p = adm.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "ADU", "ProjectLocationText": "1 Elm, Ventura", "Fee": 10, "Discipline": "Architectural", "ProjectType": "Residential (1-2 units)"}).get_json()["ProposalID"]; K = "/checks?kind=Feasibility"
    assert adm.post(f"/api/proposals/{p}/checks/start", {"kind": "Feasibility"}).status_code == 201 and adm.post(f"/api/proposals/{p}/checks/start", {"kind": "Submittal"}).status_code == 404 and eng.get(f"/api/proposals/{p}{K}").status_code == 403
    r = adm.get(f"/api/proposals/{p}{K}").get_json()["rows"]; assert {x["Heading"] for x in r} == {"General", "Architectural"}; assert adm.put(f"/api/checks/{r[0]['CheckID']}", {"State": "issue", "Note": "ADU over 1,200 sq ft"}).status_code == 200 and eng.put(f"/api/checks/{r[0]['CheckID']}", {"State": "ok"}).status_code == 403
    issue_accept(adm, p); adm.post(f"/api/proposals/{p}/accept"); a = eng.get(f"/api/projects/1{K}").get_json(); assert len(a["rows"]) == len(r) and a["problems"] == 1 and a["missing"] == 0 and any(x["Note"] == "ADU over 1,200 sq ft" for x in a["rows"])
    assert eng.get("/api/projects/1/checks").get_json()["rows"] == [] and adm.post("/api/projects/1/checks", {"kind": "Feasibility", "Title": "Oak tree permit"}).status_code == 201 and any(x["Title"] == "Oak tree permit" for x in adm.get(f"/api/proposals/{p}{K}").get_json()["rows"])


def test_a_project_that_moves_into_a_restricted_agency_needs_a_reason(env):
    adm, _ = world(env); adm.post("/api/settings/agencies", {"agencies": "City of Oakville"}); P = "/api/projects/1"; row = lambda: adm.get("/api/projects").get_json()[0]
    r = adm.put(P, {"ProjectAddress": "123 Test, Oakville"}); assert r.status_code == 409 and r.get_json()["agency"] == "City of Oakville" and "Oakville" not in row()["ProjectAddress"]                      # nothing was saved
    assert adm.put(P, {"ProjectAddress": "123 Test, Oakville", "AgencyReason": "County land, no city review"}).status_code == 200 and row()["Agency"] == "City of Oakville" and row()["AgencyWhy"].startswith("County") and adm.get("/api/deadlines").get_json() == []
    c = sqlite3.connect(env.data / "crc.db"); c.execute("UPDATE Projects SET AgencyReason=NULL"); c.commit(); assert "Restricted agency" in adm.get("/api/deadlines").get_json()[0]["What"] and adm.put(P, {"ProjectName": "New name"}).status_code == 200          # an old one is reported, not blocked
    assert adm.post(P + "/agency-reason", {"reason": "x"}).status_code == 400 and adm.post(P + "/agency-reason", {"reason": "Approved by my supervisor"}).status_code == 200 and adm.get("/api/deadlines").get_json() == []


def test_follow_up_and_win_rate(env):
    adm, cid = setup(env); ids = []
    for i in range(3): p = prop(adm, cid, f"{i} Elm").get_json()["ProposalID"]; adm.post(f"/api/proposals/{p}/conflict", {"cleared": True, "answers": CL_OK}); assert adm.post(f"/api/proposals/{p}/issue").status_code == 200; ids.append(p)
    due = lambda: [x["ProposalID"] for x in adm.get("/api/dashboard").get_json()["followUps"]]; assert due() == []; env.clock.d = __import__("datetime").date(2026, 12, 10); assert sorted(due()) == ids       # 7 days later
    F = f"/api/proposals/{ids[0]}/followup"; assert adm.post(F, {}).status_code == 400 and adm.post(F, {"NextDate": "2026-12-01"}).status_code == 400 and adm.post(F, {"Text": "Deciding in January", "NextDate": "2027-01-08"}).status_code == 200
    assert ids[0] not in due() and adm.get(f"/api/proposals/{ids[0]}/updates").get_json()[0]["Text"] == "Deciding in January"
    adm.post(f"/api/proposals/{ids[1]}/accept"); assert adm.post(f"/api/proposals/{ids[2]}/reject", {"reason": "x", "category": "Moon"}).status_code == 400 and adm.post(f"/api/proposals/{ids[2]}/reject", {"reason": "Cheaper bid", "category": "Price"}).status_code == 200
    s = adm.get("/api/proposals/stats").get_json(); assert (s["open"], s["openValue"], s["won"], s["lost"], s["winRate"], s["why"][0]["Reason"]) == (1, 1000, 1, 1, 50, "Price") and due() == [] and adm.post(f"/api/proposals/{ids[2]}/followup", {"Text": "x"}).status_code == 409
    eng, _ = make_user(env, adm, "eee", E); assert eng.get("/api/proposals/stats").status_code == 403 and "followUps" not in eng.get("/api/dashboard").get_json()


def test_board_moves_by_hand_and_with_permits(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); fin, _x = make_user(env, adm, "fff", FI); st = lambda: eng.get("/api/board").get_json()["projects"][0]["Stage"]; assert st() == "In design"          # authorizing moved it
    S = "/api/projects/1/stage"; assert eng.post(S, {"Stage": "Ready to submit"}).status_code == 200 and st() == "Ready to submit" and eng.post(S, {"Stage": "Nope"}).status_code == 400 and fin.post(S, {"Stage": "In design"}).status_code == 403
    pid = eng.post("/api/projects/1/permits", {"Agency": "Ventura"}).get_json()["PermitID"]; r = eng.post(f"/api/permits/{pid}/rounds", {"SubmittedDate": "2026-12-01"}).get_json()["RoundID"]; assert st() == "In plan check"
    eng.put(f"/api/rounds/{r}", {"SubmittedDate": "2026-12-01", "CommentsDate": "2026-12-02"}); assert st() == "Corrections"; eng.put(f"/api/rounds/{r}", {"SubmittedDate": "2026-12-01", "CommentsDate": "2026-12-02", "Notes": "x"}); assert st() == "Corrections"
    eng.put(f"/api/permits/{pid}", {"Agency": "Ventura", "ApprovedDate": "2026-12-03"}); assert st() == "Approved / construction"
    b = eng.get("/api/board").get_json()["stages"]; b[-1] = "Built"; assert adm.post("/api/settings/stages", {"stages": "\n".join(b), "auto": False, "rename": True}).status_code == 200 and st() == "Built" and eng.post("/api/settings/stages", {}).status_code == 403 and adm.post("/api/settings/stages", {"stages": "One"}).status_code == 400
    assert "Fee" not in str(eng.get("/api/board").get_json()) and "Contract" not in str(adm.get("/api/board").get_json()); adm.post("/api/projects/1/restricted", {"restricted": True}); assert eng.get("/api/board").get_json()["projects"] == [] and eng.post(S, {"Stage": "In design"}).status_code in (403, 404)


def test_project_notes(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); e2, _x = make_user(env, adm, "ee2", E); fin, _x = make_user(env, adm, "fff", FI); J = "/api/projects/1/updates"
    n = eng.post(J, {"Text": "Client called <b>"}).get_json()["UpdateID"]; assert eng.post(J, {"Text": " "}).status_code == 400 and fin.post(J, {"Text": "x"}).status_code == 403 and not e2.get(J).get_json()[0]["Mine"]
    assert e2.delete(f"/api/updates/{n}").status_code == 403 and adm.get("/api/board").get_json()["projects"][0]["LastNote"].startswith("Client called") and adm.delete(f"/api/updates/{n}").status_code == 200 and eng.get(J).get_json() == []


def test_solo_owner_is_offered_to_approve_and_looking_is_not_logged(env):
    adm, _ = world(env); c = sqlite3.connect(env.data / "crc.db"); n = lambda: c.execute("SELECT COUNT(*) FROM AuditLog WHERE ActionType LIKE 'SelfApproval%'").fetchone()[0]; k = n()
    assert adm.get("/api/me").get_json()["canSelfApprove"] and n() == k; make_user(env, adm, "mmm", MG); assert not adm.get("/api/me").get_json()["canSelfApprove"]


def test_folder_check(env):
    adm, _ = world(env); r = adm.post("/api/storage/check").get_json(); assert r["state"] in ("ok", "open", "unknown") and make_user(env, adm, "hhh", HR)[0].post("/api/storage/check").status_code == 403
    if platform.system() != "Windows": assert r["state"] == "unknown"; return
    d = env.tmp / "wide"; d.mkdir(); subprocess.run(["icacls", str(d), "/grant", "*S-1-1-0:(OI)(CI)R"], check=True, capture_output=True); c = sqlite3.connect(env.data / "crc.db")
    look = lambda p: (c.execute("UPDATE DocumentStorageSettings SET RestrictedRootPath=?", (str(p),)), c.commit(), adm.post("/api/storage/check").get_json())[2]
    r = look(d); assert r["state"] == "ok" and r["who"] and r["shares"] == []                                              # wide open but not shared
    n = "crctest" + str(abs(hash(str(d))) % 10**6); s = env.app.config["OFFICE"].windows(f"$ErrorActionPreference='Stop'; $who=(New-Object Security.Principal.SecurityIdentifier 'S-1-1-0').Translate([Security.Principal.NTAccount]).Value; New-SmbShare -Name {n} -Path '{d}' -ReadAccess $who | Out-Null"); print(s.stderr)
    if s.returncode: pytest.skip("cannot create a share on this PC")
    try: r = look(d); assert r["state"] == "open" and r["shares"] == [n]
    finally: env.app.config["OFFICE"].windows(f"Remove-SmbShare -Name {n} -Force")
    subprocess.run(["icacls", str(d), "/inheritance:r", "/remove", "*S-1-1-0", "/grant", "*S-1-5-32-544:(OI)(CI)F"], check=True, capture_output=True); r = look(d); assert r["state"] == "ok" and not r["who"]


def test_a_one_letter_reason_is_not_a_reason(env):
    adm, cid = setup(env); adm.post("/api/settings/agencies", {"agencies": "City of Oakville"}); p = adm.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "Shed", "ProjectLocationText": "1 Elm, Oakville", "Fee": 10}).get_json()["ProposalID"]
    n = len(adm.get("/api/settings/conflict-checklist").get_json()["items"]); go = lambda t: adm.post(f"/api/proposals/{p}/conflict", {"cleared": True, "answers": [True] * n, "note": t}).status_code
    assert go("1") == 400 and go("County land, no city review") == 200


def test_a_new_reason_on_the_project_replaces_the_one_from_the_proposal(env):
    adm, cid = setup(env); adm.post("/api/settings/agencies", {"agencies": "City of Oakville"}); p = adm.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "Shed", "ProjectLocationText": "1 Elm, Oakville", "Fee": 10}).get_json()["ProposalID"]
    n = len(adm.get("/api/settings/conflict-checklist").get_json()["items"]); adm.post(f"/api/proposals/{p}/conflict", {"cleared": True, "answers": [True] * n, "note": "Reason from the proposal"}); adm.post(f"/api/proposals/{p}/issue"); adm.post(f"/api/proposals/{p}/accept")
    row = lambda: adm.get("/api/projects").get_json()[0]; assert row()["AgencyWhy"] == "Reason from the proposal"
    assert adm.post("/api/projects/1/agency-reason", {"reason": "Reason written on the project"}).status_code == 200 and row()["AgencyWhy"] == "Reason written on the project"
