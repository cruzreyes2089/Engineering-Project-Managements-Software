"""Entry point for the Windows program (crc-server.exe). Double-click: first run = setup wizard, afterwards = start server."""
import getpass, json, os, platform, socket, subprocess, sys
from pathlib import Path
from . import APP_NAME, cli, security as sec

TASK = "CRC Practice Manager"   # internal name of the Windows task and firewall rule. Do not rename: "Go back to previous version" looks for it

def default_home():
    if os.environ.get("CRC_HOME"): return Path(os.environ["CRC_HOME"])
    if platform.system() == "Windows":
        base = os.environ.get("ProgramData") or os.environ.get("LOCALAPPDATA") or str(Path.home())
        return Path(base) / "CRC"
    return Path.home() / ".crc"

def config_path(home=None): return Path(home or default_home()) / "config.json"

def load_config(home=None):
    p = config_path(home)
    return json.loads(p.read_text()) if p.exists() else None

def detect_hosts():
    hosts = {socket.gethostname()}
    try: hosts.update(i for i in socket.gethostbyname_ex(socket.gethostname())[2] if not i.startswith("127."))
    except OSError: pass
    return sorted(hosts)

def do_setup(company, owner, password, root, home=None, hosts=None, port=8750, tz="America/Los_Angeles"):
    """Non-interactive core of the wizard (tested). Creates company, folders, certificates and config."""
    home = Path(home or default_home()); data = home / "data"; certs = home / "certs"
    if config_path(home).exists(): raise SystemExit("This computer is already set up. Delete nothing; just start the server.")
    cli.init_company(str(data), company, str(root), owner, password, tz)
    sec.make_certs(certs, list(dict.fromkeys((hosts or detect_hosts()) + ["localhost", "127.0.0.1"])), company)
    cfg = {"data": str(data), "certs": str(certs), "port": port, "root": str(root), "hosts": hosts or detect_hosts()}
    config_path(home).write_text(json.dumps(cfg, indent=1)); return cfg

def is_admin():
    try:
        import ctypes; return bool(ctypes.windll.shell32.IsUserAnAdmin())
    except Exception: return False

def self_command():
    return [sys.executable] if getattr(sys, "frozen", False) else [sys.executable, "-m", "crc"]

def windows_integrate(cfg):
    """Firewall rule (LAN only) + start-at-boot task. Needs Administrator. Returns list of (what, ok)."""
    out = []
    if platform.system() != "Windows": return out
    cmds = [("Firewall rule (local network only)", ["netsh", "advfirewall", "firewall", "add", "rule", "name=" + TASK, "dir=in", "action=allow", "protocol=TCP", f"localport={cfg['port']}", "remoteip=LocalSubnet"]),
            ("Start automatically at boot", ["schtasks", "/Create", "/TN", TASK, "/SC", "ONSTART", "/RU", "SYSTEM", "/RL", "HIGHEST", "/F", "/TR", subprocess.list2cmdline(self_command() + ["serve"])])]
    for label, c in cmds:
        out.append((label, subprocess.run(c, capture_output=True).returncode == 0))
    return out

def restore_wizard():
    """Restore a company from an encrypted backup onto this (new) server PC. Returns cfg, or None if it stopped."""
    from .restore import restore_backup, reissue_cert
    print("\n== Restore from a backup ==")
    while True:
        src = input("Full path of the backup file (ends in .crcbak). You can drag the file into this window: ").strip().strip('"')
        if Path(src).is_file(): break
        print("  That file was not found. Check the path and try again.")
    pw = getpass.getpass("Backup passphrase (nothing shows while you type): ")
    default_root = "D:\\CRC Engineering" if platform.system() == "Windows" and Path("D:\\").exists() else str(Path.home() / "CRC Engineering")
    print("\nWhere should the project and administration files go?")
    print("  The backup holds your documents. They will be unpacked into two new folders,")
    print("  'Projects' and 'Administration', inside the folder you choose here.")
    print("  Pick a folder that is empty or does not exist yet (it will be created).")
    root = input(f"Folder for your files - press Enter to use {default_root}: ").strip().strip('"') or default_root
    print(f"  Files will go to: {root}\\Projects and {root}\\Administration")
    keep = False
    pr, ad = Path(root) / "Projects", Path(root) / "Administration"
    if any(p.is_dir() and any(p.iterdir()) for p in (pr, ad)):
        print(f"\nThat folder already holds files ({pr} / {ad}).")
        keep = input("Keep these files exactly as they are and only restore the database from the backup? [Y/n]: ").strip().lower() not in ("n", "no")
        if not keep: print("  Choose an empty folder instead. Nothing was changed."); return None
    try: r = restore_backup(src, pw, default_home(), root, use_existing=keep)
    except SystemExit as e: print("\nRESTORE STOPPED:", e); return None
    except Exception as e: print("\nRESTORE FAILED: could not open the backup (wrong passphrase or damaged file).", f"[{type(e).__name__}]"); return None
    cfg = load_config(os.environ.get("CRC_HOME"))
    print("\nRestored.", json.dumps(r["counts"]))
    for w in r["warnings"]: print("NOTE:", w)
    if any("reissue-cert" in w for w in r["warnings"]) and (Path(cfg["certs"]) / "ca.crt").exists():
        if input("This PC has a new name. Create a certificate for it now (same CA, other PCs keep trusting it)? [Y/n]: ").strip().lower() != "n":
            hosts = reissue_cert(cfg); config_path(os.environ.get("CRC_HOME")).write_text(json.dumps(cfg, indent=1)); print("Certificate created for:", ", ".join(hosts))
    print("\nNEXT: 1) if this PC is the new server, close this window after your check and double-click 'Install or update.bat' in the windows folder. Without it the app does not start after a restart.")
    print("      2) sign in, and in Settings > Accounting and backups type the backup passphrase again (it is never stored in the backup).")
    return cfg

