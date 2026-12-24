"""Dated pay rates, HR checklists and training, planned hours, project due dates. Clock: Thursday 2026-12-03 (week of 11-30)."""
import sqlite3
from tests.test_net import env, make_user   # noqa: F401
from tests.test_roles_permits import world, PM, HR, MG, FI, E


def hours(env, emp, *rows, status="Approved"):
    c = sqlite3.connect(env.data / "crc.db")
    for d, h in rows: c.execute("INSERT INTO TimeEntries(EmployeeID,ProjectID,WorkDate,Hours,ApprovalStatus,Billable) VALUES(?,1,?,?,?,1)", (emp, d, h, status))
    c.commit()


def test_a_raise_does_not_change_the_cost_of_past_work(env):
    adm, _ = world(env); eng, r = make_user(env, adm, "ana", E); eid = r["EmployeeID"]; cost = lambda: (adm.get("/api/projects/1/profitability").get_json()["laborCost"], adm.get("/api/reports/project-summary").get_json()["rows"][0]["LaborCost"])
    assert adm.put(f"/api/employees/{eid}", {"CostRate": 50}).status_code == 200; hours(env, eid, ("2026-10-15", 10), ("2026-12-01", 10)); assert cost() == (1000, 1000)
    one = adm.get(f"/api/employees/{eid}/rates").get_json()["rows"]; assert len(one) == 1 and one[0]["First"] and one[0]["Now"] and one[0]["CostRate"] == 50
    a = adm.post(f"/api/employees/{eid}/rates", {"StartDate": "2026-12-01", "CostRate": 60, "BillableRate": 150, "Reason": "Raise"}); assert a.status_code == 201 and a.get_json()["hoursAffected"] == 10
    assert cost() == (1100, 1100)                                                             # 10 h at 50 + 10 h at 60
    f = adm.post(f"/api/employees/{eid}/rates", {"StartDate": "2027-01-01", "CostRate": 70, "BillableRate": ""}).get_json()["RateID"]; assert cost() == (1100, 1100)
    row = lambda: next(x for x in adm.get("/api/employees").get_json() if x["EmployeeID"] == eid); assert (row()["CostRate"], row()["BillableRate"]) == (60, 150)
    env.clock.d = __import__("datetime").date(2027, 1, 4); assert row()["CostRate"] == 70                                  # takes effect by itself
    env.clock.d = __import__("datetime").date(2026, 12, 3)
    assert adm.post(f"/api/employees/{eid}/rates", {"StartDate": "2027-01-01", "CostRate": 1}).status_code == 409 and adm.post(f"/api/employees/{eid}/rates", {"CostRate": 1}).status_code == 400 and adm.post(f"/api/employees/{eid}/rates", {"StartDate": "2027-02-01", "CostRate": -1}).status_code == 400
    assert adm.put(f"/api/employees/{eid}", {"CostRate": 65}).status_code == 200 and cost() == (1150, 1150)                  # correcting the staff record corrects today's rate only
    first = adm.get(f"/api/employees/{eid}/rates").get_json()["rows"][-1]; assert first["First"] and first["CostRate"] == 50 and adm.delete(f"/api/rates/{first['RateID']}").status_code == 409
    assert adm.delete(f"/api/rates/{f}").status_code == 200 and adm.delete(f"/api/rates/{a.get_json()['RateID']}").status_code == 200 and cost() == (1000, 1000) and row()["CostRate"] == 50
    for role in (MG, HR, PM, FI, E):
        u, _x = make_user(env, adm, "u" + role[:3].lower().strip(), role); assert u.get(f"/api/employees/{eid}/rates").status_code == 403 and u.post(f"/api/employees/{eid}/rates", {}).status_code == 403
    assert "60" not in str([x["Details"] for x in adm.get("/api/audit?q=EmployeeRates").get_json()])      # amounts are not written to the activity log


def test_approval_uses_the_billing_rate_of_the_day_worked(env):
    adm, _ = world(env); eng, r = make_user(env, adm, "ana", E); eid = r["EmployeeID"]; c = sqlite3.connect(env.data / "crc.db"); c.execute("UPDATE Projects SET FeeType='T&M',HourlyRate=NULL"); c.commit()
    adm.post(f"/api/employees/{eid}/rates", {"StartDate": "2026-11-25", "BillableRate": 130})
    assert eng.put("/api/timesheet", {"week": "2026-11-23", "cells": [{"date": "2026-11-24", "hours": 8, "ProjectID": 1}, {"date": "2026-11-25", "hours": 8, "ProjectID": 1}]}).status_code == 200
    assert eng.post("/api/timesheet/submit", {"week": "2026-11-23"}).status_code == 200 and adm.post("/api/timesheet/decision", {"week": "2026-11-23", "employee": eid, "decision": "Approved"}).status_code == 200
    assert c.execute("SELECT WorkDate,BillingRate FROM TimeEntries ORDER BY WorkDate").fetchall() == [("2026-11-24", 100), ("2026-11-25", 130)]


