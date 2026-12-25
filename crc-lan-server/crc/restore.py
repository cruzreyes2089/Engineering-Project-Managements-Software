"""Restore a .crcbak onto a (new) host and re-issue the server certificate under the same CA."""
import json, re, shutil, socket
from pathlib import Path
from . import cli, db as dbm, security as sec

def move_paths(c, old, new):
    """The database keeps the full path of every project folder and file. When the files go to another place, every path follows."""
    def moved(p):
        for a, b in zip(old, new):
            a = str(a or "").rstrip("\\/")
            if p and a and p[:len(a)].lower() == a.lower() and p[len(a):len(a) + 1] in ("", "\\", "/"): return str(Path(b, *[q for q in re.split(r"[\\/]", p[len(a):]) if q]))
        return p
    for t, cols in (("EngagementFolders", ("AdminPath", "ProjectPath")), ("ProjectDocuments", ("FilePath",)), ("ProjectFolderRegistry", ("ProductionFolderPath", "RestrictedFolderPath"))):
        for k in cols:
            for i, p in c.execute(f'SELECT rowid,"{k}" FROM "{t}" WHERE "{k}" IS NOT NULL').fetchall():
                if moved(p) != p: c.execute(f'UPDATE "{t}" SET "{k}"=? WHERE rowid=?', (moved(p), i))

def restore_backup(src, passphrase, home, root=None, force=False, use_existing=False):
    from .launcher import detect_hosts
    home = Path(home); src = Path(src); tmp = home / "_restore_tmp"
    if (home / "config.json").exists() and not force:
        raise SystemExit("This computer is already set up. Restore only onto a fresh install (or use --force, which replaces the data).")
    home.mkdir(parents=True, exist_ok=True); shutil.rmtree(tmp, ignore_errors=True)
    try:
        bdir = sec.unpack_encrypted(src, tmp, passphrase)
        problems, info = cli.verify_backup(bdir)
        if problems: raise SystemExit("Backup failed verification, nothing restored: " + "; ".join(problems))
        old = json.loads((bdir / "config.json").read_text()) if (bdir / "config.json").exists() else {}
        root = Path(root or old.get("root") or "")
        if not str(root).strip() or str(root) == ".": raise SystemExit("Say where project folders go: --root D:\\CRC Engineering")
        prod, adm = root / "Projects", root / "Administration"; cli.check_roots(prod, adm)
        for t in (prod, adm):
            if use_existing:
                if not t.is_dir(): raise SystemExit(f"{t} was not found. Use the folder that holds your existing Projects and Administration folders.")
            elif t.exists() and any(t.iterdir()): raise SystemExit(f"{t} is not empty. Choose an empty folder, or restore onto your existing folders (--use-existing).")
        data, certs = home / "data", home / "certs"
        if (data / "crc.db").exists():
            if not force: raise SystemExit("A database already exists here.")
            for s in ("", "-wal", "-shm"): (data / f"crc.db{s}").unlink(missing_ok=True)      # the journal of the old database must not touch the new one
        data.mkdir(parents=True, exist_ok=True); shutil.copy2(bdir / "crc.db", data / "crc.db")
        for label, tgt in (("Projects", prod), ("Administration", adm)):
            if use_existing: continue                       # keep the files exactly as they are on disk
            tgt.mkdir(parents=True, exist_ok=True)
            if (bdir / label).exists(): shutil.copytree(bdir / label, sec.longp(tgt), dirs_exist_ok=True)
        if (bdir / "certs").exists(): shutil.copytree(bdir / "certs", certs, dirs_exist_ok=True)
        c = dbm.connect(data / "crc.db")
        try: was = c.execute("SELECT ProductionRootPath,RestrictedRootPath FROM DocumentStorageSettings").fetchone(); move_paths(c, was, (prod, adm)); c.execute("UPDATE DocumentStorageSettings SET ProductionRootPath=?,RestrictedRootPath=?", (str(prod), str(adm))); c.commit()
        finally: c.close()
        hosts = detect_hosts(); warnings = []; gone = json.loads((bdir / "manifest.json").read_text()).get("skipped") or []
        if gone and not use_existing: warnings.append(f"{len(gone)} files were open when this backup was made and are not in it. Look for them in an older backup: " + ", ".join(gone[:20]))
        if not (certs / "ca.crt").exists(): warnings.append("The backup has no certificates; run: crc-server.exe reissue-cert (every PC must then install the new ca.crt).")
        elif socket.gethostname() not in old.get("hosts", []):
            warnings.append(f"This computer's name ({socket.gethostname()}) is new. Run: crc-server.exe reissue-cert  (same CA, so PCs keep trust). Then update Settings > Company > Shared folder addresses.")
        cfg = {"data": str(data), "certs": str(certs), "port": old.get("port", 8750), "root": str(root), "hosts": hosts}
        (home / "config.json").write_text(json.dumps(cfg, indent=1))
        return {"counts": info, "warnings": warnings, "root": str(root)}
    finally: shutil.rmtree(tmp, ignore_errors=True)

def reissue_cert(cfg, extra_hosts=()):
    from .launcher import detect_hosts
    hosts = list(dict.fromkeys(detect_hosts() + list(extra_hosts) + list(cfg.get("hosts", [])) + ["localhost", "127.0.0.1"]))
    company = "CRC"
    sec.make_certs(cfg["certs"], hosts, company)      # keeps the existing CA, so installed ca.crt stays trusted
    cfg["hosts"] = hosts; return hosts