def wizard():
    print(f"== {APP_NAME}: first-time setup (do this on the SERVER computer only) ==")
    print("  1) New company")
    print("  2) Restore from a backup file (new PC or after a crash)")
    if input("Type 1 or 2 [1]: ").strip() == "2": return restore_wizard()
    company = input("Company name: ").strip()
    owner = input("Owner user name (e.g. owner): ").strip() or "owner"
    print("\nChoose a temporary password for the owner (12 or more characters; you change it at first sign-in).")
    print("NOTE: Windows shows nothing while you type a password - not even dots. That is normal. Type it and press Enter.")
    while True:
        pw = getpass.getpass("Password: ")
        if len(pw) < 12: print(f"  Too short: {len(pw)} characters received, need at least 12. Try again."); continue
        if pw != getpass.getpass("Type the same password again: "): print("  The two entries did not match. Try again."); continue
        print(f"  Password accepted ({len(pw)} characters)."); break
    default_root = "D:\\CRC Engineering" if platform.system() == "Windows" and Path("D:\\").exists() else str(Path.home() / "CRC Engineering")
    root = input(f"Folder for Projects/Administration files [{default_root}]: ").strip() or default_root
    hosts = detect_hosts(); print("Employees will reach this server as:", ", ".join(hosts))
    extra = input("Other names/IPs to allow (comma separated, blank for none): ").strip()
    hosts += [h.strip() for h in extra.split(",") if h.strip()]
    cfg = do_setup(company, owner, pw, root, hosts=hosts)
    print("\nCompany created.")
    if platform.system() == "Windows":
        if is_admin():
            for label, ok in windows_integrate(cfg): print(("OK    " if ok else "FAILED ") + label)
        else: print("To start automatically and open the firewall: double-click 'Install or update.bat' in the windows folder.")
    print(f"\nNEXT: 1) copy {cfg['certs']}\\ca.crt to each employee PC and install it (double-click > Install Certificate > Local Machine > Trusted Root Certification Authorities)."
          f"\n      2) turn on BitLocker for this drive.  3) employees browse to https://{hosts[0]}:{cfg['port']}")
    return cfg

def starts_by_itself():
    """True when Windows starts the app at sign-in or at boot (the installer sets that up)."""
    if platform.system() != "Windows": return True
    try: return subprocess.run(["schtasks", "/Query", "/TN", TASK], capture_output=True, timeout=20).returncode == 0
    except Exception: return True

def banner(cfg):
    port = cfg["port"]
    print("\n" + "=" * 70 + f"\n {APP_NAME} is starting. Leave this window open.\n" + "=" * 70)
    print(f" On THIS computer, open:   https://localhost:{port}")
    for h in detect_hosts():
        if h not in ("localhost", "127.0.0.1"): print(f" Other computers use:      https://{h}:{port}")
    print(f" Certificate for other PCs: {cfg['certs']}\\ca.crt")
    if not starts_by_itself():
        print("\n IMPORTANT: after a restart of this PC the app will NOT start by itself yet.\n"
              " Close this window and double-click 'Install or update.bat' (in the windows folder) once.")
    elif platform.system() == "Windows" and not is_admin():
        print("\n Note: not running as Administrator. That is fine for using the app on this computer.\n"
              " Other PCs may be blocked by the firewall until you double-click 'Install or update.bat' (in the windows folder) once.")
    print("=" * 70 + "\n")

def renew_certificate(cfg, now=None):
    """The server certificate lasts about two years. In its last 60 days it is made again at start-up, under the same CA, so no PC has to do anything."""
    from cryptography import x509
    from datetime import datetime, timedelta, timezone
    end = x509.load_pem_x509_certificate((Path(cfg["certs"]) / "server.crt").read_bytes()).not_valid_after_utc
    if end - (now or datetime.now(timezone.utc)) > timedelta(days=60): return False
    from .restore import reissue_cert
    reissue_cert(cfg); return True

