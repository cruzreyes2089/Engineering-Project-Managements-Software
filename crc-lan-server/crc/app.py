import errno, hashlib, json, os, re, secrets, shutil, sqlite3, traceback, uuid, zoneinfo
from datetime import datetime, timedelta, timezone, date
from functools import wraps
from pathlib import Path
from flask import Flask, g, jsonify, request, send_from_directory
from werkzeug.security import generate_password_hash, check_password_hash
from . import db as dbm
from . import backups
from .overtime import split_week
from . import folders as fl
from . import extras, office, people, APP_NAME
from . import number as float
from .people import rate_sql

def _version():
    h = hashlib.sha256()                                                                 # changes whenever a screen file changes
    for f in sorted((Path(__file__).parent / "static").glob("*")): h.update(f.read_bytes())
    return h.hexdigest()[:10]
VERSION = _version()

class ApiError(Exception):
    def __init__(self, status, msg, **extra): self.status, self.msg, self.extra = status, msg, extra

def utcnow(): return datetime.now(timezone.utc).strftime("%Y-%m-%d %H:%M:%S")

def fmt_phone(p):
    d = re.sub(r"\D", "", p or "")
    if len(d) == 11 and d[0] == "1": d = d[1:]
    return f"({d[:3]}){d[3:6]}-{d[6:]}" if len(d) == 10 else (p or "")

IDLE_MINUTES = 30
MAX_FAILS, LOCK_MINUTES = 5, 15
MIN_PASSWORD = 12
FEE_TYPES = ("Fixed", "T&M", "NTE")

# hours of a project: approved so far, and the hours added by approved scope changes. "p" is the Projects row.
HOURS_USED = "(SELECT COALESCE(SUM(t.Hours),0) FROM TimeEntries t WHERE t.ProjectID=p.ProjectID AND t.ApprovalStatus='Approved')"
HOURS_MORE = "(SELECT COALESCE(SUM(a.EstimatedHours),0) FROM AdditionalServices a WHERE a.ProjectID=p.ProjectID AND a.Status='Approved')"

