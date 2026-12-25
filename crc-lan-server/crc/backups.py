"""Automatic encrypted backups: nightly job on the host, keep N, optional second copy elsewhere."""
import getpass, json, os, shutil, threading, time
from datetime import datetime
from pathlib import Path
from . import cli, db as dbm

_lock = threading.Lock()

def ensure_dir(p):
    """mkdir that also works on a network share root (Path.mkdir raises Access denied there even when it exists)."""
    p = Path(p)
    if not p.exists(): p.mkdir(parents=True, exist_ok=True)
    if not p.is_dir(): raise NotADirectoryError(str(p))

def pass_file(data): return Path(data) / "backup.pass"

def _get(c, k, d=""):
    r = c.execute("SELECT SettingValue FROM Settings WHERE SettingName=?", (k,)).fetchone()
    return r[0] if r and r[0] is not None else d

def _set(c, k, v):
    c.execute("INSERT INTO Settings VALUES(?,?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (k, str(v)))

def status(c, data):
    return {"dir": _get(c, "BackupDir"), "dir2": _get(c, "BackupDir2"), "keep": int(_get(c, "BackupKeep", "14") or 14),
            "hour": int(_get(c, "BackupHour", "2") or "2"), "hasPassphrase": pass_file(data).exists(),
            "lastOK": _get(c, "BackupLastOK"), "lastError": _get(c, "BackupLastError"), "secondError": _get(c, "BackupSecondError") if _get(c, "BackupDir2") else "", "skipped": json.loads(_get(c, "BackupSkipped", "[]") or "[]")}

def stale(c, data, days=2):
    """Text for the Home warning, or '' when backups are healthy."""
    s = status(c, data)
    if not s["dir"] or not s["hasPassphrase"]: return "Automatic backups are not set up. Settings > Accounting and backups."
    if not s["lastOK"]: return "No backup has completed yet. Settings > Accounting and backups."
    try: age = (datetime.now() - datetime.strptime(s["lastOK"], "%Y-%m-%d %H:%M")).days
    except ValueError: return ""
    if age >= days: return f"Last good backup was {age} days ago. Settings > Accounting and backups."
    if s["secondError"]: return "The backup is good, but the second copy was not made. " + s["secondError"]
    k = s["skipped"]
    return f"The last backup is good, but {len(k)} {'file was' if len(k) == 1 else 'files were'} open or locked and could not be copied: {', '.join(x.rstrip('/').rsplit('/', 1)[-1] for x in k[:3])}{' and more' if len(k) > 3 else ''}. Close them, then press Back up now." if k else ""

def explain(e, folder):
    """A Windows network error in plain words, with what to do."""
    w = getattr(e, "winerror", None) or 0; pc = str(folder).strip("\\").split("\\")[0] if str(folder).startswith("\\\\") else ""
    if w in (86, 1326, 1327, 1331, 1385, 2202, 2457): return f"{pc or 'The other PC'} did not accept the sign-in for {folder}. First check that file sharing is on (Windows Settings, Network, Advanced sharing settings) and that the network is set to Private. If it is, open Credential Manager on this server PC, Windows Credentials, and add {pc or 'that PC'} with a user name and password that can open the folder, then press Back up now."
    if w in (51, 53, 59, 64, 67, 121, 1231, 1232): return f"{pc or 'The other PC'} cannot be reached ({folder}). Check that it is on, connected to the network, and that the folder is still shared."
    if isinstance(e, PermissionError) or w == 5: return f"Windows does not allow writing in {folder}. The user of the app needs permission to change files there."
    return f"{folder}: {e.strerror or e}"

def second_copy(s, enc):
    """Copies a finished backup to the second folder and keeps the newest ones there. Returns '' or what went wrong: the first backup stays good either way."""
    d2 = Path(s["dir2"]); part = d2 / (enc.name + ".part")
    try:
        ensure_dir(d2)
        try: shutil.copy2(enc, part); os.replace(part, d2 / enc.name)             # a half copy never counts as a backup
        finally: part.unlink(missing_ok=True)
        prune(d2, s["keep"]); return ""
    except OSError as e: return explain(e, s["dir2"])[:500]

def prune(folder, keep):
    for f in sorted(folder.glob("backup-*.crcbak"))[:-keep]: f.unlink(missing_ok=True)

def retry_second(data):
    """The newest backup again to the second folder, for example after the other PC was off at night."""
    with _lock:
        c = dbm.connect(Path(data) / "crc.db")
        try:
            s = status(c, data); last = sorted(Path(s["dir"]).glob("backup-*.crcbak"))[-1:]
            if s["dir2"] and last: _set(c, "BackupSecondError", second_copy(s, last[0]))
        finally: c.close()

def run_backup(data):
    """One full encrypted backup now. Returns the file name. Raises on failure (and records it)."""
    with _lock:
        c = dbm.connect(Path(data) / "crc.db")
        try:
            s = status(c, data)
            if not s["dir"] or not s["hasPassphrase"]: raise RuntimeError("Set a backup folder and passphrase first.")
            try:
                dest = Path(s["dir"]); ensure_dir(dest)
                home = Path(data).parent; skipped = []
                enc = cli.backup(data, dest, passphrase=pass_file(data).read_text().strip(), extras={"certs": home / "certs", "config.json": home / "config.json"}, report=skipped)
                prune(dest, s["keep"]); _set(c, "BackupSecondError", second_copy(s, enc) if s["dir2"] else "")
                _set(c, "BackupLastOK", datetime.now().strftime("%Y-%m-%d %H:%M")); _set(c, "BackupLastError", ""); _set(c, "BackupSkipped", json.dumps(skipped[:500]))
                c.commit(); return enc.name
            except PermissionError as e:
                bad = str(getattr(e, "filename", None) or "a folder"); me = getpass.getuser()
                targets = [t.rstrip("\\/").lower() for t in (s["dir"], s["dir2"]) if t]
                if any(bad.lower().rstrip("\\/").startswith(t) for t in targets):
                    msg = (f"Windows denied writing to the backup folder {bad}. The account running the server ({me}) must be able to create files there. "
                           f"Use a local folder or drive (for example E:\\Backups); a network share path to this same PC often fails.")
                else:
                    msg = (f"Windows denied access to {bad}. The account running the server ({me}) needs Modify permission on the Projects and Administration folders. "
                           f"In an Administrator PowerShell run: $u = \"$env:COMPUTERNAME\\{me}\"  then  icacls \"{bad}\" /grant \"${{u}}:(OI)(CI)M\" /T")
                _set(c, "BackupLastError", f"{datetime.now():%Y-%m-%d %H:%M} {msg}"[:600]); c.commit(); raise RuntimeError(msg)
            except Exception as e:
                _set(c, "BackupLastError", f"{datetime.now():%Y-%m-%d %H:%M} {e}"[:400]); c.commit(); raise
        finally: c.close()

def start_scheduler(data):
    def loop():
        last_try = 0.0
        while True:
            time.sleep(60)
            try:
                c = dbm.connect(Path(data) / "crc.db")
                try: s = status(c, data)
                finally: c.close()
                if not s["dir"] or not s["hasPassphrase"]: continue
                now = datetime.now(); done_today = s["lastOK"][:10] == now.strftime("%Y-%m-%d")
                if now.hour >= s["hour"] and not done_today and time.time() - last_try > 3600:
                    last_try = time.time(); run_backup(data)
                elif s["secondError"] and time.time() - last_try > 3600: last_try = time.time(); retry_second(data)
            except Exception: pass
    threading.Thread(target=loop, daemon=True, name="backup-scheduler").start()