def test_hr_checklists_training_and_emergency_contact(env):
    adm, _ = world(env); hr, _x = make_user(env, adm, "hrr", HR); eng, r = make_user(env, adm, "ana", E); eid = r["EmployeeID"]; H = f"/api/employees/{eid}"
    for u in (eng, make_user(env, adm, "ppm", PM)[0]):
        assert all(u.req(m, p, {}).status_code == 403 for m, p in (("post", H + "/checklist"), ("put", H + "/emergency"), ("post", H + "/training"), ("post", H + "/items"))) and u.get(H + "/hr").status_code == 403 and [x for x in u.get("/api/people/reminders").get_json() if x["Kind"] == "HR"] == []
    adm.put(H, {"HireDate": "2026-11-20"}); assert hr.post(H + "/checklist", {"List": "Hire"}).status_code == 201 and hr.post(H + "/checklist", {"List": "Hire"}).status_code == 409
    d = hr.get(H + "/hr").get_json(); i9 = next(i for i in d["items"] if "I-9" in i["Title"]); de = next(i for i in d["items"] if "DE 34" in i["Title"]); assert (i9["DueDate"], i9["Late"]) == ("2026-11-23", True) and (de["DueDate"], de["Late"]) == ("2026-12-10", False)
    m = hr.get("/api/people/reminders").get_json(); assert len(m) == 1 and m[0]["Overdue"] and m[0]["What"] == "Hiring checklist: ana T" and f"{len(d['items'])} left" in m[0]["Sub"]
    for i in d["items"]: assert hr.put(f"/api/hr-items/{i['ItemID']}", {"State": "skip" if "CalSavers" in i["Title"] else "done"}).status_code == 200
    assert hr.get("/api/people/reminders").get_json() == [] and hr.put(f"/api/hr-items/{i9['ItemID']}", {"State": "open"}).status_code == 200 and hr.get("/api/people/reminders").get_json()[0]["Sub"] == "1 left, 1 late"
    hr.put(f"/api/hr-items/{i9['ItemID']}", {"State": "done"}); T = H + "/training"
    assert hr.post(T, {"Course": "First aid"}).status_code == 400 and hr.post(T, {"Course": "First aid", "CompletedDate": "2026-01-02", "NextDue": "2026-01-01"}).status_code == 400
    t = hr.post(T, {"Course": "Harassment prevention", "CompletedDate": "2024-12-20", "NextDue": "2026-12-20"}).get_json()["TrainingID"]; m = hr.get("/api/people/reminders").get_json(); assert "Harassment prevention" in m[0]["What"] and not m[0]["Overdue"]
    hr.post(T, {"Course": "harassment prevention ", "CompletedDate": "2026-12-02", "NextDue": "2028-12-02"}); assert hr.get("/api/people/reminders").get_json() == []          # renewed
    assert hr.delete(f"/api/training/{t}").status_code == 200 and hr.put(H + "/emergency", {"EmergencyName": "Rosa", "EmergencyPhone": "8055550000", "EmergencyRelation": "Sister"}).status_code == 200
    assert hr.get(H + "/hr").get_json()["emergency"] == {"EmergencyName": "Rosa", "EmergencyPhone": "(805)555-0000", "EmergencyRelation": "Sister"} and "Rosa" not in adm.get("/api/employees").get_data(as_text=True)
    assert adm.post("/api/settings/hr-checklists", {"leave": "Keys back | 0\nEmail closed | x"}).status_code == 400 and adm.post("/api/settings/hr-checklists", {"leave": "Keys back\nEmail closed | 2"}).status_code == 200 and hr.post("/api/settings/hr-checklists", {}).status_code == 403
    uid = next(q["UserID"] for q in adm.get("/api/users").get_json() if q["UserName"] == "ana"); adm.post(f"/api/users/{uid}/deactivate", {"lastDay": "2026-12-01"}); assert hr.post(H + "/checklist", {"List": "Leave"}).status_code == 201
    assert [(i["Title"], i["DueDate"]) for i in hr.get(H + "/hr").get_json()["items"] if i["List"] == "Leave"] == [("Keys back", "2026-12-01"), ("Email closed", "2026-12-03")] and hr.get("/api/people/reminders").get_json()[0]["What"].startswith("Leaving")


