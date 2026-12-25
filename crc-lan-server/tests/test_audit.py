"""Problems found in the code audit of December 25, 2026. Each test failed before its fix."""
import io, json, os, sqlite3, datetime as dt
from datetime import date
from pathlib import Path
import pytest
from crc import cli, security as sec
from tests.test_net import env, make_user, setup, prop, issue_accept, owner, Client, PW   # noqa: F401
from tests.test_roles_permits import world, E, FI, MG

BK = "correct horse battery"


def test_restore_to_another_folder_keeps_every_file_reachable(env, monkeypatch):
    from crc.app import create_app
    from crc.restore import restore_backup
    monkeypatch.setattr(cli, "RETRY_WAIT", 0); adm, _ = world(env)
    up = lambda n, d: adm.c.post("/api/engagements/26-0001/files/upload", headers=adm.h(), content_type="multipart/form-data", data={"path": "Calculations/Current", "file": (io.BytesIO(d), n)})
    assert up("Beam.xlsx", b"v1").status_code == 201
    assert adm.post("/api/backup/config", {"dir": str(env.tmp / "bk"), "passphrase": BK}).status_code == 200; f = env.tmp / "bk" / adm.post("/api/backup/run").get_json()["file"]
    os.rename(env.root, env.tmp / "old PC is gone"); restore_backup(f, BK, env.tmp / "home", env.tmp / "Other Drive")
    c = Client(create_app(str(env.tmp / "home/data"), today=env.clock)); assert c.login("owner", PW).status_code == 200
    r = c.get("/api/engagements/26-0001/files?path=Calculations/Current"); assert r.status_code == 200, r.get_json()
    assert [(x["name"], x["by"]) for x in r.get_json()["files"]] == [("Beam.xlsx", "owner")]
    for d in c.get("/api/engagements/26-0001/documents").get_json(): assert c.get(f"/api/documents/{d['DocumentID']}/file").status_code == 200, d
    assert c.upload("26-0001", "Signed Contract", "b.pdf").status_code == 201 and not env.root.exists()


def test_forced_restore_leaves_nothing_of_the_old_database(env, monkeypatch):
    from crc.restore import restore_backup
    monkeypatch.setattr(cli, "RETRY_WAIT", 0); f = cli.backup(str(env.data), str(env.tmp / "bk"), passphrase=BK); restore_backup(f, BK, env.tmp / "home", env.tmp / "A")
    for s in ("-wal", "-shm"): (env.tmp / f"home/data/crc.db{s}").write_bytes(b"old" * 100)
    restore_backup(f, BK, env.tmp / "home", env.tmp / "B", force=True); assert not [p.name for p in (env.tmp / "home/data").iterdir() if p.name.endswith(("-wal", "-shm")) and b"oldold" in p.read_bytes()]


def test_dates_in_the_evening_are_the_office_date(env):
    """5 pm in California is already tomorrow in UTC. Here the office day is December 3 and the real clock is any other day."""
    adm, cid = setup(env)
    p1, p2 = prop(adm, cid).get_json(), prop(adm, cid, "2 Oak").get_json(); issue_accept(adm, p1["ProposalID"]); adm.post(f"/api/proposals/{p1['ProposalID']}/accept"); adm.post(f"/api/proposals/{p2['ProposalID']}/reject", {"reason": "price"})
    adm.upload("26-0001", "Signed Contract", "a.pdf"); adm.post("/api/projects/1/authorize"); x = adm.post("/api/expenses", {"ExpenseDate": "2026-12-03", "Amount": 5, "Category": "Printing", "Overhead": 1}).get_json()["ExpenseID"]; assert adm.post(f"/api/expenses/{x}/review").status_code == 200
    c = sqlite3.connect(env.data / "crc.db"); one = lambda q: c.execute(q).fetchone()[0]
    assert [one("SELECT AcceptedDate FROM Proposals WHERE ProposalID=1"), one("SELECT RejectedDate FROM Proposals WHERE ProposalID=2"), one("SELECT StartDate FROM Projects"), one("SELECT FinancialReviewDate FROM Expenses")] == ["2026-12-03"] * 4


def test_changing_the_password_signs_out_other_places(env):
    adm = owner(env); b = Client(env.app); b.login("owner", PW); assert b.get("/api/me").status_code == 200
    assert adm.post("/api/password", {"old": PW, "new": PW + "x"}).status_code == 200 and adm.get("/api/me").status_code == 200 and b.get("/api/me").status_code == 401


def test_a_flat_rate_can_be_cleared_on_a_draft(env):
    adm, cid = setup(env); pid = adm.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "x", "ProjectLocationText": "1 A", "FeeType": "T&M", "HourlyRate": 180, "Fee": 500}).get_json()["ProposalID"]
    assert adm.put(f"/api/proposals/{pid}", {"HourlyRate": "", "Fee": ""}).status_code == 200; r = adm.get("/api/proposals").get_json()[0]; assert r["HourlyRate"] is None and not r["Fee"]
    assert adm.put(f"/api/proposals/{pid}", {"FeeType": "Fixed", "Fee": ""}).status_code == 400


