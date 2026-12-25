"""Backups: a locked file is skipped and reported, a missing drive or a full disk stops the backup, nothing unencrypted is left behind."""
import builtins, errno, json, os
from pathlib import Path
import pytest
from crc import cli, security as sec
from tests.test_net import env   # noqa: F401
from tests.test_roles_permits import world

PW = "correct horse battery"


@pytest.fixture(autouse=True)
def quick(monkeypatch): monkeypatch.setattr(cli, "RETRY_WAIT", 0)


def ready(env):
    adm, _ = world(env); b = next((env.root / "Projects/2026").glob("26-0001*")) / "Calculations/Current"
    assert adm.post("/api/backup/config", {"dir": str(env.tmp / "bk"), "passphrase": PW}).status_code == 200
    for n in ("Beam.xlsx", "Wall.xlsx", "~$Beam.xlsx"): (b / n).write_text(n)
    return adm, b


def fail_on(monkeypatch, name, err, mode="r", times=10**6):
    real, left = builtins.open, [times]
    def fake(p, m="r", *a, **k):
        if str(p).endswith(name) and mode in m and left[0] > 0: left[0] -= 1; raise err(p)
        return real(p, m, *a, **k)
    monkeypatch.setattr(builtins, "open", fake)
denied = lambda p: PermissionError(errno.EACCES, "in use", str(p))
left_behind = lambda env: sorted(p.name for p in (env.tmp / "bk").iterdir())


def test_a_locked_file_is_skipped_and_reported(env, monkeypatch):
    adm, b = ready(env); empty = b.parent / "Empty"; empty.mkdir()
    with monkeypatch.context() as m:
        fail_on(m, "Beam.xlsx", denied); r = adm.post("/api/backup/run"); assert r.status_code == 200 and r.get_json()["skipped"] == 1       # the ~$ lock file is not counted
    st = adm.get("/api/backup").get_json(); assert st["lastOK"] and not st["lastError"] and len(st["skipped"]) == 1 and st["skipped"][0].endswith("Calculations/Current/Beam.xlsx")
    w = adm.get("/api/dashboard").get_json()["backupWarning"]; assert "Beam.xlsx" in w and "1 file was" in w
    d = sec.unpack_encrypted(env.tmp / "bk" / r.get_json()["file"], env.tmp / "out", PW); pr, _i = cli.verify_backup(d); assert not pr
    got = [p.name for p in Path(d).rglob("*")]; assert "Wall.xlsx" in got and "Beam.xlsx" not in got and "~$Beam.xlsx" not in got and "Empty" in got
    import time; time.sleep(1.1); r = adm.post("/api/backup/run").get_json(); assert r["skipped"] == 0 and adm.get("/api/dashboard").get_json()["backupWarning"] == ""       # closed again: the warning goes away


def test_a_file_locked_for_a_moment_is_copied(env, monkeypatch):
    adm, _b = ready(env)
    with monkeypatch.context() as m: fail_on(m, "Beam.xlsx", denied, times=2); assert adm.post("/api/backup/run").get_json()["skipped"] == 0


def test_disk_full_or_missing_drive_stops_the_backup(env, monkeypatch):
    adm, _b = ready(env)
    with monkeypatch.context() as m:
        fail_on(m, "Beam.xlsx", lambda p: OSError(errno.ENOSPC, "No space left", str(p)), mode="w"); assert adm.post("/api/backup/run").status_code >= 400
    st = adm.get("/api/backup").get_json(); assert not st["lastOK"] and "No space" in st["lastError"] and left_behind(env) == []                    # nothing unencrypted stays
    with monkeypatch.context() as m:
        m.setattr(sec, "_kdf", lambda *a: (_ for _ in ()).throw(OSError("boom"))); assert adm.post("/api/backup/run").status_code >= 400 and left_behind(env) == []
    os.rename(env.root / "Projects", env.root / "Moved"); r = adm.post("/api/backup/run"); assert r.status_code == 400 and "cannot be reached" in r.get_json()["error"] and left_behind(env) == []
    os.rename(env.root / "Moved", env.root / "Projects"); assert adm.post("/api/backup/run").status_code == 200