def test_planned_hours_overload_and_due_date(env):
    adm, _ = world(env); pm, _x = make_user(env, adm, "ppm", PM); eng, r = make_user(env, adm, "ana", E); eid = r["EmployeeID"]; W = ["2026-11-30", "2026-12-07"]; P = f"/api/plan/{eid}"
    assert pm.put(P, {"cells": [{"ProjectID": 1, "week": W[0], "hours": 30}, {"ProjectID": 1, "week": W[1], "hours": 38}]}).status_code == 200 and eng.put(P, {"cells": []}).status_code == 403
    row = lambda u: next(x for x in u.get("/api/plan").get_json()["rows"] if x["EmployeeID"] == eid)["cells"][W[1]]; assert row(pm) == {"planned": 38, "free": 40, "off": 0, "over": False}
    c = sqlite3.connect(env.data / "crc.db"); c.execute("INSERT INTO TimeOff(EmployeeID,StartDate,EndDate,HoursPerDay,LeaveType,Status,CreatedAt) VALUES(?,'2026-12-11','2026-12-14',8,'Vacation','Approved','x')", (eid,)); c.commit()
    assert row(pm) == {"planned": 38, "free": 32, "off": 8, "over": True}                              # Friday off this week, Monday counts next week
    m = [x for x in pm.get("/api/people/reminders").get_json() if x["Kind"] == "Plan"]; assert len(m) == 1 and "38 h planned, 32 h available" in m[0]["Sub"]
    mine = eng.get("/api/plan").get_json(); assert len(mine["rows"]) == 1 and not mine["all"] and not mine["edit"] and eng.get(P).status_code == 200 and eng.get("/api/plan/1").status_code == 403
    assert pm.put(P, {"cells": [{"ProjectID": 1, "week": "2026-11-23", "hours": 5}]}).status_code == 409 and pm.put(P, {"cells": [{"ProjectID": 1, "week": W[0], "hours": 500}]}).status_code == 400 and pm.put(P, {"cells": [{"ProjectID": 99, "week": W[0], "hours": 5}]}).status_code == 404
    assert pm.put(f"/api/employees/{eid}", {"WeeklyHours": 20}).status_code == 403 and adm.put(f"/api/employees/{eid}", {"WeeklyHours": 20}).status_code == 200 and row(pm)["free"] == 12
    assert pm.put(P, {"cells": [{"ProjectID": 1, "week": W[1], "hours": 0}]}).status_code == 200 and row(pm)["planned"] == 0
    assert pm.put("/api/projects/1", {"DueDate": "12/20/26"}).status_code == 400 and pm.put("/api/projects/1", {"DueDate": "2026-12-15"}).status_code == 200
    assert eng.get("/api/projects").get_json()[0]["DueDate"] == "2026-12-15"; d = eng.get("/api/deadlines").get_json(); assert [(x["Kind"], x["Date"], x["Overdue"]) for x in d] == [("Project", "2026-12-15", False)]
    pm.put("/api/projects/1", {"DueDate": "2026-12-01"}); assert eng.get("/api/deadlines").get_json()[0]["Overdue"]; adm.post("/api/projects/1/status", {"status": "Completed"}); assert eng.get("/api/deadlines").get_json() == [] and pm.get(P).get_json()["projects"] == []


def test_project_type_follows_the_proposal(env):
    from tests.test_net import setup, issue_accept
    adm, cid = setup(env); b = {"ClientID": cid, "ProjectSummary": "House", "ProjectLocationText": "2 Elm", "Fee": 1000, "ProjectType": "Commercial"}
    assert adm.post("/api/proposals", {**b, "ProjectType": "Castle"}).status_code == 400
    p = adm.post("/api/proposals", b).get_json(); issue_accept(adm, p["ProposalID"]); adm.post(f"/api/proposals/{p['ProposalID']}/accept"); assert adm.get("/api/projects").get_json()[0]["ProjectType"] == "Commercial"
    assert adm.put("/api/projects/1", {"ProjectType": "Residential (1-2 units)"}).status_code == 200 and adm.get("/api/reports/project-summary").get_json()["rows"][0]["ProjectType"].startswith("Residential")


def test_a_review_can_never_get_stuck_and_cancelled_work_leaves_home(env):
    """Found on the live system: the reviewer answered a finding himself and then nobody could verify it."""
    adm, _ = world(env); eng, r = make_user(env, adm, "ana", E); eid = r["EmployeeID"]; emp = adm.get("/api/me").get_json()["employeeId"]
    rid = adm.post("/api/projects/1/qa", {"ReviewTitle": "Footings", "PreparedByEmployeeID": eid, "ReviewerEmployeeID": emp}).get_json()["QAReviewID"]
    adm.post(f"/api/qa/{rid}/items", {"Finding": "Depth", "AssignedEmployeeID": eid}); iid = adm.get(f"/api/qa/{rid}").get_json()["items"][0]["QAReviewItemID"]
    assert adm.post(f"/api/qa/items/{iid}/resolve", {"Resolution": "x"}).status_code == 403
    assert eng.post(f"/api/qa/items/{iid}/resolve", {"Resolution": "Deeper"}).status_code == 200 and adm.post(f"/api/qa/items/{iid}/verify", {"accept": True}).status_code == 200 and adm.post(f"/api/qa/{rid}/approve").status_code == 200
    adm.post("/api/projects/1/tasks", {"TaskName": "Draw", "AssignedEmployeeID": eid}); n = lambda: len(eng.get("/api/dashboard").get_json()["myTasks"]); assert n() == 1
    adm.post("/api/projects/1/status", {"status": "Cancelled", "reason": "x"}); assert n() == 0
