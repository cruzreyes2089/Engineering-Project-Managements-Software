"""Automatic encrypted backups: nightly job on the host, keep N, optional second copy elsewhere."""
import getpass, shutil, threading, time
from datetime import datetime
from pathlib import Path
from . import cli, db as dbm

_lock = threading.Lock()

def pass_file(data): return Path(data) / "backup.pass"

def _get(c, k, d=""):
    r = c.execute("SELECT SettingValue FROM Settings WHERE SettingName=?", (k,)).fetchone()
    return r[0] if r and r[0] is not None else d

def _set(c, k, v):
    c.execute("INSERT INTO Settings VALUES(?,?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (k, str(v)))

def status(c, data):
    return {"dir": _get(c, "BackupDir"), "dir2": _get(c, "BackupDir2"), "keep": int(_get(c, "BackupKeep", "14") or 14),
            "hour": int(_get(c, "BackupHour", "2") or 2), "hasPassphrase": pass_file(data).exists(),
            "lastOK": _get(c, "BackupLastOK"), "lastError": _get(c, "BackupLastError")}

def stale(c, data, days=2):
    """Text for the Home warning, or '' when backups are healthy."""
    s = status(c, data)
    if not s["dir"] or not s["hasPassphrase"]: return "Automatic backups are not set up. Staff > Backups."
    if not s["lastOK"]: return "No backup has completed yet. Staff > Backups."
    try: age = (datetime.now() - datetime.strptime(s["lastOK"], "%Y-%m-%d %H:%M")).days
    except ValueError: return ""
    return f"Last good backup was {age} days ago. Staff > Backups." if age >= days else ""

def run_backup(data):
    """One full encrypted backup now. Returns the file name. Raises on failure (and records it)."""
    with _lock:
        c = dbm.connect(Path(data) / "crc.db")
        try:
            s = status(c, data)
            if not s["dir"] or not s["hasPassphrase"]: raise RuntimeError("Set a backup folder and passphrase first.")
            try:
                dest = Path(s["dir"]); dest.mkdir(parents=True, exist_ok=True)
                home = Path(data).parent
                enc = cli.backup(data, dest, passphrase=pass_file(data).read_text().strip(), extras={"certs": home / "certs", "config.json": home / "config.json"})
                if s["dir2"]:
                    d2 = Path(s["dir2"]); d2.mkdir(parents=True, exist_ok=True); shutil.copy2(enc, d2 / enc.name)
                for folder in {dest, Path(s["dir2"])} if s["dir2"] else {dest}:
                    old = sorted(folder.glob("backup-*.crcbak"))
                    for f in old[:-s["keep"]]: f.unlink(missing_ok=True)
                _set(c, "BackupLastOK", datetime.now().strftime("%Y-%m-%d %H:%M")); _set(c, "BackupLastError", "")
                c.commit(); return enc.name
            except PermissionError as e:
                bad = getattr(e, "filename", None) or "a project folder"
                msg = (f"Windows denied access to {bad}. The account running the server ({getpass.getuser()}) needs Modify permission on the Projects and Administration folders. "
                       f"In an Administrator PowerShell run: icacls \"{bad}\" /grant \"{getpass.getuser()}:(OI)(CI)M\" /T")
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
            except Exception: pass
    threading.Thread(target=loop, daemon=True, name="backup-scheduler").start()
