"""Host-only administration. Company creation is possible ONLY here, never from a client/browser."""
import argparse, errno, fnmatch, getpass, hashlib, json, os, shutil, sqlite3, sys, time, uuid
from datetime import datetime, timezone
from pathlib import Path
from werkzeug.security import generate_password_hash
from . import db as dbm, folders as fl, security as sec

def init_company(data_dir, name, root, admin_user, admin_password, tz="America/Los_Angeles", adopt=True, first="Owner", last="Administrator"):
    data_dir = Path(data_dir); data_dir.mkdir(parents=True, exist_ok=True)
    path = data_dir / "crc.db"
    if path.exists() and path.stat().st_size > 0:
        c0 = dbm.connect(path)
        has = c0.execute("SELECT name FROM sqlite_master WHERE name='Company'").fetchone()
        if has and c0.execute("SELECT 1 FROM Company").fetchone():
            raise SystemExit("A company already exists in this data directory. Refusing to create another.")
    root = Path(root); prod, adm = root / "Projects", root / "Administration"
    check_roots(prod, adm)
    c = dbm.connect(path)
    dbm.create_schema(c); dbm.seed_lookups(c)
    prod.mkdir(parents=True, exist_ok=True); adm.mkdir(parents=True, exist_ok=True)
    now = datetime.now(timezone.utc).strftime("%Y-%m-%d %H:%M:%S")
    c.execute("BEGIN IMMEDIATE")
    c.execute("INSERT INTO Company VALUES(1,?,?,?,?,?)", (str(uuid.uuid4()), name, tz, dbm.SCHEMA_VERSION, now))
    c.execute("INSERT INTO DocumentStorageSettings(ProductionRootPath,RestrictedRootPath,FolderStructureVersion,RestrictedAclConfirmed,ModifiedAt,ModifiedBy) VALUES(?,?,?,?,?,?)",
              (str(prod), str(adm), "1", 0, now, "init"))
    c.execute("INSERT INTO Employees(EmployeeNo,FirstName,LastName,JobTitle,Status,HireDate) VALUES('E-0001',?,?,?,'Active',?)", (first, last, "Principal", now[:10]))
    c.execute("INSERT INTO Users(EmployeeID,UserName,PasswordHash,Role,IsActive,ForcePasswordChange,PasswordChangedDate) VALUES(1,?,?,?,1,1,?)",
              (admin_user, generate_password_hash(admin_password), "Administrator", now))
    if adopt:  # adopt existing repositories: never reuse a number already on disk
        for yy in {p.name[2:4] for r in (prod, adm) for y in r.glob("*") if y.is_dir() for p in y.iterdir() if p.name[:2].isdigit()} | {p.name[2:] for r in (prod, adm) for p in r.glob("*") if p.is_dir() and p.name.isdigit()}:
            if not yy.isdigit() or len(yy) != 2: continue
            m = max(fl.max_existing(prod, yy), fl.max_existing(adm, yy))
            if m: c.execute("INSERT OR REPLACE INTO NumberSequences VALUES(?,?)", (2000 + int(yy), m))
    for k, v in (("BackendSchema", "CRC Server 1.0"), ("CreatedAt", now)):
        c.execute("INSERT OR REPLACE INTO CRCBackendInfo VALUES(?,?)", (k, v))
    c.execute("COMMIT")
    return path

def check_roots(prod, restricted):
    """Production and Restricted storage roots must be different folders and not nested in each other."""
    a, b = Path(prod).resolve(), Path(restricted).resolve()
    if a == b: raise SystemExit("Production and Restricted folders must be different.")
    if a in b.parents or b in a.parents: raise SystemExit("Production and Restricted folders must not be inside one another.")

LEFTOVERS = ("~$*", "*.dwl", "*.dwl2", "thumbs.db", ".upload-*", ".archiving-*")      # lock files of open programs and unfinished uploads: never worth a copy, often locked
RETRY_WAIT = 5