def test_permit_edit_checks_the_restricted_agency(env):
    adm, _ = world(env); adm.post("/api/settings/agencies", {"agencies": "City of Oakville"}); k = adm.post("/api/projects/1/permits", {"Agency": "City of Ventura"}).get_json()["PermitID"]
    assert adm.put(f"/api/permits/{k}", {"Agency": "City of Oakville"}).status_code == 409 and adm.put(f"/api/permits/{k}", {"Agency": "City of Oakville", "Notes": "Allowed in writing by the city attorney"}).status_code == 200


def test_the_pay_period_cannot_move_after_an_export(env):
    adm, _ = world(env); assert adm.post("/api/settings/payperiod", {"anchor": "2026-01-12"}).status_code == 200 and adm.post("/api/settings/payperiod", {"anchor": "2026-01-05"}).status_code == 200
    assert adm.post("/api/finance/export", {"force": True, "allowMissing": True}).status_code == 200
    assert adm.post("/api/settings/payperiod", {"anchor": "2026-01-12"}).status_code == 409 and adm.post("/api/settings/payperiod", {"anchor": "2026-01-19"}).status_code == 200      # same cycle


def test_time_off_that_started_needs_an_approver_to_cancel(env):
    adm, _ = world(env); u, _x = make_user(env, adm, "eee", E)
    a = u.post("/api/timeoff", {"StartDate": "2026-12-03", "EndDate": "2026-12-04", "LeaveType": "Vacation"}).get_json()["TimeOffID"]; b = u.post("/api/timeoff", {"StartDate": "2026-12-10", "EndDate": "2026-12-11", "LeaveType": "Vacation"}).get_json()["TimeOffID"]
    for i in (a, b): assert adm.post(f"/api/timeoff/{i}/decision", {"decision": "Approved"}).status_code == 200
    assert u.post(f"/api/timeoff/{b}/cancel").status_code == 200 and u.post(f"/api/timeoff/{a}/cancel").status_code == 409 and adm.post(f"/api/timeoff/{a}/revoke", {"reason": "came back"}).status_code == 200


def test_an_exported_expense_is_locked(env):
    adm, _ = world(env); x = adm.post("/api/expenses", {"ExpenseDate": "2026-11-20", "Amount": 5, "Category": "Printing", "ProjectID": 1}).get_json()["ExpenseID"]; adm.post(f"/api/expenses/{x}/review", {"billable": 0})
    assert adm.post("/api/finance/export", {"force": True, "allowMissing": True}).status_code == 200 and adm.post(f"/api/expenses/{x}/review", {"billable": 1}).status_code == 409 and not adm.get("/api/expenses").get_json()[0]["Billable"]


def test_numbers_and_dates_that_make_no_sense_are_refused(env):
    adm, cid = setup(env); ex = lambda **k: adm.post("/api/expenses", {"ExpenseDate": "2026-12-01", "Amount": 5, "Category": "Printing", "Overhead": 1, **k}).status_code
    assert ex() == 201 and [ex(Amount=v) for v in ("nan", "inf", "1e999", [], {})] == [400] * 5 and [ex(ExpenseDate=v) for v in ("soon", "2026-13-01", 5)] == [400] * 3
    assert adm.post("/api/mileage", {"ExpenseDate": "soon", "Miles": 5, "Overhead": 1}).status_code == 400 and adm.post("/api/mileage", {"ExpenseDate": "2026-12-01", "Miles": "nan", "Overhead": 1}).status_code == 400
    assert adm.post("/api/proposals", {"ClientID": cid, "ProjectSummary": "x", "ProjectLocationText": "1 A", "Fee": "nan"}).status_code == 400


def test_time_cannot_be_added_to_a_locked_week(env):
    adm, _ = world(env); w = {"week": "2026-11-23"}; assert adm.put("/api/timesheet", {**w, "cells": [{"date": "2026-11-23", "ProjectID": 1, "hours": 8}]}).status_code == 200 and adm.post("/api/timesheet/submit", w).status_code == 200
    assert adm.post("/api/time", {"WorkDate": "2026-11-24", "Hours": 5, "ProjectID": 1}).status_code == 409


def test_draft_hours_can_still_be_removed_after_the_project_is_on_hold(env):
    adm, _ = world(env); c = {"date": "2026-12-01", "ProjectID": 1}; w = {"week": "2026-11-30"}; assert adm.put("/api/timesheet", {**w, "cells": [{**c, "hours": 8}]}).status_code == 200
    eng, _x = make_user(env, adm, "eee", E); assert eng.put("/api/timesheet", {**w, "cells": [{**c, "hours": 8}]}).status_code == 200 and adm.post("/api/projects/1/status", {"status": "On Hold"}).status_code == 200
    assert eng.put("/api/timesheet", {**w, "cells": [{**c, "hours": 8}, {"date": "2026-12-02", "Activity": "Office / Admin", "hours": 2}]}).status_code == 200       # unchanged hours do not block the rest of the week
    assert eng.put("/api/timesheet", {**w, "cells": [{**c, "hours": 9}]}).status_code == 409 and eng.put("/api/timesheet", {**w, "cells": [{**c, "hours": 0}]}).status_code == 200


