"""Project files window: browse, new folder, upload, archive Current, move. The real folders on disk are checked."""
import io, os, sqlite3
from tests.test_net import env, make_user, setup   # noqa: F401
from tests.test_roles_permits import world, E, FI

N = "/api/engagements/26-0001/files"


def up(u, path, name, data=b"x", **f): return u.c.post(N + "/upload", headers=u.h(), content_type="multipart/form-data", data={"path": path, "file": (io.BytesIO(data), name), **f})
def ls(u, path=""): return u.get(f"{N}?path={path}").get_json()
def base(env): return next((env.root / "Projects/2026").glob("26-0001*"))
names = lambda r: [f["name"] for f in r]


def test_browse_folders_and_upload(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); fin, _x = make_user(env, adm, "fff", FI); b = base(env)
    assert all((b / s / "Current").is_dir() for s in ("Calculations", "Structural DWGs", "Architectural DWGs")) and not (b / "Site Pictures/Current").exists()
    r = ls(eng); assert "Calculations" in names(r["folders"]) and len(r["folders"]) == 9 and r["path"] == "" and up(eng, "", "a.pdf").status_code == 400
    assert eng.post(N + "/folder", {"path": "Site Pictures", "name": "2026-12-25 Visit: 1 "}).get_json()["path"] == "Site Pictures/2026-12-25 Visit 1" and eng.post(N + "/folder", {"path": "Site Pictures", "name": "2026-12-25 Visit 1"}).status_code == 409
    P = "Site Pictures/2026-12-25 Visit 1"; assert up(eng, P, "North wall.JPG", b"img").status_code == 201 and (b / P / "North wall.JPG").read_bytes() == b"img"; f = ls(eng, P)["files"][0]; assert f["by"] and f["mine"] and f["size"] == 3
    (b / P / "from windows.txt").write_bytes(b"w"); (b / P / "~$lock.docx").write_bytes(b"w"); assert names(ls(eng, P)["files"]) == ["from windows.txt", "North wall.JPG"] and eng.get(f"{N}/download?file={P}/from windows.txt").data == b"w"        # files saved from Windows show; lock files do not
    r = up(eng, P, "North wall.JPG", b"new"); assert r.status_code == 409 and r.get_json()["exists"] and not r.get_json()["inCurrent"] and up(eng, P, "North wall.JPG", b"new", mode="keep").get_json()["name"] == "North wall (2).JPG" and (b / P / "North wall.JPG").read_bytes() == b"img"
    assert up(eng, P, "North wall.JPG", b"z", mode="archive").status_code == 409 and up(eng, P, "run.EXE").status_code == 400 and up(eng, P, "x.lnk").status_code == 400
    assert eng.post(N + "/folder", {"path": P, "name": "CON"}).status_code == 400 and eng.post(N + "/folder", {"path": P, "name": " ?. "}).status_code == 400 and eng.post(N + "/folder", {"path": P, "name": ".."}).status_code == 400
    for d in ("2026-01-02", "2025-12-30", "Notes", "Current"): eng.post(N + "/folder", {"path": "Sent Out", "name": d})
    assert names(ls(eng, "Sent Out")["folders"]) == ["Current", "2026-01-02", "2025-12-30", "Notes"]                                  # Current first, then the newest


def test_nothing_reaches_outside_the_project(env):
    adm, _ = world(env); b = base(env); (env.root / "secret.txt").write_text("no"); (b / "Calculations/inside.txt").write_text("ok")
    for p in ("..", "../..", "Calculations/../..", "/etc", "C:\\Windows", "Calculations/..\\..", "Calculations:x", "....//"): assert adm.get(f"{N}?path={p}").status_code in (400, 404), p
    for p in ("../../secret.txt", "../../../secret.txt", str(env.root / "secret.txt")): assert adm.get(f"{N}/download?file={p}").status_code in (400, 404), p
    assert up(adm, "../..", "a.txt").status_code == 400 and adm.post(N + "/move", {"file": "Calculations/inside.txt", "to": "../.."}).status_code == 400
    os.symlink(env.root, b / "link"); assert adm.get(f"{N}?path=link").status_code == 400 and adm.get(f"{N}/download?file=link/secret.txt").status_code == 400
    r = up(adm, "Calculations", "../../evil.txt"); assert r.status_code == 201 and (b / "Calculations/evil.txt").exists() and not (b.parent / "evil.txt").exists()


