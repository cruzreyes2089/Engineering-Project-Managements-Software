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


def test_submittal_checklist_learns(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); fin, _x = make_user(env, adm, "fff", FI); J = "/api/projects/1/checks"; adm.put("/api/projects/1", {"ProjectType": "Sign"})
    assert fin.post(J + "/start").status_code == 403 and eng.post(J + "/start").status_code == 201; d = eng.get(J).get_json(); t = [r["Title"] for r in d["rows"]]; assert d["open"] == len(t) > 15 and any("Wind load" in x for x in t) and not any("Bedroom" in x for x in t) and not any(x.startswith("#") for x in t)
    a, b = d["rows"][0]["CheckID"], d["rows"][1]["CheckID"]; eng.put(f"/api/checks/{a}", {"State": "ok"}); eng.put(f"/api/checks/{b}", {"State": "na"}); assert eng.get(J).get_json()["open"] == len(t) - 2 and eng.put(f"/api/checks/{a}", {"State": "x"}).status_code == 400
    assert eng.post(J, {"Title": "Pole base plate grout", "List": "Sign"}).status_code == 403 and eng.post(J, {"Title": "One time only"}).status_code == 201 and adm.post(J, {"Title": "Pole base plate grout", "List": "Sign"}).status_code == 201
    L = adm.get("/api/settings/submittal-lists").get_json(); assert "Pole base plate grout" in L["Sign"] and "# Learned from plan check" in L["Sign"] and "One time only" not in str(L)
    eng.post(J + "/start"); s = {r["Title"]: r["State"] for r in eng.get(J).get_json()["rows"]}; assert s[t[0]] == "open" and s[t[1]] == "na" and len(s) == len(t) + 2              # next round: ticks cleared, "does not apply" kept, nothing doubled
    assert adm.post("/api/settings/submittal-lists", {"Castle": "x"}).status_code == 400 and eng.post("/api/settings/submittal-lists", {"Sign": ""}).status_code == 403
    adm.post("/api/projects/1/restricted", {"restricted": True}); assert eng.get(J).status_code in (403, 404) and eng.put(f"/api/checks/{a}", {"State": "ok"}).status_code in (403, 404)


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
    n = "crctest" + str(abs(hash(str(d))) % 10**6); s = subprocess.run(["powershell", "-NoProfile", "-Command", f"New-SmbShare -Name {n} -Path '{d}' -ReadAccess (New-Object Security.Principal.SecurityIdentifier 'S-1-1-0').Translate([Security.Principal.NTAccount]).Value"], capture_output=True, text=True)
    if s.returncode: pytest.skip("cannot create a share on this PC")
    try: r = look(d); assert r["state"] == "open" and r["shares"] == [n]
    finally: subprocess.run(["powershell", "-NoProfile", "-Command", f"Remove-SmbShare -Name {n} -Force"], capture_output=True)
    subprocess.run(["icacls", str(d), "/inheritance:r", "/remove", "*S-1-1-0", "/grant", "*S-1-5-32-544:(OI)(CI)F"], check=True, capture_output=True); r = look(d); assert r["state"] == "ok" and not r["who"]
