"""Change a fact once and look for the old value everywhere. Every list, report and file that shows it must show the new value."""
import json, sqlite3
from tests.test_net import env, make_user, setup, prop, issue_accept   # noqa: F401
from tests.test_roles_permits import world, PM, E

READ = ["/api/projects", "/api/proposals", "/api/clients", "/api/board", "/api/plan", "/api/plan/2", "/api/deadlines", "/api/dashboard", "/api/reports/project-summary", "/api/projects/1/parties", "/api/projects/1/team", "/api/projects/1/log", "/api/projects/1/consultants", "/api/projects/1/qa", "/api/projects/1/tasks",
        "/api/projects/1/checks", "/api/consultants", "/api/employees", "/api/users", "/api/expenses", "/api/timesheet/pending", "/api/timesheet/approved", "/api/timeoff", "/api/people/reminders", "/api/reports/payroll-hours", "/api/workload", "/api/roles", "/api/me", "/api/lessons", "/api/projects/1/visits", "/api/search?q=Zz"]


def everywhere(u): return {p: json.dumps(u.get(p).get_json()) for p in READ if u.get(p).status_code == 200}


def fill(env):
    adm, cid = world(env); eng, r = make_user(env, adm, "ana", E); eid = r["EmployeeID"]; con = adm.post("/api/consultants", {"CompanyName": "OldGeo", "ContactName": "OldGeoPerson"}).get_json()["ConsultantID"]
    adm.put(f"/api/clients/{cid}", {"CompanyName": "OldClient"}); adm.put(f"/api/employees/{eid}", {"FirstName": "OldFirst", "LastName": "OldLast"}); adm.post(f"/api/clients/{cid}/contacts", {"FirstName": "OldCon", "LastName": "OldTact", "IsPrimary": True})
    adm.put("/api/projects/1", {"ProjectName": "OldName", "ProjectAddress": "OldStreet", "Discipline": "Structural", "ProjectType": "Sign", "DueDate": "2026-12-05"})
    adm.post("/api/projects/1/consultants", {"ConsultantID": con, "Scope": "Soils", "DueDate": "2026-12-04"}); adm.post("/api/projects/1/log", {"Kind": "RFI", "Title": "Q", "ReceivedDate": "2026-12-01", "DueDate": "2026-12-04", "AssignedEmployeeID": eid})
    adm.post("/api/projects/1/tasks", {"TaskName": "Draw", "AssignedEmployeeID": eid}); adm.post("/api/projects/1/assignments", {"EmployeeID": eid}); adm.put(f"/api/plan/{eid}", {"cells": [{"ProjectID": 1, "week": "2026-11-30", "hours": 50}]}); adm.post(f"/api/employees/{eid}/checklist", {"List": "Hire"})
    adm.post("/api/projects/1/qa", {"ReviewTitle": "R", "PreparedByEmployeeID": eid, "ReviewerEmployeeID": 1}); eng.post("/api/expenses", {"ExpenseDate": "2026-12-01", "ProjectID": 1, "Category": "Printing / Reproduction", "Amount": 5}); eng.post("/api/timeoff", {"LeaveType": "Vacation", "StartDate": "2026-12-21", "EndDate": "2026-12-21"})
    adm.post("/api/projects/1/visits", {"VisitDate": "2026-12-01", "EmployeeID": eid, "Observed": "ok"})
    k = adm.get(f"/api/clients/{cid}/contacts").get_json()[0]["ContactID"]; adm.post("/api/projects/1/parties", {"ClientID": cid, "ContactID": k, "ProjectPartyRoleID": adm.get("/api/party-roles").get_json()[0]["ProjectPartyRoleID"]})
    return adm, eng, cid, eid, con, k


def test_every_linked_field(env):
    adm, eng, cid, eid, con, k = fill(env); b = everywhere(adm); assert len(b) >= 27, sorted(set(READ) - set(b))
    P = "/api/projects/1"; prop_id = adm.get("/api/proposals").get_json()[0]["ProposalID"]
    changes = [("OldName", "put", P, {"ProjectName": "ZzNewName"}), ("OldStreet", "put", P, {"ProjectAddress": "ZzNewStreet"}), ("OldClient", "put", f"/api/clients/{cid}", {"CompanyName": "ZzNewClient"}), ("OldTact", "put", f"/api/contacts/{k}", {"FirstName": "Zz", "LastName": "ZzNewTact"}),
               ("OldFirst", "put", f"/api/employees/{eid}", {"FirstName": "ZzNewFirst"}), ("OldLast", "put", f"/api/employees/{eid}", {"LastName": "ZzNewLast"}), ("OldGeo", "put", f"/api/consultants/{con}", {"CompanyName": "ZzNewGeo", "ContactName": "ZzPerson"})]
    for old, m, url, js in changes:
        places = [p for p, t in b.items() if old in t]; assert len(places) >= 2, (old, places)
        assert adm.req(m, url, js).status_code == 200, (old, url); now = everywhere(adm); left = [p for p, t in now.items() if old in t]; assert not left, (old, left)
        new = next(v for v in js.values() if "New" in v); assert all(new in now[p] for p in places), (new, [p for p in places if new not in now[p]])
    # discipline and type, both ways, and the fee that must NOT follow
    q = lambda: next(x for x in adm.get("/api/proposals").get_json() if x["ProposalID"] == prop_id); j = lambda: adm.get("/api/projects").get_json()[0]; fee = q()["Fee"]
    adm.put(P, {"Discipline": "Architectural", "ProjectType": "Commercial", "ContractAmount": 9999}); assert (q()["Discipline"], q()["ProjectType"], q()["Fee"]) == ("Architectural", "Commercial", fee)
    assert adm.put(f"/api/proposals/{prop_id}", {"ProjectSummary": "From proposal", "ProjectLocationText": "77 Back St", "Discipline": "Structural", "ProjectType": "Sign", "Fee": 1}).status_code == 200
    assert (j()["ProjectName"], j()["ProjectAddress"], j()["Discipline"], j()["ProjectType"], j()["ContractAmount"], q()["Fee"], q()["Status"], q()["ConflictCleared"]) == ("From proposal", "77 Back St", "Structural", "Sign", 9999, fee, "Accepted", 1) and adm.put(f"/api/proposals/{prop_id}", {"Fee": 5}).status_code == 409


def test_old_differences_are_repaired_once_from_the_project(env):
    from crc.app import create_app
    adm, _ = world(env); c = sqlite3.connect(env.data / "crc.db"); c.execute("DELETE FROM Settings WHERE SettingName='LinkedFieldsFixed'"); c.execute("UPDATE Projects SET ProjectAddress='Right address',ProjectName='Right name'"); c.commit()
    create_app(str(env.data), today=env.clock); assert c.execute("SELECT ProjectSummary,ProjectLocationText,Status FROM Proposals").fetchone() == ("Right name", "Right address", "Accepted")