def copy_files(root, tgt, label):
    """Copies a folder for the backup and returns ({name: sha256}, [skipped names]). A file that is open or locked is tried 3 times and then skipped, never the whole backup.
    Anything else (drive gone, disk full, the root itself closed to us) stops the backup, so it can never look complete when it is not."""
    if not Path(root).is_dir(): raise RuntimeError(f"The {label} folder {root} cannot be reached. Check that the drive is connected. No backup was made.")
    root, tgt = sec.longp(root), sec.longp(tgt); done, todo, skipped = {}, [], []
    left = lambda n: any(fnmatch.fnmatch(n.lower(), p) for p in LEFTOVERS)
    linked = lambda p: os.path.islink(p) or getattr(os.path, "isjunction", lambda _: False)(p)
    rel = lambda p: f"{label}/{p.relative_to(root).as_posix()}"
    def closed(e):
        if not isinstance(e, PermissionError) or Path(e.filename or root) == root: raise e
        skipped.append(rel(Path(e.filename)) + "/")
    for d, ds, fs in os.walk(root, onerror=closed):
        d = Path(d); ds[:] = [n for n in ds if not left(n)]; (tgt / d.relative_to(root)).mkdir(parents=True, exist_ok=True)
        skipped += [rel(d / n) + "/ (a link to another folder)" for n in ds if linked(d / n)]; ds[:] = [n for n in ds if not linked(d / n)]
        todo += [d / n for n in fs if not left(n)]

    def one(p):
        """True when copied, False when the file cannot be read now. Errors of the backup drive are not caught."""
        out = tgt / p.relative_to(root); h = hashlib.sha256()
        try: f = open(p, "rb")
        except (PermissionError, FileNotFoundError): return False
        with f:
            with open(out, "wb") as o:
                while True:
                    try: b = f.read(1 << 20)
                    except PermissionError: b = None                                    # another program locked a part of the file
                    if not b: break
                    h.update(b); o.write(b)
        if b is None: out.unlink(missing_ok=True); return False
        try: shutil.copystat(p, out)
        except OSError: pass
        done[rel(p)] = h.hexdigest(); return True
    for turn in range(3):
        todo = [p for p in todo if not one(p)]
        if not todo: break
        if turn < 2: time.sleep(RETRY_WAIT)
    return done, sorted(skipped + [rel(p) for p in todo if p.exists()])                 # a file deleted or renamed meanwhile is not a problem

def backup(data_dir, dest, include_files=True, passphrase=None, extras=None, report=None):
    """Consistent DB snapshot (SQLite online backup) + separate copy of Projects/Administration with sha256 manifest. report: a list that receives the names of skipped files."""
    data_dir, dest = Path(data_dir), Path(dest)
    stamp = datetime.now().strftime("%Y%m%d-%H%M%S"); out = sec.longp(dest / f"backup-{stamp}")
    out.mkdir(parents=True, exist_ok=False)
    try: return _backup(data_dir, dest, stamp, out, include_files, passphrase, extras, report)
    except BaseException: shutil.rmtree(out, ignore_errors=True); raise                   # never leave a half backup, and never an unencrypted one

def _backup(data_dir, dest, stamp, out, include_files, passphrase, extras, report):
    src = dbm.connect(data_dir / "crc.db"); dst = sqlite3.connect(out / "crc.db")
    src.backup(dst); dst.close(); s = src.execute("SELECT ProductionRootPath,RestrictedRootPath FROM DocumentStorageSettings").fetchone(); src.close()
    manifest = {"created": stamp, "db_sha256": hashlib.sha256((out / "crc.db").read_bytes()).hexdigest(), "files": {}, "skipped": []}
    if include_files:
        for label, root in (("Projects", s[0]), ("Administration", s[1])):
            done, skipped = copy_files(root, out / label, label); manifest["files"].update(done); manifest["skipped"] += skipped
    for label, p in (extras or {}).items():      # certificates and config, so a rebuilt host keeps the same trust
        p = Path(p)
        if p.is_dir(): shutil.copytree(p, out / label)
        elif p.is_file(): shutil.copy2(p, out / label)
    (out / "manifest.json").write_text(json.dumps(manifest, indent=1))
    if report is not None: report[:] = manifest["skipped"]
    if passphrase:
        enc = dest / f"backup-{stamp}.crcbak"; sec.pack_encrypted(out, enc, passphrase); return enc
    return out

def verify_backup(bdir):
    """Restore-check into isolation: integrity, counts, sequence, and file hashes. Never touches the live system."""
    bdir = Path(bdir); m = json.loads((bdir / "manifest.json").read_text()); problems = []
    if hashlib.sha256((bdir / "crc.db").read_bytes()).hexdigest() != m["db_sha256"]: problems.append("db hash mismatch")
    c = sqlite3.connect(bdir / "crc.db")
    if c.execute("PRAGMA integrity_check").fetchone()[0] != "ok": problems.append("integrity_check failed")
    for rel, h in m["files"].items():
        p = bdir / rel
        if not p.is_file() or hashlib.sha256(p.read_bytes()).hexdigest() != h: problems.append(f"file mismatch {rel}")
    info = {t: c.execute(f"SELECT COUNT(*) FROM {t}").fetchone()[0] for t in ("Users", "Proposals", "Projects", "TimeEntries")}
    info["sequences"] = dict(c.execute("SELECT Year,LastNumber FROM NumberSequences").fetchall())
    info["proposalSequences"] = dict(c.execute("SELECT Year,LastNumber FROM ProposalSequences").fetchall())
    c.close()
    return problems, info