def test_very_long_folder_names_are_backed_up_and_restored(env):
    from crc.restore import restore_backup
    adm, b = ready(env); d = sec.longp(b) / ("a" * 90) / ("b" * 90) / ("c" * 60); d.mkdir(parents=True); (d / "deep.txt").write_text("deep")
    r = adm.post("/api/backup/run").get_json(); assert r["skipped"] == 0
    restore_backup(env.tmp / "bk" / r["file"], PW, env.tmp / "home", env.tmp / "new"); assert [p.read_text() for p in sec.longp(env.tmp / "new").rglob("deep.txt")] == ["deep"]


def test_restore_names_the_skipped_files(env, monkeypatch):
    from crc.restore import restore_backup
    adm, _b = ready(env)
    with monkeypatch.context() as m: fail_on(m, "Beam.xlsx", denied); r = adm.post("/api/backup/run").get_json()
    out = restore_backup(env.tmp / "bk" / r["file"], PW, env.tmp / "home", env.tmp / "new"); assert any("Beam.xlsx" in w and "older backup" in w for w in out["warnings"])


@pytest.mark.skipif(os.name != "nt", reason="needs a real Windows lock")
def test_a_real_windows_lock(env):
    import ctypes
    from ctypes import wintypes as w
    k = ctypes.WinDLL("kernel32", use_last_error=True); k.CreateFileW.restype = w.HANDLE; k.CreateFileW.argtypes = [w.LPCWSTR, w.DWORD, w.DWORD, ctypes.c_void_p, w.DWORD, w.DWORD, w.HANDLE]; k.CloseHandle.argtypes = [w.HANDLE]
    adm, b = ready(env); h = k.CreateFileW(str(b / "Beam.xlsx"), 0xC0000000, 0, None, 3, 0, None); assert h and h != w.HANDLE(-1).value      # open for this program only
    try: r = adm.post("/api/backup/run"); assert r.status_code == 200 and r.get_json()["skipped"] == 1
    finally: k.CloseHandle(h)


def test_a_second_copy_that_fails_does_not_spoil_the_backup(env, monkeypatch):
    from crc import backups
    adm, _b = ready(env); d2 = env.tmp / "other pc"; assert adm.post("/api/backup/config", {"dir": str(env.tmp / "bk"), "dir2": str(d2)}).status_code == 200; real = backups.ensure_dir
    def refused(p):
        if Path(p) == d2: e = OSError(errno.EINVAL, "The user name or password is incorrect"); e.winerror = 1326; raise e
        return real(p)
    with monkeypatch.context() as m:
        m.setattr(backups, "ensure_dir", refused); r = adm.post("/api/backup/run"); assert r.status_code == 200 and "Credential Manager" in r.get_json()["secondError"]
        s = adm.get("/api/backup").get_json(); assert s["lastOK"] and not s["lastError"] and s["secondError"]; w = adm.get("/api/dashboard").get_json()["backupWarning"]; assert "The backup is good" in w and "did not accept" in w
        r = adm.post("/api/backup/config", {"dir": str(env.tmp / "bk"), "dir2": str(d2)}); assert r.status_code == 400 and "Credential Manager" in r.get_json()["error"]
    backups.retry_second(str(env.data)); assert not adm.get("/api/backup").get_json()["secondError"] and adm.get("/api/dashboard").get_json()["backupWarning"] == "" and [p.name for p in d2.iterdir()] == left_behind(env)      # tried again later: only the copy
    e = OSError(22, "x"); e.winerror = 53; assert backups.explain(e, "\\\\PC-2\\Copies").startswith("PC-2 cannot be reached")