def create_app(data_dir, today=None):
    """data_dir: server-local directory holding crc.db. Never a network share."""
    data_dir = Path(data_dir); data_dir.mkdir(parents=True, exist_ok=True)
    app = Flask(__name__, static_folder=str(Path(__file__).parent / "static"))
    app.config["DB_PATH"] = str(data_dir / "crc.db"); app.config["DATA_DIR"] = str(data_dir)
    app.config["TODAY"] = today  # callable returning company business date (tests may override)
    if Path(app.config["DB_PATH"]).exists() and Path(app.config["DB_PATH"]).stat().st_size > 0:
        _c = dbm.connect(app.config["DB_PATH"])
        try:
            if _c.execute("SELECT 1 FROM sqlite_master WHERE name='Company'").fetchone(): dbm.upgrade(_c)
        finally: _c.close()

    def conn():
        if "db" not in g: g.db = dbm.connect(app.config["DB_PATH"])
        return g.db

    @app.teardown_appcontext
    def close(_):
        c = g.pop("db", None)
        if c: c.close()

    def company():
        r = conn().execute("SELECT * FROM Company").fetchone()
        if not r: raise ApiError(503, "Company not initialized. The owner must run 'crc init' on the host.")
        return r

    def business_today():
        if app.config["TODAY"]: return app.config["TODAY"]()
        return datetime.now(zoneinfo.ZoneInfo(company()["TimeZone"])).date()

    # ---------- auth ----------
    def perms_for(role_name):
        rows = conn().execute("""SELECT p.PermissionCode FROM Roles r JOIN RolePermissions rp ON rp.RoleID=r.RoleID
          JOIN Permissions p ON p.PermissionID=rp.PermissionID WHERE r.RoleName=? AND rp.Allowed<>0""", (role_name,)).fetchall()
        return {r[0] for r in rows}

    def current(require_changed=True):
        h = request.headers.get("Authorization", "")
        if not h.startswith("Bearer "): raise ApiError(401, "Sign in required.")
        th = hashlib.sha256(h[7:].encode()).hexdigest()
        r = conn().execute("""SELECT s.ExpiresAt,s.LastSeenAt, u.UserID,u.UserName,u.Role,u.IsActive,u.EmployeeID,u.ForcePasswordChange,(SELECT v.ViewRole FROM SessionViews v WHERE v.TokenHash=s.TokenHash) ViewRole
          FROM Sessions s JOIN Users u ON u.UserID=s.UserID WHERE s.TokenHash=?""", (th,)).fetchone()
        now = utcnow(); idle_limit = (datetime.now(timezone.utc) - timedelta(minutes=IDLE_MINUTES)).strftime("%Y-%m-%d %H:%M:%S")
        if not r or r["ExpiresAt"] < now or not r["IsActive"] or (r["LastSeenAt"] and r["LastSeenAt"] < idle_limit):
            if r: conn().execute("DELETE FROM Sessions WHERE TokenHash=?", (th,))
            raise ApiError(401, "Session expired or access revoked.")
        if not r["LastSeenAt"] or r["LastSeenAt"] < (datetime.now(timezone.utc) - timedelta(seconds=60)).strftime("%Y-%m-%d %H:%M:%S"):
            conn().execute("UPDATE Sessions SET LastSeenAt=? WHERE TokenHash=?", (now, th))
        if require_changed and r["ForcePasswordChange"]: raise ApiError(403, "Password change required.")
        view = r["ViewRole"] if r["Role"] == "Administrator" else None                   # an administrator trying out a role: that role's rights, and nothing can be saved
        if view and request.method != "GET" and request.path not in ("/api/roles/preview", "/api/logout"): raise ApiError(409, f"You are only viewing the app as '{view}'. Nothing is saved. Stop the preview first.")
        return {"id": r["UserID"], "name": r["UserName"], "role": view or r["Role"], "realRole": r["Role"], "view": view, "session": th, "emp": r["EmployeeID"], "perms": perms_for(view or r["Role"])}

    def need(*codes, any_=False):
        def deco(f):
            @wraps(f)
            def w(*a, **k):
                u = current(); g.user = u
                ok = any(c in u["perms"] for c in codes) if any_ else all(c in u["perms"] for c in codes)
                if not ok: raise ApiError(403, "Not permitted.")
                return f(*a, **k)
            return w
        return deco

    def audit(action, table, rid, details=""):
        conn().execute("INSERT INTO AuditLog(UserID,EventDate,ActionType,TableName,RecordID,Details) VALUES(?,?,?,?,?,?)",
                       (g.user["id"] if "user" in g else None, utcnow(), action, table, str(rid), details))

    class Tx:
        """BEGIN IMMEDIATE transaction with idempotency-key replay."""
        def __enter__(self):
            conn().execute("BEGIN IMMEDIATE"); self.key = request.headers.get("Idempotency-Key"); self.replay = None
            if self.key:
                r = conn().execute("SELECT Status,Response FROM IdempotencyKeys WHERE Key=? AND UserID=? AND Route=?",
                                   (self.key, g.user["id"], request.path)).fetchone()
                if r: self.replay = (json.loads(r["Response"]), r["Status"])
            return self
        def done(self, body, status=200):
            if self.key and not self.replay:
                conn().execute("INSERT INTO IdempotencyKeys VALUES(?,?,?,?,?,?)",
                               (self.key, g.user["id"], request.path, status, json.dumps(body), utcnow()))
            return body, status
        def __exit__(self, et, ev, tb):
            conn().execute("ROLLBACK" if et else "COMMIT")
            return False

    def allocate_number(year, kind="project"):
        """Project numbers are YY-NNNN (no gaps except cancelled projects); proposal numbers are PYY-NNNN, a separate sequence."""
        c = conn(); yy = f"{year % 100:02d}"; proposal = kind == "proposal"
        tbl, pre = ("ProposalSequences", "P") if proposal else ("NumberSequences", "")
        c.execute(f"INSERT OR IGNORE INTO {tbl} VALUES(?,0)", (year,))
        s = Path(dbm_settings("ProductionRootPath")) if dbm_settings("ProductionRootPath") and not proposal else None
        a = Path(dbm_settings("RestrictedRootPath")) if dbm_settings("RestrictedRootPath") else None
        while True:
            c.execute(f"UPDATE {tbl} SET LastNumber=LastNumber+1 WHERE Year=?", (year,))
            n = c.execute(f"SELECT LastNumber FROM {tbl} WHERE Year=?", (year,)).fetchone()[0]
            if n > 9999: raise ApiError(409, "Annual number space exhausted.")
            no = f"{pre}{yy}-{n:04d}"
            # never hand out a number whose folder already exists on disk without a DB record
            if any(r and fl.find_by_prefix(r / str(year), no) for r in (s, a)): continue
            return no

    def dbm_settings(field):
        r = conn().execute(f"SELECT {field} FROM DocumentStorageSettings ORDER BY StorageSettingsID LIMIT 1").fetchone()
        return r[0] if r else None

    # ---------- errors ----------
    @app.after_request
    def secure_headers(r):
        r.headers["Content-Security-Policy"] = ("default-src 'self'; script-src 'self'; style-src 'self'; style-src-attr 'unsafe-inline'; "
            "img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'")
        r.headers.setdefault("X-Content-Type-Options", "nosniff"); r.headers["Referrer-Policy"] = "no-referrer"
        r.headers["X-Frame-Options"] = "DENY"; r.headers["Cross-Origin-Resource-Policy"] = "same-origin"
        if request.is_secure:
            try: on = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ForceHSTS'").fetchone()
            except Exception: on = None
            r.headers["Strict-Transport-Security"] = "max-age=31536000" if (on and on[0] == "1") else "max-age=0"   # max-age=0 also makes browsers forget an earlier HSTS
        if request.path.startswith("/api/") or request.path == "/": r.headers["Cache-Control"] = "no-store"
        r.headers["X-App-Version"] = VERSION                                             # an open page that belongs to an older version offers to reload
        return r

    @app.errorhandler(ApiError)
    def api_err(e): return jsonify(error=e.msg, **e.extra), e.status
    @app.errorhandler(fl.FolderConflict)
    def fc(e): return jsonify(error=str(e)), 409
    @app.errorhandler(sqlite3.IntegrityError)
    def ie(e): return jsonify(error=f"Conflicts with existing data: {e}"), 409
    def write_down(e):
        """Keeps the technical details in errors.log next to the database. Never what was typed: it could hold a password."""
        p = data_dir / "errors.log"
        try:
            if p.exists() and p.stat().st_size > 1_000_000: os.replace(p, data_dir / "errors.old.log")
            with open(p, "a", encoding="utf-8") as f: f.write(f"{utcnow()} UTC {VERSION} {request.method} {request.path} {g.user['name'] if 'user' in g else '-'}\n{''.join(traceback.format_exception(e))}\n")
        except OSError: pass

    @app.errorhandler(Exception)
    def unexpected(e):
        from werkzeug.exceptions import HTTPException
        if isinstance(e, HTTPException): return e
        write_down(e); return jsonify(error="The app could not finish this. Check what you typed and try again. If it happens again, tell the administrator: the details are in errors.log on the server."), 500
    @app.errorhandler(sqlite3.OperationalError)
    def oe(e):
        write_down(e)
        if "locked" in str(e).lower() or "busy" in str(e).lower():
            return jsonify(error="Server busy or unavailable; nothing was saved. Retry."), 503
        return jsonify(error=f"Database error (nothing was saved): {e}. Tell the administrator."), 500

    def body():
        d = request.get_json(silent=True)
        if not isinstance(d, dict): raise ApiError(400, "JSON body required.")
        return d

    def req(d, *fields):
        miss = [f for f in fields if d.get(f) in (None, "")]
        if miss: raise ApiError(400, "Required: " + ", ".join(miss))

    def rowd(r): return dict(r) if r else None

    # ---------- info / login ----------
    def app_name():
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='AppName'").fetchone(); return r[0] if r else APP_NAME

    @app.get("/api/info")
    def info():
        r = conn().execute("SELECT CompanyUid,Name,SchemaVersion FROM Company").fetchone()
        return jsonify(initialized=bool(r), company=rowd(r), appName=app_name(), version=VERSION, protocol=1)

    @app.post("/api/login")
    def login():
        d = body(); req(d, "username", "password"); company()
        key = str(d["username"]).strip().lower()[:100]; c = conn()
        la = c.execute("SELECT Fails,LockedUntil FROM LoginAttempts WHERE UserKey=?", (key,)).fetchone()
        if la and la["LockedUntil"] and la["LockedUntil"] > utcnow():
            raise ApiError(429, "Too many failed attempts. Try again in 15 minutes or ask an administrator.")
        u = c.execute("SELECT * FROM Users WHERE UserName=? COLLATE NOCASE", (d["username"],)).fetchone()
        ok = bool(u) and bool(u["IsActive"]) and check_password_hash(u["PasswordHash"], d["password"])
        if not u: check_password_hash("scrypt:32768:8:1$x$" + "0" * 128, d["password"])   # equalize timing
        if not ok:
            fails = (la["Fails"] if la else 0) + 1
            lock = (datetime.now(timezone.utc) + timedelta(minutes=LOCK_MINUTES)).strftime("%Y-%m-%d %H:%M:%S") if fails >= MAX_FAILS else None
            c.execute("INSERT INTO LoginAttempts VALUES(?,?,?) ON CONFLICT(UserKey) DO UPDATE SET Fails=?,LockedUntil=?", (key, fails % MAX_FAILS if lock else fails, lock, fails % MAX_FAILS if lock else fails, lock))
            c.execute("INSERT INTO AuditLog(UserID,EventDate,ActionType,TableName,RecordID,Details) VALUES(?,?,?,?,?,?)",
                      (u["UserID"] if u else None, utcnow(), "LoginLocked" if lock else "LoginFailed", "Users", key, request.remote_addr))
            raise ApiError(401, "Invalid user name or password.")
        c.execute("DELETE FROM LoginAttempts WHERE UserKey=?", (key,))
        tok = secrets.token_urlsafe(32)
        conn().execute("INSERT INTO Sessions VALUES(?,?,?,?,?)", (hashlib.sha256(tok.encode()).hexdigest(), u["UserID"], utcnow(),
                       (datetime.now(timezone.utc) + timedelta(hours=10)).strftime("%Y-%m-%d %H:%M:%S"), utcnow()))
        conn().execute("UPDATE Users SET LastLoginAt=? WHERE UserID=?", (utcnow(), u["UserID"]))
        return jsonify(token=tok, user=u["UserName"], role=u["Role"], mustChangePassword=bool(u["ForcePasswordChange"]),
                       permissions=sorted(perms_for(u["Role"])))

    @app.post("/api/logout")
    def logout():
        h = request.headers.get("Authorization", "")[7:]
        conn().execute("DELETE FROM Sessions WHERE TokenHash=?", (hashlib.sha256(h.encode()).hexdigest(),))
        return jsonify(ok=True)

    @app.post("/api/password")
    def change_password():
        u = current(require_changed=False); d = body(); req(d, "old", "new")
        row = conn().execute("SELECT PasswordHash FROM Users WHERE UserID=?", (u["id"],)).fetchone()
        if not check_password_hash(row[0], d["old"]): raise ApiError(403, "Current password is wrong.")
        if len(d["new"]) < MIN_PASSWORD or d["new"] == d["old"]: raise ApiError(400, f"New password must differ and be at least {MIN_PASSWORD} characters.")
        conn().execute("UPDATE Users SET PasswordHash=?,ForcePasswordChange=0,PasswordChangedDate=? WHERE UserID=?",
                       (generate_password_hash(d["new"]), utcnow(), u["id"]))
        conn().execute("DELETE FROM Sessions WHERE UserID=? AND TokenHash<>?", (u["id"], u["session"]))      # whoever knew the old password is signed out everywhere else
        conn().execute("INSERT INTO UserPasswordAudit(UserID,ActionDate,ActionByUserID,ActionType,Notes) VALUES(?,?,?,?,?)",
                       (u["id"], utcnow(), u["id"], "Change", "self"))
        return jsonify(ok=True)

    @app.get("/api/me")
    def me():
        u = current(); g.user = u; return jsonify(user=u["name"], firstName=(conn().execute("SELECT FirstName FROM Employees WHERE EmployeeID=?", (u["emp"],)).fetchone() or [""])[0], role=u["role"], roleLabel=extras.LABELS.get(u["role"], u["role"]), preview=u["view"], appName=app_name(), disciplines=extras.DISCIPLINES, projectTypes=extras.PROJECT_TYPES, employeeId=u["emp"], timeMethod=(conn().execute("SELECT TimeMethod FROM Employees WHERE EmployeeID=?", (u["emp"],)).fetchone() or ["Report"])[0], permissions=sorted(u["perms"]),
                                      businessDate=business_today().isoformat(), company=company()["Name"],
                       canSelfApprove="TimeApproval.Edit" in u["perms"] and not u["view"] and may_self_approve(look=True), clockUsers=conn().execute("SELECT COUNT(*) FROM Employees WHERE Status='Active' AND TimeMethod='Clock'").fetchone()[0])

    # ---------- visibility helpers ----------
    def sees_all_projects(u): return bool({"Projects.Edit", "Projects.Admin", "TimeApproval.Edit"} & u["perms"])

    def visibility_mode():
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ProjectVisibility'").fetchone()
        return r[0] if r else "All"

    def visible_project(pid, on=None):
        u = g.user
        p = conn().execute("SELECT * FROM Projects WHERE ProjectID=?", (pid,)).fetchone()
        if not p: raise ApiError(404, "Not found.")
        if sees_all_projects(u) or "TimeEntries.UseUnassignedProject" in u["perms"]: return p
        if visibility_mode() == "All" and not p["Restricted"]: return p
        on = on or business_today().isoformat()
        a = conn().execute("""SELECT 1 FROM ProjectAssignments WHERE ProjectID=? AND EmployeeID=?
              AND (AssignmentStart IS NULL OR AssignmentStart<=?) AND (AssignmentEnd IS NULL OR AssignmentEnd>=?)""",
                           (pid, u["emp"], on, on)).fetchone()
        if not a: raise ApiError(404, "Not found.")  # do not leak existence
        return p

    # ---------- clients / contacts ----------
    @app.get("/api/clients")
    @need("Clients.View")
    def clients():
        q = f"%{request.args.get('q','')}%"
        rows = conn().execute("""SELECT *,(SELECT COUNT(*) FROM Contacts k WHERE k.ClientID=Clients.ClientID) ContactCount,
                 (SELECT COUNT(*) FROM Projects j WHERE j.ClientID=Clients.ClientID AND j.Status IN ('Active','On Hold','Pending Authorization')) OpenProjects,
                 (SELECT COUNT(*) FROM Proposals q WHERE q.ClientID=Clients.ClientID) ProposalCount,
                 (SELECT COUNT(*) FROM Projects j WHERE j.ClientID=Clients.ClientID) ProjectCount,
                 (SELECT GROUP_CONCAT(TRIM(COALESCE(k.FirstName,'')||' '||COALESCE(k.LastName,'')||' '||COALESCE(k.Firm,'')||' '||COALESCE(k.Role,'')||' '||COALESCE(k.Email,'')||' '||COALESCE(k.Phone,'')),' | ') FROM Contacts k WHERE k.ClientID=Clients.ClientID) ContactText
                 FROM Clients WHERE CompanyName LIKE ? OR LastName LIKE ? OR FirstName LIKE ? OR Email LIKE ? OR Phone LIKE ?
                 OR EXISTS(SELECT 1 FROM Contacts k WHERE k.ClientID=Clients.ClientID AND (k.FirstName LIKE ? OR k.LastName LIKE ? OR k.Firm LIKE ? OR k.Email LIKE ? OR k.Phone LIKE ?))
                 ORDER BY COALESCE(NULLIF(CompanyName,''),LastName)""", (q,) * 10).fetchall()
        return jsonify([dict(r) for r in rows])

    CONTACT_ROLES = ("Primary", "Owner's rep", "Architect", "Designer", "Engineer", "Contractor", "Developer", "Property manager", "Attorney", "Accounting")

    def clean_role(v):
        v = " ".join(str(v or "").split())
        if len(v) > 40: raise ApiError(400, "Role is too long (40 characters max).")
        return next((r for r in CONTACT_ROLES if r.lower() == v.lower()), v) or None      # "architect" becomes "Architect"; custom roles are kept as typed

    def contact_vals(d):
        last, first, firm = (d.get("LastName") or "").strip(), (d.get("FirstName") or "").strip(), (d.get("Firm") or "").strip()
        if not (last or firm): raise ApiError(400, "A contact needs a last name or a firm.")
        role = clean_role(d.get("Role"))
        return (first or None, last, d.get("Title"), d.get("Email"), fmt_phone(d.get("Phone")), 1 if d.get("IsPrimary") else 0, firm or None, role)

    def add_contact(cid, d):
        v = contact_vals(d)
        if v[5]: conn().execute("UPDATE Contacts SET IsPrimary=0 WHERE ClientID=?", (cid,))
        cur = conn().execute("INSERT INTO Contacts(ClientID,FirstName,LastName,Title,Email,Phone,IsPrimary,Firm,Role) VALUES(?,?,?,?,?,?,?,?,?)", (cid, *v))
        audit("Create", "Contacts", cur.lastrowid); return cur.lastrowid

    @app.post("/api/clients")
    @need("Clients.Edit")
    def client_create():
        d = body()
        if not (d.get("CompanyName") or d.get("LastName")): raise ApiError(400, "Required: CompanyName or LastName")
        kids = [k for k in (d.get("contacts") or []) if any(str(k.get(x) or "").strip() for x in ("FirstName", "LastName", "Firm", "Email", "Phone"))]
        for k in kids: contact_vals(k)                                   # validate before writing anything
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            n = conn().execute("SELECT COALESCE(MAX(ClientID),0)+1 FROM Clients").fetchone()[0]
            cur = conn().execute("""INSERT INTO Clients(ClientNo,ClientType,CompanyName,FirstName,LastName,Email,Phone,Address1,Address2,
               City,State,Zip,Status,Notes,CreatedAt) VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)""",
               (f"C-{n:05d}", d.get("ClientType", "Company"), d.get("CompanyName"), d.get("FirstName"), d.get("LastName"),
                d.get("Email"), fmt_phone(d.get("Phone")), d.get("Address1"), d.get("Address2"), d.get("City"), d.get("State"),
                d.get("Zip"), "Active", d.get("Notes"), utcnow()))
            audit("Create", "Clients", cur.lastrowid)
            for i, k in enumerate(kids):
                add_contact(cur.lastrowid, {**k, "IsPrimary": k.get("IsPrimary") or (i == 0 and not any(x.get("IsPrimary") for x in kids))})
            b, s = tx.done({"ClientID": cur.lastrowid, "ClientNo": f"C-{n:05d}"}, 201)
        return jsonify(b), s

    @app.put("/api/clients/<int:cid>")
    @need("Clients.Edit")
    def client_update(cid):
        d = body(); allowed = ["ClientType", "CompanyName", "FirstName", "LastName", "Email", "Phone", "Address1", "Address2",
                               "City", "State", "Zip", "Status", "Notes"]
        sets = {k: (fmt_phone(d[k]) if k == "Phone" else d[k]) for k in allowed if k in d}
        if not sets: raise ApiError(400, "Nothing to update.")
        with Tx():
            cur = conn().execute(f"UPDATE Clients SET {','.join(k+'=?' for k in sets)} WHERE ClientID=?", (*sets.values(), cid))
            if not cur.rowcount: raise ApiError(404, "Not found.")
            audit("Update", "Clients", cid)
        return jsonify(ok=True)

    @app.delete("/api/clients/<int:cid>")
    @need("Users.Admin")
    def client_delete(cid):
        with Tx():
            if not conn().execute("SELECT 1 FROM Clients WHERE ClientID=?", (cid,)).fetchone(): raise ApiError(404, "Not found.")
            n = conn().execute("SELECT (SELECT COUNT(*) FROM Proposals WHERE ClientID=?)+(SELECT COUNT(*) FROM Projects WHERE ClientID=?)", (cid, cid)).fetchone()[0]
            if n: raise ApiError(409, "This client has history (proposals or projects). Deactivate it instead.")
            conn().execute("DELETE FROM Contacts WHERE ClientID=?", (cid,))
            conn().execute("DELETE FROM Clients WHERE ClientID=?", (cid,)); audit("Delete", "Clients", cid)
        return jsonify(ok=True)

    @app.get("/api/contact-roles")
    @need("Contacts.View")
    def contact_roles():
        used = [r[0] for r in conn().execute("SELECT DISTINCT Role FROM Contacts WHERE Role IS NOT NULL AND Role<>'' ORDER BY Role")]
        return jsonify(list(CONTACT_ROLES) + [r for r in used if r not in CONTACT_ROLES])       # defaults first, then roles your team has typed before

    @app.get("/api/clients/<int:cid>/contacts")
    @need("Contacts.View")
    def contacts(cid):
        return jsonify([dict(r) for r in conn().execute("SELECT * FROM Contacts WHERE ClientID=? ORDER BY IsPrimary DESC,LastName", (cid,))])

    @app.post("/api/clients/<int:cid>/contacts")
    @need("Contacts.Edit")
    def contact_create(cid):
        d = body()
        with Tx():
            if not conn().execute("SELECT 1 FROM Clients WHERE ClientID=?", (cid,)).fetchone(): raise ApiError(404, "Not found.")
            kid = add_contact(cid, d)
        return jsonify(ContactID=kid), 201

    @app.put("/api/contacts/<int:kid>")
    @need("Contacts.Edit")
    def contact_update(kid):
        d = body(); allowed = ["FirstName", "LastName", "Title", "Email", "Phone", "IsPrimary", "Firm", "Role"]
        sets = {k: (fmt_phone(d[k]) if k == "Phone" else (1 if d[k] else 0) if k == "IsPrimary" else d[k]) for k in allowed if k in d}
        if not sets: raise ApiError(400, "Nothing to update.")
        if "Role" in sets: sets["Role"] = clean_role(sets["Role"])
        with Tx():
            row = conn().execute("SELECT ClientID,LastName,Firm FROM Contacts WHERE ContactID=?", (kid,)).fetchone()
            if not row: raise ApiError(404, "Not found.")
            if not (str(sets.get("LastName", row["LastName"]) or "").strip() or str(sets.get("Firm", row["Firm"]) or "").strip()): raise ApiError(400, "A contact needs a last name or a firm.")
            for k in ("Firm", "Role", "FirstName"):
                if k in sets and not (sets[k] or "").strip(): sets[k] = None
            if sets.get("IsPrimary"): conn().execute("UPDATE Contacts SET IsPrimary=0 WHERE ClientID=?", (row[0],))
            conn().execute(f"UPDATE Contacts SET {','.join(k+'=?' for k in sets)} WHERE ContactID=?", (*sets.values(), kid)); audit("Update", "Contacts", kid)
        return jsonify(ok=True)

    @app.delete("/api/contacts/<int:kid>")
    @need("Contacts.Edit")
    def contact_delete(kid):
        with Tx():
            if conn().execute("SELECT 1 FROM ProjectParties WHERE ContactID=? AND EndDate IS NULL", (kid,)).fetchone():
                raise ApiError(409, "This contact is listed on an active project. End that project party first.")
            if not conn().execute("DELETE FROM Contacts WHERE ContactID=?", (kid,)).rowcount: raise ApiError(404, "Not found.")
            audit("Delete", "Contacts", kid)
        return jsonify(ok=True)

    # ---------- proposals ----------
    def provision(number, address, want_project, admin_from=None):
        """Create/reuse folders outside the DB transaction; state is recorded so failures can be retried."""
        prod, adm = dbm_settings("ProductionRootPath"), dbm_settings("RestrictedRootPath")
        year = 2000 + int(re.match(r"[A-Za-z]*(\d{2})-", number).group(1))
        try:
            ap = None
            if admin_from:   # the job keeps ONE Administration folder, the one created for the proposal (named by the P-number)
                src = conn().execute("SELECT AdminPath FROM EngagementFolders WHERE Number=?", (admin_from,)).fetchone()
                if src and src["AdminPath"] and Path(src["AdminPath"]).is_dir():
                    ap = Path(src["AdminPath"])
                    for sub in fl.ADMIN_SUBS: (ap / sub).mkdir(exist_ok=True)
            if ap is None: ap, _ = fl.ensure(Path(adm), year, number, address, fl.ADMIN_SUBS)
            pp = None
            if want_project: pp, _ = fl.ensure(Path(prod), year, number, address, fl.PROJECT_TREE)
            st, det = "Ready", None
        except (fl.FolderConflict, OSError) as e:
            ap = pp = None; st, det = "Failed", str(e)
        conn().execute("""INSERT INTO EngagementFolders VALUES(?,?,?,?,?,?) ON CONFLICT(Number) DO UPDATE SET
            AdminPath=COALESCE(excluded.AdminPath,AdminPath), ProjectPath=COALESCE(excluded.ProjectPath,ProjectPath),
            Status=excluded.Status, Detail=excluded.Detail, UpdatedAt=excluded.UpdatedAt""",
            (number, str(ap) if ap else None, str(pp) if pp else None, st, det, utcnow()))
        return st, det

    def expire_proposals():
        today = business_today().isoformat()
        ids = [r[0] for r in conn().execute("SELECT ProposalID FROM Proposals WHERE Status='Issued' AND ValidUntil IS NOT NULL AND ValidUntil<?", (today,)).fetchall()]
        if not ids: return
        with Tx():
            for pid in ids:
                if conn().execute("UPDATE Proposals SET Status='Expired',ExpiredDate=?,RowVersion=COALESCE(RowVersion,1)+1 WHERE ProposalID=? AND Status='Issued'", (today, pid)).rowcount:
                    conn().execute("INSERT INTO ProposalStatusAudit(ProposalID,ChangedAt,IsAutomatic,OldStatus,NewStatus,ChangedBy,Reason) VALUES(?,?,?,?,?,?,?)",
                                   (pid, utcnow(), 1, "Issued", "Expired", "system", "Valid-until date passed"))

    @app.get("/api/proposals")
    @need("Proposals.View")
    def proposals():
        expire_proposals()
        rows = conn().execute("""SELECT p.*,(SELECT ProjectNo FROM Projects j WHERE j.ProjectID=p.ProjectID) ProjectNo,COALESCE(NULLIF(c.CompanyName,''),c.LastName) ClientName,(SELECT TRIM(COALESCE(k.FirstName,'')||' '||COALESCE(k.LastName,''))||COALESCE(' '||k.Phone,'') FROM Contacts k WHERE k.ClientID=p.ClientID ORDER BY k.IsPrimary DESC,k.ContactID LIMIT 1) ClientContact FROM Proposals p
            LEFT JOIN Clients c ON c.ClientID=p.ClientID ORDER BY p.ProposalID DESC""").fetchall()
        cv = shared.field_values("Proposal"); return jsonify([{**dict(r), "Custom": cv.get(r["ProposalID"], {}), "Agency": prop_restricted(r) if r["Status"] in ("Draft", "Issued", "Expired") else None} for r in rows])

    def discipline(d):
        v = d.get("Discipline") or None
        if v and v not in extras.DISCIPLINES: raise ApiError(400, "Choose the discipline from the list.")
        return v

    def project_type(d):
        v = d.get("ProjectType") or None
        if v and v not in extras.PROJECT_TYPES: raise ApiError(400, "Choose the project type from the list.")
        return v

    @app.post("/api/proposals")
    @need("Proposals.Edit")
    def proposal_create():
        d = body(); req(d, "ClientID", "ProjectSummary", "ProjectLocationText")
        ft = d.get("FeeType", "Fixed")
        if ft not in FEE_TYPES: raise ApiError(400, "FeeType must be Fixed, T&M or NTE (not-to-exceed).")
        try: fee = float(d.get("Fee") or 0); rate = float(d["HourlyRate"]) if d.get("HourlyRate") not in (None, "") else None
        except ValueError: raise ApiError(400, "Fee and hourly rate must be numbers.")
        if fee < 0 or (rate is not None and rate <= 0): raise ApiError(400, "Fee cannot be negative; rate must be positive.")
        if ft == "Fixed" and fee <= 0: raise ApiError(400, "Enter the fixed fee.")
        if ft == "NTE" and fee <= 0: raise ApiError(400, "Enter the not-to-exceed cap.")
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            cl_ = conn().execute("SELECT Status FROM Clients WHERE ClientID=?", (d["ClientID"],)).fetchone()
            if not cl_: raise ApiError(400, "Unknown client.")
            if cl_["Status"] == "Inactive": raise ApiError(409, "This client is inactive. Reactivate it on the Clients tab first.")
            today = business_today(); no = allocate_number(today.year, "proposal")
            cur = conn().execute("""INSERT INTO Proposals(ProposalNo,ClientID,ProposalDate,Fee,Status,Notes,ProjectSummary,ProjectLocationText,
               PropertyOwnerName,DesignCompanyName,CreatedBy,CreatedAt,FeeType,HourlyRate,Discipline,ProjectType,LeadSource,ReferredBy,EstimatedHours) VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)""",
               (no, d["ClientID"], today.isoformat(), fee, "Draft", d.get("Notes"), d["ProjectSummary"], d["ProjectLocationText"],
                d.get("PropertyOwnerName"), d.get("DesignCompanyName"), g.user["id"], utcnow(), ft, rate if ft in ("T&M", "NTE") else None, discipline(d), project_type(d), shared.source(d.get("LeadSource")), (d.get("ReferredBy") or "").strip()[:120] or None, shared.hours(d.get("EstimatedHours"))))
            conn().execute("INSERT INTO ProposalStatusAudit(ProposalID,ChangedAt,IsAutomatic,NewStatus,ChangedBy,Reason) VALUES(?,?,?,?,?,?)",
                           (cur.lastrowid, utcnow(), 0, "Draft", g.user["name"], "Created"))
            conn().execute("INSERT INTO EngagementFolders VALUES(?,?,?,?,?,?)", (no, None, None, "Pending", None, utcnow()))
            shared.save_fields("Proposal", cur.lastrowid, d.get("Custom")); audit("Create", "Proposals", cur.lastrowid, no)
            b, s = tx.done({"ProposalID": cur.lastrowid, "ProposalNo": no}, 201)
        if not tx.replay:
            st, det = provision(no, d["ProjectLocationText"], False)
            conn().execute("UPDATE Proposals SET FolderStatus=? WHERE ProposalNo=?", (st, no)); b["FolderStatus"] = st
        return jsonify(b), s

    def get_prop(pid):
        p = conn().execute("SELECT * FROM Proposals WHERE ProposalID=?", (pid,)).fetchone()
        if not p: raise ApiError(404, "Not found.")
        return p

    def transition(pid, frm, to, extra=None, reason=None):
        extra = extra or {}
        sets = ",".join(f"{k}=?" for k in extra)
        cur = conn().execute(f"UPDATE Proposals SET Status=?,RowVersion=RowVersion+1{','+sets if sets else ''} WHERE ProposalID=? AND Status IN ({','.join('?'*len(frm))})",
                             (to, *extra.values(), pid, *frm))
        if not cur.rowcount: raise ApiError(409, "Proposal changed status; reload and retry.")
        conn().execute("INSERT INTO ProposalStatusAudit(ProposalID,ChangedAt,IsAutomatic,OldStatus,NewStatus,ChangedBy,Reason) VALUES(?,?,?,?,?,?,?)",
                       (pid, utcnow(), 0, frm[0] if len(frm) == 1 else None, to, g.user["name"], reason))

    DEFAULT_CONFLICT_ITEMS = [
        "I do not hold an official review or approval role over this project (for example a city or agency plan review).",
        "Neither the client nor the project is adverse to a current client or active project of this firm.",
        "No owner or employee has a personal or financial interest in the project or property.",
        "I know of no other conflict of interest (employer, agency, prior work on this site)."]

    def restricted_match(*texts):
        """The first restricted agency (Settings) named in any of these texts, or None. 'City of Oakville' also matches an address that ends in Oakville."""
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='RestrictedAgencies'").fetchone(); hay = " " + re.sub(r"[^a-z0-9]+", " ", " ".join(t or "" for t in texts).lower()) + " "
        for a in (r[0] or "").splitlines() if r else []:
            w = re.sub(r"[^a-z0-9]+", " ", re.sub(r"^\s*(city|county|town)\s+of\s+", "", a.lower())).strip()
            if w and f" {w} " in hay: return a.strip()
        return None

    def prop_restricted(p):
        c = conn().execute("SELECT CompanyName,LastName FROM Clients WHERE ClientID=?", (p["ClientID"],)).fetchone()
        return restricted_match(p["ProjectLocationText"], p["ProjectSummary"], *(c or ()))

    def agency_ok(p):
        """A proposal that names a restricted agency needs a cleared conflict screen WITH a written reason, even when the screen is otherwise turned off."""
        a = prop_restricted(p)
        if a and not (p["ConflictCleared"] == 1 and (p["ConflictNote"] or "").strip()): raise ApiError(409, f"This proposal names {a}, which is on your restricted agency list. Open the conflict screen and write why it is allowed, or place it on HOLD.")

    def conflict_items():
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ConflictChecklist'").fetchone()
        try: items = json.loads(r[0]) if r and r[0] else None
        except ValueError: items = None
        return items if isinstance(items, list) and items else DEFAULT_CONFLICT_ITEMS

    def conflict_required():
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='RequireConflict'").fetchone()
        return not (r and str(r[0]) == "0")

    @app.get("/api/settings/conflict-checklist")
    @need("Proposals.View")
    def cl_get(): return jsonify(items=conflict_items(), required=conflict_required())

    @app.post("/api/settings/conflict-required")
    @need("Users.Admin")
    def cl_required():
        on = bool(body().get("required"))
        with Tx():
            conn().execute("INSERT INTO Settings VALUES('RequireConflict',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", ("1" if on else "0",))
            audit("Setting", "Settings", "RequireConflict", "on" if on else "off")
        return jsonify(ok=True, required=on)

    @app.post("/api/settings/conflict-checklist")
    @need("Users.Admin")
    def cl_set():
        items = [str(i).strip() for i in (body().get("items") or []) if str(i).strip()]
        if not 1 <= len(items) <= 12 or any(len(i) > 300 for i in items): raise ApiError(400, "Give 1 to 12 statements, each up to 300 characters.")
        with Tx():
            conn().execute("INSERT INTO Settings VALUES('ConflictChecklist',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (json.dumps(items),))
            audit("Setting", "Settings", "ConflictChecklist", f"{len(items)} items")
        return jsonify(ok=True)

    @app.post("/api/proposals/<int:pid>/conflict")
    @need("Proposals.Edit")
    def conflict(pid):
        d = body()
        if "cleared" not in d: raise ApiError(400, "Required: cleared (true/false).")
        note = (d.get("note") or "").strip()
        with Tx():
            p = get_prop(pid)
            if p["Status"] not in ("Draft", "Issued"): raise ApiError(409, "This proposal is already closed.")
            items = conflict_items(); ans = d.get("answers")
            if d["cleared"]:
                if not (isinstance(ans, list) and len(ans) == len(items) and all(a is True for a in ans)):
                    raise ApiError(400, "Confirm every statement on the checklist to clear this proposal, or place it on HOLD.")
                a = prop_restricted(p)
                if a and len((note or "").strip()) < 10: raise ApiError(400, f"{a} is on your restricted agency list. Write in Notes why this project is allowed (a full reason, at least 10 letters), or place it on HOLD.")
            elif not note: raise ApiError(400, "Say why it is on HOLD.")
            snap = json.dumps([{"item": it, "ok": bool(ans[i]) if isinstance(ans, list) and i < len(ans) else None} for i, it in enumerate(items)])
            conn().execute("UPDATE Proposals SET ConflictCleared=?,ConflictNote=?,ConflictBy=?,ConflictAt=?,ConflictAnswers=? WHERE ProposalID=?",
                           (1 if d["cleared"] else 0, note or None, g.user["name"], utcnow(), snap, pid))
            audit("Conflict", "Proposals", pid, "cleared" if d["cleared"] else "HOLD")
        return jsonify(ok=True)

    @app.post("/api/proposals/<int:pid>/issue")
    @need("Proposals.Edit")
    def issue(pid):
        with Tx():
            p = get_prop(pid)
            if conflict_required() and p["ConflictCleared"] != 1: raise ApiError(409, "Complete the conflict screen (clear) before issuing.")
            agency_ok(p)
            vu = (body().get("ValidUntil") or "").strip()
            if vu:
                try: vud = date.fromisoformat(vu)
                except ValueError: raise ApiError(400, "Valid until must be a date (YYYY-MM-DD).")
                if vud < business_today(): raise ApiError(400, "Valid until cannot be in the past.")
            else:
                r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ProposalValidDays'").fetchone()
                vu = (business_today() + timedelta(days=int(r[0]) if r and str(r[0]).isdigit() else 30)).isoformat()
            fu = body().get("FollowUpDate")
            try: fu = date.fromisoformat(fu).isoformat() if fu else (business_today() + timedelta(days=7)).isoformat() if fu is None else None
            except (TypeError, ValueError): raise ApiError(400, "The follow-up date must look like 2026-12-23.")
            transition(pid, ["Draft", "Expired"], "Issued", {"IssueDate": business_today().isoformat(), "SentBy": g.user["name"], "ValidUntil": vu, "FollowUpDate": fu})
        return jsonify(ok=True)

    @app.post("/api/proposals/<int:pid>/close")
    @need("Users.Admin")
    def proposal_close(pid):
        reason = (body().get("reason") or "").strip()
        if not reason: raise ApiError(400, "A reason is required to close a proposal.")
        with Tx():
            p = get_prop(pid)
            if p["Status"] == "Accepted" or p["ProjectID"]: raise ApiError(409, "An accepted proposal may already govern a project. Use project status instead.")
            transition(pid, ["Draft", "Issued", "Expired"], "Closed", {"ClosedDate": business_today().isoformat(), "ClosedBy": g.user["name"], "ClosedReason": reason}, reason)
            audit("Close", "Proposals", pid, reason)
        return jsonify(ok=True)

    @app.post("/api/proposals/<int:pid>/reopen")
    @need("Users.Admin")
    def proposal_reopen(pid):
        reason = (body().get("reason") or "").strip()
        if not reason: raise ApiError(400, "A reason is required to reopen a proposal.")
        with Tx():
            p = get_prop(pid)
            if p["ProjectID"]: raise ApiError(409, "This proposal already has a project. Reopen the project from Projects > Status instead.")
            transition(pid, ["Rejected", "Closed", "Expired"], "Draft", {"RejectedDate": None, "RejectedBy": None, "RejectedReason": None, "ClosedDate": None, "ClosedBy": None, "ClosedReason": None, "ConflictCleared": 0, "ConflictBy": None}, reason)
            audit("Reopen", "Proposals", pid, reason)
        return jsonify(ok=True)

    @app.post("/api/proposals/<int:pid>/revise")
    @need("Proposals.Edit")
    def proposal_revise(pid):
        """The client changed the scope after the proposal was issued: take it back to Draft so it can be edited and issued again."""
        reason = (body().get("reason") or "").strip()
        if not reason: raise ApiError(400, "Say what changed (for example: client reduced the scope).")
        with Tx():
            p = get_prop(pid)
            if p["ProjectID"]: raise ApiError(409, "This proposal was already accepted. Use a scope change on the project.")
            transition(pid, ["Issued"], "Draft", {"ConflictCleared": p["ConflictCleared"]}, "Revised: " + reason)
            conn().execute("UPDATE Proposals SET Notes=TRIM(COALESCE(Notes,'')||CHAR(10)||?) WHERE ProposalID=?", (f"{business_today().isoformat()} revised: {reason}", pid))
            audit("Revise", "Proposals", pid, reason)
        return jsonify(ok=True)

    @app.post("/api/proposals/<int:pid>/reject")
    @need("Proposals.Edit")
    def reject(pid):
        d = body()
        if not (d.get("reason") or "").strip(): raise ApiError(400, "A reason is required to reject a proposal.")
        if d.get("category") and d["category"] not in office.LOST: raise ApiError(400, "Choose the main reason from the list.")
        with Tx():
            get_prop(pid)
            transition(pid, ["Draft", "Issued"], "Rejected", {"LostCategory": d.get("category") or None, "RejectedDate": business_today().isoformat(), "RejectedBy": g.user["name"], "RejectedReason": d.get("reason")}, d.get("reason"))
        return jsonify(ok=True)

    @app.post("/api/proposals/<int:pid>/accept")
    @need("Proposals.Edit", "Projects.Edit")
    def accept(pid):
        d = request.get_json(silent=True) or {}
        with Tx() as tx:
            p = get_prop(pid)
            if p["ProjectID"]:  # already accepted: idempotent, same project
                return jsonify(ProjectID=p["ProjectID"], ProjectNo=conn().execute("SELECT ProjectNo FROM Projects WHERE ProjectID=?", (p["ProjectID"],)).fetchone()[0], already=True)
            if conflict_required() and p["ConflictCleared"] != 1: raise ApiError(409, "Conflict screen not cleared.")
            agency_ok(p)
            if p["Status"] not in ("Issued", "Draft"): raise ApiError(409, f"Cannot accept a {p['Status']} proposal.")
            # proposals numbered before separate numbering (no "P") keep their number; new ones get the next project number
            pno = p["ProposalNo"] if not p["ProposalNo"].startswith("P") else allocate_number(business_today().year)
            cur = conn().execute("""INSERT INTO Projects(ProjectNo,ClientID,ProjectName,ProjectAddress,Status,ContractAmount,ScopeNotes,CreatedAt,ProposalID,FeeType,HourlyRate,BillingMethod,Discipline,ProjectType,EstimatedHours)
               VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)""", (pno, p["ClientID"], p["ProjectSummary"], p["ProjectLocationText"],
               "Pending Authorization", p["Fee"], p["Scope"], utcnow(), pid, p["FeeType"], p["HourlyRate"], p["FeeType"], p["Discipline"], p["ProjectType"], p["EstimatedHours"]))
            pj = cur.lastrowid
            conn().execute("UPDATE Proposals SET ProjectID=? WHERE ProposalID=?", (pj, pid))
            transition(pid, ["Issued", "Draft"], "Accepted", {"AcceptedDate": business_today().isoformat(), "AcceptedBy": g.user["name"], "AcceptanceNote": d.get("note")})
            audit("Accept", "Proposals", pid, f"{p['ProposalNo']} -> {pno}")
        st, det = provision(pno, p["ProjectLocationText"], True, p["ProposalNo"] if pno != p["ProposalNo"] else None)
        conn().execute("UPDATE Projects SET FolderStatus=? WHERE ProjectID=?", (st, pj))
        row = conn().execute("SELECT ProjectPath,AdminPath FROM EngagementFolders WHERE Number=?", (pno,)).fetchone()
        if st == "Ready":
            conn().execute("""INSERT OR IGNORE INTO ProjectFolderRegistry(ProjectID,ProductionFolderPath,RestrictedFolderPath,FolderStructureVersion,
              ProvisionStatus,CreatedAt,CreatedBy) VALUES(?,?,?,?,?,?,?)""", (pj, row["ProjectPath"], row["AdminPath"], "1", "Ready", utcnow(), g.user["name"]))
        return jsonify(ProjectID=pj, ProjectNo=pno, FolderStatus=st, FolderDetail=det), 201

    @app.post("/api/projects/<int:pj>/authorize")
    @need("Projects.Admin")
    def authorize(pj):
        with Tx():
            p = conn().execute("""SELECT p.ProjectNo FROM Projects p WHERE p.ProjectID=?""", (pj,)).fetchone()
            if not p: raise ApiError(404, "Not found.")
            if not conn().execute("SELECT 1 FROM ProjectDocuments WHERE EngagementNo=? AND Category='Signed Contract' AND Status='Active'", (p["ProjectNo"],)).fetchone():
                raise ApiError(409, "Upload the signed contract first. Below, choose type Signed Contract, drop or choose the file, and click Upload. Then click Authorize work again.")
            cur = conn().execute("""UPDATE Projects SET WorkAuthorized=1,WorkAuthorizedBy=?,WorkAuthorizedAt=?,Status='Active',
                 StartDate=COALESCE(StartDate,?) WHERE ProjectID=? AND WorkAuthorized=0""", (g.user["name"], utcnow(), business_today().isoformat(), pj))
            if cur.rowcount:
                audit("Authorize", "Projects", pj); st = conn().execute("SELECT Stage FROM Projects WHERE ProjectID=?", (pj,)).fetchone()[0]
                if st in (None, "Not started"): shared.auto_stage(pj, "In design")
        return jsonify(ok=True)

    @app.post("/api/folders/reconcile")
    @need("ProjectFolders.Provision")
    def reconcile():
        out = []
        with Tx():
            rows = conn().execute("SELECT Number FROM EngagementFolders WHERE Status<>'Ready'").fetchall()
            live = conn().execute("SELECT f.Number,f.ProjectPath FROM EngagementFolders f JOIN Projects p ON p.ProjectNo=f.Number WHERE f.Status='Ready' AND p.Status NOT IN ('Cancelled','Closed','Completed')").fetchall()
        if Path(dbm_settings("ProductionRootPath")).is_dir() and Path(dbm_settings("RestrictedRootPath")).is_dir():          # an open project that lost a folder; never while the drive is away
            rows += [r for r in live if not r["ProjectPath"] or not all((Path(r["ProjectPath"]) / s).is_dir() for s in fl.PROJECT_TREE)]
        for r in rows:
            n = r["Number"]
            pj = conn().execute("SELECT ProjectID,ProjectAddress,(SELECT ProposalNo FROM Proposals q WHERE q.ProposalID=Projects.ProposalID) PNo FROM Projects WHERE ProjectNo=?", (n,)).fetchone()
            pr = conn().execute("SELECT ProjectLocationText FROM Proposals WHERE ProposalNo=?", (n,)).fetchone()
            st, det = provision(n, (pj["ProjectAddress"] if pj else pr["ProjectLocationText"]), bool(pj), (pj["PNo"] if pj and pj["PNo"] != n else None))
            out.append({"number": n, "status": st, "detail": det})
        return jsonify(out)

    @app.get("/api/projects")
    @need("Projects.View")
    def projects():
        u = g.user
        base = f"""SELECT p.ProjectID,p.TargetDate DueDate,p.ProjectNo,p.ProjectName,p.ProjectAddress,p.Status,p.ClientID,p.FolderStatus,p.WorkAuthorized,
                  p.ContractAmount,p.FeeType,p.HourlyRate,p.Restricted,p.Discipline,p.ProjectType,p.EstimatedHours,{HOURS_USED} HoursUsed,{HOURS_MORE} HoursMore,(SELECT pr.ProposalNo FROM Proposals pr WHERE pr.ProposalID=p.ProposalID) ProposalNo,
                  (SELECT COALESCE(NULLIF(c.CompanyName,''),c.LastName) FROM Clients c WHERE c.ClientID=p.ClientID) ClientName,
                  (SELECT TRIM(COALESCE(k.FirstName,'')||' '||COALESCE(k.LastName,''))||COALESCE(' '||k.Phone,'') FROM Contacts k WHERE k.ClientID=p.ClientID ORDER BY k.IsPrimary DESC,k.ContactID LIMIT 1) ClientContact,
                  CASE WHEN p.FeeType='NTE' AND p.ContractAmount>0 THEN ROUND(100.0*(SELECT COALESCE(SUM(t.Hours*COALESCE(p.HourlyRate,t.BillingRate,{rate_sql('BillableRate')},(SELECT CAST(SettingValue AS REAL) FROM Settings WHERE SettingName='DefaultTMRate'),0)),0) FROM TimeEntries t
                       WHERE t.ProjectID=p.ProjectID AND t.ApprovalStatus IN ('Draft','Pending','Approved'))/p.ContractAmount,0) END CapUsed FROM Projects p"""
        if sees_all_projects(u): rows = conn().execute(base + " ORDER BY p.ProjectNo DESC").fetchall()
        elif visibility_mode() == "All":
            rows = conn().execute(base + """ WHERE p.Restricted=0 OR EXISTS(SELECT 1 FROM ProjectAssignments a WHERE a.ProjectID=p.ProjectID AND a.EmployeeID=?
               AND (a.AssignmentStart IS NULL OR a.AssignmentStart<=?) AND (a.AssignmentEnd IS NULL OR a.AssignmentEnd>=?)) ORDER BY p.ProjectNo DESC""",
               (u["emp"], business_today().isoformat(), business_today().isoformat())).fetchall()
        else:
            rows = conn().execute(base + """ JOIN ProjectAssignments a ON a.ProjectID=p.ProjectID AND a.EmployeeID=?
               AND (a.AssignmentStart IS NULL OR a.AssignmentStart<=?) AND (a.AssignmentEnd IS NULL OR a.AssignmentEnd>=?)
               ORDER BY p.ProjectNo DESC""", (u["emp"], business_today().isoformat(), business_today().isoformat())).fetchall()
        res = [dict(r) for r in rows]
        if "Projects.Admin" not in u["perms"] and "ProjectPlanning.Financial" not in u["perms"]:
            for r in res:
                for k in ("ContractAmount", "HourlyRate", "CapUsed"): r.pop(k, None)      # no fee, rate or cap for people without fee access
        for r in res:
            r["Agency"], why = project_agency(visible_project(r["ProjectID"])) if r["Status"] not in ("Cancelled", "Closed") else (None, None)
            if r["Agency"]: r["AgencyWhy"] = why
        return jsonify(res)

    @app.get("/api/projects/<int:pj>/folders")
    @need("Projects.View")
    def project_folders(pj):
        p = visible_project(pj)
        f = conn().execute("SELECT * FROM EngagementFolders WHERE Number=?", (p["ProjectNo"],)).fetchone()
        d = rowd(f) or {}
        d["ProjectUnc"] = to_unc(d.get("ProjectPath"), "Project"); d["AdminUnc"] = to_unc(d.get("AdminPath"), "Administration")
        if "Documents.RestrictedView" not in g.user["perms"]: d.pop("AdminPath", None); d.pop("AdminUnc", None)
        d.pop("ProjectPath", None) if d.get("ProjectUnc") else None
        if "Documents.RestrictedView" not in g.user["perms"] or d.get("AdminUnc"): d.pop("AdminPath", None)
        return jsonify(d)

    @app.post("/api/projects/<int:pj>/assignments")
    @need("ProjectAssignments.Edit")
    def assign(pj):
        d = body(); req(d, "EmployeeID")
        with Tx():
            if not conn().execute("SELECT 1 FROM Projects WHERE ProjectID=?", (pj,)).fetchone(): raise ApiError(404, "Not found.")
            cur = conn().execute("INSERT INTO ProjectAssignments(ProjectID,EmployeeID,AssignmentStart,AssignmentEnd,Billable,Role,Notes) VALUES(?,?,?,?,?,?,?)",
                (pj, d["EmployeeID"], d.get("AssignmentStart"), d.get("AssignmentEnd"), d.get("Billable", 1), d.get("Role"), d.get("Notes")))
            audit("Assign", "ProjectAssignments", cur.lastrowid)
        return jsonify(ProjectAssignmentID=cur.lastrowid), 201

    # ---------- employees / users ----------
    @app.get("/api/employees")
    @need("Employees.View", "Users.View", "Projects.Edit", any_=True)
    def employees():
        if not {"Employees.View", "Users.View"} & g.user["perms"]:                       # someone who builds project teams needs names, not personal details
            return jsonify([dict(r) for r in conn().execute("SELECT EmployeeID,EmployeeNo,FirstName,LastName,JobTitle,Status FROM Employees ORDER BY LastName")])
        cols = "EmployeeID,EmployeeNo,FirstName,LastName,JobTitle,Email,Phone,Status,LicenseType,LicenseNo,LicenseExpiration,TimeMethod,Exempt,SelfApprove,WeeklyHours"; day_ = f"'{business_today().isoformat()}'"
        if "Employees.Admin" in g.user["perms"]: cols += f",HireDate,VacationHoursYear,SickHoursYear,{rate_sql('BillableRate', 'Employees.EmployeeID', day_)} BillableRate,{rate_sql('CostRate', 'Employees.EmployeeID', day_)} CostRate"
        return jsonify([dict(r) for r in conn().execute(f"SELECT {cols} FROM Employees ORDER BY LastName")])

    @app.post("/api/employees")
    @need("Employees.Edit", "Users.Edit")
    def employee_create():
        d = body(); req(d, "FirstName", "LastName", "UserName", "Role")
        if not conn().execute("SELECT 1 FROM Roles WHERE RoleName=?", (d["Role"],)).fetchone(): raise ApiError(400, "Unknown role.")
        if d["Role"] == "Administrator" and "Users.Admin" not in g.user["perms"]: raise ApiError(403, "Not permitted.")
        temp = secrets.token_urlsafe(12)
        exempt = 0 if d.get("exempt") is False else 1
        adm = "Employees.Admin" in g.user["perms"]
        extra_f = ["LicenseType", "LicenseNo", "LicenseExpiration"] + (["VacationHoursYear", "SickHoursYear"] if adm else [])
        clean_emp(d, extra_f + (["HireDate", "BillableRate", "CostRate"] if adm else []))   # validate before writing anything
        with Tx():
            n = conn().execute("SELECT COALESCE(MAX(EmployeeID),0)+1 FROM Employees").fetchone()[0]
            cur = conn().execute("""INSERT INTO Employees(EmployeeNo,FirstName,LastName,JobTitle,Email,Phone,HireDate,Status,BillableRate,CostRate,Exempt,TimeMethod)
                VALUES(?,?,?,?,?,?,?,?,?,?,?,?)""", (f"E-{n:04d}", d["FirstName"], d["LastName"], d.get("JobTitle"), d.get("Email"),
                fmt_phone(d.get("Phone")), (d.get("HireDate") or None) if adm else None, "Active", (d.get("BillableRate") or None) if adm else None, (d.get("CostRate") or None) if adm else None, exempt, "Report" if exempt else "Card"))
            xs, xv = clean_emp(d, extra_f)
            if xs: conn().execute(f"UPDATE Employees SET {','.join(xs)} WHERE EmployeeID=?", xv + [cur.lastrowid])
            uc = conn().execute("INSERT INTO Users(EmployeeID,UserName,PasswordHash,Role,IsActive,ForcePasswordChange,PasswordChangedDate) VALUES(?,?,?,?,1,1,?)",
                (cur.lastrowid, d["UserName"], generate_password_hash(temp), d["Role"], utcnow()))
            conn().execute("INSERT INTO UserPasswordAudit(UserID,ActionDate,ActionByUserID,ActionType,Notes) VALUES(?,?,?,?,?)",
                           (uc.lastrowid, utcnow(), g.user["id"], "Create", "temporary password issued"))
            audit("Create", "Employees", cur.lastrowid)
        return jsonify(EmployeeID=cur.lastrowid, UserID=uc.lastrowid, temporaryPassword=temp), 201

    def last_admin(uid):
        """True if uid is the only active Administrator (so it must not be demoted or deactivated)."""
        c = conn(); me = c.execute("SELECT Role,IsActive FROM Users WHERE UserID=?", (uid,)).fetchone()
        if not me or me["Role"] != "Administrator" or not me["IsActive"]: return False
        return c.execute("SELECT COUNT(*) FROM Users WHERE Role='Administrator' AND IsActive=1 AND UserID<>?", (uid,)).fetchone()[0] == 0

    @app.get("/api/users")
    @need("Users.View")
    def users_list():
        rows = conn().execute("""SELECT u.UserID,u.EmployeeID,u.UserName,u.Role,u.IsActive,u.LastLoginAt,u.ForcePasswordChange,e.FirstName,e.LastName,
                                 (SELECT 1 FROM LoginAttempts l WHERE l.UserKey=LOWER(u.UserName) AND l.LockedUntil>?) Locked
                                 FROM Users u LEFT JOIN Employees e ON e.EmployeeID=u.EmployeeID ORDER BY e.LastName,u.UserName""", (utcnow(),)).fetchall()
        return jsonify([dict(r) for r in rows])

    @app.post("/api/users/<int:uid>/username")
    @need("Users.Admin")
    def rename_user(uid):
        name = (body().get("userName") or "").strip()
        if not re.fullmatch(r"[A-Za-z0-9._@-]{3,64}", name): raise ApiError(400, "User name must be 3-64 characters: letters, numbers, . _ @ -")
        with Tx():
            old = conn().execute("SELECT UserName FROM Users WHERE UserID=?", (uid,)).fetchone()
            if not old: raise ApiError(404, "Not found.")
            if conn().execute("SELECT 1 FROM Users WHERE lower(UserName)=lower(?) AND UserID<>?", (name, uid)).fetchone(): raise ApiError(409, "That user name is already taken.")
            conn().execute("UPDATE Users SET UserName=? WHERE UserID=?", (name, uid))
            if uid != g.user["id"]: conn().execute("DELETE FROM Sessions WHERE UserID=?", (uid,))
            audit("Rename", "Users", uid, f"{old[0]} -> {name}")
        return jsonify(ok=True)

    @app.post("/api/users/<int:uid>/activate")
    @need("Users.Edit")
    def activate(uid):
        with Tx():
            if not conn().execute("UPDATE Users SET IsActive=1 WHERE UserID=?", (uid,)).rowcount: raise ApiError(404, "Not found.")
            conn().execute("UPDATE Employees SET Status='Active',EndDate=NULL WHERE EmployeeID=(SELECT EmployeeID FROM Users WHERE UserID=?)", (uid,))
            audit("Activate", "Users", uid)
        return jsonify(ok=True)

    @app.post("/api/users/<int:uid>/deactivate")
    @need("Users.Edit")
    def deactivate(uid):
        last = (body().get("lastDay") or business_today().isoformat()).strip()
        try: assert date.fromisoformat(last) <= business_today()
        except (ValueError, AssertionError): raise ApiError(400, "Last day worked must be a date like 2026-12-23, not in the future.")
        with Tx():
            if uid == g.user["id"]: raise ApiError(409, "You cannot deactivate yourself.")
            if last_admin(uid): raise ApiError(409, "This is the only active Administrator.")
            cur = conn().execute("UPDATE Users SET IsActive=0 WHERE UserID=?", (uid,))
            if not cur.rowcount: raise ApiError(404, "Not found.")
            conn().execute("DELETE FROM Sessions WHERE UserID=?", (uid,)); audit("Deactivate", "Users", uid)
            conn().execute("UPDATE Employees SET Status='Inactive',EndDate=? WHERE EmployeeID=(SELECT EmployeeID FROM Users WHERE UserID=?)", (last, uid))   # also leaves approval and assignment lists
        return jsonify(ok=True)

    @app.delete("/api/employees/<int:eid>")
    @need("Users.Admin")
    def employee_delete(eid):
        raise ApiError(405, "Staff are never deleted: their time, expense and approval history must stay for audits. Use Deactivate instead.")
        with Tx():
            if not conn().execute("SELECT 1 FROM Employees WHERE EmployeeID=?", (eid,)).fetchone(): raise ApiError(404, "Not found.")
            if eid == g.user["emp"]: raise ApiError(409, "You cannot delete yourself.")
            u = conn().execute("SELECT UserID FROM Users WHERE EmployeeID=?", (eid,)).fetchone()
            if u and last_admin(u["UserID"]): raise ApiError(409, "This is the only active Administrator.")
            used = 0
            for (tbl_,) in conn().execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT IN ('Employees','Users')").fetchall():
                for col in [r[1] for r in conn().execute(f'PRAGMA table_info("{tbl_}")') if r[1].lower().endswith("employeeid")]:
                    used += conn().execute(f'SELECT COUNT(*) FROM "{tbl_}" WHERE "{col}"=?', (eid,)).fetchone()[0]
            if used: raise ApiError(409, "This person has history (time, expenses, assignments or reviews). Deactivate them instead.")
            if u:
                for t_, c_ in (("Sessions", "UserID"), ("UserPasswordAudit", "UserID"), ("Users", "UserID")): conn().execute(f"DELETE FROM {t_} WHERE {c_}=?", (u["UserID"],))
            conn().execute("DELETE FROM Employees WHERE EmployeeID=?", (eid,)); audit("Delete", "Employees", eid)
        return jsonify(ok=True)

    @app.post("/api/users/<int:uid>/reset-password")
    @need("Users.ResetPassword")
    def reset_pw(uid):
        temp = secrets.token_urlsafe(12)
        with Tx():
            cur = conn().execute("UPDATE Users SET PasswordHash=?,ForcePasswordChange=1 WHERE UserID=?", (generate_password_hash(temp), uid))
            if not cur.rowcount: raise ApiError(404, "Not found.")
            conn().execute("DELETE FROM Sessions WHERE UserID=?", (uid,))
            conn().execute("DELETE FROM LoginAttempts WHERE UserKey=(SELECT LOWER(UserName) FROM Users WHERE UserID=?)", (uid,))   # a reset also lifts a lockout
            conn().execute("INSERT INTO UserPasswordAudit(UserID,ActionDate,ActionByUserID,ActionType,Notes) VALUES(?,?,?,?,?)", (uid, utcnow(), g.user["id"], "Reset", ""))
        return jsonify(temporaryPassword=temp)

    @app.post("/api/users/<int:uid>/unlock")
    @need("Users.ResetPassword")
    def unlock_user(uid):
        with Tx():
            u = conn().execute("SELECT UserName FROM Users WHERE UserID=?", (uid,)).fetchone()
            if not u: raise ApiError(404, "Not found.")
            conn().execute("DELETE FROM LoginAttempts WHERE UserKey=?", (u["UserName"].lower(),))
            audit("Unlock", "Users", uid)
        return jsonify(ok=True)

    @app.post("/api/users/<int:uid>/role")
    @need("Users.Admin")
    def set_role(uid):
        d = body(); req(d, "Role")
        with Tx():
            if not conn().execute("SELECT 1 FROM Roles WHERE RoleName=?", (d["Role"],)).fetchone(): raise ApiError(400, "Unknown role.")
            if d["Role"] != "Administrator" and last_admin(uid): raise ApiError(409, "This is the only active Administrator. Create another one first.")
            cur = conn().execute("UPDATE Users SET Role=? WHERE UserID=?", (d["Role"], uid))
            if not cur.rowcount: raise ApiError(404, "Not found.")
            audit("Role", "Users", uid, d["Role"])
        return jsonify(ok=True)


    # ---------- clock in/out: optional per employee (non-exempt staff are always on Clock) ----------
    def emp_row(eid):
        r = conn().execute("SELECT * FROM Employees WHERE EmployeeID=?", (eid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        return r

    @app.post("/api/employees/<int:eid>/time-method")
    @need("Employees.Admin")
    def set_time_method(eid):
        d = body(); exempt = 0 if d.get("exempt") is False or d.get("exempt") == 0 else 1
        method = d.get("method", "Card" if not exempt else "Report")
        if method not in ("Report", "Clock", "None", "Card"): raise ApiError(400, "method must be Report, Card, Clock or None.")
        if not exempt and method not in ("Card", "Clock"): raise ApiError(409, "Non-exempt (overtime-eligible) employees must record start, end and lunch times (time card).")
        if exempt and method == "Card": raise ApiError(409, "A time card is for non-exempt employees. Exempt employees report weekly hours.")
        with Tx():
            emp_row(eid)
            old = emp_row(eid)
            since = old["ClockSince"]
            if method in ("Clock", "Card") and old["TimeMethod"] != method: since = business_today().isoformat()   # earlier weeks were reported or recorded another way
            if method not in ("Clock", "Card"): since = None
            conn().execute("UPDATE Employees SET Exempt=?,TimeMethod=?,ClockSince=? WHERE EmployeeID=?", (exempt, method, since, eid))
            audit("TimeMethod", "Employees", eid, f"exempt={exempt} method={method}")
        return jsonify(ok=True)

    @app.post("/api/employees/<int:eid>/self-approve")
    @need("Employees.Admin")
    def set_self_approve(eid):
        v = 1 if body().get("value") else 0
        with Tx():
            emp_row(eid)
            conn().execute("UPDATE Employees SET SelfApprove=? WHERE EmployeeID=?", (v, eid)); audit("SelfApproveFlag", "Employees", eid, f"value={v}")
        return jsonify(ok=True)

    def local_date(ts):
        tz = zoneinfo.ZoneInfo(company()["TimeZone"])
        return datetime.strptime(ts, "%Y-%m-%d %H:%M:%S").replace(tzinfo=timezone.utc).astimezone(tz).date().isoformat()

    def clocked_hours(eid, day):
        tot = 0.0
        for r in conn().execute("SELECT ClockIn,ClockOut FROM AttendanceSessions WHERE EmployeeID=?", (eid,)):
            if local_date(r["ClockIn"]) != day: continue
            end = r["ClockOut"] or utcnow()
            tot += (datetime.strptime(end, "%Y-%m-%d %H:%M:%S") - datetime.strptime(r["ClockIn"], "%Y-%m-%d %H:%M:%S")).total_seconds() / 3600
        return tot

    @app.post("/api/attendance/clock-in")
    @need("Attendance.Clock")
    def clock_in():
        with Tx():
            e = emp_row(g.user["emp"])
            if e["TimeMethod"] != "Clock": raise ApiError(409, "Your profile uses reported time, not clock in/out.")
            cur = conn().execute("INSERT INTO AttendanceSessions(EmployeeID,ClockIn,ClockInUserID,CreatedAt,Adjusted) VALUES(?,?,?,?,0)", (e["EmployeeID"], utcnow(), g.user["id"], utcnow()))
        return jsonify(AttendanceID=cur.lastrowid), 201

    @app.post("/api/attendance/clock-out")
    @need("Attendance.Clock")
    def clock_out():
        with Tx():
            cur = conn().execute("UPDATE AttendanceSessions SET ClockOut=?,ClockOutUserID=?,ModifiedAt=? WHERE EmployeeID=? AND ClockOut IS NULL", (utcnow(), g.user["id"], utcnow(), g.user["emp"]))
            if not cur.rowcount: raise ApiError(409, "You are not clocked in.")
        return jsonify(ok=True)

    @app.get("/api/attendance")
    @need("Attendance.ViewOwn")
    def attendance_list():
        u = g.user; q = "SELECT a.*,e.LastName||', '||e.FirstName Employee FROM AttendanceSessions a JOIN Employees e ON e.EmployeeID=a.EmployeeID"
        if "Attendance.Manage" in u["perms"] and request.args.get("all"): rows = conn().execute(q + " ORDER BY a.ClockIn DESC LIMIT 500").fetchall()
        else: rows = conn().execute(q + " WHERE a.EmployeeID=? ORDER BY a.ClockIn DESC LIMIT 200", (u["emp"],)).fetchall()
        return jsonify([dict(r) for r in rows])

    @app.post("/api/attendance/<int:aid>/correct")
    @need("Attendance.Manage")
    def attendance_correct(aid):
        d = body(); req(d, "reason")
        with Tx():
            r = conn().execute("SELECT * FROM AttendanceSessions WHERE AttendanceID=?", (aid,)).fetchone()
            if not r: raise ApiError(404, "Not found.")
            if r["EmployeeID"] == g.user["emp"]: raise ApiError(403, "Another manager must correct your own attendance.")
            cin, cout = d.get("ClockIn", r["ClockIn"]), d.get("ClockOut", r["ClockOut"])
            try:
                a1 = datetime.strptime(cin, "%Y-%m-%d %H:%M:%S")
                if cout and datetime.strptime(cout, "%Y-%m-%d %H:%M:%S") <= a1: raise ValueError
            except (ValueError, TypeError): raise ApiError(400, "Times must be UTC 'YYYY-MM-DD HH:MM:SS' and clock-out after clock-in.")
            conn().execute("UPDATE AttendanceSessions SET ClockIn=?,ClockOut=?,Adjusted=1,AdjustedByUserID=?,AdjustmentReason=?,ModifiedAt=? WHERE AttendanceID=?", (cin, cout, g.user["id"], d["reason"], utcnow(), aid))
            conn().execute("INSERT INTO AttendanceAudit(AttendanceID,EmployeeID,ActionType,OldClockIn,NewClockIn,OldClockOut,NewClockOut,Reason,ChangedByUserID,ChangedAt) VALUES(?,?,?,?,?,?,?,?,?,?)",
                           (aid, r["EmployeeID"], "Correct", r["ClockIn"], cin, r["ClockOut"], cout, d["reason"], g.user["id"], utcnow()))
        return jsonify(ok=True)

    # ---------- time ----------
    @app.get("/api/lookups")
    def lookups():
        current()
        return jsonify({t: [dict(r) for r in conn().execute(f"SELECT * FROM {t} WHERE IsActive=1 ORDER BY SortOrder")]
                        for t in ("Activities", "TaskTypes", "ExpenseCategories", "AdditionalServiceTypes", "QAReviewTypes")})

    @app.get("/api/time")
    @need("TimeEntries.View")
    def time_list():
        u = g.user; q = "SELECT t.*,p.ProjectNo,e.LastName||', '||e.FirstName Employee FROM TimeEntries t LEFT JOIN Projects p ON p.ProjectID=t.ProjectID JOIN Employees e ON e.EmployeeID=t.EmployeeID"
        a, w = [], []
        if "TimeApproval.View" not in u["perms"] and "TimeEntries.Admin" not in u["perms"]:
            w.append("t.EmployeeID=?"); a.append(u["emp"])
        elif request.args.get("employee"): w.append("t.EmployeeID=?"); a.append(request.args["employee"])
        if request.args.get("status"): w.append("t.ApprovalStatus=?"); a.append(request.args["status"])
        if request.args.get("from"): w.append("t.WorkDate>=?"); a.append(request.args["from"])
        if request.args.get("to"): w.append("t.WorkDate<=?"); a.append(request.args["to"])
        rows = conn().execute(q + (" WHERE " + " AND ".join(w) if w else "") + " ORDER BY t.WorkDate DESC,t.TimeEntryID DESC LIMIT 1000", a).fetchall()
        res = [dict(r) for r in rows]
        if "Invoices.View" not in u["perms"] and "ProjectProfitability.View" not in u["perms"]:
            for r in res: r.pop("BillingRate", None)
        return jsonify(res)

    @app.post("/api/time")
    @need("TimeEntries.Edit")
    def time_create():
        d = body(); req(d, "WorkDate", "Hours")
        try:
            hours = float(d["Hours"]); wd = date.fromisoformat(d["WorkDate"])
        except ValueError: raise ApiError(400, "Invalid date or hours.")
        if not (0 < hours <= 24): raise ApiError(400, "Hours must be between 0 and 24.")
        if wd > business_today() + timedelta(days=1): raise ApiError(400, "Work date cannot be in the future.")
        emp = d.get("EmployeeID") or g.user["emp"]
        if emp != g.user["emp"] and "TimeEntries.EnterForOthers" not in g.user["perms"]: raise ApiError(403, "Not permitted to enter time for others.")
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            emp_row(emp); mon = wd - timedelta(days=wd.weekday()); wr = conn().execute("SELECT Status FROM WeekReviews WHERE WeekStart=? AND EmployeeID=?", (mon.isoformat(), emp)).fetchone()
            if wr and wr["Status"] in ("Submitted", "Approved"): raise ApiError(409, f"This week is {wr['Status'].lower()} and locked.")
            pid = d.get("ProjectID")
            if pid:
                p = visible_project(pid, d["WorkDate"])
                if p["Status"] not in ("Active",) and "TimeEntries.Admin" not in g.user["perms"]:
                    raise ApiError(409, "Project is not authorized for work.")
            elif not d.get("Activity"): raise ApiError(400, "Choose a project or an office activity.")
            cur = conn().execute("""INSERT INTO TimeEntries(EmployeeID,ProjectID,WorkDate,Hours,Activity,Notes,Approved,TaskID,ApprovalRequired,
               ApprovalStatus,SubmittedDate,CreatedByUserID) VALUES(?,?,?,?,?,?,0,?,1,'Draft',?,?)""",
               (emp, pid, d["WorkDate"], hours, d.get("Activity"), d.get("Notes"), d.get("TaskID"), None, g.user["id"]))
            audit("Create", "TimeEntries", cur.lastrowid)
            b, s = tx.done({"TimeEntryID": cur.lastrowid}, 201)
        return jsonify(b), s

    @app.post("/api/time/<int:tid>/decision")
    @need("TimeApproval.Edit")
    def time_decision(tid):
        d = body(); dec = d.get("decision")
        if dec not in ("Approved", "Rejected"): raise ApiError(400, "decision must be Approved or Rejected.")
        if dec == "Rejected" and not d.get("notes"): raise ApiError(400, "A reason is required to reject.")
        with Tx():
            t = conn().execute("SELECT * FROM TimeEntries WHERE TimeEntryID=?", (tid,)).fetchone()
            if not t: raise ApiError(404, "Not found.")
            if t["EmployeeID"] == g.user["emp"] and not may_self_approve():
                raise ApiError(403, "You cannot approve your own time.")
            if "RowVersion" in d and d["RowVersion"] != t["RowVersion"]: raise ApiError(409, "Entry changed; reload.")
            billable = 1 if d.get("billable", t["Billable"] if t["Billable"] is not None else 1) else 0
            rate = None
            if billable:
                rate = emp_rate(t["EmployeeID"], t["WorkDate"])
            cur = conn().execute("""UPDATE TimeEntries SET ApprovalStatus=?,Approved=?,ApprovedByEmployeeID=?,ApprovalDate=?,ApprovalNotes=?,
                Billable=?,BillingRate=?,RowVersion=RowVersion+1 WHERE TimeEntryID=? AND ApprovalStatus='Pending'""",
                (dec, 1 if dec == "Approved" else 0, g.user["emp"], utcnow(), d.get("notes"), billable, rate, tid))
            if not cur.rowcount: raise ApiError(409, "Already decided by someone else.")
            conn().execute("""INSERT INTO TimeApprovalAudit(TimeEntryID,ActionDate,ActionByUserID,ActionByEmployeeID,ActionType,PreviousStatus,NewStatus,Notes)
               VALUES(?,?,?,?,?,?,?,?)""", (tid, utcnow(), g.user["id"], g.user["emp"], dec, "Pending", dec, d.get("notes")))
        return jsonify(ok=True)


    # ---------- weekly timesheet: enter a week, submit the week, manager approves the week ----------
    def may_self_approve(code="TimeApproval.Edit", look=False):
        """Documented exception (also covers the Access SelfApprove permission): allowed only while no OTHER active user holds approval authority. Always audited."""
        p = g.user["perms"]
        if code not in p: return False
        mine = conn().execute("SELECT SelfApprove FROM Employees WHERE EmployeeID=?", (g.user["emp"],)).fetchone()
        if mine and mine[0]:
            if not look: audit("SelfApprovalOwner", code, g.user["id"], "owner flag")
            return True
        others = conn().execute("""SELECT 1 FROM Users u JOIN Roles r ON r.RoleName=u.Role JOIN RolePermissions rp ON rp.RoleID=r.RoleID JOIN Permissions pm ON pm.PermissionID=rp.PermissionID
            WHERE u.IsActive=1 AND u.UserID<>? AND pm.PermissionCode=? AND rp.Allowed<>0 LIMIT 1""", (g.user["id"], code)).fetchone()
        if others: return False
        if not look: audit("SelfApprovalException", code, g.user["id"], "no other eligible reviewer")
        return True

    def week_bounds(day):
        try: dd = date.fromisoformat(day)
        except (TypeError, ValueError): raise ApiError(400, "week must be a date YYYY-MM-DD.")
        mon = dd - timedelta(days=dd.weekday()); return mon, mon + timedelta(days=6)

    def target_emp(d):
        emp = d.get("employee") or g.user["emp"]
        if int(emp) != g.user["emp"] and "TimeEntries.EnterForOthers" not in g.user["perms"]: raise ApiError(403, "Not permitted.")
        return int(emp)

    def hhmm(v, what):
        try: h, m = str(v).split(":"); h, m = int(h), int(m); assert 0 <= h < 24 and 0 <= m < 60
        except (ValueError, AssertionError): raise ApiError(400, f"{what} must be a time like 08:00.")
        return h * 60 + m

    def card_hours(r):
        return round(((hhmm(r["EndTime"], "End") - hhmm(r["StartTime"], "Start")) - r["LunchMin"]) / 60, 2)

    def cards_for(emp, a, b):
        return {r["WorkDate"]: {"start": r["StartTime"], "end": r["EndTime"], "lunch": r["LunchMin"], "hours": card_hours(r)}
                for r in conn().execute("SELECT * FROM TimeCards WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ?", (emp, a, b))}

    @app.get("/api/timesheet")
    @need("TimeEntries.View")
    def ts_get():
        mon, sun = week_bounds(request.args.get("week") or business_today().isoformat())
        emp = int(request.args.get("employee") or g.user["emp"])
        if emp != g.user["emp"] and "TimeApproval.View" not in g.user["perms"]: raise ApiError(403, "Not permitted.")
        rows = conn().execute("""SELECT t.TimeEntryID,t.ProjectID,t.Activity,t.WorkDate,t.Hours,t.ApprovalStatus,t.Notes,p.ProjectNo,p.FeeType FROM TimeEntries t
              LEFT JOIN Projects p ON p.ProjectID=t.ProjectID WHERE t.EmployeeID=? AND t.WorkDate BETWEEN ? AND ? AND t.ApprovalStatus<>'Rejected' ORDER BY p.ProjectNo,t.Activity""", (emp, mon.isoformat(), sun.isoformat())).fetchall()
        wr = conn().execute("SELECT * FROM WeekReviews WHERE WeekStart=? AND EmployeeID=?", (mon.isoformat(), emp)).fetchone()
        leave = conn().execute("SELECT StartDate,EndDate,LeaveType,HoursPerDay FROM TimeOff WHERE EmployeeID=? AND Status='Approved' AND StartDate<=? AND EndDate>=?", (emp, sun.isoformat(), mon.isoformat())).fetchall()
        clocked = {(mon + timedelta(days=i)).isoformat(): round(clocked_hours(emp, (mon + timedelta(days=i)).isoformat()), 2) for i in range(7)} if emp_row(emp)["TimeMethod"] == "Clock" else None
        er = emp_row(emp); cards = cards_for(emp, mon.isoformat(), sun.isoformat()) if er["TimeMethod"] == "Card" else None
        ot = meal = None
        if cards is not None:
            meal = [dd for dd, cv in sorted(cards.items()) if cv["hours"] > 6 and cv["lunch"] < 30]
            rule = overtime_rule()
            if not er["Exempt"] and rule != "None":
                dh = [round(cards[(mon + timedelta(days=i)).isoformat()]["hours"], 2) if (mon + timedelta(days=i)).isoformat() in cards else 0.0 for i in range(7)]
                r_, o_, d_ = split_week(dh, rule); ot = {"regular": r_, "ot": o_, "dt": d_, "rule": rule}
        return jsonify(week=mon.isoformat(), employee=emp, status=(wr["Status"] if wr else "Open"), reviewNotes=(wr["Notes"] if wr else None),
                       entries=[dict(r) for r in rows], leave=[dict(r) for r in leave], clocked=clocked, cards=cards, overtime=ot, mealMissing=meal)

    @app.put("/api/timesheet")
    @need("TimeEntries.Edit")
    def ts_put():
        d = body(); mon, sun = week_bounds(d.get("week")); emp = target_emp(d)
        if emp_row(emp)["TimeMethod"] == "None": raise ApiError(409, "This employee is set to not record time.")
        cells = d.get("cells")
        if not isinstance(cells, list) or len(cells) > 400: raise ApiError(400, "cells must be a list (max 400).")
        cards = d.get("cards") or []
        if cards and emp_row(emp)["TimeMethod"] != "Card": raise ApiError(409, "This employee does not use a time card.")
        with Tx():
            wr = conn().execute("SELECT Status FROM WeekReviews WHERE WeekStart=? AND EmployeeID=?", (mon.isoformat(), emp)).fetchone()
            if wr and wr["Status"] in ("Submitted", "Approved"): raise ApiError(409, f"This week is {wr['Status'].lower()} and locked.")
            for c in cards:
                try: day = date.fromisoformat(c["date"])
                except (KeyError, ValueError, TypeError): raise ApiError(400, "Each time card needs a valid date.")
                if not (mon <= day <= sun): raise ApiError(400, "Time card date outside the week.")
                st, en = (c.get("start") or "").strip(), (c.get("end") or "").strip()
                if not st and not en:
                    conn().execute("DELETE FROM TimeCards WHERE EmployeeID=? AND WorkDate=?", (emp, day.isoformat())); continue
                if day > business_today() + timedelta(days=1): raise ApiError(400, "Work date cannot be in the future.")
                if not st or not en: raise ApiError(400, f"{day.isoformat()}: enter both a start and an end time.")
                try: lunch = int(c.get("lunch") or 0)
                except (ValueError, TypeError): raise ApiError(400, "Lunch must be whole minutes.")
                if not 0 <= lunch <= 480: raise ApiError(400, "Lunch must be between 0 and 480 minutes.")
                row = {"StartTime": st, "EndTime": en, "LunchMin": lunch}
                if hhmm(en, "End") <= hhmm(st, "Start"): raise ApiError(400, f"{day.isoformat()}: end time must be after the start time (one card per calendar day).")
                if card_hours(row) <= 0: raise ApiError(400, f"{day.isoformat()}: lunch is longer than the time worked.")
                conn().execute("INSERT INTO TimeCards(EmployeeID,WorkDate,StartTime,EndTime,LunchMin) VALUES(?,?,?,?,?) ON CONFLICT(EmployeeID,WorkDate) DO UPDATE SET StartTime=excluded.StartTime,EndTime=excluded.EndTime,LunchMin=excluded.LunchMin",
                               (emp, day.isoformat(), st, en, lunch))
                audit("TimeCard", "TimeCards", emp, f"{day.isoformat()} {st}-{en} lunch {lunch}")
            for c in cells:
                try: day = date.fromisoformat(c["date"]); h = float(c.get("hours") or 0)
                except (KeyError, ValueError, TypeError): raise ApiError(400, "Each cell needs a valid date and hours.")
                if not (mon <= day <= sun): raise ApiError(400, "Cell date outside the week.")
                if h < 0 or h > 24: raise ApiError(400, "Hours must be between 0 and 24.")
                if day > business_today() + timedelta(days=1): raise ApiError(400, "Work date cannot be in the future.")
                pid, act = c.get("ProjectID"), (c.get("Activity") or None)
                if not pid and not act: raise ApiError(400, "Each row needs a project or an office activity.")
                ex = conn().execute("SELECT TimeEntryID,ApprovalStatus,Hours,Notes FROM TimeEntries WHERE EmployeeID=? AND WorkDate=? AND COALESCE(ProjectID,0)=? AND COALESCE(Activity,'')=? AND ApprovalStatus IN ('Draft','Pending','Approved')",
                                    (emp, day.isoformat(), pid or 0, "" if pid else act)).fetchone()
                note = c["notes"] if "notes" in c else (ex["Notes"] if ex else None)
                if ex and ex["Hours"] == h and note == ex["Notes"]: continue      # the page sends the whole week: hours that did not change must not stop the rest
                if pid and h:                                                      # hours can always be taken out, even when the project is on hold or closed
                    p = visible_project(pid, day.isoformat())
                    if p["Status"] != "Active" and "TimeEntries.Admin" not in g.user["perms"]: raise ApiError(409, f"Project {p['ProjectNo']} is {p['Status'].lower()}, so hours cannot be added or changed on it. You can remove them.")
                if ex and ex["ApprovalStatus"] != "Draft": raise ApiError(409, "That entry is already submitted and locked.")
                if h == 0:
                    if ex: conn().execute("DELETE FROM TimeEntries WHERE TimeEntryID=?", (ex["TimeEntryID"],))
                elif ex: conn().execute("UPDATE TimeEntries SET Hours=?,Notes=?,RowVersion=RowVersion+1 WHERE TimeEntryID=?", (h, note, ex["TimeEntryID"]))
                else: conn().execute("""INSERT INTO TimeEntries(EmployeeID,ProjectID,WorkDate,Hours,Activity,Notes,Approved,ApprovalRequired,ApprovalStatus,CreatedByUserID)
                    VALUES(?,?,?,?,?,?,0,1,'Draft',?)""", (emp, pid, day.isoformat(), h, None if pid else act, note, g.user["id"]))
            over = conn().execute("SELECT WorkDate,SUM(Hours) h FROM TimeEntries WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ? AND ApprovalStatus IN ('Draft','Pending','Approved') GROUP BY WorkDate HAVING h>24", (emp, mon.isoformat(), sun.isoformat())).fetchone()
            if over: raise ApiError(400, f"More than 24 hours on {over['WorkDate']}.")
        return jsonify(ok=True)

    @app.post("/api/timesheet/submit")
    @need("TimeEntries.Edit")
    def ts_submit():
        d = body(); mon, sun = week_bounds(d.get("week")); emp = target_emp(d)
        with Tx():
            wr = conn().execute("SELECT Status FROM WeekReviews WHERE WeekStart=? AND EmployeeID=?", (mon.isoformat(), emp)).fetchone()
            if wr and wr["Status"] in ("Submitted", "Approved"): raise ApiError(409, f"This week is already {wr['Status'].lower()}.")
            ents = conn().execute("SELECT TimeEntryID,WorkDate,Hours FROM TimeEntries WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ? AND ApprovalStatus='Draft'", (emp, mon.isoformat(), sun.isoformat())).fetchall()
            if not ents: raise ApiError(409, "Nothing to submit for this week.")
            if emp_row(emp)["TimeMethod"] == "Card":
                since = emp_row(emp)["ClockSince"]; cards = cards_for(emp, mon.isoformat(), sun.isoformat()); per = {}
                for e in conn().execute("SELECT WorkDate,Hours FROM TimeEntries WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ? AND ApprovalStatus IN ('Draft','Pending','Approved')", (emp, mon.isoformat(), sun.isoformat())): per[e["WorkDate"]] = per.get(e["WorkDate"], 0) + e["Hours"]
                for day in sorted(set(per) | set(cards)):
                    h, rec = per.get(day, 0), (cards.get(day) or {}).get("hours", 0)
                    if day not in cards: raise ApiError(409, f"{day}: enter your start time, lunch and end time for this day (time card) before submitting.")
                    if abs(h - rec) > 0.25:
                        raise ApiError(409, f"{day}: your time card shows {rec:g} h worked but {h:g} h are assigned to projects or activities. Assign the {'remaining ' + format(rec - h, 'g') + ' h' if rec > h else 'difference'} (use an office activity if it is not project work).")
            if emp_row(emp)["TimeMethod"] == "Clock":
                per = {}
                for e in ents: per[e["WorkDate"]] = per.get(e["WorkDate"], 0) + e["Hours"]
                since = emp_row(emp)["ClockSince"]
                for day, h in per.items():
                    if since and day < since: continue          # entered before this person switched to clock in/out
                    if h > clocked_hours(emp, day) + 0.25:
                        raise ApiError(409, f"Reported {h:g} h on {day} but clocked {clocked_hours(emp, day):.2f} h. Clock in/out records must cover reported time; ask a manager to correct attendance.")
            conn().execute("UPDATE TimeEntries SET ApprovalStatus='Pending',SubmittedDate=? WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ? AND ApprovalStatus='Draft'", (utcnow(), emp, mon.isoformat(), sun.isoformat()))
            conn().execute("""INSERT INTO WeekReviews(WeekStart,EmployeeID,SubmittedAt,Status) VALUES(?,?,?,'Submitted') ON CONFLICT(WeekStart,EmployeeID) DO UPDATE SET Status='Submitted',SubmittedAt=?,Notes=NULL""",
                            (mon.isoformat(), emp, utcnow(), utcnow()))
            audit("SubmitWeek", "TimeEntries", emp, mon.isoformat())
        return jsonify(ok=True)

    @app.get("/api/timesheet/pending")
    @need("TimeApproval.Edit")
    def ts_pending():
        rows = conn().execute("""SELECT w.WeekStart,w.EmployeeID,e.LastName||', '||e.FirstName Employee,w.SubmittedAt,
            (SELECT SUM(Hours) FROM TimeEntries t WHERE t.EmployeeID=w.EmployeeID AND t.WorkDate BETWEEN w.WeekStart AND date(w.WeekStart,'+6 day') AND t.ApprovalStatus='Pending') Hours,
            (SELECT COUNT(*) FROM TimeOff o WHERE o.EmployeeID=w.EmployeeID AND o.Status='Pending' AND o.StartDate<=date(w.WeekStart,'+6 day') AND o.EndDate>=w.WeekStart) PendingLeave
            FROM WeekReviews w JOIN Employees e ON e.EmployeeID=w.EmployeeID WHERE w.Status='Submitted' ORDER BY w.WeekStart,e.LastName""").fetchall()
        return jsonify([dict(r) for r in rows])

    @app.post("/api/timesheet/decision")
    @need("TimeApproval.Edit")
    def ts_decision():
        d = body(); mon, sun = week_bounds(d.get("week")); emp = int(d.get("employee") or 0); dec = d.get("decision")
        if dec not in ("Approved", "Returned"): raise ApiError(400, "decision must be Approved or Returned.")
        if dec == "Returned" and not d.get("notes"): raise ApiError(400, "A reason is required to return a timesheet.")
        with Tx():
            if emp == g.user["emp"] and not may_self_approve(): raise ApiError(403, "You cannot approve your own time.")
            wr = conn().execute("SELECT Status FROM WeekReviews WHERE WeekStart=? AND EmployeeID=?", (mon.isoformat(), emp)).fetchone()
            if not wr or wr["Status"] != "Submitted": raise ApiError(409, "This week is not awaiting approval (already decided?).")
            if dec == "Approved":
                if conn().execute("SELECT 1 FROM TimeOff WHERE EmployeeID=? AND Status='Pending' AND StartDate<=? AND EndDate>=?", (emp, sun.isoformat(), mon.isoformat())).fetchone():
                    raise ApiError(409, "Decide the pending time-off request for this week first.")
                nb = set(d.get("nonBillableProjectIds") or [])
                for e in conn().execute("SELECT TimeEntryID,ProjectID,Activity,WorkDate FROM TimeEntries WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ? AND ApprovalStatus='Pending'", (emp, mon.isoformat(), sun.isoformat())).fetchall():
                    bill = 1 if e["ProjectID"] and e["ProjectID"] not in nb and (conn().execute("SELECT FeeType FROM Projects WHERE ProjectID=?", (e["ProjectID"],)).fetchone() or [""])[0] in ("T&M", "NTE") else 0   # Fixed-fee time is never billed by the hour
                    conn().execute("UPDATE TimeEntries SET ApprovalStatus='Approved',Approved=1,ApprovedByEmployeeID=?,ApprovalDate=?,ApprovalNotes=?,Billable=?,BillingRate=?,RowVersion=RowVersion+1 WHERE TimeEntryID=?",
                                   (g.user["emp"], utcnow(), d.get("notes"), bill, emp_rate(emp, e["WorkDate"]) if bill else None, e["TimeEntryID"]))
                    conn().execute("INSERT INTO TimeApprovalAudit(TimeEntryID,ActionDate,ActionByUserID,ActionByEmployeeID,ActionType,PreviousStatus,NewStatus,Notes) VALUES(?,?,?,?,?,?,?,?)",
                                   (e["TimeEntryID"], utcnow(), g.user["id"], g.user["emp"], "Approved", "Pending", "Approved", d.get("notes")))
                new = "Approved"
            else:
                conn().execute("UPDATE TimeEntries SET ApprovalStatus='Draft',SubmittedDate=NULL,ApprovalNotes=? WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ? AND ApprovalStatus='Pending'", (d["notes"], emp, mon.isoformat(), sun.isoformat()))
                new = "Returned"
            conn().execute("UPDATE WeekReviews SET Status=?,DecidedByUserID=?,DecidedAt=?,Notes=? WHERE WeekStart=? AND EmployeeID=?", (new, g.user["id"], utcnow(), d.get("notes"), mon.isoformat(), emp))
            audit(dec + "Week", "TimeEntries", emp, mon.isoformat())
        return jsonify(ok=True)

    @app.get("/api/timesheet/returned")
    @need("TimeApproval.Edit")
    def ts_returned():
        rows = conn().execute("""SELECT w.WeekStart,w.EmployeeID,e.LastName||', '||e.FirstName Employee,w.DecidedAt,w.Notes,
            (SELECT SUM(Hours) FROM TimeEntries t WHERE t.EmployeeID=w.EmployeeID AND t.WorkDate BETWEEN w.WeekStart AND date(w.WeekStart,'+6 day') AND t.ApprovalStatus IN ('Draft','Pending')) Hours
            FROM WeekReviews w JOIN Employees e ON e.EmployeeID=w.EmployeeID WHERE w.Status='Returned' AND w.WeekStart>=date(?, '-56 day')
            ORDER BY w.WeekStart DESC,e.LastName""", (business_today().isoformat(),)).fetchall()
        return jsonify([dict(r) for r in rows])

    @app.get("/api/timesheet/approved")
    @need("TimeApproval.Edit")
    def ts_approved():
        rows = conn().execute("""SELECT w.WeekStart,w.EmployeeID,e.LastName||', '||e.FirstName Employee,w.DecidedAt,
            (SELECT SUM(Hours) FROM TimeEntries t WHERE t.EmployeeID=w.EmployeeID AND t.WorkDate BETWEEN w.WeekStart AND date(w.WeekStart,'+6 day') AND t.ApprovalStatus='Approved') Hours
            FROM WeekReviews w JOIN Employees e ON e.EmployeeID=w.EmployeeID WHERE w.Status='Approved' AND w.WeekStart>=date(?, '-56 day')
            ORDER BY w.WeekStart DESC,e.LastName""", (business_today().isoformat(),)).fetchall()
        return jsonify([dict(r) for r in rows])

    @app.post("/api/timesheet/reopen")
    @need("TimeApproval.Edit")
    def ts_reopen():
        d = body(); mon, sun = week_bounds(d.get("week")); emp = int(d.get("employee") or 0); why = (d.get("notes") or "").strip()
        if not why: raise ApiError(400, "A reason is required to reopen approved time.")
        with Tx():
            if emp == g.user["emp"] and not may_self_approve(): raise ApiError(403, "You cannot reopen your own approved time.")
            wr = conn().execute("SELECT Status FROM WeekReviews WHERE WeekStart=? AND EmployeeID=?", (mon.isoformat(), emp)).fetchone()
            if not wr or wr["Status"] != "Approved": raise ApiError(409, "Only an approved week can be reopened.")
            ps, pe_ = pay_period(mon.isoformat()); ps2, pe2 = pay_period(sun.isoformat())
            xb = conn().execute("SELECT BatchID FROM ExportBatches WHERE Kind='finance' AND UndoneAt IS NULL AND PeriodStart IN (?,?) ORDER BY BatchID DESC LIMIT 1", (ps.isoformat(), ps2.isoformat())).fetchone()
            if xb: raise ApiError(409, f"This week was already exported to finance (batch {xb['BatchID']}). Undo that export first (Reports > Finance export), or ask finance to adjust it.")
            ents = conn().execute("SELECT TimeEntryID FROM TimeEntries WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ? AND ApprovalStatus='Approved'", (emp, mon.isoformat(), sun.isoformat())).fetchall()
            for e in ents:
                conn().execute("UPDATE TimeEntries SET ApprovalStatus='Draft',Approved=0,ApprovedByEmployeeID=NULL,ApprovalDate=NULL,SubmittedDate=NULL,ApprovalNotes=?,Billable=0,BillingRate=NULL,RowVersion=RowVersion+1 WHERE TimeEntryID=?", (why, e["TimeEntryID"]))
                conn().execute("INSERT INTO TimeApprovalAudit(TimeEntryID,ActionDate,ActionByUserID,ActionByEmployeeID,ActionType,PreviousStatus,NewStatus,Notes) VALUES(?,?,?,?,?,?,?,?)",
                               (e["TimeEntryID"], utcnow(), g.user["id"], g.user["emp"], "Reopened", "Approved", "Draft", why))
            conn().execute("UPDATE WeekReviews SET Status='Returned',DecidedByUserID=?,DecidedAt=?,Notes=? WHERE WeekStart=? AND EmployeeID=?", (g.user["id"], utcnow(), "Reopened: " + why, mon.isoformat(), emp))
            audit("ReopenWeek", "TimeEntries", emp, mon.isoformat())
        return jsonify(ok=True, entries=len(ents))

    # ---------- time off ----------
    @app.get("/api/timeoff")
    @need("TimeEntries.View")
    def to_list():
        u = g.user; q = "SELECT o.*,e.LastName||', '||e.FirstName Employee FROM TimeOff o JOIN Employees e ON e.EmployeeID=o.EmployeeID"
        if "TimeApproval.Edit" in u["perms"]: rows = conn().execute(q + " ORDER BY o.StartDate DESC LIMIT 500").fetchall()
        else: rows = conn().execute(q + " WHERE o.EmployeeID=? ORDER BY o.StartDate DESC", (u["emp"],)).fetchall()
        out = [dict(r) for r in rows]; cache = {}
        for r in out:
            if r["Status"] == "Pending" and r["LeaveType"] in ("Vacation", "Sick"):
                b = cache.setdefault(r["EmployeeID"], leave_balance(r["EmployeeID"]))[r["LeaveType"].lower()]
                r["Balance"] = f"{b['allotted']:g} h {'accrued so far' if b.get('accrual') else 'per year'}{(' + ' + format(b['carry'], 'g') + ' h carried over') if b.get('carry') else ''}, {b['used']:g} used, {b['remaining']:g} left after pending requests"
        return jsonify(out)

    @app.post("/api/timeoff")
    @need("TimeEntries.Edit")
    def to_create():
        d = body(); req(d, "StartDate", "EndDate", "LeaveType")
        try: s, e = date.fromisoformat(d["StartDate"]), date.fromisoformat(d["EndDate"]); hpd = float(d.get("HoursPerDay") or 8)
        except ValueError: raise ApiError(400, "Invalid date or hours.")
        if e < s or (e - s).days > 120 or not (0 < hpd <= 24): raise ApiError(400, "Check the dates and hours per day.")
        if d["LeaveType"] not in ("Vacation", "Sick", "Unpaid"): raise ApiError(400, "LeaveType must be Vacation, Sick or Unpaid.")
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            if conn().execute("SELECT 1 FROM TimeOff WHERE EmployeeID=? AND Status IN ('Pending','Approved') AND StartDate<=? AND EndDate>=?", (g.user["emp"], e.isoformat(), s.isoformat())).fetchone():
                raise ApiError(409, "You already have time off requested for some of these dates.")
            cur = conn().execute("INSERT INTO TimeOff(EmployeeID,StartDate,EndDate,HoursPerDay,LeaveType,Reason,CreatedAt) VALUES(?,?,?,?,?,?,?)",
                                 (g.user["emp"], s.isoformat(), e.isoformat(), hpd, d["LeaveType"], d.get("Reason"), utcnow()))
            audit("Create", "TimeOff", cur.lastrowid); b, st = tx.done({"TimeOffID": cur.lastrowid}, 201)
        return jsonify(b), st

    @app.post("/api/timeoff/<int:oid>/decision")
    @need("TimeApproval.Edit")
    def to_decide(oid):
        d = body()
        if d.get("decision") not in ("Approved", "Rejected"): raise ApiError(400, "decision must be Approved or Rejected.")
        with Tx():
            o = conn().execute("SELECT * FROM TimeOff WHERE TimeOffID=?", (oid,)).fetchone()
            if not o: raise ApiError(404, "Not found.")
            if o["EmployeeID"] == g.user["emp"] and not may_self_approve(): raise ApiError(403, "You cannot approve your own time off.")
            cur = conn().execute("UPDATE TimeOff SET Status=?,DecidedByUserID=?,DecidedAt=?,DecisionNote=? WHERE TimeOffID=? AND Status='Pending'", (d["decision"], g.user["id"], utcnow(), d.get("note"), oid))
            if not cur.rowcount: raise ApiError(409, "Already decided.")
            audit(d["decision"], "TimeOff", oid)
        return jsonify(ok=True)

    @app.post("/api/timeoff/<int:oid>/revoke")
    @need("TimeApproval.Edit")
    def to_revoke(oid):
        why = (body().get("reason") or "").strip()
        if not why: raise ApiError(400, "A reason is required.")
        with Tx():
            o = conn().execute("SELECT EmployeeID,Status,EndDate FROM TimeOff WHERE TimeOffID=?", (oid,)).fetchone()
            if not o: raise ApiError(404, "Not found.")
            if o["EmployeeID"] == g.user["emp"] and not may_self_approve(): raise ApiError(403, "You cannot cancel your own approved time off. Ask another approver.")
            if o["Status"] != "Approved" or o["EndDate"] < business_today().isoformat(): raise ApiError(409, "Only approved time off that has not ended can be cancelled.")
            conn().execute("UPDATE TimeOff SET Status='Cancelled',DecisionNote=? WHERE TimeOffID=?", (f"Cancelled by manager: {why}", oid)); audit("Revoke", "TimeOff", oid, why)
        return jsonify(ok=True)

    @app.post("/api/timeoff/<int:oid>/cancel")
    @need("TimeEntries.Edit")
    def to_cancel(oid):
        with Tx():
            o = conn().execute("SELECT Status,StartDate FROM TimeOff WHERE TimeOffID=? AND EmployeeID=?", (oid, g.user["emp"])).fetchone()
            if o and o["Status"] == "Approved" and o["StartDate"] <= business_today().isoformat(): raise ApiError(409, "This approved time off already started, so days were taken. Ask your approver to change it.")
            cur = conn().execute("UPDATE TimeOff SET Status='Cancelled' WHERE TimeOffID=? AND EmployeeID=? AND Status IN ('Pending','Approved') AND EndDate>=?", (oid, g.user["emp"], business_today().isoformat()))
            if not cur.rowcount: raise ApiError(404, "Not found.")
            audit("Cancel", "TimeOff", oid)
        return jsonify(ok=True)

    # ---------- folder links: map host paths to the UNC share employees use ----------
    @app.get("/api/storage")
    @need("DocumentStorage.Configure")
    def storage_get():
        r = conn().execute("SELECT ProductionRootPath,RestrictedRootPath FROM DocumentStorageSettings").fetchone()
        s = {k: v for k, v in conn().execute("SELECT SettingName,SettingValue FROM Settings WHERE SettingName IN ('ProjectsUnc','AdministrationUnc')")}
        return jsonify({**(dict(r) if r else {}), **s})

    @app.post("/api/storage")
    @need("DocumentStorage.Configure")
    def storage_set():
        d = body()
        for k in ("ProjectsUnc", "AdministrationUnc"):
            v = (d.get(k) or "").strip().rstrip("\\")
            if v and not re.match(r"^\\\\[^\\/:*?\"<>|]+\\[^\\/:*?\"<>|]+(\\.*)?$", v): raise ApiError(400, f"{k} must look like \\\\SERVER\\Share")
            with Tx():
                conn().execute("INSERT INTO Settings VALUES(?,?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=?", (k, v, v)); audit("Setting", "Settings", k, v)
        return jsonify(ok=True)

    def to_unc(host_path, area):
        key = "ProjectsUnc" if area == "Project" else "AdministrationUnc"
        base = dbm_settings("ProductionRootPath" if area == "Project" else "RestrictedRootPath")
        unc = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName=?", (key,)).fetchone()
        if not (host_path and base and unc and unc[0]): return None
        rel = os.path.relpath(host_path, base)
        return unc[0] + "\\" + rel.replace("/", "\\") if not rel.startswith("..") else None



    # ---------- Manager.io (read-only link; Manager stays the accounting system) ----------
    from . import manager as mgr

    def mgr_cfg():
        c = conn(); g_ = lambda n: (c.execute("SELECT SettingValue FROM Settings WHERE SettingName=?", (n,)).fetchone() or [None])[0]
        return g_("ManagerUrl"), g_("ManagerKey")

    @app.get("/api/manager/config")
    @need("Users.Admin")
    def mgr_get():
        u, k = mgr_cfg(); return jsonify(url=u, hasKey=bool(k))

    @app.post("/api/manager/config")
    @need("Users.Admin")
    def mgr_set():
        d = body()
        try: url = mgr.clean_base(d.get("url"))
        except mgr.ManagerError as e: raise ApiError(400, str(e))
        key = (d.get("key") or "").strip()
        with Tx():
            c = conn(); up = "INSERT INTO Settings VALUES(?,?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue"
            c.execute(up, ("ManagerUrl", url))
            if key: c.execute(up, ("ManagerKey", key))
            audit("Setting", "Settings", "Manager", "url changed" + ("; token replaced" if key else ""))
        mgr._cache.clear()
        return jsonify(ok=True, url=url)

    @app.post("/api/manager/test")
    @need("Users.Admin")
    def mgr_test():
        u, k = mgr_cfg()
        if not u or not k: raise ApiError(400, "Save the Manager.io address and token first.")
        try: rows = mgr.fetch_all(u, k, "/sales-invoices", "salesInvoices", mgr.FIELDS, page=5, limit=5)
        except mgr.ManagerError as e: raise ApiError(502, str(e))
        return jsonify(ok=True, sampleInvoices=len(rows), projectFieldSeen=any("project" in r for r in rows))

    def mgr_data():
        u, k = mgr_cfg()
        if not u or not k: raise ApiError(409, "Manager.io is not connected. An administrator can set it up in Settings > Accounting and backups.")
        try: return mgr.invoices(u, k)
        except mgr.ManagerError as e: raise ApiError(502, str(e))

    @app.get("/api/projects/<int:pj>/manager")
    @need("Reports.ProjectFinancial")
    def project_manager(pj):
        p = visible_project(pj); inv = mgr_data()
        by, _ = mgr.link(inv, [p["ProjectNo"]]); rows = by.get(p["ProjectNo"], [])
        return jsonify(projectNo=p["ProjectNo"], totals=mgr.totals(rows), invoices=rows)

    @app.get("/api/projects/<int:pj>/profitability")
    @need("Reports.ProjectFinancial")
    def project_profit(pj):
        p = visible_project(pj); c = conn()
        hrs, labor = c.execute(f"""SELECT COALESCE(SUM(t.Hours),0),COALESCE(SUM(t.Hours*COALESCE({rate_sql('CostRate')},0)),0) FROM TimeEntries t JOIN Employees e ON e.EmployeeID=t.EmployeeID
              WHERE t.ProjectID=? AND t.ApprovalStatus='Approved'""", (pj,)).fetchone()
        pend = c.execute("SELECT COALESCE(SUM(Hours),0) FROM TimeEntries WHERE ProjectID=? AND ApprovalStatus IN ('Draft','Pending')", (pj,)).fetchone()[0]
        exp = c.execute("SELECT COALESCE(SUM(Amount),0) FROM Expenses WHERE ProjectID=?", (pj,)).fetchone()[0]
        nocost = c.execute(f"""SELECT COUNT(DISTINCT t.EmployeeID) FROM TimeEntries t JOIN Employees e ON e.EmployeeID=t.EmployeeID
              WHERE t.ProjectID=? AND t.ApprovalStatus='Approved' AND COALESCE({rate_sql('CostRate')},0)=0""", (pj,)).fetchone()[0]
        out = {"projectNo": p["ProjectNo"], "approvedHours": hrs, "pendingHours": pend, "laborCost": round(labor, 2), "expenses": round(exp, 2), "totalCost": round(labor + exp, 2),
               "employeesWithoutCostRate": nocost, "consultants": c.execute("SELECT COALESCE(SUM(Fee),0) FROM ProjectConsultants WHERE ProjectID=? AND Cancelled=0", (pj,)).fetchone()[0], "invoiced": None, "paid": None, "margin": None, "capUsedPct": None,
               "note": "Management estimate, not accounting. Labor cost = approved hours x the cost rate on the day worked. Revenue comes from Manager.io."}
        if p["FeeType"] == "NTE" and p["ContractAmount"]:
            val = conn().execute(f"SELECT COALESCE(SUM(t.Hours*COALESCE(p.HourlyRate,t.BillingRate,{rate_sql('BillableRate')},(SELECT CAST(SettingValue AS REAL) FROM Settings WHERE SettingName='DefaultTMRate'),0)),0) FROM TimeEntries t JOIN Projects p ON p.ProjectID=t.ProjectID WHERE t.ProjectID=? AND t.ApprovalStatus IN ('Draft','Pending','Approved')", (pj,)).fetchone()[0]
            out["capUsedPct"] = round(100.0 * val / p["ContractAmount"], 0)
        try:
            by, _ = mgr.link(mgr_data(), [p["ProjectNo"]]); t = mgr.totals(by.get(p["ProjectNo"], []))
            out["invoiced"], out["paid"] = t["invoiced"], t["paid"]; out["margin"] = round(t["invoiced"] - out["totalCost"], 2)
        except ApiError as e: out["managerNote"] = e.msg
        return jsonify(out)

    @app.get("/api/manager/unlinked")
    @need("Reports.ProjectFinancial")
    def manager_unlinked():
        inv = mgr_data()
        nos = [r[0] for r in conn().execute("SELECT ProjectNo FROM Projects")]
        _, un = mgr.link(inv, nos); return jsonify(invoices=un)

    # ---------- edit / status ----------
    PROJECT_STATUSES = ("Pending Authorization", "Active", "On Hold", "Completed", "Closed", "Cancelled")

    LINKED = (("ProjectSummary", "ProjectName"), ("ProjectLocationText", "ProjectAddress"), ("Discipline", "Discipline"), ("ProjectType", "ProjectType"), ("EstimatedHours", "EstimatedHours"))      # one fact, kept on the proposal and on its project

    def link_fields(pj, source):
        """Copy the shared facts from the side that was just edited to the other side. Fees are NOT shared: the proposal keeps what was offered."""
        a, b, j = ("Projects", "Proposals", 1) if source == "project" else ("Proposals", "Projects", 0)
        r = conn().execute(f"SELECT * FROM {a} WHERE ProjectID=?", (pj,)).fetchone()
        if r: conn().execute(f"UPDATE {b} SET {','.join(k[1 - j] + '=?' for k in LINKED)},RowVersion=COALESCE(RowVersion,1)+1 WHERE ProjectID=?", (*[r[k[j]] for k in LINKED], pj))

    def project_agency(p):
        """(agency, reason on file) for a project: the reason can come from the proposal's conflict screen or from the project itself."""
        a = restricted_match(p["ProjectAddress"], p["ProjectName"], *(conn().execute("SELECT CompanyName,LastName FROM Clients WHERE ClientID=?", (p["ClientID"],)).fetchone() or ()))
        if not a: return None, None
        q = conn().execute("SELECT ConflictNote FROM Proposals WHERE ProjectID=? AND ConflictCleared=1", (p["ProjectID"],)).fetchone(); return a, (p["AgencyReason"] or (q and q[0]) or None)

    @app.post("/api/projects/<int:pj>/agency-reason")
    @need("Projects.Edit")
    def agency_reason(pj):
        t = (body().get("reason") or "").strip()[:500]
        if len(t) < 10: raise ApiError(400, "Write a full reason, at least 10 letters.")
        with Tx(): visible_project(pj); conn().execute("UPDATE Projects SET AgencyReason=? WHERE ProjectID=?", (t, pj)); audit("Agency", "Projects", pj, t)
        return jsonify(ok=True)

    @app.put("/api/projects/<int:pj>")
    @need("Projects.Edit")
    def project_edit(pj):
        d = body()
        with Tx():
            p = visible_project(pj); sets, vals = [], []
            if "Projects.Admin" not in g.user["perms"] and "ProjectPlanning.Financial" not in g.user["perms"]:
                for k in ("FeeType", "ContractAmount", "HourlyRate"): d.pop(k, None)     # someone who cannot see the fee must not overwrite it
            if "Discipline" in d: sets.append("Discipline=?"); vals.append(discipline(d))
            if "ProjectType" in d: sets.append("ProjectType=?"); vals.append(project_type(d))
            if "EstimatedHours" in d: sets.append("EstimatedHours=?"); vals.append(shared.hours(d["EstimatedHours"]))
            if "DueDate" in d:
                try: vals.append(date.fromisoformat(d["DueDate"]).isoformat() if d["DueDate"] else None); sets.append("TargetDate=?")
                except (TypeError, ValueError): raise ApiError(400, "The due date must look like 2026-12-23.")
            for k in ("ProjectName", "ProjectAddress", "ScopeNotes"):
                if k in d: sets.append(f"{k}=?"); vals.append((d[k] or "").strip() or None)
            if "FeeType" in d:
                if d["FeeType"] not in FEE_TYPES: raise ApiError(400, "FeeType must be Fixed, T&M or NTE.")
                sets += ["FeeType=?", "BillingMethod=?"]; vals += [d["FeeType"], d["FeeType"]]
            for k in ("ContractAmount", "HourlyRate"):
                if k in d:
                    try: v = float(d[k]) if d[k] not in (None, "") else None
                    except ValueError: raise ApiError(400, f"{k} must be a number.")
                    if v is not None and v < 0: raise ApiError(400, f"{k} cannot be negative.")
                    sets.append(f"{k}=?"); vals.append(v)
            if not sets: raise ApiError(400, "Nothing to change.")
            for k in ("ProjectName", "ProjectAddress"):
                if k in d and not (d[k] or "").strip(): raise ApiError(400, "The project needs a name and an address.")
            before = project_agency(p)[0]; reason = (d.get("AgencyReason") or "").strip()[:500]
            conn().execute(f"UPDATE Projects SET {','.join(sets)},RowVersion=COALESCE(RowVersion,1)+1 WHERE ProjectID=?", vals + [pj])
            if reason: conn().execute("UPDATE Projects SET AgencyReason=? WHERE ProjectID=?", (reason, pj))
            a, why = project_agency(visible_project(pj))
            if a and a != before and len(why or "") < 10: raise ApiError(409, f"{a} is on your restricted agency list. Write why you may work on this project.", agency=a)
            link_fields(pj, "project")
            audit("Edit", "Projects", pj, ",".join(k for k in d if k != "ProjectNo"))
        return jsonify(ok=True)

    @app.post("/api/projects/<int:pj>/status")
    @need("Projects.Admin")
    def project_status(pj):
        d = body(); st = d.get("status"); reason = (d.get("reason") or "").strip()
        if st not in PROJECT_STATUSES: raise ApiError(400, "Status must be one of: " + ", ".join(PROJECT_STATUSES))
        if st == "Cancelled" and not reason: raise ApiError(400, "A reason is required to cancel a project.")
        with Tx():
            p = visible_project(pj)
            was_cancelled = p["Status"] == "Cancelled"
            if was_cancelled and st != "Cancelled" and not reason: raise ApiError(400, "A reason is required to reactivate a cancelled project.")
            if not p["WorkAuthorized"] and st not in ("Cancelled",) and not (st == "Pending Authorization" and was_cancelled):
                raise ApiError(409, "Authorize the project first (an unauthorized project can only be cancelled).")
            if st == "Pending Authorization" and p["WorkAuthorized"]: raise ApiError(409, "An authorized project goes back to Active, not Pending Authorization.")
            if was_cancelled and p["WorkAuthorized"] and st == "Cancelled": raise ApiError(409, "Already cancelled.")
            conn().execute("UPDATE Projects SET Status=?,CloseDate=?,CancelReason=? WHERE ProjectID=?", (st, business_today().isoformat() if st in ("Completed", "Closed", "Cancelled") else None, reason if st == "Cancelled" else None, pj))
            audit("Status", "Projects", pj, f"{p['Status']} -> {st}" + (f": {reason}" if reason else ""))
        return jsonify(ok=True)

    @app.put("/api/proposals/<int:pid>")
    @need("Proposals.Edit")
    def proposal_edit(pid):
        d = body()
        with Tx():
            p = conn().execute("SELECT * FROM Proposals WHERE ProposalID=?", (pid,)).fetchone()
            if not p: raise ApiError(404, "Not found.")
            if p["Status"] == "Accepted" and p["ProjectID"]:                                  # the shared facts can still be corrected, and the project follows
                d = {k: v for k, v in d.items() if k in ("ProjectSummary", "ProjectLocationText", "Discipline", "ProjectType", "EstimatedHours", "LeadSource", "ReferredBy", "Custom")}
                if not d: raise ApiError(409, "After acceptance only the name, address, discipline and type can change here. Use a scope change for the fee.")
                visible_project(p["ProjectID"]); hit = restricted_match(d.get("ProjectLocationText"), d.get("ProjectSummary"))
                if hit and hit != prop_restricted(p) and not (conn().execute("SELECT AgencyReason FROM Projects WHERE ProjectID=?", (p["ProjectID"],)).fetchone()[0]): raise ApiError(409, f"{hit} is on your restricted agency list. Make this change on the project, where you can write the reason.")
            elif p["Status"] != "Draft": raise ApiError(409, "Only draft proposals can be edited. Use Revise to bring this one back to draft.")
            sets, vals = [], []
            for k in ("ProjectSummary", "ProjectLocationText", "PropertyOwnerName", "DesignCompanyName", "Notes"):
                if k in d:
                    v = (d[k] or "").strip() or None
                    if k in ("ProjectSummary", "ProjectLocationText") and not v: raise ApiError(400, f"{k} is required.")
                    sets.append(f"{k}=?"); vals.append(v)
            if "Discipline" in d: sets.append("Discipline=?"); vals.append(discipline(d))
            if "ProjectType" in d: sets.append("ProjectType=?"); vals.append(project_type(d))
            if "EstimatedHours" in d: sets.append("EstimatedHours=?"); vals.append(shared.hours(d["EstimatedHours"]))
            if "LeadSource" in d: sets.append("LeadSource=?"); vals.append(shared.source(d["LeadSource"]))
            if "ReferredBy" in d: sets.append("ReferredBy=?"); vals.append((d["ReferredBy"] or "").strip()[:120] or None)
            ft = d.get("FeeType", p["FeeType"])
            if ft not in FEE_TYPES: raise ApiError(400, "FeeType must be Fixed, T&M or NTE.")
            try:
                fee = float(d["Fee"]) if d.get("Fee") not in (None, "") else 0 if "Fee" in d else (p["Fee"] or 0)      # an emptied box means no amount, not "keep the old one"
                rate = float(d["HourlyRate"]) if d.get("HourlyRate") not in (None, "") else None if "HourlyRate" in d else p["HourlyRate"]
            except ValueError: raise ApiError(400, "Fee and hourly rate must be numbers.")
            if fee < 0 or (rate is not None and rate <= 0): raise ApiError(400, "Fee cannot be negative; rate must be positive.")
            if ft == "Fixed" and fee <= 0: raise ApiError(400, "Enter the fixed fee.")
            if ft == "NTE" and fee <= 0: raise ApiError(400, "Enter the not-to-exceed cap.")
            if "ClientID" in d:
                if not conn().execute("SELECT 1 FROM Clients WHERE ClientID=?", (d["ClientID"],)).fetchone(): raise ApiError(400, "Unknown client.")
                sets.append("ClientID=?"); vals.append(d["ClientID"])
            sets += ["FeeType=?", "Fee=?", "HourlyRate=?"]; vals += [ft, fee, rate if ft in ("T&M", "NTE") else None]
            changed = ("ClientID" in d and int(d["ClientID"]) != p["ClientID"]) or any(k in d and (d[k] or "").strip() != (p[k] or "") for k in ("ProjectSummary", "ProjectLocationText", "PropertyOwnerName", "DesignCompanyName"))
            if changed and p["ConflictCleared"] == 1 and p["Status"] == "Draft":
                sets += ["ConflictCleared=0", "ConflictNote=?"]; vals += ["Details changed after clearance - re-screen required."]
            conn().execute(f"UPDATE Proposals SET {','.join(sets)},RowVersion=COALESCE(RowVersion,1)+1 WHERE ProposalID=?", vals + [pid])
            if p["Status"] == "Accepted": link_fields(p["ProjectID"], "proposal")
            shared.save_fields("Proposal", pid, d.get("Custom")); audit("Edit", "Proposals", pid)
        return jsonify(ok=True)

    def clean_emp(d, fields):
        sets, vals = [], []
        for k in fields:
            if k not in d: continue
            v = d[k]
            if k in ("LicenseExpiration", "HireDate") and v:
                try: date.fromisoformat(v)
                except ValueError: raise ApiError(400, f"{k} must be a date (YYYY-MM-DD).")
            if k in ("BillableRate", "CostRate", "VacationHoursYear", "SickHoursYear", "WeeklyHours") and v not in (None, ""):
                try: v = float(v); assert v >= 0
                except (ValueError, AssertionError): raise ApiError(400, f"{k} must be a positive number.")
            if k in ("FirstName", "LastName") and not (v or "").strip(): raise ApiError(400, f"{k} is required.")
            sets.append(f"{k}=?"); vals.append(v.strip() if k in ("FirstName", "LastName") else (v if v not in ("",) else None))
        return sets, vals

    @app.put("/api/employees/<int:eid>")
    @need("Employees.Edit")
    def employee_edit(eid):
        d = body(); admin = "Employees.Admin" in g.user["perms"]
        fields = ["FirstName", "LastName", "JobTitle", "Email", "Phone", "LicenseType", "LicenseNo", "LicenseExpiration", "WeeklyHours"] + (["HireDate", "BillableRate", "CostRate", "VacationHoursYear", "SickHoursYear"] if admin else [])
        with Tx():
            if not conn().execute("SELECT 1 FROM Employees WHERE EmployeeID=?", (eid,)).fetchone(): raise ApiError(404, "Not found.")
            sets, vals = clean_emp(d, fields)
            if not sets: raise ApiError(400, "Nothing to change.")
            conn().execute(f"UPDATE Employees SET {','.join(sets)} WHERE EmployeeID=?", vals + [eid])
            rs = [(k, v) for k, v in zip(sets, vals) if k in ("BillableRate=?", "CostRate=?")]
            if rs: conn().execute(f"UPDATE EmployeeRates SET {','.join(k for k, _ in rs)} WHERE EmployeeID=? AND StartDate=(SELECT MAX(StartDate) FROM EmployeeRates WHERE EmployeeID=? AND StartDate<=?)", [v for _, v in rs] + [eid, eid, business_today().isoformat()])      # a correction of today's rate
            audit("Edit", "Employees", eid, ",".join(k for k in d if k in fields))
        return jsonify(ok=True)

    # ---------- tasks (optional; shown on the assignee's Home) ----------
    def task_row(tid):
        r = conn().execute("SELECT t.*,p.ProjectNo FROM Tasks t LEFT JOIN Projects p ON p.ProjectID=t.ProjectID WHERE t.TaskID=?", (tid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        return r

    @app.get("/api/projects/<int:pid>/tasks")
    @need("Tasks.View")
    def tasks_list(pid):
        visible_project(pid)
        rows = conn().execute("""SELECT t.TaskID,t.TaskName,t.Status,t.Priority,t.DueDate,t.CompletedDate,t.Notes,t.AssignedEmployeeID,e.LastName||', '||e.FirstName AssignedName
              FROM Tasks t LEFT JOIN Employees e ON e.EmployeeID=t.AssignedEmployeeID WHERE t.ProjectID=?
              ORDER BY CASE t.Status WHEN 'Open' THEN 0 ELSE 1 END, COALESCE(t.DueDate,'9999'), t.TaskID""", (pid,)).fetchall()
        return jsonify([dict(r) for r in rows])

    @app.post("/api/projects/<int:pid>/tasks")
    @need("Tasks.Edit")
    def task_add(pid):
        d = body(); req(d, "TaskName"); p = visible_project(pid)
        name = d["TaskName"].strip()
        if not name or len(name) > 200: raise ApiError(400, "TaskName is required (200 characters max).")
        if p["Status"] != "Active": raise ApiError(409, "Tasks can only be added to an active project.")
        emp = d.get("AssignedEmployeeID") or None
        if emp is not None:
            if not conn().execute("SELECT 1 FROM Employees WHERE EmployeeID=? AND Status='Active'", (int(emp),)).fetchone(): raise ApiError(400, "Assigned employee not found or inactive.")
            emp = int(emp)
        due = d.get("DueDate") or None
        if due:
            try: date.fromisoformat(due)
            except ValueError: raise ApiError(400, "DueDate must be a date (YYYY-MM-DD).")
        pri = d.get("Priority") or "Normal"
        if pri not in ("Low", "Normal", "High"): raise ApiError(400, "Priority must be Low, Normal or High.")
        with Tx():
            cur = conn().execute("INSERT INTO Tasks(ProjectID,AssignedEmployeeID,TaskName,Status,Priority,DueDate,Notes) VALUES(?,?,?,?,?,?,?)", (pid, emp, name, "Open", pri, due, d.get("Notes")))
            audit("Create", "Tasks", cur.lastrowid, name)
        return jsonify(TaskID=cur.lastrowid), 201

    def task_mine_or_edit(t):
        if t["AssignedEmployeeID"] != g.user["emp"] and "Tasks.Edit" not in g.user["perms"]: raise ApiError(403, "Not permitted.")

    @app.post("/api/tasks/<int:tid>/complete")
    def task_complete(tid):
        g.user = current()
        with Tx():
            t = task_row(tid); task_mine_or_edit(t)
            if t["Status"] != "Open": raise ApiError(409, "Only an open task can be completed.")
            conn().execute("UPDATE Tasks SET Status='Completed',CompletedDate=? WHERE TaskID=?", (business_today().isoformat(), tid)); audit("Complete", "Tasks", tid, t["TaskName"])
        return jsonify(ok=True)

    @app.post("/api/tasks/<int:tid>/reopen")
    def task_reopen(tid):
        g.user = current()
        with Tx():
            t = task_row(tid); task_mine_or_edit(t)
            if t["Status"] != "Completed": raise ApiError(409, "Only a completed task can be reopened.")
            conn().execute("UPDATE Tasks SET Status='Open',CompletedDate=NULL WHERE TaskID=?", (tid,)); audit("Reopen", "Tasks", tid, t["TaskName"])
        return jsonify(ok=True)

    @app.post("/api/tasks/<int:tid>/cancel")
    @need("Tasks.Edit")
    def task_cancel(tid):
        with Tx():
            t = task_row(tid)
            if t["Status"] != "Open": raise ApiError(409, "Only an open task can be cancelled.")
            conn().execute("UPDATE Tasks SET Status='Cancelled' WHERE TaskID=?", (tid,)); audit("Cancel", "Tasks", tid, t["TaskName"])
        return jsonify(ok=True)

    # ---------- leave balances (annual allotment; approved leave counts as used) ----------
    def setting(k, dflt=None):
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName=?", (k,)).fetchone()
        return r[0] if r and r[0] not in (None, "") else dflt

    def leave_balance(emp, year=None):
        today = business_today(); year = year or today.year
        row = conn().execute("SELECT VacationHoursYear v,SickHoursYear s FROM Employees WHERE EmployeeID=?", (emp,)).fetchone()
        mode = setting("LeaveMode", "Annual")
        def pol(key):          # (year-end rule, carryover limit, maximum balance) for vacation or sick; older single settings are the fallback
            p = "Vac" if key == "vacation" else "Sick"
            return (setting(p + "CarryMode", setting("LeaveCarryMode", "All" if p == "Vac" else "None")), float(setting(p + "CarryLimit", setting("LeaveCarryLimit", 0)) or 0),
                    float(setting(p + "MaxBalance", setting("LeaveMaxBalance", 0)) or 0))
        f = conn().execute("""SELECT MIN(y) FROM (SELECT MIN(CAST(substr(StartDate,1,4) AS INTEGER)) y FROM TimeOff WHERE EmployeeID=?
              UNION ALL SELECT MIN(CAST(substr(WorkDate,1,4) AS INTEGER)) FROM TimeEntries WHERE EmployeeID=?)""", (emp, emp)).fetchone()
        first_year = max(f[0] or today.year, year - 5)          # carry only from years the app has records for
        def used_pend(key, y0, y1):
            used = pend = 0.0
            for o in conn().execute("SELECT StartDate,EndDate,HoursPerDay,Status FROM TimeOff WHERE EmployeeID=? AND LeaveType=? AND Status IN ('Approved','Pending') AND StartDate<=? AND EndDate>=?",
                                    (emp, key.capitalize(), y1.isoformat(), y0.isoformat())):
                s_, e_ = max(date.fromisoformat(o["StartDate"]), y0), min(date.fromisoformat(o["EndDate"]), y1)
                hrs = sum(o["HoursPerDay"] for i in range((e_ - s_).days + 1) if (s_ + timedelta(days=i)).weekday() < 5)
                if o["Status"] == "Approved": used += hrs
                else: pend += hrs
            if key == "vacation": used += conn().execute("SELECT COALESCE(SUM(Hours),0) FROM LeavePayouts WHERE EmployeeID=? AND LeaveType='Final' AND Year BETWEEN ? AND ?", (emp, y0.year, y1.year)).fetchone()[0]
            return used, pend
        def annual(col, st):
            if row and row[col] is not None: return row[col]
            try: return float(setting(st, 0))
            except (TypeError, ValueError): return 0.0
        def carry_in(key, col, st, y):
            cmode, climit, maxbal = pol(key)
            if cmode in ("None", "Payout") or y <= first_year: return 0.0
            py0, py1 = date(y - 1, 1, 1), date(y - 1, 12, 31)
            end = carry_in(key, col, st, y - 1) + annual(col, st) - used_pend(key, py0, py1)[0]
            if maxbal > 0: end = min(end, maxbal)
            end = max(end, 0.0)
            return round(min(end, climit) if cmode == "Limit" else end, 2)
        out = {"year": year}
        for key, col, st in (("vacation", "v", "VacationHoursYear"), ("sick", "s", "SickHoursYear")):
            y0, y1 = date(year, 1, 1), date(year, 12, 31); full = annual(col, st); allot = full; accr = False
            if year == today.year and mode == "Accrual":
                accr = True; allot = round(full * ((today - y0).days + 1) / ((y1 - y0).days + 1), 2)
            elif year == today.year and mode == "PayPeriod":
                accr = True; ps, pe_ = pay_period(today.isoformat()); n = 0; d0 = ps
                while d0 > y0: d0 -= timedelta(days=14)
                d0 += timedelta(days=13)                      # first period end on or after Jan 1
                while d0 < today and d0 <= y1: n += 1; d0 += timedelta(days=14)
                allot = round(full * min(n, 26) / 26, 2)
            carry = carry_in(key, col, st, year); used, pend = used_pend(key, y0, y1); maxbal = pol(key)[2]
            bal = allot + carry - used - pend; capped = False
            if maxbal > 0 and bal > maxbal: bal = maxbal; capped = True
            out[key] = {"allotted": allot, "carry": carry, "used": used, "pending": pend, "remaining": round(bal, 2), "accrual": accr, "capped": capped, "annual": full,
                        "payout": pol(key)[0] == "Payout", "yearEnd": round(max(0.0, full + carry - used), 2)}
        return out

    @app.get("/api/leave-balance")
    def leave_bal():
        u = current(); g.user = u; emp = int(request.args.get("employee") or u["emp"])
        if emp != u["emp"] and not ({"TimeApproval.View", "Employees.View"} & u["perms"]): raise ApiError(403, "Not permitted.")
        return jsonify(leave_balance(emp, int(request.args["year"]) if request.args.get("year") else None))

    @app.get("/api/settings/leave-defaults")
    @need("Employees.View")
    def leave_defaults_get():
        r = lambda k: float(conn().execute("SELECT SettingValue FROM Settings WHERE SettingName=?", (k,)).fetchone()[0])
        return jsonify(vacation=r("VacationHoursYear"), sick=r("SickHoursYear"), mode=setting("LeaveMode", "Annual"), carry=setting("LeaveCarryMode", "None"),
                       carryLimit=float(setting("LeaveCarryLimit", 0) or 0), maxBalance=float(setting("LeaveMaxBalance", 0) or 0),
                       vcarry=setting("VacCarryMode", setting("LeaveCarryMode", "All")), vlimit=float(setting("VacCarryLimit", setting("LeaveCarryLimit", 0)) or 0), vmax=float(setting("VacMaxBalance", setting("LeaveMaxBalance", 0)) or 0),
                       scarry=setting("SickCarryMode", setting("LeaveCarryMode", "None")), slimit=float(setting("SickCarryLimit", setting("LeaveCarryLimit", 0)) or 0), smax=float(setting("SickMaxBalance", setting("LeaveMaxBalance", 0)) or 0))

    @app.post("/api/settings/leave-defaults")
    @need("Users.Admin")
    def leave_defaults_set():
        d = body()
        try: v, s = float(d["vacation"]), float(d["sick"]); assert v >= 0 and s >= 0
        except (KeyError, ValueError, TypeError, AssertionError): raise ApiError(400, "Give vacation and sick hours per year (0 or more).")
        with Tx():
            mode = d.get("mode") if d.get("mode") in ("Annual", "Accrual", "PayPeriod") else "Annual"
            items = [("VacationHoursYear", v), ("SickHoursYear", s), ("LeaveMode", mode)]
            for pre, nm, ok in (("v", "Vac", ("None", "Limit", "All", "Payout")), ("s", "Sick", ("None", "Limit", "All"))):
                carry = d.get(pre + "carry", d.get("carry"))
                if pre == "v" and (pre + "carry") in d and carry not in ok[1:]: raise ApiError(400, "Choose what happens to unused vacation at year end. California does not allow earned vacation to expire.")
                carry = carry if carry in ok else "None"
                try: cl = max(0.0, float(d.get(pre + "limit", d.get("carryLimit")) or 0)); mb = max(0.0, float(d.get(pre + "max", d.get("maxBalance")) or 0))
                except (TypeError, ValueError): raise ApiError(400, "Carryover limit and maximum balance must be numbers (hours).")
                if carry == "Limit" and cl <= 0: raise ApiError(400, f"{nm.replace('Vac', 'Vacation')}: enter the carryover limit in hours, or choose another year-end rule.")
                items += [(nm + "CarryMode", carry), (nm + "CarryLimit", cl), (nm + "MaxBalance", mb)]
            for k, x in items:
                conn().execute("INSERT INTO Settings VALUES(?,?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (k, str(x)))
            audit("Setting", "Settings", "LeaveDefaults", f"vacation={v} sick={s}")
        return jsonify(ok=True)

    # ---------- year-end vacation payout (hours only; the app never handles money) ----------
    def payout_rows(year):
        rows = []
        for e in conn().execute("SELECT EmployeeID,EmployeeNo,LastName||', '||FirstName Employee FROM Employees WHERE Status='Active' ORDER BY LastName,FirstName").fetchall():
            v = leave_balance(e["EmployeeID"], year)["vacation"]
            paid = conn().execute("SELECT COALESCE(SUM(Hours),0) FROM LeavePayouts WHERE EmployeeID=? AND Year=? AND LeaveType='Vacation'", (e["EmployeeID"], year)).fetchone()[0]
            if v["yearEnd"] > 0 or paid:
                rows.append({"EmployeeID": e["EmployeeID"], "EmployeeNo": e["EmployeeNo"], "Employee": e["Employee"], "annual": v["annual"] + v["carry"], "used": v["used"], "unused": v["yearEnd"], "paid": round(paid, 2), "due": round(max(0.0, v["yearEnd"] - paid), 2)})
        return rows

    def payout_year():
        try: y = int(request.args.get("year") or (business_today().year if business_today().month == 12 else business_today().year - 1))
        except ValueError: raise ApiError(400, "year must be a number.")
        return y

    @app.get("/api/reports/leave-payout")
    @need("Reports.EmployeeTime")
    def rpt_leave_payout():
        y = payout_year(); t = business_today()
        return jsonify(year=y, enabled=setting("VacCarryMode", setting("LeaveCarryMode", "None")) == "Payout", final=y < t.year or (y == t.year and t.month == 12), rows=payout_rows(y))

    @app.post("/api/leave-payout")
    @need("Employees.Admin")
    def leave_payout_mark():
        d = body(); t = business_today()
        try: y = int(d["year"])
        except (KeyError, ValueError, TypeError): raise ApiError(400, "year is required.")
        if setting("VacCarryMode", setting("LeaveCarryMode", "None")) != "Payout": raise ApiError(409, "Vacation payout is not turned on in Settings.")
        if not (y < t.year or (y == t.year and t.month == 12)): raise ApiError(409, "This year has not ended. Payout hours can still change until December.")
        with Tx():
            n = 0
            for r in payout_rows(y):
                if (d.get("all") or d.get("employee") == r["EmployeeID"]) and r["due"] > 0:
                    conn().execute("INSERT INTO LeavePayouts(EmployeeID,Year,LeaveType,Hours,PaidDate,RecordedBy) VALUES(?,?,?,?,?,?)", (r["EmployeeID"], y, "Vacation", r["due"], t.isoformat(), g.user["id"]))
                    audit("Payout", "LeavePayouts", r["EmployeeID"], f"{y} vacation {r['due']} h marked paid out"); n += 1
            if not n: raise ApiError(409, "Nothing due to mark.")
        return jsonify(ok=True, marked=n)

    @app.post("/api/leave-payout/undo")
    @need("Employees.Admin")
    def leave_payout_undo():
        d = body()
        with Tx():
            c = conn().execute("DELETE FROM LeavePayouts WHERE EmployeeID=? AND Year=? AND LeaveType='Vacation'", (d.get("employee"), d.get("year"))).rowcount
            if not c: raise ApiError(404, "Nothing recorded for that employee and year.")
            audit("PayoutUndo", "LeavePayouts", d.get("employee"), f"{d.get('year')} vacation payout record removed")
        return jsonify(ok=True)

    # ---------- final pay: people who left (hours only; payroll pays the money) ----------
    def final_vacation(emp, last):
        """Vacation earned but not used on the last day. Earned day by day (days employed this year / days in the year x yearly hours), the method the
        California Labor Commissioner publishes, whatever the normal 'Leave counted' setting is. Sick hours are not paid out."""
        e = conn().execute("SELECT HireDate FROM Employees WHERE EmployeeID=?", (emp,)).fetchone(); v = leave_balance(emp, last.year)["vacation"]
        y0, y1 = date(last.year, 1, 1), date(last.year, 12, 31); start = y0
        try: start = max(y0, date.fromisoformat((e["HireDate"] or "")[:10]))
        except ValueError: pass
        earned = round(v["annual"] * max(0, (last - start).days + 1) / ((y1 - y0).days + 1), 2); used = 0.0
        for o in conn().execute("SELECT StartDate,EndDate,HoursPerDay FROM TimeOff WHERE EmployeeID=? AND LeaveType='Vacation' AND Status='Approved' AND StartDate<=? AND EndDate>=?", (emp, last.isoformat(), y0.isoformat())):
            a, z = max(date.fromisoformat(o["StartDate"]), y0), min(date.fromisoformat(o["EndDate"]), last)
            used += sum(o["HoursPerDay"] for i in range((z - a).days + 1) if (a + timedelta(days=i)).weekday() < 5)
        owed = 0.0                                                                       # last year's year-end payout that was never marked paid
        if v["payout"]:
            paid = conn().execute("SELECT COALESCE(SUM(Hours),0) FROM LeavePayouts WHERE EmployeeID=? AND Year=? AND LeaveType='Vacation'", (emp, last.year - 1)).fetchone()[0]
            had = conn().execute("SELECT 1 FROM TimeEntries WHERE EmployeeID=? AND WorkDate<? LIMIT 1", (emp, y0.isoformat())).fetchone()
            if had: owed = max(0.0, leave_balance(emp, last.year - 1)["vacation"]["yearEnd"] - paid)
        return {"carry": round(v["carry"] + owed, 2), "earned": earned, "used": round(used, 2), "unused": round(max(0.0, v["carry"] + owed + earned - used), 2)}

    def final_pay_rows():
        """Everyone who left in the last 180 days, or longer ago with something still owed."""
        out = []; ps, pe_ = pay_period(None); before = (pe_ + timedelta(days=1)).isoformat(); lo = (ps - timedelta(days=14)).isoformat()
        for e in conn().execute("""SELECT e.EmployeeID,e.EmployeeNo,e.LastName||', '||e.FirstName Employee,COALESCE(e.EndDate,(SELECT substr(MAX(a.EventDate),1,10) FROM AuditLog a JOIN Users u ON CAST(u.UserID AS TEXT)=a.RecordID
              WHERE a.TableName='Users' AND a.ActionType='Deactivate' AND u.EmployeeID=e.EmployeeID)) LastDay FROM Employees e WHERE e.Status='Inactive' ORDER BY e.LastName""").fetchall():
            if not e["LastDay"]: continue
            last = date.fromisoformat(e["LastDay"]); v = final_vacation(e["EmployeeID"], last); c = conn()
            paid = c.execute("SELECT COALESCE(SUM(Hours),0),MAX(PaidDate) FROM LeavePayouts WHERE EmployeeID=? AND LeaveType='Final' AND PaidDate>=?", (e["EmployeeID"], e["LastDay"])).fetchone()
            wk = late_payroll(before, e["EmployeeID"], lo); s = lambda k: round(sum(w[k] for w in wk), 2)
            waiting = c.execute("SELECT COALESCE(SUM(Hours),0) FROM TimeEntries WHERE EmployeeID=? AND ApprovalStatus IN ('Draft','Pending')", (e["EmployeeID"],)).fetchone()[0]
            exp = c.execute("SELECT COALESCE(SUM(Amount),0) FROM Expenses WHERE EmployeeID=? AND Reimbursable=1 AND ExportBatchID IS NULL", (e["EmployeeID"],)).fetchone()[0]
            r = {"EmployeeID": e["EmployeeID"], "EmployeeNo": e["EmployeeNo"], "Employee": e["Employee"], "LastDay": e["LastDay"], **{"Vac" + k.capitalize(): x for k, x in v.items()}, "VacDue": round(max(0.0, v["unused"] - paid[0]), 2),
                 "Hours": s("Hours"), "Regular": s("Regular"), "OT15": s("OT15"), "DT20": s("DT20"), "LeaveTaken": round(s("Vacation") + s("Sick"), 2), "NotApproved": round(waiting, 2), "Reimburse": round(exp, 2), "PaidOn": paid[1], "weeks": wk}
            f = c.execute("SELECT MAX(CreatedAt) FROM ExportBatches WHERE Kind='final' AND UndoneAt IS NULL AND CreatedBy IS NOT NULL AND Details LIKE ?", (f"{e['EmployeeNo']} %",)).fetchone()[0]
            r["PaidOn"] = r["PaidOn"] or (f or "")[:10] or None; r["Due"] = bool(r["VacDue"] or r["Hours"] or r["LeaveTaken"])
            if r["Due"] or waiting or (business_today() - last).days <= 180: out.append(r)
        return out

    @app.get("/api/reports/final-pay")
    @need("Reports.EmployeeTime")
    def rpt_final_pay():
        return jsonify(california=overtime_rule() == "CA", rows=[{k: v for k, v in r.items() if k != "weeks"} for r in final_pay_rows()])

    @app.post("/api/final-pay")
    @need("Employees.Admin")
    def final_pay_mark():
        emp = body().get("employee")
        with Tx():
            r = next((x for x in final_pay_rows() if x["EmployeeID"] == emp), None)
            if not r: raise ApiError(404, "Not found, or this person is still active.")
            if r["NotApproved"]: raise ApiError(409, f"{r['Employee']} has {r['NotApproved']:g} h not approved yet. Approve or correct that time first, so the final pay is complete.")
            if not r["Due"]: raise ApiError(409, "Nothing left to pay.")
            now = utcnow(); bid = conn().execute("INSERT INTO ExportBatches(Kind,CreatedAt,CreatedBy,Details,PayrollSnap) VALUES('final',?,?,?,1)", (now, g.user["name"], f"{r['EmployeeNo']} final pay: {r['Hours']:g} h worked, {r['VacDue']:g} h vacation")).lastrowid
            for w in r["weeks"]:
                for (dy, kind), h in w["deltas"].items(): conn().execute("INSERT INTO PayrollReported VALUES(?,?,?,?,?,1)", (bid, emp, dy, kind, h))
            if r["VacDue"]: conn().execute("INSERT INTO LeavePayouts(EmployeeID,Year,LeaveType,Hours,PaidDate,RecordedBy) VALUES(?,?,'Final',?,?,?)", (emp, int(r["LastDay"][:4]), r["VacDue"], business_today().isoformat(), g.user["id"]))
            audit("FinalPay", "Employees", emp, f"{r['Hours']:g} h worked and {r['VacDue']:g} h vacation marked paid")
        return jsonify(ok=True, hours=r["Hours"], vacation=r["VacDue"])

    @app.post("/api/final-pay/undo")
    @need("Employees.Admin")
    def final_pay_undo():
        emp = body().get("employee")
        with Tx():
            e = conn().execute("SELECT EmployeeNo,Status FROM Employees WHERE EmployeeID=?", (emp,)).fetchone()
            if not e: raise ApiError(404, "Not found.")
            if e["Status"] != "Inactive": raise ApiError(409, "This person is active again. The final pay record stays as history.")
            n = conn().execute("UPDATE ExportBatches SET UndoneAt=?,UndoneBy=?,UndoReason='final pay undone' WHERE Kind='final' AND UndoneAt IS NULL AND Details LIKE ?", (utcnow(), g.user["name"], f"{e['EmployeeNo']} %")).rowcount
            n += conn().execute("DELETE FROM LeavePayouts WHERE EmployeeID=? AND LeaveType='Final'", (emp,)).rowcount
            if not n: raise ApiError(404, "No final pay is recorded for this person.")
            audit("FinalPayUndo", "Employees", emp, "final pay record removed")
        return jsonify(ok=True)

    # ---------- activity log and search ----------
    @app.get("/api/audit")
    @need("Users.Admin")
    def audit_view():
        q = (request.args.get("q") or "").strip(); lim = min(max(int(request.args.get("limit") or 200), 1), 500)
        like = f"%{q}%"
        rows = conn().execute("""SELECT a.AuditID,a.EventDate,COALESCE(u.UserName,'system') UserName,a.ActionType,a.TableName,a.RecordID,a.Details FROM AuditLog a
              LEFT JOIN Users u ON u.UserID=a.UserID WHERE (?='' OR a.ActionType LIKE ? OR a.TableName LIKE ? OR a.RecordID LIKE ? OR a.Details LIKE ? OR u.UserName LIKE ?)
              ORDER BY a.AuditID DESC LIMIT ?""", (q, like, like, like, like, like, lim)).fetchall()
        return jsonify([dict(r) for r in rows])

    def project_visibility_cond(u):
        if sees_all_projects(u): return "1=1", []
        on = business_today().isoformat()
        mine = """EXISTS(SELECT 1 FROM ProjectAssignments a WHERE a.ProjectID=p.ProjectID AND a.EmployeeID=?
                 AND (a.AssignmentStart IS NULL OR a.AssignmentStart<=?) AND (a.AssignmentEnd IS NULL OR a.AssignmentEnd>=?))"""
        return (mine if visibility_mode() != "All" else f"(p.Restricted=0 OR {mine})"), [u["emp"], on, on]

    @app.get("/api/search")
    def search():
        u = current(); g.user = u; q = (request.args.get("q") or "").strip()
        if len(q) < 2: return jsonify(clients=[], projects=[], proposals=[])
        like = f"%{q}%"; out = {"clients": [], "projects": [], "proposals": []}; c = conn()
        if "Clients.View" in u["perms"]:
            out["clients"] = [dict(r) for r in c.execute("""SELECT ClientID,ClientNo,COALESCE(NULLIF(CompanyName,''),LastName) Name,Phone,Email FROM Clients
                WHERE CompanyName LIKE ? OR FirstName LIKE ? OR LastName LIKE ? OR ClientNo LIKE ? OR Email LIKE ? OR Phone LIKE ? ORDER BY Name LIMIT 8""", (like,) * 6)]
        if "Projects.View" in u["perms"]:
            cond, prm = project_visibility_cond(u)
            out["projects"] = [dict(r) for r in c.execute(f"""SELECT p.ProjectID,p.ProjectNo,p.ProjectName,p.ProjectAddress,p.Status FROM Projects p
                WHERE (p.ProjectNo LIKE ? OR p.ProjectName LIKE ? OR p.ProjectAddress LIKE ?) AND {cond} ORDER BY p.ProjectNo DESC LIMIT 8""", [like] * 3 + prm)]
        if "Proposals.View" in u["perms"]:
            out["proposals"] = [dict(r) for r in c.execute("""SELECT p.ProposalID,p.ProposalNo,p.ProjectSummary,p.ProjectLocationText,p.Status FROM Proposals p
                WHERE p.ProposalNo LIKE ? OR p.ProjectSummary LIKE ? OR p.ProjectLocationText LIKE ? ORDER BY p.ProposalNo DESC LIMIT 8""", (like,) * 3)]
        return jsonify(out)

    # ---------- expenses ----------
    @app.post("/api/expenses/<int:eid>/review")
    @need("Expenses.Approve")
    def expense_review(eid):
        with Tx():
            x = conn().execute("SELECT EmployeeID,ProjectID,Billable,ExportBatchID FROM Expenses WHERE ExpenseID=?", (eid,)).fetchone()
            if x and x["ExportBatchID"]: raise ApiError(409, f"This expense was exported to finance in batch {x['ExportBatchID']} and is locked.")
            d = request.get_json(silent=True) or {}
            if x and "billable" in d:
                nb = 1 if d["billable"] else 0
                if nb and not x["ProjectID"]: raise ApiError(400, "This expense has no project, so it cannot be charged to a client.")
                if nb != (x["Billable"] or 0): conn().execute("UPDATE Expenses SET Billable=? WHERE ExpenseID=?", (nb, eid)); audit("Edit", "Expenses", eid, f"billable {x['Billable'] or 0} -> {nb} at approval")
            if x and x["EmployeeID"] == g.user["emp"] and not may_self_approve("Expenses.Approve"): raise ApiError(403, "You cannot approve your own expense. Another reviewer must, or an administrator can mark you as the owner (Staff > Open > Owner: approves own time).")
            if not conn().execute("UPDATE Expenses SET FinancialReviewed=1,FinancialReviewedByUserID=?,FinancialReviewDate=? WHERE ExpenseID=?", (g.user["id"], business_today().isoformat(), eid)).rowcount:
                raise ApiError(404, "Not found.")
            audit("Review", "Expenses", eid, "reviewed")
        return jsonify(ok=True)

    def own_open_expense(eid):
        x = conn().execute("SELECT * FROM Expenses WHERE ExpenseID=?", (eid,)).fetchone()
        if not x: raise ApiError(404, "Not found.")
        if x["EmployeeID"] != g.user["emp"] and "Expenses.Admin" not in g.user["perms"]: raise ApiError(403, "Not permitted.")
        if x["FinancialReviewed"]: raise ApiError(409, "This expense was already reviewed. An administrator must remove the review first.")
        return x

    def chk_billable(x, d, sets, vals):
        """An expense can be charged to a client only if it has a project (after this edit)."""
        bill = d["Billable"] if "Billable" in d else x["Billable"]
        pid = (d["ProjectID"] or None) if "ProjectID" in d else x["ProjectID"]
        if bill and not pid: raise ApiError(400, "Pick a project to charge this to a client.")
        if not pid and "ProjectID" in d and x["Billable"] and "Billable" not in d: sets.append("Billable=?"); vals.append(0)

    @app.put("/api/expenses/<int:eid>")
    @need("Expenses.Edit")
    def expense_edit(eid):
        d = body()
        d.pop("Billable", None)
        if "ProjectID" in d and not d["ProjectID"] and not d.get("Overhead"): raise ApiError(400, "Choose a project, or Overhead if it is not for a project.")
        with Tx():
            x = own_open_expense(eid)
            sets, vals, ch = [], [], []
            if x["Miles"]:
                if "ExpenseDate" in d:
                    try: date.fromisoformat((d["ExpenseDate"] or "").strip())
                    except ValueError: raise ApiError(400, "ExpenseDate must be a date (YYYY-MM-DD).")
                    sets.append("ExpenseDate=?"); vals.append(d["ExpenseDate"].strip())
                if "ProjectID" in d:
                    pid = d["ProjectID"] or None
                    if pid: visible_project(int(pid), d.get("ExpenseDate") or x["ExpenseDate"])
                    sets.append("ProjectID=?"); vals.append(int(pid) if pid else None)
                if "ExpenseDate" in d and "Miles" not in d and mileage_rate(d["ExpenseDate"]) != mileage_rate(x["ExpenseDate"]): d["Miles"] = x["Miles"]      # moved to a day with another rate
                if "Miles" in d:
                    try: miles = float(d["Miles"]); assert 0 < miles <= 2000
                    except (ValueError, TypeError, AssertionError): raise ApiError(400, "Miles must be a number between 0 and 2000.")
                    nd = d.get("ExpenseDate") or x["ExpenseDate"]
                    rate = x["Amount"] / x["Miles"] if mileage_rate(nd) == mileage_rate(x["ExpenseDate"]) else mileage_rate(nd)          # keep the rate it was recorded at, unless the trip moved to another rate
                    sets += ["Miles=?", "Amount=?", "Description=?"]; vals += [miles, round(miles * rate, 2), f"{miles:g} mi @ ${rate:.3f}/mi"]
                    ch.append(f"miles {x['Miles']:g} -> {miles:g}")
                if "Billable" in d: sets.append("Billable=?"); vals.append(1 if d["Billable"] else 0)
                chk_billable(x, d, sets, vals)
                if not sets: raise ApiError(400, "Nothing to change.")
                conn().execute(f"UPDATE Expenses SET {','.join(sets)} WHERE ExpenseID=?", vals + [eid]); audit("Edit", "Expenses", eid, "mileage " + ("; ".join(ch) or ",".join(d)))
                return jsonify(ok=True)
            for k in ("ExpenseDate", "Category", "Vendor", "Description"):
                if k in d:
                    v = (d[k] or "").strip() or None
                    if k in ("ExpenseDate", "Category") and not v: raise ApiError(400, f"{k} is required.")
                    if k == "ExpenseDate":
                        try: date.fromisoformat(v)
                        except ValueError: raise ApiError(400, "ExpenseDate must be a date (YYYY-MM-DD).")
                    sets.append(f"{k}=?"); vals.append(v)
            if "Amount" in d:
                try: amt = float(d["Amount"]); assert amt > 0
                except (ValueError, TypeError, AssertionError): raise ApiError(400, "Amount must be a positive number.")
                sets.append("Amount=?"); vals.append(amt); ch.append(f"amount {x['Amount']} -> {amt}")
            if "ProjectID" in d:
                pid = d["ProjectID"] or None
                if pid: visible_project(int(pid), d.get("ExpenseDate") or x["ExpenseDate"])
                sets.append("ProjectID=?"); vals.append(int(pid) if pid else None)
            if "Reimbursable" in d: sets.append("Reimbursable=?"); vals.append(1 if d["Reimbursable"] else 0)
            if "Billable" in d: sets.append("Billable=?"); vals.append(1 if d["Billable"] else 0)
            chk_billable(x, d, sets, vals)
            if not sets: raise ApiError(400, "Nothing to change.")
            conn().execute(f"UPDATE Expenses SET {','.join(sets)} WHERE ExpenseID=?", vals + [eid])
            audit("Edit", "Expenses", eid, "; ".join(ch) or ",".join(d))
        return jsonify(ok=True)

    @app.delete("/api/expenses/<int:eid>")
    @need("Expenses.Edit")
    def expense_delete(eid):
        with Tx():
            x = own_open_expense(eid)
            conn().execute("DELETE FROM Expenses WHERE ExpenseID=?", (eid,))
            audit("Delete", "Expenses", eid, f"{x['ExpenseDate']} {x['Category']} {x['Amount']} {x['Vendor'] or ''}".strip())
        return jsonify(ok=True)

    @app.post("/api/expenses/<int:eid>/unreview")
    @need("Expenses.Approve")
    def expense_unreview(eid):
        with Tx():
            x = conn().execute("SELECT ExportBatchID FROM Expenses WHERE ExpenseID=?", (eid,)).fetchone()
            if x and x["ExportBatchID"]: raise ApiError(409, f"This expense was exported to finance in batch {x['ExportBatchID']} and is locked.")
            if not conn().execute("UPDATE Expenses SET FinancialReviewed=0,FinancialReviewedByUserID=NULL,FinancialReviewDate=NULL WHERE ExpenseID=?", (eid,)).rowcount: raise ApiError(404, "Not found.")
            audit("Unreview", "Expenses", eid, "review removed")
        return jsonify(ok=True)

    @app.get("/api/expenses")
    @need("Expenses.View")
    def expenses():
        u = g.user; sel = "SELECT x.*,p.ProjectNo,(SELECT LastName||', '||FirstName FROM Employees e WHERE e.EmployeeID=x.EmployeeID) Employee FROM Expenses x LEFT JOIN Projects p ON p.ProjectID=x.ProjectID"
        if {"Expenses.Admin", "Expenses.Approve"} & u["perms"]: rows = conn().execute(sel + " ORDER BY ExpenseDate DESC LIMIT 1000").fetchall()
        else: rows = conn().execute(sel + " WHERE x.EmployeeID=? ORDER BY ExpenseDate DESC LIMIT 1000", (u["emp"],)).fetchall()
        return jsonify([dict(r) for r in rows])

    def expense_day(d):
        try: d["ExpenseDate"] = date.fromisoformat(str(d["ExpenseDate"]).strip()).isoformat()
        except ValueError: raise ApiError(400, "ExpenseDate must be a date (YYYY-MM-DD).")

    @app.post("/api/expenses")
    @need("Expenses.Edit")
    def expense_create():
        d = body(); req(d, "ExpenseDate", "Amount", "Category"); expense_day(d)
        try: amt = float(d["Amount"])
        except ValueError: raise ApiError(400, "Amount must be a number.")
        if amt <= 0: raise ApiError(400, "Amount must be positive.")
        emp = d.get("EmployeeID") or g.user["emp"]
        if emp != g.user["emp"] and "Expenses.EnterForOthers" not in g.user["perms"]: raise ApiError(403, "Not permitted.")
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            if d.get("ProjectID"): visible_project(d["ProjectID"], d["ExpenseDate"])
            d.pop("Billable", None)          # approvers decide what is charged to a client, at review
            if not d.get("ProjectID") and not d.get("Overhead"): raise ApiError(400, "Choose a project, or Overhead if it is not for a project.")
            cur = conn().execute("""INSERT INTO Expenses(ProjectID,EmployeeID,ExpenseDate,Category,Vendor,Amount,Reimbursable,Billable,Description,FinancialReviewed,CreatedByUserID)
               VALUES(?,?,?,?,?,?,?,?,?,0,?)""", (d.get("ProjectID"), emp, d["ExpenseDate"], d["Category"], d.get("Vendor"), amt,
               1 if d.get("Reimbursable") else 0, 1 if d.get("Billable") else 0, d.get("Description"), g.user["id"]))
            audit("Create", "Expenses", cur.lastrowid)
            b, s = tx.done({"ExpenseID": cur.lastrowid}, 201)
        return jsonify(b), s


    # ---------- mileage (an expense with miles x rate; rate is a setting) ----------
    def mileage_rate(on=None):
        """Dollars per mile on a day. Before the first dated rate exists, the single setting counts."""
        r = conn().execute("SELECT Rate FROM MileageRates WHERE StartDate<=? ORDER BY StartDate DESC LIMIT 1", (on or business_today().isoformat(),)).fetchone()
        if r: return r[0]
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='MileageRate'").fetchone()
        return float(r[0]) if r and r[0] else 0.0

    @app.get("/api/settings/mileage-rate")
    @need("Expenses.View")
    def mrate_get(): return jsonify(rate=mileage_rate(), rows=[dict(r) for r in conn().execute("SELECT StartDate,Rate FROM MileageRates ORDER BY StartDate DESC")])

    @app.post("/api/settings/mileage-rate")
    @need("Users.Admin")
    def mrate_set():
        try: v = float(body().get("rate")); assert 0 < v < 5
        except (TypeError, ValueError, AssertionError): raise ApiError(400, "rate must be dollars per mile, e.g. 0.70.")
        with Tx():
            conn().execute("INSERT INTO Settings VALUES('MileageRate',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=?", (str(v), str(v))); audit("Setting", "Settings", "MileageRate", str(v))
            conn().execute("UPDATE MileageRates SET Rate=? WHERE StartDate=(SELECT MAX(StartDate) FROM MileageRates WHERE StartDate<=?)", (v, business_today().isoformat()))
        return jsonify(ok=True)

    @app.post("/api/mileage")
    @need("Expenses.Edit")
    def mileage_create():
        d = body(); req(d, "ExpenseDate", "Miles"); expense_day(d)
        try: miles = float(d["Miles"]); assert 0 < miles <= 2000
        except (ValueError, AssertionError): raise ApiError(400, "Miles must be a number between 0 and 2000.")
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            if d.get("ProjectID"): visible_project(d["ProjectID"], d["ExpenseDate"])
            d.pop("Billable", None)
            if not d.get("ProjectID") and not d.get("Overhead"): raise ApiError(400, "Choose a project, or Overhead if it is not for a project.")
            rate = mileage_rate(d["ExpenseDate"]); amt = round(miles * rate, 2)
            cur = conn().execute("""INSERT INTO Expenses(ProjectID,EmployeeID,ExpenseDate,Category,Amount,Reimbursable,Billable,Description,FinancialReviewed,CreatedByUserID,Miles)
               VALUES(?,?,?,?,?,1,?,?,0,?,?)""", (d.get("ProjectID"), g.user["emp"], d["ExpenseDate"], "Mileage", amt, 1 if d.get("Billable") else 0,
               d.get("Description") or f"{miles:g} mi @ ${rate:.3f}/mi", g.user["id"], miles))
            audit("Create", "Expenses", cur.lastrowid, f"mileage {miles} @ {rate}")
            b, s = tx.done({"ExpenseID": cur.lastrowid, "Amount": amt}, 201)
        return jsonify(b), s

    # ---------- project parties (client, owner, designer, contractor ...) ----------
    @app.get("/api/projects/<int:pj>/parties")
    @need("ProjectParties.View")
    def parties(pj):
        visible_project(pj)
        rows = conn().execute("""SELECT pp.ProjectPartyID,pp.ClientID,c.CompanyName,pp.ContactID,
            TRIM(COALESCE(k.FirstName,'')||' '||COALESCE(k.LastName,'')) ContactName,k.Email,k.Phone,
            r.RoleName,pp.ProjectPartyRoleID,pp.IsPrimary,pp.Notes FROM ProjectParties pp
            JOIN Clients c ON c.ClientID=pp.ClientID LEFT JOIN Contacts k ON k.ContactID=pp.ContactID
            JOIN ProjectPartyRoles r ON r.ProjectPartyRoleID=pp.ProjectPartyRoleID
            WHERE pp.ProjectID=? AND pp.EndDate IS NULL ORDER BY r.SortOrder,c.CompanyName""", (pj,)).fetchall()
        return jsonify([dict(r) for r in rows])

    @app.get("/api/party-roles")
    @need("ProjectParties.View")
    def party_roles():
        return jsonify([dict(r) for r in conn().execute("SELECT ProjectPartyRoleID,RoleName FROM ProjectPartyRoles WHERE IsActive=1 ORDER BY SortOrder")])

    @app.post("/api/projects/<int:pj>/parties")
    @need("ProjectParties.Edit")
    def party_add(pj):
        d = body(); req(d, "ClientID", "ProjectPartyRoleID")
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            visible_project(pj)
            if not conn().execute("SELECT 1 FROM Clients WHERE ClientID=?", (d["ClientID"],)).fetchone(): raise ApiError(400, "Unknown client.")
            if not conn().execute("SELECT 1 FROM ProjectPartyRoles WHERE ProjectPartyRoleID=? AND IsActive=1", (d["ProjectPartyRoleID"],)).fetchone(): raise ApiError(400, "Unknown role.")
            if d.get("ContactID") and not conn().execute("SELECT 1 FROM Contacts WHERE ContactID=? AND ClientID=?", (d["ContactID"], d["ClientID"])).fetchone():
                raise ApiError(400, "Contact does not belong to that company.")
            if conn().execute("SELECT 1 FROM ProjectParties WHERE ProjectID=? AND ClientID=? AND ProjectPartyRoleID=? AND EndDate IS NULL", (pj, d["ClientID"], d["ProjectPartyRoleID"])).fetchone():
                raise ApiError(409, "That company already has this role on the project.")
            if d.get("IsPrimary"):
                conn().execute("UPDATE ProjectParties SET IsPrimary=0 WHERE ProjectID=? AND ProjectPartyRoleID=? AND EndDate IS NULL", (pj, d["ProjectPartyRoleID"]))
            cur = conn().execute("""INSERT INTO ProjectParties(ProjectID,ClientID,ContactID,ProjectPartyRoleID,IsPrimary,StartDate,Notes,SourceType,CreatedAt,CreatedByUserID)
               VALUES(?,?,?,?,?,?,?,'Manual',?,?)""", (pj, d["ClientID"], d.get("ContactID"), d["ProjectPartyRoleID"], 1 if d.get("IsPrimary") else 0,
               business_today().isoformat(), d.get("Notes"), utcnow(), g.user["id"]))
            audit("Create", "ProjectParties", cur.lastrowid)
            b, s = tx.done({"ProjectPartyID": cur.lastrowid}, 201)
        return jsonify(b), s

    @app.delete("/api/parties/<int:ppid>")
    @need("ProjectParties.Edit")
    def party_end(ppid):
        with Tx():
            row = conn().execute("SELECT ProjectID FROM ProjectParties WHERE ProjectPartyID=? AND EndDate IS NULL", (ppid,)).fetchone()
            if not row: raise ApiError(404, "Not found.")
            visible_project(row[0])
            conn().execute("UPDATE ProjectParties SET EndDate=?,UpdatedAt=?,UpdatedByUserID=? WHERE ProjectPartyID=?", (business_today().isoformat(), utcnow(), g.user["id"], ppid))
            audit("End", "ProjectParties", ppid)
        return jsonify(ok=True)

    # ---------- workload: hours per employee per week (read-only) ----------
    @app.get("/api/workload")
    @need("Reports.EmployeeTime")
    def workload():
        today = business_today(); mon = today - timedelta(days=today.weekday())
        weeks = [(mon - timedelta(days=7 * i)).isoformat() for i in range(3, -1, -1)]
        out = []
        for e in conn().execute("SELECT EmployeeID,FirstName,LastName FROM Employees WHERE Status='Active' AND COALESCE(TimeMethod,'Report')<>'None' ORDER BY LastName"):
            row = {"Employee": f"{e['LastName']}, {e['FirstName']}", "OpenProjects": conn().execute(
                "SELECT COUNT(*) FROM ProjectAssignments WHERE EmployeeID=? AND AssignmentEnd IS NULL", (e["EmployeeID"],)).fetchone()[0]}
            for w in weeks:
                end = (date.fromisoformat(w) + timedelta(days=6)).isoformat()
                row["w" + w] = conn().execute("SELECT COALESCE(SUM(Hours),0) FROM TimeEntries WHERE EmployeeID=? AND WorkDate>=? AND WorkDate<=? AND ApprovalStatus IN ('Approved','Pending')",
                                              (e["EmployeeID"], w, end)).fetchone()[0]
            out.append(row)
        return jsonify(weeks=weeks, rows=out)

    # ---------- reports / dashboard ----------
    @app.get("/api/reports/employee-time")
    @need("Reports.EmployeeTime")
    def rpt_emp_time():
        a = [request.args.get("from", "0000-01-01"), request.args.get("to", "9999-12-31")]
        rows = conn().execute("""SELECT e.EmployeeNo,e.LastName||', '||e.FirstName Employee,
          SUM(CASE WHEN t.ApprovalStatus='Approved' THEN t.Hours ELSE 0 END) ApprovedHours,
          SUM(CASE WHEN t.ApprovalStatus='Pending' THEN t.Hours ELSE 0 END) PendingHours,
          SUM(CASE WHEN t.ApprovalStatus='Approved' AND t.Billable=1 THEN t.Hours ELSE 0 END) BillableHours
          FROM Employees e JOIN TimeEntries t ON t.EmployeeID=e.EmployeeID WHERE t.WorkDate>=? AND t.WorkDate<=?
          GROUP BY e.EmployeeID ORDER BY e.LastName""", a).fetchall()
        return jsonify([dict(r) for r in rows])


    # ---------- payroll-hours report (hours only; not payroll) ----------
    def pay_period(day=None):
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='PayPeriodAnchor'").fetchone()
        anchor = date.fromisoformat(r[0]) if r else date(2026, 1, 5)
        d = date.fromisoformat(day) if day else business_today()
        start = anchor + timedelta(days=((d - anchor).days // 14) * 14)
        return start, start + timedelta(days=13)

    @app.post("/api/settings/payperiod")
    @need("Users.Admin")
    def payperiod_set():
        d = body()
        try: a = date.fromisoformat(d.get("anchor"))
        except (TypeError, ValueError): raise ApiError(400, "anchor must be a date (first day of any pay period).")
        with Tx():
            if (a - pay_period(None)[0]).days % 14 and conn().execute("SELECT 1 FROM ExportBatches WHERE Kind IN ('finance','final') AND UndoneAt IS NULL").fetchone():
                raise ApiError(409, "Payroll was already exported with the current pay periods. Moving them would pay some days twice or skip them. Choose a day that starts one of the current periods.")
            conn().execute("INSERT INTO Settings VALUES('PayPeriodAnchor',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=?", (a.isoformat(), a.isoformat())); audit("Setting", "Settings", "PayPeriodAnchor", a.isoformat())
        return jsonify(ok=True)

    def overtime_rule():
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='OvertimeRule'").fetchone()
        return r[0] if r and r[0] in ("CA", "Federal", "None") else "CA"

    # ---------- finance export (one package, every item marked once so nothing is missed or counted twice) ----------
    def csv_bytes(header, rows, exact=False):
        """Text that starts like a formula gets a ' in front, so Excel shows it and never runs it. exact = files that Manager.io reads."""
        import csv, io
        plain = lambda v: "'" + v if isinstance(v, str) and v[:1] in ("=", "+", "-", "@", "\t") and not exact else v
        b = io.StringIO(); w = csv.writer(b); w.writerow(header); w.writerows([plain(v) for v in r] for r in rows); return b.getvalue().encode("utf-8-sig")

    def last_period_day():
        s, _ = pay_period(None); return (s - timedelta(days=1)).isoformat()

    # What each payroll file reported is kept day by day (PayrollReported), so hours or time off approved after their pay period
    # was exported (or corrected later) are found and sent once, with the next export. Nobody goes unpaid because of a late approval.
    def payroll_current(emp, a, z):
        """{(day, kind): approved hours} for one employee; kind is Work, Vacation, Sick or Unpaid."""
        out = {(r[0], "Work"): r[1] for r in conn().execute("SELECT WorkDate,SUM(Hours) FROM TimeEntries WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ? AND ApprovalStatus='Approved' GROUP BY WorkDate", (emp, a, z))}
        for o in conn().execute("SELECT * FROM TimeOff WHERE EmployeeID=? AND Status='Approved' AND StartDate<=? AND EndDate>=?", (emp, z, a)):
            d, last = max(date.fromisoformat(o["StartDate"]), date.fromisoformat(a)), min(date.fromisoformat(o["EndDate"]), date.fromisoformat(z))
            while d <= last:
                if d.weekday() < 5: k = (d.isoformat(), o["LeaveType"]); out[k] = out.get(k, 0.0) + o["HoursPerDay"]
                d += timedelta(days=1)
        return out

    def payroll_reported():
        """{employee: {(day, kind): hours}} already sent to payroll. A newer export of the same period replaces the older one."""
        rep, final = {}, {}                                                          # final pay is kept apart: a payroll export never holds those hours, so it must not replace them
        for b in conn().execute("SELECT BatchID,Kind,PeriodStart,PeriodEnd FROM ExportBatches WHERE Kind IN ('finance','final') AND UndoneAt IS NULL ORDER BY BatchID").fetchall():
            for m in rep.values() if b["Kind"] == "finance" else ():
                for k in [k for k in m if b["PeriodStart"] <= k[0] <= b["PeriodEnd"]]: del m[k]
            for r in conn().execute("SELECT EmployeeID,WorkDate,Kind,Hours FROM PayrollReported WHERE BatchID=?", (b["BatchID"],)):
                m = (rep if b["Kind"] == "finance" else final).setdefault(r["EmployeeID"], {}); k = (r["WorkDate"], r["Kind"]); m[k] = m.get(k, 0.0) + r["Hours"]
        for e, f in final.items():
            m = rep.setdefault(e, {})
            for k, h in f.items(): m[k] = m.get(k, 0.0) + h
        return rep

    def final_paid(emp, a, z):
        """{(day, kind): hours} already covered by this person's final pay."""
        return {(r[0], r[1]): r[2] for r in conn().execute("""SELECT r.WorkDate,r.Kind,SUM(r.Hours) FROM PayrollReported r JOIN ExportBatches b ON b.BatchID=r.BatchID WHERE b.Kind='final' AND b.UndoneAt IS NULL
                                          AND r.EmployeeID=? AND r.WorkDate BETWEEN ? AND ? GROUP BY r.WorkDate,r.Kind""", (emp, a, z))}

    def late_payroll(before, only=None, lo=None):
        """Differences for weeks before the pay period that starts on `before`, back to the first period ever exported (or `lo`)."""
        lo = conn().execute("SELECT MIN(PeriodStart) FROM ExportBatches WHERE Kind='finance'").fetchone()[0] or lo
        if not lo or lo >= before: return []
        z = (date.fromisoformat(before) - timedelta(days=1)).isoformat(); rep = payroll_reported(); rule = overtime_rule(); out = []
        for e in conn().execute("SELECT EmployeeID,EmployeeNo,LastName||', '||FirstName Name,Exempt FROM Employees ORDER BY LastName").fetchall():
            if only and e["EmployeeID"] != only: continue
            now = payroll_current(e["EmployeeID"], lo, z); old = {k: v for k, v in rep.get(e["EmployeeID"], {}).items() if lo <= k[0] <= z}
            diff = {k: round(now.get(k, 0.0) - old.get(k, 0.0), 2) for k in set(now) | set(old)}; diff = {k: v for k, v in diff.items() if abs(v) >= 0.01}
            wk = date.fromisoformat(before) - timedelta(days=7)
            while wk + timedelta(days=6) >= date.fromisoformat(lo):
                days = [(wk + timedelta(days=i)).isoformat() for i in range(7)]; dd = {k: v for k, v in diff.items() if k[0] in days}
                if dd:
                    w_now, w_old = [now.get((x, "Work"), 0.0) for x in days], [old.get((x, "Work"), 0.0) for x in days]
                    a_, b_ = (split_week(w_now, rule), split_week(w_old, rule)) if not e["Exempt"] and rule != "None" else ((sum(w_now), 0, 0), (sum(w_old), 0, 0))
                    g_ = lambda kind: round(sum(v for k, v in dd.items() if k[1] == kind), 2)
                    out.append({"EmployeeID": e["EmployeeID"], "EmployeeNo": e["EmployeeNo"], "Employee": e["Name"], "WeekOf": days[0], "Before": round(sum(w_old), 2), "Now": round(sum(w_now), 2), "Hours": g_("Work"),
                                "Regular": round(a_[0] - b_[0], 2), "OT15": round(a_[1] - b_[1], 2), "DT20": round(a_[2] - b_[2], 2), "Vacation": g_("Vacation"), "Sick": g_("Sick"), "Unpaid": g_("Unpaid"), "deltas": dd})
                wk -= timedelta(days=7)
        return sorted(out, key=lambda r: (r["Employee"], r["WeekOf"]))

    def finance_status(day):
        c = conn(); pd = payroll_data(day)
        batch = c.execute("SELECT BatchID,CreatedAt,CreatedBy FROM ExportBatches WHERE Kind='finance' AND UndoneAt IS NULL AND PeriodStart=? ORDER BY BatchID DESC LIMIT 1", (pd["start"],)).fetchone()
        ready = c.execute("SELECT COUNT(*),COALESCE(SUM(Amount),0) FROM Expenses WHERE FinancialReviewed=1 AND ExportBatchID IS NULL").fetchone()
        unrev = c.execute("SELECT COUNT(*) FROM Expenses WHERE FinancialReviewed=0").fetchone()[0]
        th = c.execute("SELECT COUNT(*),COALESCE(SUM(Hours),0) FROM TimeEntries WHERE ApprovalStatus='Approved' AND ProjectID IS NOT NULL AND ExportBatchID IS NULL AND WorkDate<=?", (pd["end"],)).fetchone()
        blockers = [{"employee": r["Employee"], "why": ("Time not approved" if r["PendingHours"] else "Needs review") + ("; " + "; ".join(r["Flags"]) if r["Flags"] else "")} for r in pd["rows"] if not r["Final"]]
        return {"periodStart": pd["start"], "periodEnd": pd["end"], "periodOpen": pd["end"] >= business_today().isoformat(), "payrollExported": dict(batch) if batch else None,
                "payrollBlockers": blockers, "expensesReady": ready[0], "expensesReadyTotal": round(ready[1], 2), "expensesUnreviewed": unrev, "projectHoursReady": round(th[1], 2), "projectEntriesReady": th[0],
                "late": [{k: v for k, v in r.items() if k != "deltas"} for r in late_payroll(pd["start"])]}

    @app.get("/api/finance/status")
    @need("Expenses.Admin", "Reports.EmployeeTime")
    def finance_stat():
        try: day = request.args.get("date") or last_period_day(); date.fromisoformat(day)
        except ValueError: raise ApiError(400, "date must be YYYY-MM-DD.")
        out = finance_status(day)
        out["batches"] = [dict(r) for r in conn().execute("SELECT BatchID,CreatedAt,CreatedBy,PeriodStart,PeriodEnd,Details,UndoneAt,UndoneBy,UndoReason FROM ExportBatches WHERE Kind='finance' ORDER BY BatchID DESC LIMIT 20")]
        return jsonify(out)

    @app.post("/api/finance/export")
    @need("Expenses.Admin", "Reports.EmployeeTime")
    def finance_export():
        import zipfile, io
        d = body(); force = bool(d.get("force")); redo = bool(d.get("reexport"))
        try: day = d.get("date") or last_period_day(); date.fromisoformat(day)
        except ValueError: raise ApiError(400, "date must be YYYY-MM-DD.")
        mu, mk = mgr_cfg(); lk, lk_bad = {"customers": {}, "accounts": {}, "projects": {}}, []
        if mu and mk:                                                                    # read Manager before the transaction: a slow Manager must not block other users
            try: lk, lk_bad = mgr.lookup(mu, mk, ttl=0)
            except Exception: lk_bad = ["Manager.io could not be read"]
        with Tx():
            st = finance_status(day)
            if st["periodOpen"] and not force: raise ApiError(409, "This pay period has not ended yet. Export it after the last day, or tick the override.")
            if st["payrollBlockers"] and not force: raise ApiError(409, "Payroll hours are not final for: " + ", ".join(b["employee"] for b in st["payrollBlockers"]) + ". Fix them first, or tick the override (items stay flagged).")
            if st["payrollExported"] and not redo: raise ApiError(409, f"This pay period was already exported in batch {st['payrollExported']['BatchID']}. Use re-export to produce it again.")
            pd = payroll_data(day)
            payroll = csv_bytes(["Employee No", "Employee", *pd["days"], "Approved hrs", "Pending hrs", "Vacation", "Sick", "Unpaid", "Regular hrs", "OT 1.5x hrs", "DT 2x hrs", "Final", "Flags"],
                [[r["EmployeeNo"], r["Employee"], *[round(r["days"][x]["approved"] + r["days"][x]["leave"], 2) for x in pd["days"]], r["ApprovedHours"], r["PendingHours"], r["Vacation"], r["Sick"], r["Unpaid"], r["Regular"], r["OT15"], r["DT20"], "Yes" if r["Final"] else "No", "; ".join(r["Flags"])] for r in pd["rows"]])
            ex = conn().execute("""SELECT x.ExpenseID,x.ExpenseDate,(SELECT LastName||', '||FirstName FROM Employees e WHERE e.EmployeeID=x.EmployeeID) Emp,p.ProjectNo,x.Category,x.Vendor,x.Amount,x.Reimbursable,x.Billable,x.Miles,x.Description,
                 p.ProjectName,p.FeeType,p.ContractAmount,p.HourlyRate,(SELECT COALESCE(NULLIF(c.CompanyName,''),c.LastName) FROM Clients c WHERE c.ClientID=p.ClientID) Client
                 FROM Expenses x LEFT JOIN Projects p ON p.ProjectID=x.ProjectID WHERE x.FinancialReviewed=1 AND x.ExportBatchID IS NULL ORDER BY x.ExpenseDate,x.ExpenseID""").fetchall()
            late = late_payroll(pd["start"])
            late_csv = csv_bytes(["Employee No", "Employee", "Week of", "Hours already reported", "Hours now approved", "Late hrs to pay", "Regular hrs", "OT 1.5x hrs", "DT 2x hrs", "Vacation", "Sick", "Unpaid"],
                [[r["EmployeeNo"], r["Employee"], r["WeekOf"], r["Before"], r["Now"], r["Hours"], r["Regular"], r["OT15"], r["DT20"], r["Vacation"], r["Sick"], r["Unpaid"]] for r in late])
            total = round(sum(r["Amount"] for r in ex), 2)
            te = conn().execute("""SELECT t.TimeEntryID,t.WorkDate,p.ProjectNo,p.ProjectName,p.FeeType,p.ContractAmount,p.HourlyRate,(SELECT COALESCE(NULLIF(c.CompanyName,''),c.LastName) FROM Clients c WHERE c.ClientID=p.ClientID) Client,
                 e.LastName||', '||e.FirstName Emp,t.Activity,t.Hours,t.Billable,t.BillingRate FROM TimeEntries t JOIN Projects p ON p.ProjectID=t.ProjectID JOIN Employees e ON e.EmployeeID=t.EmployeeID
                 WHERE t.ApprovalStatus='Approved' AND t.ExportBatchID IS NULL AND t.WorkDate<=? ORDER BY p.ProjectNo,t.WorkDate,e.LastName""", (pd["end"],)).fetchall()
            cur = conn().execute("INSERT INTO ExportBatches(Kind,CreatedAt,CreatedBy,PeriodStart,PeriodEnd,Details,PayrollSnap) VALUES('finance',?,?,?,?,?,1)",
                                 (utcnow(), g.user["name"], pd["start"], pd["end"], f"{len(pd['rows'])} payroll rows; " + (f"{len(late)} late payroll rows; " if late else "") + f"{len(te)} time entries; {len(ex)} expenses ${total:.2f}" + ("; override" if force else "") + ("; re-export" if redo else "")))
            bid = cur.lastrowid
            for r in pd["rows"]:
                fp = final_paid(r["EmployeeID"], pd["start"], pd["end"])
                for (dy, kind), h in payroll_current(r["EmployeeID"], pd["start"], pd["end"]).items():
                    h = round(h - fp.get((dy, kind), 0.0), 2)
                    if h: conn().execute("INSERT INTO PayrollReported VALUES(?,?,?,?,?,0)", (bid, r["EmployeeID"], dy, kind, h))
            for r in late:
                for (dy, kind), h in r["deltas"].items(): conn().execute("INSERT INTO PayrollReported VALUES(?,?,?,?,?,1)", (bid, r["EmployeeID"], dy, kind, h))
            if ex: conn().execute(f"UPDATE Expenses SET ExportBatchID=? WHERE ExpenseID IN ({','.join('?'*len(ex))})", [bid] + [r["ExpenseID"] for r in ex])
            if te: conn().execute(f"UPDATE TimeEntries SET ExportBatchID=? WHERE TimeEntryID IN ({','.join('?'*len(te))})", [bid] + [r["TimeEntryID"] for r in te])
            def amt(r):
                if not r["Billable"] or r["FeeType"] == "Fixed": return None
                rate = r["HourlyRate"] or r["BillingRate"] or 0; return round(r["Hours"] * rate, 2)
            hrs_csv = csv_bytes(["Project", "Client", "Project name", "Date", "Employee", "Activity", "Hours", "Billable", "Fee type", "Rate used", "Amount (T&M/NTE only)", "Batch"],
                [[r["ProjectNo"], r["Client"], r["ProjectName"], r["WorkDate"], r["Emp"], r["Activity"], r["Hours"], "Yes" if r["Billable"] else "No", r["FeeType"], (r["HourlyRate"] or r["BillingRate"] or "") if r["Billable"] and r["FeeType"] != "Fixed" else "", amt(r), bid] for r in te])
            tot = {}
            for r in te:
                t = tot.setdefault(r["ProjectNo"], {"c": r["Client"], "n": r["ProjectName"], "f": r["FeeType"], "fee": r["ContractAmount"], "rate": r["HourlyRate"], "h": 0.0, "bh": 0.0, "a": 0.0, "x": 0.0, "L": {}}); t["h"] += r["Hours"]
                if r["Billable"]: t["bh"] += r["Hours"]
                t["a"] += amt(r) or 0
                if r["Billable"] and r["FeeType"] != "Fixed":
                    ln = t["L"].setdefault((r["Emp"], r["HourlyRate"] or r["BillingRate"] or 0), [0.0]); ln[0] += r["Hours"]
            for r in ex:
                if not r["Billable"] or not r["ProjectNo"] or not r["Amount"]: continue
                t = tot.setdefault(r["ProjectNo"], {"c": r["Client"], "n": r["ProjectName"], "f": r["FeeType"], "fee": r["ContractAmount"], "rate": r["HourlyRate"], "h": 0.0, "bh": 0.0, "a": 0.0, "x": 0.0, "L": {}})
                t["x"] += r["Amount"]
                miles = f"{r['Miles']:g} mi" if r["Miles"] and f"{r['Miles']:g} mi" not in (r["Description"] or "") else ""
                what = " - ".join(str(x).strip() for x in (r["Category"], r["Vendor"], miles, r["Description"]) if x and str(x).strip())
                t.setdefault("X", []).append((f"{r['ProjectNo']} Expense {r['ExpenseDate']}: {what}"[:200], 1, round(r["Amount"], 2)))
            totals_csv = csv_bytes(["Project", "Client", "Project name", "Fee type", "Fee / cap", "Hours", "Billable hours", "Billable labor amount (T&M/NTE)", "Billable expenses", "Batch"],
                [[k, v["c"], v["n"], v["f"], v["fee"], round(v["h"], 2), round(v["bh"], 2), round(v["a"], 2), round(v["x"], 2), bid] for k, v in sorted(tot.items())])
            acct = (conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ManagerRevenueAccount'").fetchone() or [""])[0] or ""
            dd_ = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ManagerDueDays'").fetchone(); due_days = int(dd_[0]) if dd_ and str(dd_[0]).isdigit() else 30
            inv_rows = []; maxn = 1; norate = 0; unmatched = set()
            ak_ = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ManagerRevenueAccountKey'").fetchone()
            acct_key = (ak_[0].strip() if ak_ and ak_[0] else "") or lk["accounts"].get(acct.strip().lower())
            for k, v in sorted(tot.items()):
                if v["f"] == "Fixed" or v["a"] <= 0: lines = []                          # Fixed-fee hours are billed by milestone; its billable expenses still go out
                elif v["rate"]: lines = [(f"Engineering services {k} - {v['bh']:.2f} h through {pd['end']}", round(v["bh"], 2), v["rate"])]   # one flat rate for everyone
                else: lines = [(f"{k} {emp} - {ln[0]:.2f} h through {pd['end']}" + ("" if rate else " - NO RATE SET"), round(ln[0], 2), rate) for (emp, rate), ln in sorted(v["L"].items())]
                norate += sum(1 for x in lines if not x[2]); lines += v.get("X", [])      # billable expenses at cost, one line each
                if not lines: continue
                maxn = max(maxn, len(lines))
                arch = conn().execute("""SELECT GROUP_CONCAT(COALESCE(NULLIF(c.Firm,''),TRIM(COALESCE(c.FirstName,'')||' '||c.LastName)),', ') FROM Contacts c JOIN Projects p ON p.ClientID=c.ClientID
                                          WHERE p.ProjectNo=? AND c.Role='Architect'""", (k,)).fetchone()[0]
                cust = lk["customers"].get((v["c"] or "").strip().lower())
                if not cust: unmatched.add(f"customer '{v['c']}'")
                pkey = lk["projects"].get(k.lower())
                if not pkey: unmatched.add(f"project '{k}'")
                row = [business_today().isoformat(), "By", (business_today() + timedelta(days=due_days)).isoformat(), f"{k}-B{bid}", cust or v["c"], f"{k} {v['n']}" + (f" (Architect: {arch})" if arch else "")]
                for d_, q_, pr_ in lines: row += [acct_key or acct, d_, q_, pr_, pkey or ""]
                inv_rows.append(row)
            if inv_rows and not acct_key:
                unmatched.add(f"account '{acct}' (check the name, or paste the account key in Settings > Finance export)" if acct else "revenue account (none set in Settings > Finance export)")
            unrated = sorted({f"{r['Emp']} on {r['ProjectNo']}" for r in te if r["Billable"] and r["FeeType"] != "Fixed" and not (r["HourlyRate"] or r["BillingRate"])})
            overcap = []                                                                 # NTE: billable labor already exported plus this batch, against the cap
            for k, v in sorted(tot.items()):
                if v["f"] != "NTE" or not v["fee"] or v["a"] <= 0: continue
                used = conn().execute("""SELECT COALESCE(SUM(t.Hours*COALESCE(NULLIF(p.HourlyRate,0),t.BillingRate,0)),0) FROM TimeEntries t JOIN Projects p ON p.ProjectID=t.ProjectID
                     WHERE p.ProjectNo=? AND t.ApprovalStatus='Approved' AND t.Billable=1 AND t.ExportBatchID IS NOT NULL""", (k,)).fetchone()[0]     # this batch is already marked
                if round(used, 2) > round(v["fee"], 2):
                    overcap.append(f"over the not-to-exceed cap: {k} reaches ${used:,.2f} of ${v['fee']:,.2f} with this export's ${v['a']:,.2f} of labor")
            if not d.get("allowMissing"):                                                # raising here rolls everything back: no hours are marked exported
                probs = overcap + [f"no billing rate: {x}" for x in unrated]
                if mu and mk and inv_rows:
                    probs += [f"not read from Manager.io: {x}" for x in lk_bad if not x.startswith("accounts")] + [f"not found in Manager.io: {x}" for x in sorted(unmatched)]
                if probs: raise ApiError(409, "Nothing was exported. Check first: " + "; ".join(probs) + ".", missing=probs)
            hdr = ["IssueDate", "DueDate", "DueDateDate", "Reference", "Customer", "Description"] + [f"Lines.{n}.{c}" for n in range(1, maxn + 1) for c in ("Account", "LineDescription", "Qty", "SalesUnitPrice", "Project")]
            inv_csv = csv_bytes(hdr, [r + [""] * (len(hdr) - len(r)) for r in inv_rows], True)
            exp_csv = csv_bytes(["Date", "Employee", "Project", "Category", "Vendor", "Amount", "Reimbursable", "Billable", "Miles", "Description", "Batch"],
                [[r["ExpenseDate"], r["Emp"], r["ProjectNo"], r["Category"], r["Vendor"], r["Amount"], "Yes" if r["Reimbursable"] else "No", "Yes" if r["Billable"] else "No", r["Miles"], r["Description"], bid] for r in ex])
            readme = (f"{app_name()} finance export, batch {bid}\r\nCreated {utcnow()} UTC by {g.user['name']}\r\nPay period {pd['start']} to {pd['end']}\r\n"
                      f"payroll-hours.csv: {len(pd['rows'])} employees (hours report only, not payroll)\r\n" + (f"payroll-late-hours.csv: PAY THESE TOO. {len(late)} row(s) approved or corrected after their pay period was exported; they are not in payroll-hours.csv and will not be repeated in a later export\r\n" if late else "") + f"manager-draft-invoices.csv: {len(inv_rows)} draft invoices (T&M/NTE labor, plus billable expenses of any project at cost, one line each) in Manager's Batch Create column names, one line per person at their own rate (or one line if the project has a flat rate; {norate} line(s) have no rate and say NO RATE SET). Fixed-fee projects are billed by finance by milestone. If there are 0 draft invoices, either no billable T&M/NTE time was approved and not yet exported, or it was exported in an earlier batch. Reference is automatic (project no + batch). Manager's Batch Create needs Manager's internal keys for Customer, Account and Project; this app looks them up by name through the Manager link. "+("NOT FOUND IN MANAGER (those cells keep the plain name and will import blank): "+", ".join(sorted(unmatched))+". Make the names identical in Manager and CRC, or fix them in Manager. " if unmatched else "All names were found in Manager. ")+f"Test with one row first.\r\nproject-hours.csv: {len(te)} approved time entries by project with rates and amounts, to support invoices (each is now marked exported)\r\nexpenses-and-mileage.csv: {len(ex)} reviewed expenses, ${total:.2f}; each is now marked exported and will not appear again\r\n"
                      + "".join(f"WARNING: {x}. Reduce the invoice in Manager.io or agree the extra with the client.\r\n" for x in overcap)
                      + ("Override used: some payroll rows were not final (see Flags column).\r\n" if force and st["payrollBlockers"] else "")).encode()
            buf = io.BytesIO()
            with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
                z.writestr("payroll-hours.csv", payroll)
                if late: z.writestr("payroll-late-hours.csv", late_csv)
                z.writestr("expenses-and-mileage.csv", exp_csv); z.writestr("project-hours.csv", hrs_csv); z.writestr("manager-draft-invoices.csv", inv_csv); z.writestr("README.txt", readme)
            folder = Path(app.config["DATA_DIR"]) / "exports"; folder.mkdir(exist_ok=True); (folder / f"batch-{bid}.zip").write_bytes(buf.getvalue())
            audit("Export", "ExportBatches", bid, f"{pd['start']}..{pd['end']} {len(ex)} expenses")
        nbill = sum(1 for r_ in te if r_["Billable"] and r_["FeeType"] != "Fixed")
        why = "" if inv_rows else ("no approved time that has not been exported already (exported hours never appear again)" if not te else
              "the exported time is all on Fixed-fee projects or marked non-billable" if not nbill else "billable time has no rate set")
        r = app.response_class(buf.getvalue(), mimetype="application/zip"); r.headers["X-Draft-Invoices"] = str(len(inv_rows)); r.headers["X-Draft-Note"] = why; r.headers["X-Late-Rows"] = str(len(late)); r.headers["Content-Disposition"] = f"attachment; filename=crc-finance-batch-{bid}.zip"; return r

    @app.post("/api/finance/batches/<int:bid>/undo")
    @need("Expenses.Admin", "Reports.EmployeeTime")
    def finance_undo(bid):
        """Release the hours and expenses of one export so they can be exported again. Refused while Manager still holds an invoice from it (double billing)."""
        d = body(); why = (d.get("reason") or "").strip()[:300]
        if not why: raise ApiError(400, "A reason is required to undo an export.")
        if d.get("confirm") is not True: raise ApiError(400, "Confirm that no invoice, payroll or expense entry made from this export is still in use.")
        u, k = mgr_cfg()
        if u and k:
            try: inv = mgr.invoices(u, k, ttl=0)
            except mgr.ManagerError as e: raise ApiError(502, f"Could not check Manager.io for invoices from this export, so nothing was undone. {e}")
            refs = sorted({str(i.get("reference")).strip() for i in inv if str(i.get("reference") or "").strip().upper().endswith(f"-B{bid}")})
            if refs: raise ApiError(409, "Manager.io still has invoices from this export: " + ", ".join(refs) + ". Delete them in Manager.io first, or the hours would be billed twice.")
        with Tx():
            b = conn().execute("SELECT UndoneAt FROM ExportBatches WHERE BatchID=? AND Kind='finance'", (bid,)).fetchone()
            if not b: raise ApiError(404, "Not found.")
            if b["UndoneAt"]: raise ApiError(409, f"Batch {bid} was already undone.")
            nt = conn().execute("UPDATE TimeEntries SET ExportBatchID=NULL WHERE ExportBatchID=?", (bid,)).rowcount
            nx = conn().execute("UPDATE Expenses SET ExportBatchID=NULL WHERE ExportBatchID=?", (bid,)).rowcount
            conn().execute("UPDATE ExportBatches SET UndoneAt=?,UndoneBy=?,UndoReason=? WHERE BatchID=?", (utcnow(), g.user["name"], why, bid))
            audit("UndoExport", "ExportBatches", bid, f"{nt} time entries, {nx} expenses released: {why}")
        return jsonify(ok=True, timeEntries=nt, expenses=nx)

    @app.get("/api/finance/batches/<int:bid>/download")
    @need("Expenses.Admin", "Reports.EmployeeTime")
    def finance_download(bid):
        from flask import send_file
        b = conn().execute("SELECT UndoneAt FROM ExportBatches WHERE BatchID=?", (bid,)).fetchone()
        if b and b["UndoneAt"]: raise ApiError(409, f"Batch {bid} was undone. Its file must not be used; export again.")
        p = Path(app.config["DATA_DIR"]) / "exports" / f"batch-{bid}.zip"
        if not p.is_file(): raise ApiError(404, "Not found.")
        return send_file(p, as_attachment=True, download_name=f"crc-finance-batch-{bid}.zip")

    @app.get("/api/finance/manager-setup")
    @need("Expenses.Admin", "Reports.EmployeeTime")
    def manager_setup():
        """Clients and projects that are not in Manager.io yet, as Manager.io Batch Create files. Import these BEFORE exporting invoices."""
        import io, zipfile
        u, k = mgr_cfg()
        if not u or not k: raise ApiError(409, "Manager.io is not connected (Settings > Accounting and backups).")
        try: lk, bad = mgr.lookup(u, k, ttl=0)
        except mgr.ManagerError as e: raise ApiError(502, str(e))
        bad = [b for b in bad if not b.startswith("accounts")]                           # accounts are not needed for the setup files
        if bad: raise ApiError(502, "Could not read Manager.io: " + "; ".join(bad))
        # what a draft invoice can name: open T&M/NTE projects, and any project with a billable expense waiting for export
        want = """((p.FeeType IN ('T&M','NTE') AND p.Status NOT IN ('Cancelled'))
                   OR EXISTS(SELECT 1 FROM Expenses x WHERE x.ProjectID=p.ProjectID AND x.Billable=1 AND x.FinancialReviewed=1 AND x.ExportBatchID IS NULL))"""
        cl = conn().execute("""SELECT DISTINCT COALESCE(NULLIF(c.CompanyName,''),c.LastName) Name,
              (SELECT k.Email FROM Contacts k WHERE k.ClientID=c.ClientID ORDER BY k.IsPrimary DESC,k.ContactID LIMIT 1) Email
              FROM Clients c JOIN Projects p ON p.ClientID=c.ClientID WHERE """ + want).fetchall()
        newc = [r for r in cl if r["Name"] and r["Name"].strip().lower() not in lk["customers"]]
        pj = conn().execute(f"SELECT p.ProjectNo,p.ProjectName FROM Projects p WHERE {want} ORDER BY p.ProjectNo").fetchall()
        newp = [r for r in pj if r["ProjectNo"].lower() not in lk["projects"]]
        cc = csv_bytes(["Name", "Email"], [[r["Name"], r["Email"] or ""] for r in newc], True)
        pc = csv_bytes(["Name", "Inactive"], [[f"{r['ProjectNo']} {r['ProjectName'] or ''}".strip(), "FALSE"] for r in newp], True)
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, "w", zipfile.ZIP_DEFLATED) as z:
            z.writestr("manager-new-customers.csv", cc); z.writestr("manager-new-projects.csv", pc)
            z.writestr("README.txt", (f"{len(newc)} customer(s) and {len(newp)} project(s) are not in Manager.io yet.\r\n1. Manager.io > Customers > Batch Operations > Batch Create: paste manager-new-customers.csv.\r\n2. Manager.io > Projects > Batch Create: paste manager-new-projects.csv.\r\n3. Then run the finance export. Invoices find customers and projects by name.\r\nIf Manager's Batch Create says a column is unknown, delete that column.\r\n").encode())
        r = app.response_class(buf.getvalue(), mimetype="application/zip"); r.headers["X-New-Customers"] = str(len(newc)); r.headers["X-New-Projects"] = str(len(newp))
        r.headers["Content-Disposition"] = "attachment; filename=new-clients-and-projects-for-manager-io.zip"; return r

    @app.get("/api/settings/finance-export")
    @need("Users.Admin")
    def fx_get():
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ManagerRevenueAccount'").fetchone()
        dd = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ManagerDueDays'").fetchone()
        ak = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ManagerRevenueAccountKey'").fetchone()
        return jsonify(account=r[0] if r else "", accountKey=(ak[0] if ak else "") or "", dueDays=int(dd[0]) if dd and str(dd[0]).isdigit() else 30)

    @app.post("/api/settings/finance-export")
    @need("Users.Admin")
    def fx_set():
        v = (body().get("account") or "").strip()[:100]
        with Tx():
            conn().execute("INSERT INTO Settings VALUES('ManagerRevenueAccount',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (v,)); audit("Setting", "Settings", "ManagerRevenueAccount", v)
            conn().execute("INSERT INTO Settings VALUES('ManagerRevenueAccountKey',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", ((body().get("accountKey") or "").strip()[:80],))
            try: days_ = max(0, min(365, int(body().get("dueDays") if body().get("dueDays") not in (None, "") else 30)))
            except (TypeError, ValueError): raise ApiError(400, "Due days must be a whole number.")
            conn().execute("INSERT INTO Settings VALUES('ManagerDueDays',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (str(days_),)); audit("Setting", "Settings", "ManagerDueDays", str(days_))
        return jsonify(ok=True)

    @app.get("/api/settings/hsts")
    @need("Users.Admin")
    def hsts_get():
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='ForceHSTS'").fetchone()
        return jsonify(on=bool(r and r[0] == "1"))

    @app.post("/api/settings/hsts")
    @need("Users.Admin")
    def hsts_set():
        on = bool(body().get("on"))
        with Tx():
            conn().execute("INSERT INTO Settings VALUES('ForceHSTS',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", ("1" if on else "0",)); audit("Setting", "Settings", "ForceHSTS", str(on))
        return jsonify(ok=True, on=on)

    @app.get("/api/settings/overtime-rule")
    @need("Reports.EmployeeTime")
    def ot_get(): return jsonify(rule=overtime_rule())

    @app.post("/api/settings/overtime-rule")
    @need("Users.Admin")
    def ot_set():
        v = body().get("rule")
        if v not in ("CA", "Federal", "None"): raise ApiError(400, "rule must be CA, Federal or None.")
        with Tx():
            conn().execute("INSERT INTO Settings VALUES('OvertimeRule',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=excluded.SettingValue", (v,)); audit("Setting", "Settings", "OvertimeRule", v)
        return jsonify(ok=True, rule=v)

    def punch_flags(emp, days, per):
        """Review flags for a clock in/out employee: open punches, corrected punches, clocked vs entered time."""
        flags = []; today = business_today().isoformat(); clocked = {}; adjusted = 0
        for r in conn().execute("SELECT ClockIn,ClockOut,Adjusted FROM AttendanceSessions WHERE EmployeeID=?", (emp,)):
            d = local_date(r["ClockIn"])
            if d not in per: continue
            if r["Adjusted"]: adjusted += 1
            if not r["ClockOut"]:
                if d < today: flags.append(f"Missing clock-out on {d[5:]}")
                continue
            clocked[d] = clocked.get(d, 0.0) + (datetime.strptime(r["ClockOut"], "%Y-%m-%d %H:%M:%S") - datetime.strptime(r["ClockIn"], "%Y-%m-%d %H:%M:%S")).total_seconds() / 3600
        for d in days:
            if d >= today: continue
            ent = per[d]["approved"] + per[d]["pending"]; ck = clocked.get(d, 0.0)
            if abs(ck - ent) > 0.25 and (ck or ent): flags.append(f"{d[5:]}: clocked {ck:.2f} h, entered {ent:.2f} h")
        if adjusted: flags.append(f"{adjusted} corrected punch(es)")
        return flags

    def payroll_data(day):
        s, e = pay_period(day)
        days = [(s + timedelta(days=i)).isoformat() for i in range(14)]
        out = []; rule = overtime_rule()
        for emp in conn().execute("SELECT EmployeeID,EmployeeNo,LastName||', '||FirstName Name,TimeMethod,Exempt,Status FROM Employees ORDER BY LastName").fetchall():   # deactivated people stay in: their last hours must be paid
            per = {d: {"approved": 0.0, "pending": 0.0, "draft": 0.0, "leave": 0.0} for d in days}
            finalpaid = final_paid(emp["EmployeeID"], days[0], days[-1])
            for t in conn().execute("SELECT WorkDate,Hours,ApprovalStatus FROM TimeEntries WHERE EmployeeID=? AND WorkDate BETWEEN ? AND ? AND ApprovalStatus IN ('Approved','Pending','Draft')", (emp["EmployeeID"], days[0], days[-1])):
                per[t["WorkDate"]]["approved" if t["ApprovalStatus"] == "Approved" else "pending" if t["ApprovalStatus"] == "Pending" else "draft"] += t["Hours"]
            lv = {"Vacation": 0.0, "Sick": 0.0, "Unpaid": 0.0}; unresolved_leave = 0
            for o in conn().execute("SELECT * FROM TimeOff WHERE EmployeeID=? AND Status IN ('Approved','Pending') AND StartDate<=? AND EndDate>=?", (emp["EmployeeID"], days[-1], days[0])):
                if o["Status"] == "Pending": unresolved_leave += 1; continue
                for d in days:
                    if o["StartDate"] <= d <= o["EndDate"] and date.fromisoformat(d).weekday() < 5: per[d]["leave"] += o["HoursPerDay"]; lv[o["LeaveType"]] += o["HoursPerDay"]
            for (wd, kind), h in finalpaid.items():                                                   # already paid in this person's final pay: not again here
                if kind == "Work": per[wd]["approved"] = round(per[wd]["approved"] - h, 2)
                else: per[wd]["leave"] = round(per[wd]["leave"] - h, 2); lv[kind] = round(lv[kind] - h, 2)
            ap = sum(v["approved"] for v in per.values()); pe = sum(v["pending"] for v in per.values()); dr = sum(v["draft"] for v in per.values())
            if emp["TimeMethod"] == "None" and not ap: continue                            # does not record time
            flags = punch_flags(emp["EmployeeID"], days, per) if emp["TimeMethod"] == "Clock" else []
            notes = ["deactivated employee"] if emp["Status"] != "Active" else []
            if finalpaid: notes.append(f"{sum(finalpaid.values()):g} h left out: already paid in final pay")
            if emp["TimeMethod"] == "Card":
                for dd, cv in cards_for(emp["EmployeeID"], days[0], days[-1]).items():
                    if cv["hours"] > 6 and cv["lunch"] < 30: notes.append(f"{dd[5:]}: worked {cv['hours']:g} h, lunch {cv['lunch']} min (meal period needed)")
            if ap or pe or dr or any(lv.values()) or unresolved_leave or flags:
                reg, o15, d20 = ap, 0.0, 0.0
                if not emp["Exempt"] and rule != "None":
                    reg = o15 = d20 = 0.0
                    for wk in (days[:7], days[7:]):
                        r_, o_, d_ = split_week([per[x]["approved"] for x in wk], rule); reg += r_; o15 += o_; d20 += d_
                out.append({"EmployeeID": emp["EmployeeID"], "EmployeeNo": emp["EmployeeNo"], "Employee": emp["Name"], "days": per, "ApprovedHours": ap, "PendingHours": pe, "DraftHours": dr, "Vacation": lv["Vacation"], "Sick": lv["Sick"], "Unpaid": lv["Unpaid"],
                            "Exempt": bool(emp["Exempt"]), "Regular": round(reg, 2), "OT15": round(o15, 2), "DT20": round(d20, 2), "Flags": flags + notes, "Final": pe == 0 and dr == 0 and unresolved_leave == 0 and not flags,
                            "Status": "; ".join(x for x in ["Submitted, awaiting approval" if pe else "", "Not submitted (draft)" if dr else "", "Time off not decided" if unresolved_leave else "", "Clock issue" if flags else ""] if x) or "Approved"})
        return dict(start=s.isoformat(), end=e.isoformat(), days=days, rows=out, overtimeRule=rule,
                       note="Hours report only. Not payroll; verify against your payroll provider. Overtime (non-exempt only) is computed from approved hours per 7-day workweek starting on the pay-period start day.")

    @app.get("/api/reports/payroll-hours")
    @need("Reports.EmployeeTime")
    def rpt_payroll():
        try: return jsonify(payroll_data(request.args.get("date")))
        except ValueError: raise ApiError(400, "date must be YYYY-MM-DD.")

    @app.get("/api/reports/time-detail")
    @need("Reports.EmployeeTime")
    def rpt_detail():
        emp = request.args.get("employee"); a, b = request.args.get("from", "0000-01-01"), request.args.get("to", "9999-12-31")
        if not emp or not emp.isdigit(): raise ApiError(400, "employee is required.")
        rows = conn().execute("""SELECT t.WorkDate,COALESCE(p.ProjectNo,'Office') ProjectNo,t.Activity,t.Hours,t.ApprovalStatus,t.Billable,t.Notes FROM TimeEntries t
              LEFT JOIN Projects p ON p.ProjectID=t.ProjectID WHERE t.EmployeeID=? AND t.WorkDate BETWEEN ? AND ? ORDER BY t.WorkDate,p.ProjectNo""", (int(emp), a, b)).fetchall()
        return jsonify([dict(r) for r in rows])

    @app.get("/api/reports/project-summary")
    @need("Reports.ProjectSummary")
    def rpt_proj():
        u = g.user; fin = "Reports.ProjectFinancial" in u["perms"]; cond, prm = project_visibility_cond(u)
        rows = conn().execute(f"""SELECT p.ProjectNo,p.ProjectName,p.Discipline,p.ProjectType,p.EstimatedHours,{HOURS_MORE} HoursMore,p.Status,p.FeeType,p.ContractAmount,p.HourlyRate,
          (SELECT COALESCE(NULLIF(c.CompanyName,''),c.LastName) FROM Clients c WHERE c.ClientID=p.ClientID) ClientName,
          COALESCE((SELECT SUM(Hours) FROM TimeEntries t WHERE t.ProjectID=p.ProjectID AND t.ApprovalStatus='Approved'),0) ApprovedHours,
          COALESCE((SELECT SUM(t.Hours*COALESCE({rate_sql('CostRate')},0)) FROM TimeEntries t JOIN Employees e ON e.EmployeeID=t.EmployeeID WHERE t.ProjectID=p.ProjectID AND t.ApprovalStatus='Approved'),0) LaborCost,
          COALESCE((SELECT SUM(Hours) FROM TimeEntries t WHERE t.ProjectID=p.ProjectID AND t.ApprovalStatus IN ('Draft','Pending')),0) PendingHours,
          COALESCE((SELECT SUM(t.Hours*COALESCE(p.HourlyRate,t.BillingRate,{rate_sql('BillableRate')},(SELECT CAST(SettingValue AS REAL) FROM Settings WHERE SettingName='DefaultTMRate'),0)) FROM TimeEntries t JOIN Employees e ON e.EmployeeID=t.EmployeeID
              WHERE t.ProjectID=p.ProjectID AND t.ApprovalStatus IN ('Draft','Pending','Approved') AND COALESCE(t.Billable,1)=1),0) BillableAmt,
          COALESCE((SELECT SUM(Amount) FROM Expenses x WHERE x.ProjectID=p.ProjectID),0) Expenses
          FROM Projects p WHERE {cond} ORDER BY p.ProjectNo DESC""", prm).fetchall()
        out = []
        for r in rows:
            d = dict(r); est = (d["EstimatedHours"] or 0) + (d.pop("HoursMore") or 0) if d["EstimatedHours"] else None; d["EstimatedHours"] = est; d["HoursPct"] = round(100 * d["ApprovedHours"] / est) if est else None; fee = d["ContractAmount"] or 0; rate = d["HourlyRate"] or 0; cost = d["LaborCost"] + d["Expenses"]; d["TotalCost"] = round(cost, 2)
            if True:
                billable = d["BillableAmt"]                      # each hour at its own rate: project rate, else the rate on the entry, else the employee rate, else the company default
                ft = d["FeeType"]
                if ft == "Fixed": rev, used = fee, (100.0 * cost / fee if fee else None)
                elif ft == "NTE": rev, used = min(billable, fee) if fee else billable, (100.0 * billable / fee if fee else None)
                else: rev, used = billable, None
                d["Revenue"] = round(rev, 2); d["Margin"] = round(rev - cost, 2); d["BudgetUsedPct"] = None if used is None else round(used, 0)
                d["Budget"] = "n/a" if used is None else ("Over budget" if used > 100 else "Near limit" if used >= 80 else "Within budget")
                if ft == "Fixed" and rev - cost < 0: d["Budget"] = "Over budget"
            if not fin:
                for k in ("LaborCost", "TotalCost", "Revenue", "Margin", "ContractAmount", "HourlyRate"): d.pop(k, None)
            out.append(d)
        return jsonify(rows=out, financial=fin,
                       note="Management estimate, not accounting. Cost = approved hours x cost rate + expenses. Fixed: budget used = cost / fee. NTE: cap used = hours x rate / cap. T&M: revenue = billable hours x each person's rate (a project rate wins if set).")

    @app.get("/api/backup")
    @need("Users.Admin")
    def bk_get(): return jsonify(**backups.status(conn(), app.config["DATA_DIR"]))

    @app.post("/api/backup/config")
    @need("Users.Admin")
    def bk_cfg():
        d = body(); data = app.config["DATA_DIR"]
        folder = (d.get("dir") or "").strip(); folder2 = (d.get("dir2") or "").strip()
        if not folder or not Path(folder).is_absolute(): raise ApiError(400, "Give the full backup folder path, for example D:\\Backups.")
        try: keep = int(d.get("keep") or 14); hour = int(d.get("hour") if d.get("hour") not in (None, "") else 2)
        except (TypeError, ValueError): raise ApiError(400, "Keep and hour must be numbers.")
        if not 1 <= keep <= 90 or not 0 <= hour <= 23: raise ApiError(400, "Keep 1-90 backups; hour 0-23.")
        pw = d.get("passphrase") or ""
        for f in filter(None, (folder, folder2)):                                       # a backup inside what it copies would copy itself every night
            here = Path(f).resolve(); s_ = [dbm_settings("ProductionRootPath"), dbm_settings("RestrictedRootPath"), data]
            if any(here == Path(r).resolve() or Path(r).resolve() in here.parents for r in s_ if r): raise ApiError(400, "Choose a backup folder outside the Projects, Administration and app data folders, best on another drive.")
        if pw and len(pw) < 12: raise ApiError(400, "Passphrase must be at least 12 characters.")
        if not pw and not backups.pass_file(data).exists(): raise ApiError(400, "Set a passphrase (12+ characters). Write it down: backups cannot be opened without it.")
        for f in filter(None, (folder, folder2)):
            try: backups.ensure_dir(f); t = Path(f) / ".crc-write-test"; t.write_text("x"); t.unlink()
            except OSError as e: raise ApiError(400, backups.explain(e, f))
        if pw:
            pf = backups.pass_file(data); pf.write_text(pw)
            try: pf.chmod(0o600)
            except OSError: pass
        with Tx():
            for k, v in (("BackupDir", folder), ("BackupDir2", folder2), ("BackupKeep", keep), ("BackupHour", hour)): backups._set(conn(), k, v)
            audit("Setting", "Settings", "Backup", f"dir={folder} keep={keep} hour={hour}")
        return jsonify(ok=True)

    @app.post("/api/backup/run")
    @need("Users.Admin")
    def bk_run():
        try: name = backups.run_backup(app.config["DATA_DIR"])
        except RuntimeError as e: raise ApiError(400, str(e))
        except OSError as e: raise ApiError(500, f"Backup failed: {e}")
        audit("Backup", "Settings", "Backup", name); s = backups.status(conn(), app.config["DATA_DIR"]); return jsonify(ok=True, file=name, skipped=len(s["skipped"]), secondError=s["secondError"])

    @app.get("/api/dashboard")
    def dashboard():
        u = current(); g.user = u; c = conn()
        out = {"pendingTime": 0, "openProposals": 0, "myPendingHours": 0}
        if "TimeApproval.Edit" in u["perms"]:
            out["pendingTime"] = c.execute("SELECT COUNT(*) FROM TimeEntries WHERE ApprovalStatus='Pending'").fetchone()[0]
            out["pendingWeeks"] = c.execute("SELECT COUNT(*) FROM (SELECT DISTINCT EmployeeID,date(WorkDate,'-6 days','weekday 1') FROM TimeEntries WHERE ApprovalStatus='Pending')").fetchone()[0]
            out["pendingTimeOff"] = c.execute("SELECT COUNT(*) FROM TimeOff WHERE Status='Pending'").fetchone()[0]
        if "Proposals.View" in u["perms"]:
            out["openProposals"] = c.execute("SELECT COUNT(*) FROM Proposals WHERE Status IN ('Draft','Issued')").fetchone()[0]
        if "Proposals.View" in u["perms"]:
            today = business_today(); soon = (today + timedelta(days=7)).isoformat()
            out["proposalsWaiting"] = [dict(r) | {"DaysWaiting": (today - date.fromisoformat(r["IssueDate"])).days if r["IssueDate"] else None} for r in c.execute(
                """SELECT p.ProposalNo,COALESCE(NULLIF(cl.CompanyName,''),cl.LastName) ClientName,p.ProjectSummary,p.IssueDate,p.ValidUntil FROM Proposals p
                   LEFT JOIN Clients cl ON cl.ClientID=p.ClientID WHERE p.Status='Issued' ORDER BY p.IssueDate LIMIT 15""")]
            out["proposalsExpiringSoon"] = c.execute("SELECT COUNT(*) FROM Proposals WHERE Status='Issued' AND ValidUntil<=?", (soon,)).fetchone()[0]
            out["proposalsExpired"] = c.execute("SELECT COUNT(*) FROM Proposals WHERE Status='Expired'").fetchone()[0]
            out["followUps"] = [dict(r) for r in c.execute("""SELECT p.ProposalID,p.ProposalNo,p.ProjectSummary,p.FollowUpDate,COALESCE(NULLIF(cl.CompanyName,''),cl.LastName) ClientName FROM Proposals p LEFT JOIN Clients cl ON cl.ClientID=p.ClientID
                   WHERE p.Status='Issued' AND p.FollowUpDate<=? ORDER BY p.FollowUpDate LIMIT 20""", (today.isoformat(),))]
            out["proposalsDraft"] = c.execute("SELECT COUNT(*) FROM Proposals WHERE Status='Draft'").fetchone()[0]
        if "Projects.View" in u["perms"]:
            if sees_all_projects(u): out["activeProjects"] = c.execute("SELECT COUNT(*) FROM Projects WHERE Status='Active'").fetchone()[0]
            else:
                on = business_today().isoformat(); mine = """EXISTS(SELECT 1 FROM ProjectAssignments a WHERE a.ProjectID=p.ProjectID AND a.EmployeeID=?
                    AND (a.AssignmentStart IS NULL OR a.AssignmentStart<=?) AND (a.AssignmentEnd IS NULL OR a.AssignmentEnd>=?))"""
                cond = mine if visibility_mode() != "All" else f"(p.Restricted=0 OR {mine})"
                out["activeProjects"] = c.execute(f"SELECT COUNT(*) FROM Projects p WHERE p.Status='Active' AND {cond}", (u["emp"], on, on)).fetchone()[0]
        out["myTasks"] = [dict(r) for r in c.execute("""SELECT t.TaskID,t.TaskName,t.DueDate,t.Priority,p.ProjectNo FROM Tasks t LEFT JOIN Projects p ON p.ProjectID=t.ProjectID
              WHERE t.AssignedEmployeeID=? AND t.Status='Open' AND COALESCE(p.Status,'') NOT IN ('Cancelled','Completed','Closed') ORDER BY COALESCE(t.DueDate,'9999'),t.TaskID LIMIT 30""", (u["emp"],))]
        out["leave"] = leave_balance(u["emp"])
        today_ = business_today(); lm = today_ - timedelta(days=today_.weekday() + 7); ls = lm + timedelta(days=6); lf = lm + timedelta(days=4)
        missing = [dict(r) for r in c.execute("""SELECT e.EmployeeID,e.LastName||', '||e.FirstName Name FROM Employees e WHERE e.Status='Active' AND COALESCE(e.TimeMethod,'Report')<>'None' AND (e.HireDate IS NULL OR e.HireDate<=?)
              AND (e.Exempt=0 OR e.TimeMethod='Clock' OR EXISTS(SELECT 1 FROM TimeEntries t WHERE t.EmployeeID=e.EmployeeID AND t.WorkDate BETWEEN date(?, '-56 day') AND ?))
              AND NOT EXISTS(SELECT 1 FROM TimeEntries t WHERE t.EmployeeID=e.EmployeeID AND t.WorkDate BETWEEN ? AND ? AND t.ApprovalStatus IN ('Pending','Approved'))
              AND NOT EXISTS(SELECT 1 FROM TimeOff o WHERE o.EmployeeID=e.EmployeeID AND o.Status='Approved' AND o.StartDate<=? AND o.EndDate>=?)
              ORDER BY e.LastName""", (ls.isoformat(), lm.isoformat(), ls.isoformat(), lm.isoformat(), ls.isoformat(), lm.isoformat(), lf.isoformat()))]
        out["myTimesheetMissing"] = {"week": lm.isoformat()} if any(m["EmployeeID"] == u["emp"] for m in missing) else None
        if "TimeApproval.Edit" in u["perms"]: out["timesheetsMissing"] = {"week": lm.isoformat(), "employees": [m["Name"] for m in missing]}
        if {"Expenses.Admin", "Reports.EmployeeTime"} <= u["perms"]:
            fs = finance_status(last_period_day())
            out["financeToExport"] = {"periodStart": fs["periodStart"], "periodEnd": fs["periodEnd"], "payrollDone": bool(fs["payrollExported"]), "blockers": len(fs["payrollBlockers"]), "expenses": fs["expensesReady"], "total": fs["expensesReadyTotal"], "late": len(fs["late"])}
            out["finalPayDue"] = [r["Employee"] for r in final_pay_rows() if r["Due"] or r["NotApproved"]]
        if "Expenses.Approve" in u["perms"]: out["expensesToReview"] = c.execute("SELECT COUNT(*) FROM Expenses WHERE COALESCE(FinancialReviewed,0)=0").fetchone()[0]
        if "Users.Admin" in u["perms"]: out["backupWarning"] = backups.stale(c, app.config["DATA_DIR"])
        out["myPendingHours"] = c.execute("SELECT COALESCE(SUM(Hours),0) FROM TimeEntries WHERE EmployeeID=? AND ApprovalStatus='Pending'", (u["emp"],)).fetchone()[0]
        out["licenseAlerts"] = []
        if "LicenseAlerts.View" in u["perms"]:
            days = int(c.execute("SELECT SettingValue FROM Settings WHERE SettingName='LicenseAlertDays'").fetchone()[0])
            lim = (business_today() + timedelta(days=days)).isoformat()
            out["licenseAlerts"] = [dict(r) for r in c.execute("SELECT FirstName,LastName,LicenseType,LicenseExpiration FROM Employees WHERE LicenseExpiration IS NOT NULL AND LicenseExpiration<=? AND Status='Active'", (lim,))]
        return jsonify(out)


    # ---------- documents (bytes stay in the shared folders; metadata + audit in the DB) ----------
    DOC_CATS = {  # category -> (area, subfolder)
        "Proposal": ("Administration", "Proposals"), "Signed Contract": ("Administration", "Signed Contracts"),
        "Change Order": ("Administration", "Change Orders"), "Issued Invoice": ("Administration", "Issued Invoices"),
        **{n: ("Project", n) for n in fl.PROJECT_SUBS}}
    BLOCKED_EXT = {".exe", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".msi", ".scr", ".com", ".dll", ".html", ".htm", ".hta", ".lnk", ".jar"}
    app.config["MAX_CONTENT_LENGTH"] = 250 * 1024 * 1024

    def engagement(number):
        f = conn().execute("SELECT * FROM EngagementFolders WHERE Number=?", (number,)).fetchone()
        if not f: raise ApiError(404, "Not found.")
        pj = conn().execute("SELECT ProjectID FROM Projects WHERE ProjectNo=?", (number,)).fetchone()
        return f, (pj["ProjectID"] if pj else None)

    def area_check(area, pj, write):
        p = g.user["perms"]
        if area == "Administration":
            if ("Documents.RestrictedAdd" if write else "Documents.RestrictedView") not in p: raise ApiError(403, "Not permitted.")
        else:
            if pj is None: raise ApiError(409, "Project folders exist only after the proposal is accepted.")
            visible_project(pj)
            if ("Documents.Add" if write else "Documents.View") not in p: raise ApiError(403, "Not permitted.")

    @app.get("/api/engagements/<number>/documents")
    @need("Documents.View")
    def doc_list(number):
        f, pj = engagement(number)
        if pj: visible_project(pj)
        elif "Documents.RestrictedView" not in g.user["perms"]: raise ApiError(404, "Not found.")
        pno_ = conn().execute("SELECT q.ProposalNo FROM Projects j JOIN Proposals q ON q.ProposalID=j.ProposalID WHERE j.ProjectNo=?", (number,)).fetchone()
        nums = [number] + ([pno_[0]] if pno_ and pno_[0] != number else [])            # a project also shows its proposal's documents
        rows = conn().execute("SELECT DocumentID,Category,Title,Revision,FileName,Status,Notes,FileSizeBytes,AddedAt,AddedBy,StorageArea FROM ProjectDocuments WHERE EngagementNo IN (%s) ORDER BY Category,Title,DocumentID" % ",".join("?" * len(nums)), tuple(nums)).fetchall()
        out = [dict(r) for r in rows]
        if "Documents.RestrictedView" not in g.user["perms"]: out = [r for r in out if r["StorageArea"] != "Administration"]
        return jsonify(out)

    @app.post("/api/engagements/<number>/documents")
    @need("Documents.Add")
    def doc_upload(number):
        cat = request.form.get("category", ""); title = (request.form.get("title") or "").strip()
        fobj = request.files.get("file")
        if cat not in DOC_CATS: raise ApiError(400, "Choose a valid category.")
        if not fobj or not fobj.filename: raise ApiError(400, "Choose a file.")
        area, sub = DOC_CATS[cat]
        f, pj = engagement(number); area_check(area, pj, True)
        if cat == "Signed Contract" and pj is None: raise ApiError(409, "The signed contract is uploaded on the PROJECT, not the proposal. Click Accepted on the proposal first, then open Projects, Documents.")
        name = fl.safe_suffix(os.path.basename(fobj.filename.replace("\\", "/"))) or "file"
        ext = os.path.splitext(name)[1].lower()
        if ext in BLOCKED_EXT: raise ApiError(400, f"File type {ext} is not allowed.")
        base = f["AdminPath"] if area == "Administration" else f["ProjectPath"]
        if not base: raise ApiError(409, "Folder is not ready. Run folder reconcile first.")
        title = title or os.path.splitext(name)[0]
        co_id = request.form.get("change_order_id")
        if co_id:
            if cat != "Change Order": raise ApiError(400, "Only a Change Order document can be linked to a scope change.")
            ok = conn().execute("SELECT 1 FROM AdditionalServices WHERE AdditionalServiceID=? AND ProjectID=?", (co_id, pj)).fetchone()
            if not ok: raise ApiError(404, "Not found.")
        if not Path(base).is_dir(): raise ApiError(409, "The folder cannot be reached. Check that the drive is connected, or use Folders > Repair folders.")
        dest_dir = Path(base) / sub; tmp = dest_dir / f".upload-{uuid.uuid4().hex[:8]}"; h = hashlib.sha256(); size = 0; dest = None
        try:                                                                            # copied before the transaction, so a large file never makes other people wait
            dest_dir.mkdir(exist_ok=True)
            with open(tmp, "wb") as out:
                while chunk := fobj.stream.read(1 << 20): h.update(chunk); size += len(chunk); out.write(chunk)
        except OSError as e: tmp.unlink(missing_ok=True); raise ApiError(507 if e.errno == errno.ENOSPC else 500, "The disk is full. Nothing was saved." if e.errno == errno.ENOSPC else f"The folder did not accept the file: {e.strerror or e}")
        try: cur, rev = doc_record(number, cat, title, name, ext, dest_dir, tmp, pj, size, area, h, sub, co_id)
        finally: tmp.unlink(missing_ok=True)
        return jsonify(DocumentID=cur, Revision=rev, Sha256=h.hexdigest()), 201

    def doc_record(number, cat, title, name, ext, dest_dir, tmp, pj, size, area, h, sub, co_id):
        with Tx():
            prev = conn().execute("SELECT DocumentID,Revision FROM ProjectDocuments WHERE EngagementNo=? AND Category=? AND Title=? AND Status='Active' ORDER BY DocumentID DESC LIMIT 1", (number, cat, title)).fetchone()
            rev = chr(ord(prev["Revision"] or "A") + 1) if prev and (prev["Revision"] or "A") < "Z" else ("A" if not prev else "Z")
            dest = dest_dir / name; k = 2
            while dest.exists(): dest = dest_dir / f"{os.path.splitext(name)[0]} ({k}){ext}"; k += 1   # never overwrite
            cur = conn().execute("""INSERT INTO ProjectDocuments(ProjectID,EngagementNo,DocumentNo,Category,Title,Revision,DocumentDate,FileName,FilePath,Status,Notes,
               FileSizeBytes,AddedAt,AddedBy,AddedByUserID,StorageArea,Sha256,Subfolder,ChangeOrderID) VALUES(?,?,?,?,?,?,?,?,?,'Active',?,?,?,?,?,?,?,?,?)""",
               (pj, number, f"{number}-D{conn().execute('SELECT COALESCE(MAX(DocumentID),0)+1 FROM ProjectDocuments').fetchone()[0]:04d}", cat, title, rev,
                business_today().isoformat(), dest.name, str(dest), request.form.get("notes"), size, utcnow(), g.user["name"], g.user["id"], area, h.hexdigest(), sub, co_id))
            if prev: conn().execute("UPDATE ProjectDocuments SET Status='Superseded',ModifiedAt=?,ModifiedBy=? WHERE DocumentID=?", (utcnow(), g.user["name"], prev["DocumentID"]))
            if cat == "Signed Contract": conn().execute("UPDATE Proposals SET SignedAgreementAttached=1 WHERE ProposalNo=? OR (? IS NOT NULL AND ProjectID=?)", (number, pj, pj))
            conn().execute("INSERT INTO ProjectDocumentAudit(DocumentID,ProjectID,ActionDate,ActionBy,ActionType,Details) VALUES(?,?,?,?,?,?)",
                           (cur.lastrowid, pj, utcnow(), g.user["name"], "Add", f"{cat} rev {rev} sha256={h.hexdigest()[:16]}"))
            os.rename(tmp, dest)                                                        # last: if this fails, the record is undone too
        return cur.lastrowid, rev

    def get_doc(did, write=False):
        d = conn().execute("SELECT * FROM ProjectDocuments WHERE DocumentID=?", (did,)).fetchone()
        if not d: raise ApiError(404, "Not found.")
        try: area_check(d["StorageArea"], d["ProjectID"] if d["StorageArea"] != "Administration" else None, write)
        except ApiError as e:
            raise ApiError(404, "Not found.") if e.status == 403 else e
        return d

    @app.get("/api/documents/<int:did>/file")
    @need("Documents.View")
    def doc_file(did):
        from flask import send_file
        d = get_doc(did); p = Path(d["FilePath"]).resolve()
        base = Path(dbm_settings("ProductionRootPath")).resolve(), Path(dbm_settings("RestrictedRootPath")).resolve()
        nc = lambda x: os.path.normcase(str(x))
        if not any(nc(p).startswith(nc(b) + os.sep) for b in base) or not p.is_file(): raise ApiError(404, "File is missing from the shared folder.")
        if d["Sha256"] and hashlib.sha256(p.read_bytes()).hexdigest() != d["Sha256"]:
            conn().execute("INSERT INTO ProjectDocumentAudit(DocumentID,ProjectID,ActionDate,ActionBy,ActionType,Details) VALUES(?,?,?,?,?,?)", (did, d["ProjectID"], utcnow(), g.user["name"], "HashMismatch", "file differs from uploaded version"))
        r = send_file(p, as_attachment=True, download_name=d["FileName"]); r.headers["X-Content-Type-Options"] = "nosniff"; return r

    @app.post("/api/documents/<int:did>/archive")
    @need("Documents.Edit")
    def doc_archive(did):
        with Tx():
            d = get_doc(did, True)
            conn().execute("UPDATE ProjectDocuments SET Status='Archived',ModifiedAt=?,ModifiedBy=? WHERE DocumentID=?", (utcnow(), g.user["name"], did))
            conn().execute("INSERT INTO ProjectDocumentAudit(DocumentID,ProjectID,ActionDate,ActionBy,ActionType,Details) VALUES(?,?,?,?,?,?)", (did, d["ProjectID"], utcnow(), g.user["name"], "Archive", "metadata only; file kept"))
        return jsonify(ok=True)


    doc_tools = (engagement, area_check)

    # ---------- scope changes (additional services): scope + client approval only; billing stays in Manager.io ----------
    def sc_project(pj):
        p = visible_project(pj)
        if not ({"ScopeChange.ViewAll", "ScopeChange.View"} & g.user["perms"]): raise ApiError(404, "Not found.")
        return p

    def sc_row(r):
        d = dict(r)
        if "ScopeChange.Financial" not in g.user["perms"]:
            for k in ("EstimatedFee", "ApprovedFee"): d.pop(k, None)
        return d

    def sc_move(cid, frm, to, extra, note):
        sets = "".join(f",{k}=?" for k in extra)
        cur = conn().execute(f"UPDATE AdditionalServices SET Status=?,UpdatedByUserID=?,UpdatedAt=?{sets} WHERE AdditionalServiceID=? AND Status IN ({','.join('?'*len(frm))})",
                             (to, g.user["id"], utcnow(), *extra.values(), cid, *frm))
        if not cur.rowcount: raise ApiError(409, "This scope change was already updated; reload.")
        conn().execute("INSERT INTO AdditionalServiceHistory(AdditionalServiceID,ActionType,FromStatus,ToStatus,ActionByUserID,ActionDate,Notes) VALUES(?,?,?,?,?,?,?)",
                       (cid, to, frm[0] if len(frm) == 1 else None, to, g.user["id"], utcnow(), note))

    def sc_get(cid, perm):
        r = conn().execute("SELECT * FROM AdditionalServices WHERE AdditionalServiceID=?", (cid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        sc_project(r["ProjectID"])
        if perm not in g.user["perms"]: raise ApiError(403, "Not permitted.")
        return r

    @app.get("/api/projects/<int:pj>/changes")
    @need("ScopeChange.View")
    def sc_list(pj):
        sc_project(pj)
        rows = conn().execute("""SELECT s.*,t.TypeName,(SELECT COUNT(*) FROM ProjectDocuments d WHERE d.ChangeOrderID=s.AdditionalServiceID AND d.Status='Active') Documents
              FROM AdditionalServices s LEFT JOIN AdditionalServiceTypes t ON t.AdditionalServiceTypeID=s.AdditionalServiceTypeID WHERE s.ProjectID=? ORDER BY s.AdditionalServiceID""", (pj,)).fetchall()
        return jsonify([sc_row(r) for r in rows])

    @app.post("/api/projects/<int:pj>/changes")
    @need("ScopeChange.Manage")
    def sc_create(pj):
        d = body(); req(d, "Title", "AdditionalScope")
        p = sc_project(pj)
        for k in ("EstimatedFee", "EstimatedHours"):
            try:
                if d.get(k) not in (None, "") and float(d[k]) < 0: raise ValueError
            except ValueError: raise ApiError(400, f"{k} must be a non-negative number.")
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            if p["Status"] != "Active": raise ApiError(409, "Scope changes can be added only to an active project.")
            n = conn().execute("SELECT COUNT(*)+1 FROM AdditionalServices WHERE ProjectID=?", (pj,)).fetchone()[0]
            no = f"{p['ProjectNo']}-CO{n}"
            fee = float(d["EstimatedFee"]) if d.get("EstimatedFee") not in (None, "") and "ScopeChange.Financial" in g.user["perms"] else None
            cur = conn().execute("""INSERT INTO AdditionalServices(AdditionalServiceNo,ProjectID,AdditionalServiceTypeID,Title,Status,IdentifiedDate,RequestedBy,
               OriginalScope,AdditionalScope,EstimatedHours,EstimatedFee,Notes,CreatedByUserID,CreatedAt,UpdatedByUserID,UpdatedAt) VALUES(?,?,?,?,'Identified',?,?,?,?,?,?,?,?,?,?,?)""",
               (no, pj, d.get("AdditionalServiceTypeID") or 9, d["Title"], business_today().isoformat(), d.get("RequestedBy"), p["ScopeNotes"], d["AdditionalScope"],
                d.get("EstimatedHours") or None, fee, d.get("Notes"), g.user["id"], utcnow(), g.user["id"], utcnow()))
            conn().execute("INSERT INTO AdditionalServiceHistory(AdditionalServiceID,ActionType,ToStatus,ActionByUserID,ActionDate) VALUES(?,?,?,?,?)", (cur.lastrowid, "Create", "Identified", g.user["id"], utcnow()))
            audit("Create", "AdditionalServices", cur.lastrowid, no)
            b, s = tx.done({"AdditionalServiceID": cur.lastrowid, "AdditionalServiceNo": no}, 201)
        return jsonify(b), s

    @app.post("/api/changes/<int:cid>/submit")
    @need("ScopeChange.Manage")
    def sc_submit(cid):
        with Tx():
            sc_get(cid, "ScopeChange.Manage"); sc_move(cid, ["Identified"], "Pending Client Approval", {}, "Sent to client")
        return jsonify(ok=True)

    @app.post("/api/changes/<int:cid>/fee")
    @need("ScopeChange.Financial")
    def sc_fee(cid):
        d = body(); req(d, "EstimatedFee")
        try: fee = float(d["EstimatedFee"]); assert fee >= 0
        except (ValueError, AssertionError): raise ApiError(400, "EstimatedFee must be a non-negative number.")
        with Tx():
            sc_get(cid, "ScopeChange.Financial")
            cur = conn().execute("UPDATE AdditionalServices SET EstimatedFee=?,UpdatedAt=?,UpdatedByUserID=? WHERE AdditionalServiceID=? AND Status IN ('Identified','Pending Client Approval')", (fee, utcnow(), g.user["id"], cid))
            if not cur.rowcount: raise ApiError(409, "Fee can be changed only before approval.")
            audit("Fee", "AdditionalServices", cid, str(fee))
        return jsonify(ok=True)

    @app.post("/api/changes/<int:cid>/approve")
    @need("ScopeChange.Authorize")
    def sc_approve(cid):
        d = body()
        with Tx():
            r = sc_get(cid, "ScopeChange.Authorize")
            if not conn().execute("SELECT 1 FROM ProjectDocuments WHERE ChangeOrderID=? AND Status='Active'", (cid,)).fetchone():
                raise ApiError(409, "Upload the signed change order (or client approval) before recording approval.")
            fee = d.get("ApprovedFee", r["EstimatedFee"])
            if fee not in (None, ""):
                try: fee = float(fee)
                except ValueError: raise ApiError(400, "ApprovedFee must be a number.")
            sc_move(cid, ["Pending Client Approval"], "Approved", {"ApprovedFee": fee if fee != "" else None, "AuthorizationDate": business_today().isoformat(),
                    "AuthorizedBy": g.user["name"], "AuthorizationReference": d.get("reference")}, d.get("note"))
            audit("Approve", "AdditionalServices", cid)
        return jsonify(ok=True)

    @app.post("/api/changes/<int:cid>/decline")
    @need("ScopeChange.Manage")
    def sc_decline(cid):
        d = body()
        with Tx():
            sc_get(cid, "ScopeChange.Manage"); sc_move(cid, ["Pending Client Approval"], "Declined", {"ClosedDate": business_today().isoformat()}, d.get("reason"))
        return jsonify(ok=True)

    @app.post("/api/changes/<int:cid>/withdraw")
    @need("ScopeChange.Manage")
    def sc_withdraw(cid):
        d = body()
        with Tx():
            sc_get(cid, "ScopeChange.Manage"); sc_move(cid, ["Identified", "Pending Client Approval"], "Withdrawn", {"ClosedDate": business_today().isoformat()}, d.get("reason"))
        return jsonify(ok=True)


    # ---------- QA/QC: one review per package, findings tracked to verified, then sign-off ----------
    def qa_hist(rid, iid, action, frm, to, note=None):
        conn().execute("INSERT INTO QAReviewHistory(QAReviewID,QAReviewItemID,ActionType,FromStatus,ToStatus,ActionByUserID,ActionByEmployeeID,ActionDate,Notes) VALUES(?,?,?,?,?,?,?,?,?)",
                       (rid, iid, action, frm, to, g.user["id"], g.user["emp"], utcnow(), note))

    def qa_review(rid):
        r = conn().execute("SELECT * FROM QAReviews WHERE QAReviewID=?", (rid,)).fetchone()
        if not r: raise ApiError(404, "Not found.")
        visible_project(r["ProjectID"])
        u = g.user
        if "QAQC.ViewAll" not in u["perms"]:
            mine = u["emp"] in (r["PreparedByEmployeeID"], r["ReviewerEmployeeID"]) or conn().execute("SELECT 1 FROM QAReviewItems WHERE QAReviewID=? AND AssignedEmployeeID=?", (rid, u["emp"])).fetchone()
            if not mine: raise ApiError(404, "Not found.")
        return r

    @app.get("/api/projects/<int:pj>/qa")
    @need("QAQC.View")
    def qa_list(pj):
        visible_project(pj); u = g.user
        base = """SELECT r.QAReviewID,r.ReviewNo,r.ReviewTitle,r.Status,r.DueDate,r.PackageReference,t2.ReviewTypeName TypeName,
          pe.LastName PreparedBy,re.LastName Reviewer,
          (SELECT COUNT(*) FROM QAReviewItems i WHERE i.QAReviewID=r.QAReviewID) Items,
          (SELECT COUNT(*) FROM QAReviewItems i WHERE i.QAReviewID=r.QAReviewID AND i.Status<>'Verified') OpenItems
          FROM QAReviews r LEFT JOIN QAReviewTypes t2 ON t2.QAReviewTypeID=r.QAReviewTypeID
          LEFT JOIN Employees pe ON pe.EmployeeID=r.PreparedByEmployeeID LEFT JOIN Employees re ON re.EmployeeID=r.ReviewerEmployeeID WHERE r.ProjectID=?"""
        if "QAQC.ViewAll" in u["perms"]: rows = conn().execute(base + " ORDER BY r.QAReviewID", (pj,)).fetchall()
        else: rows = conn().execute(base + " AND (r.PreparedByEmployeeID=? OR r.ReviewerEmployeeID=? OR EXISTS(SELECT 1 FROM QAReviewItems i WHERE i.QAReviewID=r.QAReviewID AND i.AssignedEmployeeID=?)) ORDER BY r.QAReviewID", (pj, u["emp"], u["emp"], u["emp"])).fetchall()
        return jsonify([dict(r) for r in rows])

    @app.post("/api/projects/<int:pj>/qa")
    @need("QAQC.Manage")
    def qa_create(pj):
        d = body(); req(d, "ReviewTitle", "PreparedByEmployeeID", "ReviewerEmployeeID")
        p = visible_project(pj)
        if int(d["PreparedByEmployeeID"]) == int(d["ReviewerEmployeeID"]): raise ApiError(400, "The reviewer must be a different person than the preparer.")
        for k in ("PreparedByEmployeeID", "ReviewerEmployeeID"):
            if not conn().execute("SELECT 1 FROM Employees WHERE EmployeeID=? AND Status='Active'", (d[k],)).fetchone(): raise ApiError(400, "Unknown or inactive employee.")
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            n = conn().execute("SELECT COUNT(*)+1 FROM QAReviews WHERE ProjectID=?", (pj,)).fetchone()[0]; no = f"{p['ProjectNo']}-QA{n}"
            cur = conn().execute("""INSERT INTO QAReviews(ReviewNo,ProjectID,QAReviewTypeID,ReviewTitle,PackageReference,RevisionReference,Status,PreparedByEmployeeID,ReviewerEmployeeID,DueDate,Notes,CreatedByUserID,CreatedAt,UpdatedByUserID,UpdatedAt)
               VALUES(?,?,?,?,?,?,'Open',?,?,?,?,?,?,?,?)""", (no, pj, d.get("QAReviewTypeID") or 9, d["ReviewTitle"], d.get("PackageReference"), d.get("RevisionReference"), d["PreparedByEmployeeID"], d["ReviewerEmployeeID"], d.get("DueDate"), d.get("Notes"), g.user["id"], utcnow(), g.user["id"], utcnow()))
            qa_hist(cur.lastrowid, None, "Create", None, "Open"); b, s = tx.done({"QAReviewID": cur.lastrowid, "ReviewNo": no}, 201)
        return jsonify(b), s

    @app.get("/api/qa/<int:rid>")
    @need("QAQC.View")
    def qa_get(rid):
        r = qa_review(rid)
        items = conn().execute("""SELECT i.*,e.LastName||', '||e.FirstName AssignedTo FROM QAReviewItems i LEFT JOIN Employees e ON e.EmployeeID=i.AssignedEmployeeID WHERE i.QAReviewID=? ORDER BY i.ItemNo""", (rid,)).fetchall()
        return jsonify(review=dict(r), items=[dict(i) for i in items])

    @app.post("/api/qa/<int:rid>/items")
    @need("QAQC.Respond")
    def qa_add_item(rid):
        d = body(); req(d, "Finding", "AssignedEmployeeID")
        with Tx() as tx:
            if tx.replay: return jsonify(tx.replay[0]), tx.replay[1]
            r = qa_review(rid)
            if r["Status"] != "Open": raise ApiError(409, f"Review is {r['Status'].lower()}.")
            if g.user["emp"] != r["ReviewerEmployeeID"] and "QAQC.Manage" not in g.user["perms"]: raise ApiError(403, "Only the reviewer or a manager can add findings.")
            if not conn().execute("SELECT 1 FROM Employees WHERE EmployeeID=? AND Status='Active'", (d["AssignedEmployeeID"],)).fetchone(): raise ApiError(400, "Unknown or inactive employee.")
            pr = d.get("Priority", "Normal")
            if pr not in ("Low", "Normal", "High", "Critical"): raise ApiError(400, "Priority must be Low, Normal, High or Critical.")
            n = conn().execute("SELECT COALESCE(MAX(ItemNo),0)+1 FROM QAReviewItems WHERE QAReviewID=?", (rid,)).fetchone()[0]
            cur = conn().execute("""INSERT INTO QAReviewItems(QAReviewID,ItemNo,Category,Priority,Status,AssignedEmployeeID,DueDate,Finding,CreatedByUserID,CreatedAt,UpdatedByUserID,UpdatedAt)
               VALUES(?,?,?,?,'Open',?,?,?,?,?,?,?)""", (rid, n, d.get("Category"), pr, d["AssignedEmployeeID"], d.get("DueDate"), d["Finding"], g.user["id"], utcnow(), g.user["id"], utcnow()))
            qa_hist(rid, cur.lastrowid, "AddFinding", None, "Open"); b, s = tx.done({"QAReviewItemID": cur.lastrowid, "ItemNo": n}, 201)
        return jsonify(b), s

    def qa_item(iid):
        i = conn().execute("SELECT * FROM QAReviewItems WHERE QAReviewItemID=?", (iid,)).fetchone()
        if not i: raise ApiError(404, "Not found.")
        return i, qa_review(i["QAReviewID"])

    @app.post("/api/qa/items/<int:iid>/resolve")
    @need("QAQC.Respond")
    def qa_resolve(iid):
        d = body(); req(d, "Resolution")
        with Tx():
            i, r = qa_item(iid)
            if r["Status"] != "Open": raise ApiError(409, f"Review is {r['Status'].lower()}.")
            if g.user["emp"] != i["AssignedEmployeeID"] and "QAQC.Manage" not in g.user["perms"]: raise ApiError(403, "Only the assigned person can respond.")
            if g.user["emp"] == r["ReviewerEmployeeID"]: raise ApiError(403, "You are the reviewer of this package. The person who did the work must respond, then you verify it.")   # otherwise nobody could verify it
            cur = conn().execute("UPDATE QAReviewItems SET Status='Resolved',Resolution=?,ResolvedByEmployeeID=?,ResolvedDate=?,UpdatedByUserID=?,UpdatedAt=? WHERE QAReviewItemID=? AND Status='Open'",
                                 (d["Resolution"], g.user["emp"], business_today().isoformat(), g.user["id"], utcnow(), iid))
            if not cur.rowcount: raise ApiError(409, "This finding was already updated; reload.")
            qa_hist(r["QAReviewID"], iid, "Resolve", "Open", "Resolved", d["Resolution"])
        return jsonify(ok=True)

    @app.post("/api/qa/items/<int:iid>/verify")
    @need("QAQC.Respond")
    def qa_verify(iid):
        d = body(); accept = bool(d.get("accept"))
        if not accept and not d.get("note"): raise ApiError(400, "Say what is still wrong to reopen a finding.")
        with Tx():
            i, r = qa_item(iid)
            if r["Status"] != "Open": raise ApiError(409, f"Review is {r['Status'].lower()}.")
            if g.user["emp"] != r["ReviewerEmployeeID"]: raise ApiError(403, "Only the reviewer can verify findings.")
            if accept and i["ResolvedByEmployeeID"] == g.user["emp"]: raise ApiError(403, "You cannot verify your own resolution.")
            new = "Verified" if accept else "Open"
            cur = conn().execute("UPDATE QAReviewItems SET Status=?,VerifiedByEmployeeID=?,VerifiedDate=?,UpdatedByUserID=?,UpdatedAt=? WHERE QAReviewItemID=? AND Status='Resolved'",
                                 (new, g.user["emp"] if accept else None, business_today().isoformat() if accept else None, g.user["id"], utcnow(), iid))
            if not cur.rowcount: raise ApiError(409, "This finding is not awaiting verification.")
            qa_hist(r["QAReviewID"], iid, "Verify" if accept else "Reopen", "Resolved", new, d.get("note"))
        return jsonify(ok=True)

    @app.post("/api/qa/<int:rid>/approve")
    @need("QAQC.Approve")
    def qa_approve(rid):
        with Tx():
            r = qa_review(rid)
            if r["Status"] != "Open": raise ApiError(409, f"Review is already {r['Status'].lower()}.")
            if conn().execute("SELECT 1 FROM QAReviewItems WHERE QAReviewID=? AND Status<>'Verified'", (rid,)).fetchone(): raise ApiError(409, "All findings must be verified before sign-off.")
            if g.user["emp"] == r["PreparedByEmployeeID"] and not may_self_approve("QAQC.Approve"): raise ApiError(403, "The preparer cannot sign off their own work.")
            conn().execute("UPDATE QAReviews SET Status='Approved',ApproverEmployeeID=?,ApprovedDate=?,UpdatedByUserID=?,UpdatedAt=? WHERE QAReviewID=? AND Status='Open'", (g.user["emp"], business_today().isoformat(), g.user["id"], utcnow(), rid))
            qa_hist(rid, None, "Approve", "Open", "Approved")
        return jsonify(ok=True)

    @app.post("/api/qa/<int:rid>/cancel")
    @need("QAQC.Manage")
    def qa_cancel(rid):
        d = body()
        with Tx():
            r = qa_review(rid)
            cur = conn().execute("UPDATE QAReviews SET Status='Cancelled',UpdatedAt=? WHERE QAReviewID=? AND Status='Open'", (utcnow(), rid))
            if not cur.rowcount: raise ApiError(409, "Only open reviews can be cancelled.")
            qa_hist(rid, None, "Cancel", "Open", "Cancelled", d.get("reason"))
        return jsonify(ok=True)

    # ---------- project team (simple access list, no phases/tasks) ----------
    @app.post("/api/projects/<int:pj>/restricted")
    @need("Projects.Admin")
    def set_restricted(pj):
        d = body()
        with Tx():
            cur = conn().execute("UPDATE Projects SET Restricted=? WHERE ProjectID=?", (1 if d.get("restricted") else 0, pj))
            if not cur.rowcount: raise ApiError(404, "Not found.")
            audit("Restricted", "Projects", pj, str(bool(d.get("restricted"))))
        return jsonify(ok=True)

    def default_rate():
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='DefaultTMRate'").fetchone()
        try: return float(r[0]) if r and r[0] else None
        except (TypeError, ValueError): return None

    def emp_rate(eid, on=None):
        """Employee's own billable rate on that day, or the company default when none is set."""
        r = conn().execute(f"SELECT {rate_sql('BillableRate', '?1', '?2')}", (eid, on or business_today().isoformat())).fetchone()
        return r[0] if r and r[0] is not None else default_rate()

    @app.get("/api/settings/tm-rate")
    @need("Proposals.Edit")
    def tm_get():
        r = conn().execute("SELECT SettingValue FROM Settings WHERE SettingName='DefaultTMRate'").fetchone()
        return jsonify(rate=float(r[0]) if r and r[0] else None)

    @app.post("/api/settings/tm-rate")
    @need("Users.Admin")
    def tm_set():
        d = body()
        try: v = float(d.get("rate")); assert v > 0
        except (TypeError, ValueError, AssertionError): raise ApiError(400, "rate must be a positive number.")
        with Tx():
            conn().execute("INSERT INTO Settings VALUES('DefaultTMRate',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=?", (str(v), str(v))); audit("Setting", "Settings", "DefaultTMRate", str(v))
        return jsonify(ok=True)

    @app.get("/api/settings/visibility")
    @need("Users.Admin")
    def vis_get(): return jsonify(mode=visibility_mode())

    @app.post("/api/settings/visibility")
    @need("Users.Admin")
    def vis_set():
        d = body()
        if d.get("mode") not in ("All", "Assigned"): raise ApiError(400, "mode must be All or Assigned.")
        with Tx():
            conn().execute("INSERT INTO Settings VALUES('ProjectVisibility',?) ON CONFLICT(SettingName) DO UPDATE SET SettingValue=?", (d["mode"], d["mode"])); audit("Setting", "Settings", "ProjectVisibility", d["mode"])
        return jsonify(ok=True)

    @app.get("/api/projects/<int:pj>/team")
    @need("Projects.View")
    def team(pj):
        visible_project(pj)
        return jsonify([dict(r) for r in conn().execute("""SELECT a.ProjectAssignmentID,a.EmployeeID,e.FirstName,e.LastName FROM ProjectAssignments a
            JOIN Employees e ON e.EmployeeID=a.EmployeeID WHERE a.ProjectID=? AND a.AssignmentEnd IS NULL ORDER BY e.LastName""", (pj,))])

    @app.delete("/api/assignments/<int:aid>")
    @need("ProjectAssignments.Edit")
    def unassign(aid):
        with Tx():
            cur = conn().execute("UPDATE ProjectAssignments SET AssignmentEnd=? WHERE ProjectAssignmentID=? AND AssignmentEnd IS NULL", ((business_today() - timedelta(days=1)).isoformat(), aid))   # access ends immediately; past work dates stay valid
            if not cur.rowcount: raise ApiError(404, "Not found.")
            audit("Unassign", "ProjectAssignments", aid)
        return jsonify(ok=True)

    def ensure_current_year_roots():
        """New-year folders are created at first operational start/use (host may have been offline on Jan 1)."""
        c = dbm.connect(app.config["DB_PATH"])
        try:
            if not c.execute("SELECT name FROM sqlite_master WHERE name='Company'").fetchone() or not c.execute("SELECT 1 FROM Company").fetchone(): return
            tz = c.execute("SELECT TimeZone FROM Company").fetchone()[0]
            s = c.execute("SELECT ProductionRootPath,RestrictedRootPath FROM DocumentStorageSettings").fetchone()
            y = (app.config["TODAY"]() if app.config["TODAY"] else datetime.now(zoneinfo.ZoneInfo(tz)).date()).year
            fl.ensure_year_roots(Path(s[0]), Path(s[1]), y)
        except OSError: pass
        finally: c.close()
    ensure_current_year_roots()
    app.ensure_current_year_roots = ensure_current_year_roots

    @app.before_request
    def _year_roll():
        if request.path.startswith("/api/") and request.path != "/api/info" and request.method == "POST": ensure_current_year_roots()

    @app.get("/")
    def index():
        import html
        t = (Path(app.static_folder) / "index.html").read_text(encoding="utf-8"); return t.replace("{v}", VERSION).replace("{name}", html.escape(app_name()))

    from types import SimpleNamespace
    shared = SimpleNamespace(conn=conn, need=need, audit=audit, Tx=Tx, ApiError=ApiError, body=body, current=current, utcnow=utcnow, business_today=business_today, visible_project=visible_project, project_visibility_cond=project_visibility_cond, fmt_phone=fmt_phone, mileage_rate=mileage_rate, hours_sql=(HOURS_USED, HOURS_MORE), restricted_match=restricted_match, project_agency=project_agency)
    shared.engagement, shared.area_check = doc_tools; shared.to_unc = to_unc
    from . import firm, files; files.register(app, shared, BLOCKED_EXT); firm.register(app, shared); extras.register(app, shared); people.register(app, shared); office.register(app, shared)

    return app