def test_archive_current_and_replace(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); b = base(env) / "Calculations"; C = "Calculations/Current"; A = lambda **k: eng.post(N + "/archive", {"path": "Calculations", **k})
    assert A().status_code == 409 and eng.post(N + "/archive", {"path": "Site Pictures"}).status_code == 409                                   # empty; no Current there
    up(eng, C, "Beam.xlsx", b"v1"); eng.post(N + "/folder", {"path": C, "name": "Lateral"}); up(eng, C + "/Lateral", "Wall.xlsx", b"w1"); lock = b / "Current/~$Beam.xlsx"; lock.write_bytes(b"lock"); t = ls(eng)["today"]
    r = A(); assert r.status_code == 409 and r.get_json()["open"] == ["Beam.xlsx"] and not (b / t).exists()                                  # open in Excel: ask first
    assert up(eng, C, "Beam.xlsx", b"v2", mode="archive").status_code == 409 and not (b / t).exists()                                         # and never replaced while open
    r = A(openOk=True); lock.unlink(); assert r.status_code == 201 and r.get_json()["name"] == t and (b / t / "Beam.xlsx").read_bytes() == b"v1" and (b / t / "Lateral/Wall.xlsx").exists() and not (b / t / "~$Beam.xlsx").exists() and (b / "Current/Beam.xlsx").read_bytes() == b"v1"
    assert A().get_json()["name"] == f"{t} (2)" and A(name="2026-12-20 Plan check 1").get_json()["name"] == "2026-12-20 Plan check 1" and A(name="current").status_code == 400
    r = up(eng, C, "Beam.xlsx", b"v2"); assert r.status_code == 409 and r.get_json()["inCurrent"] and up(eng, C, "Beam.xlsx", b"v2", mode="replace", archived="2026-12-20 Nope").status_code == 409
    r = up(eng, C, "Beam.xlsx", b"v2", mode="archive").get_json(); a = r["archived"]; assert r["name"] == "Beam.xlsx" and (b / "Current/Beam.xlsx").read_bytes() == b"v2" and (b / a / "Beam.xlsx").read_bytes() == b"v1"
    assert up(eng, C + "/Lateral", "Wall.xlsx", b"w2", mode="replace", archived=a).status_code == 201 and (b / a / "Lateral/Wall.xlsx").read_bytes() == b"w1" and up(eng, C, "Beam.xlsx", b"v3", mode="replace", archived=a).status_code == 409      # v2 was never archived: refused
    assert up(eng, C, "Beam.xlsx", b"v3", mode="replace", archived="../Current").status_code == 400 and up(eng, C, "Beam.xlsx", b"v3", mode="replace", archived="Current").status_code == 409 and (b / "Current/Beam.xlsx").read_bytes() == b"v2"
    c = sqlite3.connect(env.data / "crc.db"); rows = c.execute("SELECT Revision,Status,FilePath FROM ProjectDocuments WHERE FileName='Beam.xlsx' ORDER BY DocumentID").fetchall(); assert [(q[0], q[1]) for q in rows] == [("A", "Superseded"), ("B", "Active")] and a in rows[0][2] and os.path.isfile(rows[0][2])
    assert not [p for p in b.rglob(".*")]


def test_open_files_are_found(env):
    adm, _ = world(env); b = base(env) / "Structural DWGs"; C = "Structural DWGs/Current"
    for n in ("S-101.dwg", "Letter.docx", "Free.dwg"): up(adm, C, n)
    (b / "Current/S-101.dwl").write_text("x"); (b / "Current/~$tter.docx").write_text("x")
    r = adm.post(N + "/archive", {"path": "Structural DWGs"}); assert r.status_code == 409 and r.get_json()["open"] == ["Letter.docx", "S-101.dwg"]