def serve(cfg):
    try:
        if renew_certificate(cfg): config_path(os.environ.get("CRC_HOME")).write_text(json.dumps(cfg, indent=1)); print(" The server certificate was renewed. Other PCs do not need anything.")
    except Exception as e: print(f" The server certificate could not be checked: {e}")
    banner(cfg)
    if os.environ.get("CRC_NO_BROWSER") != "1":
        try:
            import threading, webbrowser
            threading.Timer(3.0, lambda: webbrowser.open(f"https://localhost:{cfg['port']}")).start()
        except Exception: pass
    cli.main(["serve", "--data", cfg["data"], "--certs", cfg["certs"], "--port", str(cfg["port"])])

def main(argv=None):
    argv = list(sys.argv[1:] if argv is None else argv)
    cfg = load_config(os.environ.get("CRC_HOME"))
    if not argv or argv[0] in ("run",):
        if not cfg:
            cfg = wizard()
            if not cfg: input("\nPress Enter to close..."); return 1
            input("\nPress Enter to start the server (close this window to stop it)...")
        return serve(cfg)
    if argv[0] == "setup":
        if cfg: sys.exit("Already set up.")
        return wizard()
    if argv[0] == "restore":
        import argparse
        from .restore import restore_backup
        ap = argparse.ArgumentParser(prog="crc-server restore"); ap.add_argument("file"); ap.add_argument("--root"); ap.add_argument("--force", action="store_true"); ap.add_argument("--use-existing", action="store_true", help="Keep the files already in the Projects and Administration folders; restore only the database")
        n = ap.parse_args(argv[1:])
        pw = os.environ.get("CRC_BACKUP_PASSPHRASE") or getpass.getpass("Backup passphrase: ")
        r = restore_backup(n.file, pw, os.environ.get("CRC_HOME") or default_home(), n.root, n.force, n.use_existing)
        print("Restored.", json.dumps(r["counts"]))
        for w in r["warnings"]: print("NOTE:", w)
        print("Next: run 'crc-server.exe integrate' as Administrator, share the folders, then start the server and re-enter the backup passphrase in Settings > Accounting and backups.")
        return
    if argv[0] == "reissue-cert":
        if not cfg: sys.exit("Run setup or restore first.")
        from .restore import reissue_cert
        hosts = reissue_cert(cfg, [argv[i + 1] for i, a in enumerate(argv) if a == "--host" and i + 1 < len(argv)])
        config_path(os.environ.get("CRC_HOME")).write_text(json.dumps(cfg, indent=1)); print("New server certificate for:", ", ".join(hosts)); print("Same CA: PCs that already trust ca.crt keep working. Restart the server."); return
    if argv[0] == "issue-pfx":      # certificate for Manager.io (or any Kestrel app) signed by this server's CA
        if not cfg: sys.exit("Run setup or restore first.")
        import secrets
        _write_secret = sec._write_secret
        hosts = list(dict.fromkeys(detect_hosts() + [argv[i + 1] for i, a in enumerate(argv) if a == "--host" and i + 1 < len(argv)] + ["localhost", "127.0.0.1"]))
        out = Path(cfg["certs"]) / "manager"; pw = secrets.token_urlsafe(18)
        pfx = sec.make_pfx(cfg["certs"], hosts, out, pw)
        script = out / "start-manager-https.ps1"
        _write_secret(script, ("param([Parameter(Mandatory=$true)][string]$ExePath)\r\n"
            "$env:Kestrel__Endpoints__Http__Url = 'http://*:5000'\r\n$env:Kestrel__Endpoints__Https__Url = 'https://*:5443'\r\n"
            f"$env:Kestrel__Endpoints__Https__Certificate__Path = '{pfx}'\r\n$env:Kestrel__Endpoints__Https__Certificate__Password = '{pw}'\r\n"
            "& $ExePath\r\n").encode())
        print("Manager certificate for:", ", ".join(hosts)); print("Created:", pfx); print("Test launcher:", script)
        print('Test: close Manager, then run:  powershell -ExecutionPolicy Bypass -File "' + str(script) + '" -ExePath "<path to ManagerServer.exe>"')
        print("Then open https://<this PC>:5443 . Keep this folder private: the launcher holds the certificate password."); return
    if argv[0] == "integrate":
        if not cfg: sys.exit("Run setup first.")
        for label, ok in windows_integrate(cfg): print(("OK    " if ok else "FAILED ") + label)
        return
    if cfg and argv[0] in ("serve", "backup", "security-check", "shares") and "--data" not in argv:
        argv += ["--data", cfg["data"]] + (["--certs", cfg["certs"]] if argv[0] in ("serve", "security-check") else [])
        if argv[0] == "serve": argv += ["--port", str(cfg["port"])]
    return cli.main(argv)