def test_midnight_backup_and_second_copy(env, monkeypatch):
    from crc import backups
    monkeypatch.setattr(cli, "RETRY_WAIT", 0); adm, _ = world(env); cfg = lambda **k: adm.post("/api/backup/config", {"dir": str(env.tmp / "bk"), "passphrase": BK, **k})
    assert cfg(hour=0).status_code == 200 and adm.get("/api/backup").get_json()["hour"] == 0
    for bad in (env.root / "Projects/bk", env.root / "Administration", env.data / "x"): assert cfg(dir=str(bad)).status_code == 400, bad                              # a backup inside what it copies grows every night
    assert cfg(dir2=str(env.root / "Projects/bk")).status_code == 400 and cfg(dir2=str(env.tmp / "bk2")).status_code == 200; real = backups.shutil.copy2
    def half(a, b): Path(b).write_bytes(b"half"); raise OSError("cable")
    monkeypatch.setattr(backups.shutil, "copy2", half); r = adm.post("/api/backup/run"); assert r.status_code == 200 and "cable" in r.get_json()["secondError"] and not [p for p in (env.tmp / "bk2").iterdir()]


def test_the_server_certificate_renews_itself(env):
    from cryptography import x509
    from crc import launcher
    d = env.tmp / "certs"; sec.make_certs(d, ["localhost"]); ca = (d / "ca.crt").read_bytes(); old = (d / "server.crt").read_bytes(); end = lambda: x509.load_pem_x509_certificate((d / "server.crt").read_bytes()).not_valid_after_utc
    cfg = {"certs": str(d), "hosts": ["localhost", "crc-pc"], "port": 8750}; launcher.renew_certificate(cfg); assert (d / "server.crt").read_bytes() == old                 # still good for a long time
    launcher.renew_certificate(cfg, now=end() - dt.timedelta(days=30)); assert (d / "server.crt").read_bytes() != old and (d / "ca.crt").read_bytes() == ca
    assert "crc-pc" in x509.load_pem_x509_certificate((d / "server.crt").read_bytes()).extensions.get_extension_for_class(x509.SubjectAlternativeName).value.get_values_for_type(x509.DNSName)


def test_an_unexpected_error_is_clear_and_written_down(env, monkeypatch):
    adm, _ = world(env); env.app.config["PROPAGATE_EXCEPTIONS"] = False
    monkeypatch.setattr("crc.files.shutil.copytree", lambda *a, **k: 1 / 0); adm.c.post("/api/engagements/26-0001/files/upload", headers=adm.h(), content_type="multipart/form-data", data={"path": "Calculations/Current", "file": (io.BytesIO(b"x"), "a.txt")})
    r = adm.post("/api/engagements/26-0001/files/archive", {"path": "Calculations"}); assert r.status_code == 500 and "administrator" in r.get_json()["error"] and "ZeroDivisionError" in (env.data / "errors.log").read_text()


def test_a_failed_upload_leaves_no_half_file(env, monkeypatch):
    import builtins
    adm, _ = world(env); real = builtins.open; d = next((env.root / "Administration/2026").iterdir()) / "Signed Contracts"; before = sorted(p.name for p in d.iterdir())
    class Bad(io.BytesIO):
        def write(self, b): raise OSError(28, "No space left on device")
    def fake(p, m="r", *a, **k):
        if "w" in m and str(p).startswith(str(d)): real(p, m).close(); return Bad()
        return real(p, m, *a, **k)
    monkeypatch.setattr(builtins, "open", fake); assert adm.upload("26-0001", "Signed Contract", "c.pdf").status_code >= 400; assert sorted(p.name for p in d.iterdir()) == before


def test_formulas_in_text_are_not_run_by_excel(env):
    import csv, zipfile
    adm, _ = world(env); x = adm.post("/api/expenses", {"ExpenseDate": "2026-11-20", "Amount": 5, "Category": "Printing", "Overhead": 1, "Description": "=HYPERLINK(\"http://x\")"}).get_json()["ExpenseID"]; adm.post(f"/api/expenses/{x}/review")
    z = zipfile.ZipFile(io.BytesIO(adm.post("/api/finance/export", {"force": True, "allowMissing": True}).data)); rows = list(csv.reader(io.StringIO(z.read("expenses-and-mileage.csv").decode("utf-8-sig")))); assert rows[1][9].startswith("'=") and rows[1][5] == "5.0"


def test_the_window_says_when_the_app_will_not_start_by_itself(env, monkeypatch, capsys):
    from crc import launcher
    cfg = {"port": 8750, "certs": str(env.tmp)}; monkeypatch.setattr(launcher, "starts_by_itself", lambda: False); launcher.banner(cfg); assert "will NOT start by itself" in capsys.readouterr().out
    monkeypatch.setattr(launcher, "starts_by_itself", lambda: True); launcher.banner(cfg); assert "will NOT start" not in capsys.readouterr().out