def test_shares_command_for_the_installer(env, capsys):
    from crc import cli
    adm, _ = world(env); cli.main(["shares", "--data", str(env.data)]); assert capsys.readouterr().out == ""
    assert adm.post("/api/storage", {"ProjectsUnc": r"\\HOST\Projects", "AdministrationUnc": ""}).status_code == 200
    capsys.readouterr(); cli.main(["shares", "--data", str(env.data)]); assert capsys.readouterr().out.split() == [r"\\HOST\Projects"]


def test_archive_is_all_or_nothing(env, monkeypatch):
    import shutil
    adm, _ = world(env); b = base(env) / "Calculations"; up(adm, "Calculations/Current", "a.txt"); up(adm, "Calculations/Current", "b.txt"); real = shutil.copytree
    def locked(s, d, **k):
        real(s, d, **k); raise shutil.Error([(str(b / "Current/b.txt"), str(d), "in use")])                                                  # one file is open in another program
    monkeypatch.setattr("crc.files.shutil.copytree", locked); r = adm.post(N + "/archive", {"path": "Calculations"}); assert r.status_code == 409 and "b.txt" in r.get_json()["error"]
    assert up(adm, "Calculations/Current", "a.txt", b"new", mode="archive").status_code == 409 and sorted(p.name for p in b.iterdir()) == ["Current"] and (b / "Current/a.txt").read_bytes() == b"x"


def test_move_and_permissions(env):
    adm, _ = world(env); eng, _x = make_user(env, adm, "eee", E); en2, _x = make_user(env, adm, "eee2", E); fin, _x = make_user(env, adm, "fff", FI); b = base(env); up(eng, "Calculations", "Report.pdf", b"r"); (b / "QA-QC/win.txt").write_text("w"); M = lambda u, f, to: u.post(N + "/move", {"file": f, "to": to})
    assert en2.post(N + "/move", {"file": "Calculations/Report.pdf", "to": "Construction Administration"}).status_code == 403 and M(eng, "QA-QC/win.txt", "Sent Out").status_code == 403 and M(adm, "QA-QC/win.txt", "Sent Out").status_code == 200
    assert M(eng, "Calculations/Report.pdf", "").status_code == 400 and M(eng, "Calculations/Report.pdf", "Calculations").status_code == 400 and M(eng, "Calculations/Report.pdf", "Construction Administration").status_code == 200 and (b / "Construction Administration/Report.pdf").exists() and not (b / "Calculations/Report.pdf").exists()
    did = next(d for d in adm.get("/api/engagements/26-0001/documents").get_json() if d["FileName"] == "Report.pdf"); assert did["Category"] == "Construction Administration" and adm.get(f"/api/documents/{did['DocumentID']}/file").data == b"r"      # the old download link still works after a move
    up(eng, "Calculations", "Report.pdf", b"other"); assert M(eng, "Calculations/Report.pdf", "Construction Administration").status_code == 409 and M(eng, "Calculations/none.pdf", "Sent Out").status_code == 404 and "Construction Administration" in eng.get(N + "/tree").get_json() and "Calculations/Current" in eng.get(N + "/tree").get_json()
    adm.post("/api/projects/1/restricted", {"restricted": True})
    for r in (eng.get(N), eng.get(N + "/tree"), eng.get(N + "/download?file=Calculations/Report.pdf"), up(eng, "Calculations", "z.txt"), eng.post(N + "/folder", {"path": "", "name": "z"}), eng.post(N + "/archive", {"path": "Calculations"}), M(eng, "Calculations/Report.pdf", "Sent Out")): assert r.status_code in (403, 404)
    assert adm.get("/api/engagements/P26-0001/files").status_code == 409


def test_old_projects_get_current_with_repair(env):
    import shutil
    adm, _ = world(env); b = base(env); shutil.rmtree(b / "Calculations/Current"); r = ls(adm, "Calculations"); assert r["usesCurrent"] and not r["hasCurrent"]
    adm.post("/api/folders/reconcile", {}); assert (b / "Calculations/Current").is_dir()
