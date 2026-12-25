"""Project files window: the real folders of one project, shown in the app. New folder, upload here, archive Current, move. Registered from app.create_app.
The disk is the truth: files saved from Windows are listed too. ProjectDocuments only adds who uploaded a file and its revision."""
import errno, fnmatch, hashlib, os, re, shutil, uuid
from datetime import datetime, timezone
from pathlib import Path
from flask import g, jsonify, request
from . import folders as fl

CUR = "Current"
SKIP = ("~$*", ".*", "thumbs.db", "desktop.ini", "*.dwl", "*.dwl2", "*.tmp")          # lock files and Windows leftovers
skip = lambda n: any(fnmatch.fnmatch(n.lower(), p) for p in SKIP)
MAX_LIST = 3000


def register(app, x, blocked):
    conn, need, audit, Tx, ApiError, body = x.conn, x.need, x.audit, x.Tx, x.ApiError, x.body
    today = lambda: x.business_today().isoformat()

    def root(number, write=False):
        """(project folder, project id). Same permission rules as the project's documents."""
        f, pj = x.engagement(number); x.area_check("Project", pj, write)
        p = Path(f["ProjectPath"]) if f["ProjectPath"] else None
        if not p or not p.is_dir(): raise ApiError(409, "The project folder cannot be reached. Check that the drive is connected, or use Folders > Repair folders.")
        return p, pj

    def inside(base, rel):
        """A path inside the project folder, or an error. Nothing the browser sends can reach another folder."""
        parts = [p for p in str(rel or "").replace("\\", "/").split("/") if p]
        if any(p in (".", "..") or fl.BAD.search(p) or p != p.strip() or p.endswith(".") for p in parts) or len(parts) > 12: raise ApiError(400, "Invalid folder.")
        p = base.joinpath(*parts); real, top = p.resolve(), base.resolve()             # follow links, so a shortcut folder cannot lead outside
        if real != top and top not in real.parents: raise ApiError(400, "Invalid folder.")
        return p

    def folder(base, rel):
        p = inside(base, rel)
        if not p.is_dir(): raise ApiError(404, "This folder no longer exists. Someone may have moved or renamed it.")
        return p
    rel = lambda base, p: "/".join(p.relative_to(base).parts)

    def clean(name):
        n = re.sub(r"\s+", " ", fl.BAD.sub(" ", str(name or ""))).strip().rstrip(". ")
        if not n: raise ApiError(400, "Write a name for the folder.")
        if len(n) > 80: raise ApiError(400, "Use a name of 80 characters or fewer.")
        if n.split(".")[0].upper() in fl.RESERVED or skip(n): raise ApiError(400, "Windows does not allow this name. Choose another one.")
        return n

    def free(d, name):
        """name, or name (2), (3)... Never an existing one."""
        s, e = os.path.splitext(name) if (d / name).is_file() else (name, ""); p = d / name; k = 2
        while p.exists(): p = d / f"{s} ({k}){e}"; k += 1
        return p

    def disk(e, what):
        if isinstance(e, PermissionError) or getattr(e, "winerror", 0) in (5, 32, 33): return ApiError(409, f"{what} is open in another program, or Windows does not allow the change. Close it and try again.")
        if e.errno == errno.ENOSPC: return ApiError(507, "The disk is full. Nothing was changed.")
        if e.errno in (errno.ENAMETOOLONG,) or getattr(e, "winerror", 0) in (3, 206): return ApiError(400, "The folder path is too long for Windows. Use shorter names.")
        return ApiError(500, f"The shared folder did not accept it: {e.strerror or e}")

    def is_open(p):
        """True when Office or AutoCAD left its lock file beside p. A copy then holds only what was last saved."""
        n = p.name; ext = p.suffix.lower()
        if ext == ".dwg": return p.with_suffix(".dwl").exists() or p.with_suffix(".dwl2").exists()
        return (p.parent / ("~$" + n)).exists() or ext.startswith(".doc") and (p.parent / ("~$" + n[2:])).exists()      # Word may replace the first two letters
    open_in = lambda d: sorted(f for r, _, fs in os.walk(d) for f in fs if not skip(f) and is_open(Path(r) / f))

    @app.get("/api/engagements/<number>/files")
    @need("Documents.View")
    def files_list(number):
        base, pj = root(number); d = folder(base, request.args.get("path")); dirs, files = [], []
        rec = {os.path.normcase(r["FilePath"]): r for r in conn().execute("SELECT DocumentID,FilePath,Revision,AddedBy,AddedByUserID FROM ProjectDocuments WHERE EngagementNo=? AND StorageArea='Project'", (number,))}
        try:
            for e in sorted(os.scandir(d), key=lambda e: e.name.lower()):
                if skip(e.name): continue
                if len(dirs) + len(files) >= MAX_LIST: break
                try:
                    s = e.stat(); when = datetime.fromtimestamp(s.st_mtime, timezone.utc).strftime("%Y-%m-%d %H:%M:%S")
                    if e.is_dir(): dirs.append({"name": e.name, "items": sum(not skip(n) for n in os.listdir(e.path))})
                    else: r = rec.get(os.path.normcase(e.path)); files.append({"name": e.name, "size": s.st_size, "modified": when, "by": r["AddedBy"] if r else None, "mine": bool(r and r["AddedByUserID"] == g.user["id"])})
                except OSError: continue
        except OSError as e: raise disk(e, "This folder")
        dated = re.compile(r"^\d{4}-\d\d-\d\d"); dirs.sort(key=lambda f: (f["name"] != CUR, not dated.match(f["name"]), [-ord(c) for c in f["name"][:10]] if dated.match(f["name"]) else [], f["name"].lower()))    # Current first, then the newest date
        perms = g.user["perms"]; path = rel(base, d)
        return jsonify(path=path, root=base.name, folders=dirs, files=files, hasCurrent=(d / CUR).is_dir(), usesCurrent=path in fl.CURRENT_IN, canAdd="Documents.Add" in perms, canMove="Documents.Edit" in perms, today=today(), full=len(dirs) + len(files) >= MAX_LIST, windows=x.to_unc(str(d), "Project"))

    @app.post("/api/engagements/<number>/files/folder")
    @need("Documents.Add")
    def files_folder(number):
        base, pj = root(number, True); d = folder(base, body().get("path")); n = clean(body().get("name"))
        try: (d / n).mkdir()
        except FileExistsError: raise ApiError(409, f"{n} already exists here.")
        except OSError as e: raise disk(e, "This folder")
        with Tx(): audit("Create", "Folders", pj, rel(base, d / n))
        return jsonify(path=rel(base, d / n)), 201

    def archive(base, top, name, pj, number):
        """Copy Current to a dated folder. All or nothing: the copy is built under a hidden name and renamed when complete. Current is never touched."""
        cur = top / CUR
        if not cur.is_dir(): raise ApiError(409, "There is no Current folder here.")
        if not any(not skip(f) for _, _, fs in os.walk(cur) for f in fs): raise ApiError(409, "Current is empty. There is nothing to archive.")
        n = clean(name or today())
        if n.lower() == CUR.lower(): raise ApiError(400, "Choose another name.")
        dest = free(top, n); tmp = top / f".archiving-{uuid.uuid4().hex[:8]}"
        try: shutil.copytree(cur, tmp, ignore=lambda d_, ns: [n for n in ns if skip(n) or os.path.islink(os.path.join(d_, n))]); os.replace(tmp, dest)
        except (OSError, shutil.Error) as e:
            shutil.rmtree(tmp, ignore_errors=True)
            if isinstance(e, shutil.Error): raise ApiError(409, f"{Path(e.args[0][0][0]).name} could not be copied. Close it in the other program and try again. Nothing was changed.")
            raise disk(e, "A file in Current")
        with Tx(): audit("Archive", "Folders", pj, f"{number} {rel(base, cur)} -> {dest.name}")
        return dest

    @app.post("/api/engagements/<number>/files/archive")
    @need("Documents.Add")
    def files_archive(number):
        base, pj = root(number, True); top = folder(base, body().get("path")); busy = open_in(top / CUR)
        if busy and not body().get("openOk"): raise ApiError(409, f"{', '.join(busy[:5])}{' and more' if len(busy) > 5 else ''} {'is' if len(busy) == 1 else 'are'} open in another program.", open=busy)
        d = archive(base, top, body().get("name"), pj, number)
        return jsonify(name=d.name, path=rel(base, d)), 201

    @app.post("/api/engagements/<number>/files/upload")
    @need("Documents.Add")
    def files_upload(number):
        """mode: none = stop if the name exists; keep = save as name (2); archive = archive Current first, then replace; replace = only a file that was just archived."""
        base, pj = root(number, True); d = folder(base, request.form.get("path")); mode = request.form.get("mode") or ""; fobj = request.files.get("file"); parts = d.relative_to(base).parts
        if not parts: raise ApiError(400, "Open the folder where the file belongs first.")
        if not fobj or not fobj.filename: raise ApiError(400, "Choose a file.")
        s, ext = os.path.splitext(fl.BAD.sub(" ", os.path.basename(fobj.filename.replace("\\", "/"))).strip()); s = re.sub(r"\s+", " ", s)[:120].strip().rstrip("."); ext = ext.lower() if ext.lower() in blocked else ext; name = (("_" + s) if s.split(".")[0].upper() in fl.RESERVED else s or "file") + ext.rstrip(". ")
        if os.path.splitext(name)[1].lower() in blocked: raise ApiError(400, f"File type {os.path.splitext(name)[1].lower()} is not allowed.")
        if skip(name): raise ApiError(400, "This is a temporary file of another program. Choose the real file.")
        dest = d / name; ci = next((i for i, p in enumerate(parts) if p == CUR), None); arch = None
        if dest.is_dir(): raise ApiError(409, "A folder with that name is already here.")
        if dest.exists() and mode not in ("keep", "archive", "replace"): raise ApiError(409, f"{name} is already in this folder.", exists=True, inCurrent=ci is not None)
        if dest.exists() and mode == "keep": dest = free(d, name)
        old = dest.exists()
        if old:
            if ci is None: raise ApiError(409, "Files are replaced only inside a Current folder, because the old one is archived first.")
            if is_open(dest): raise ApiError(409, f"{name} is open in another program. Close it, then upload again. Nothing was changed.")
            top = base.joinpath(*parts[:ci])
            if mode == "archive": arch = archive(base, top, None, pj, number)
            else:
                arch = inside(base, "/".join(parts[:ci]) + "/" + str(request.form.get("archived") or "")); same = arch.joinpath(*parts[ci + 1:], name)
                if arch == top or arch.parent != top or arch.name == CUR or not same.is_file() or same.stat().st_size != dest.stat().st_size or same.read_bytes() != dest.read_bytes(): raise ApiError(409, "The old file is not archived yet. Try again and choose Archive and replace.")
        tmp = d / f".upload-{uuid.uuid4().hex[:8]}"; h = hashlib.sha256(); size = 0
        try:
            with open(tmp, "wb") as out:
                while chunk := fobj.stream.read(1 << 20): h.update(chunk); size += len(chunk); out.write(chunk)
            if old: os.replace(tmp, dest)
            else: os.rename(tmp, dest) if not dest.exists() else os.rename(tmp, dest := free(d, name))
        except OSError as e: tmp.unlink(missing_ok=True); raise disk(e, name)
        with Tx():
            prev = conn().execute("SELECT DocumentID,Revision FROM ProjectDocuments WHERE EngagementNo=? AND FilePath=? AND Status='Active' ORDER BY DocumentID DESC LIMIT 1", (number, str(dest))).fetchone(); rev = chr(min(ord((prev["Revision"] or "A")[0]) + 1, ord("Z"))) if prev else "A"
            if prev: conn().execute("UPDATE ProjectDocuments SET Status='Superseded',FilePath=?,ModifiedAt=?,ModifiedBy=? WHERE DocumentID=?", (str(arch.joinpath(*parts[ci + 1:], name)) if arch else str(dest), x.utcnow(), g.user["name"], prev["DocumentID"]))
            n = conn().execute("SELECT COALESCE(MAX(DocumentID),0)+1 FROM ProjectDocuments").fetchone()[0]
            did = conn().execute("""INSERT INTO ProjectDocuments(ProjectID,EngagementNo,DocumentNo,Category,Title,Revision,DocumentDate,FileName,FilePath,Status,FileSizeBytes,AddedAt,AddedBy,AddedByUserID,StorageArea,Sha256,Subfolder)
                VALUES(?,?,?,?,?,?,?,?,?,'Active',?,?,?,?,'Project',?,?)""", (pj, number, f"{number}-D{n:04d}", parts[0], os.path.splitext(dest.name)[0], rev, today(), dest.name, str(dest), size, x.utcnow(), g.user["name"], g.user["id"], h.hexdigest(), "/".join(parts))).lastrowid
            conn().execute("INSERT INTO ProjectDocumentAudit(DocumentID,ProjectID,ActionDate,ActionBy,ActionType,Details) VALUES(?,?,?,?,?,?)", (did, pj, x.utcnow(), g.user["name"], "Add", f"{rel(base, dest)} rev {rev} sha256={h.hexdigest()[:16]}"))
        return jsonify(name=dest.name, path=rel(base, d), archived=arch.name if arch else None), 201

    @app.post("/api/engagements/<number>/files/move")
    @need("Documents.Add")
    def files_move(number):
        base, pj = root(number, True); b = body(); src = inside(base, b.get("file")); to = folder(base, b.get("to"))
        if not src.is_file(): raise ApiError(404, "This file no longer exists. Someone may have moved or renamed it.")
        if to == base: raise ApiError(400, "Choose a folder, not the project itself.")
        if to == src.parent: raise ApiError(400, "The file is already in that folder.")
        mine = conn().execute("SELECT 1 FROM ProjectDocuments WHERE EngagementNo=? AND FilePath=? AND AddedByUserID=?", (number, str(src), g.user["id"])).fetchone()
        if "Documents.Edit" not in g.user["perms"] and not mine: raise ApiError(403, "You can move only the files you uploaded.")
        dest = to / src.name
        if dest.exists(): raise ApiError(409, f"{src.name} is already in that folder. Rename one of them first.")
        try: os.rename(src, dest)
        except OSError as e: raise disk(e, src.name)
        r = rel(base, to)
        with Tx(): conn().execute("UPDATE ProjectDocuments SET FilePath=?,Category=?,Subfolder=?,ModifiedAt=?,ModifiedBy=? WHERE EngagementNo=? AND FilePath=?", (str(dest), r.split("/")[0], r, x.utcnow(), g.user["name"], number, str(src))); audit("Move", "Files", pj, f"{number} {rel(base, src)} -> {r}")
        return jsonify(path=r)

    @app.get("/api/engagements/<number>/files/tree")
    @need("Documents.View")
    def files_tree(number):
        """Every folder of the project, for the Move list."""
        base, _pj = root(number); out = []
        for d, ds, _f in os.walk(base):
            ds[:] = sorted((n for n in ds if not skip(n)), key=str.lower); p = Path(d)
            if p != base: out.append(rel(base, p))
            if len(out) >= 1000 or len(p.relative_to(base).parts) >= 11: ds[:] = []
        return jsonify(out[:1000])

    @app.get("/api/engagements/<number>/files/download")
    @need("Documents.View")
    def files_download(number):
        from flask import send_file
        base, _pj = root(number); p = inside(base, request.args.get("file"))
        if not p.is_file() or skip(p.name): raise ApiError(404, "This file no longer exists. Someone may have moved or renamed it.")
        try: r = send_file(p, as_attachment=True, download_name=p.name)
        except OSError as e: raise disk(e, p.name)
        r.headers["X-Content-Type-Options"] = "nosniff"; r.headers["Cache-Control"] = "no-store"; return r