def main(argv=None):
    ap = argparse.ArgumentParser(prog="crc"); sp = ap.add_subparsers(dest="cmd", required=True)
    a = sp.add_parser("init"); a.add_argument("--data", required=True); a.add_argument("--company", required=True)
    a.add_argument("--root", required=True); a.add_argument("--admin", required=True); a.add_argument("--tz", default="America/Los_Angeles")
    s = sp.add_parser("serve"); s.add_argument("--data", required=True); s.add_argument("--host", default="0.0.0.0"); s.add_argument("--port", type=int, default=8750)
    s.add_argument("--certs"); s.add_argument("--insecure-dev", action="store_true", help="HTTP without TLS. Development only.")
    b = sp.add_parser("backup"); b.add_argument("--data", required=True); b.add_argument("--dest", required=True); b.add_argument("--plain", action="store_true", help="Do not encrypt (not recommended)")
    v = sp.add_parser("verify-backup"); v.add_argument("path"); v.add_argument("--workdir", help="Where to unpack an encrypted backup (isolated folder)")
    i = sp.add_parser("import-legacy", help="Import clients/contacts/projects exported from Access as CSV (dry run unless --apply)")
    i.add_argument("--data", required=True); i.add_argument("--clients"); i.add_argument("--contacts"); i.add_argument("--projects"); i.add_argument("--apply", action="store_true")
    k = sp.add_parser("make-cert"); k.add_argument("--out", required=True); k.add_argument("--host", action="append", required=True, help="Server name or IP (repeat)"); k.add_argument("--company", default="CRC")
    q = sp.add_parser("security-check"); q.add_argument("--data", required=True); q.add_argument("--certs")
    q = sp.add_parser("shares"); q.add_argument("--data", required=True)
    n = ap.parse_args(argv)
    if n.cmd == "init":
        pw = getpass.getpass("Temporary password for the owner account (min 10 chars; change forced at first login): ")
        if len(pw) < 10: sys.exit("Password too short.")
        print("Created", init_company(n.data, n.company, n.root, n.admin, pw, n.tz))
    elif n.cmd == "serve":
        from cheroot.wsgi import Server
        from cheroot.ssl.builtin import BuiltinSSLAdapter
        from .app import create_app
        from .backups import start_scheduler
        srv = Server((n.host, n.port), create_app(n.data), numthreads=8); start_scheduler(n.data)
        if n.certs:
            ad = BuiltinSSLAdapter(str(Path(n.certs) / "server.crt"), str(Path(n.certs) / "server.key")); ad.context = sec.ssl_context(n.certs); srv.ssl_adapter = ad
        elif not n.insecure_dev: sys.exit("Refusing to start without TLS. Run 'make-cert' then pass --certs (or --insecure-dev for local testing).")
        print(("https" if n.certs else "http") + f"://{n.host}:{n.port}"); 
        try: srv.start()
        except KeyboardInterrupt: srv.stop()
    elif n.cmd == "import-legacy":
        from .legacy import import_legacy
        print(json.dumps(import_legacy(n.data, n.clients, n.contacts, n.projects, n.apply), indent=2))
    elif n.cmd == "shares":      # the shared folder addresses saved in Settings, one per line (the installer sets up "Open in Windows" with them)
        c = dbm.connect(Path(n.data) / "crc.db")
        for r in c.execute("SELECT SettingValue FROM Settings WHERE SettingName IN ('ProjectsUnc','AdministrationUnc') AND SettingValue LIKE '\\\\%' ORDER BY SettingName DESC"): print(r[0])
        c.close()
    elif n.cmd == "make-cert": print("Certificates in", sec.make_certs(n.out, n.host, n.company), "- install ca.crt on each workstation (Trusted Root CAs). Keep ca.key private.")
    elif n.cmd == "security-check":
        for label, ok in sec.security_check(n.data, n.certs): print(("PASS  " if ok else "FAIL  ") + label)
    elif n.cmd == "backup":
        pw = None if n.plain else (os.environ.get("CRC_BACKUP_PASSPHRASE") or getpass.getpass("Backup passphrase (12+ chars; store it safely, it cannot be recovered): "))
        print("Backup written to", backup(n.data, n.dest, passphrase=pw))
    elif n.cmd == "verify-backup":
        p = Path(n.path)
        if p.suffix == ".crcbak":
            pw = os.environ.get("CRC_BACKUP_PASSPHRASE") or getpass.getpass("Backup passphrase: ")
            p = sec.unpack_encrypted(p, n.workdir or (p.parent / (p.stem + "-verify")), pw)
        pr, info = verify_backup(p); print(json.dumps(info)); sys.exit("PROBLEMS: " + "; ".join(pr) if pr else 0)

if __name__ == "__main__": main()
