"""Import clients/contacts/projects exported from the Access BE as CSV (Access: External Data > Export > Text File,
with field names in the first row). Safe to re-run: existing client numbers / project numbers are skipped.
Default is a dry run; pass apply=True to write."""
import csv, re, sqlite3
from datetime import datetime
from pathlib import Path
from . import db as dbm

PNO = re.compile(r"^(\d{2})-(\d{4})$")
FORMATS = ("%Y-%m-%d", "%Y-%m-%d %H:%M:%S", "%m/%d/%Y", "%m/%d/%Y %H:%M:%S", "%m/%d/%y", "%m/%d/%y %H:%M:%S")

def iso(v):
    v = (v or "").strip()
    for f in FORMATS:
        try: return datetime.strptime(v, f).date().isoformat()
        except ValueError: pass
    return None

def rows(path):
    with open(path, newline="", encoding="utf-8-sig") as fh: return list(csv.DictReader(fh))

def import_legacy(data_dir, clients=None, contacts=None, projects=None, apply=False):
    if not (Path(data_dir) / "crc.db").exists(): raise SystemExit("No company database found. Run setup first.")
    c = dbm.connect(str(Path(data_dir) / "crc.db"))
    rep = {"clients_new": 0, "clients_skipped": 0, "contacts_new": 0, "projects_new": 0, "projects_skipped": 0, "problems": []}
    cmap = {}
    try:
        c.execute("BEGIN IMMEDIATE")
        if clients:
            for r in rows(clients):
                name = (r.get("CompanyName") or "").strip() or f"{r.get('FirstName','')} {r.get('LastName','')}".strip()
                if not name: rep["problems"].append(f"client row {r.get('ClientID')}: no name"); continue
                no = (r.get("ClientNo") or "").strip() or None
                ex = c.execute("SELECT ClientID FROM Clients WHERE ClientNo=?", (no,)).fetchone() if no else c.execute("SELECT ClientID FROM Clients WHERE CompanyName=?", (name,)).fetchone()
                if ex: cmap[r.get("ClientID")] = ex[0]; rep["clients_skipped"] += 1; continue
                cur = c.execute("""INSERT INTO Clients(ClientNo,ClientType,CompanyName,FirstName,LastName,Email,Phone,Address1,Address2,City,State,Zip,Status,Notes,CreatedAt)
                    VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)""", (no, r.get("ClientType"), name, r.get("FirstName"), r.get("LastName"), r.get("Email"), r.get("Phone"),
                    r.get("Address1"), r.get("Address2"), r.get("City"), r.get("State"), r.get("Zip"), r.get("Status") or "Active", r.get("Notes"), datetime.utcnow().isoformat()))
                cmap[r.get("ClientID")] = cur.lastrowid; rep["clients_new"] += 1
        if contacts:
            for r in rows(contacts):
                cid = cmap.get(r.get("ClientID"))
                if not cid or not (r.get("LastName") or r.get("FirstName")): continue
                if c.execute("SELECT 1 FROM Contacts WHERE ClientID=? AND FirstName IS ? AND LastName IS ?", (cid, r.get("FirstName"), r.get("LastName"))).fetchone(): continue
                c.execute("INSERT INTO Contacts(ClientID,FirstName,LastName,Title,Email,Phone,IsPrimary) VALUES(?,?,?,?,?,?,?)",
                          (cid, r.get("FirstName"), r.get("LastName"), r.get("Title"), r.get("Email"), r.get("Phone"), 1 if (r.get("IsPrimary") or "").strip() in ("1", "-1", "True", "Yes") else 0))
                rep["contacts_new"] += 1
        if projects:
            for r in rows(projects):
                no = (r.get("ProjectNo") or "").strip(); m = PNO.match(no)
                if not m: rep["problems"].append(f"project '{no}': number must look like YY-NNNN"); continue
                if c.execute("SELECT 1 FROM Projects WHERE ProjectNo=?", (no,)).fetchone(): rep["projects_skipped"] += 1; continue
                cid = cmap.get(r.get("ClientID")) or (int(r["ClientID"]) if (r.get("ClientID") or "").isdigit() and not clients and
                      c.execute("SELECT 1 FROM Clients WHERE ClientID=?", (r["ClientID"],)).fetchone() else None)
                if not cid: rep["problems"].append(f"project {no}: client {r.get('ClientID')} not found (import clients first)"); continue
                amt = (r.get("ContractAmount") or "").replace("$", "").replace(",", "").strip()
                c.execute("""INSERT INTO Projects(ProjectNo,ClientID,ProjectName,ProjectType,ProjectAddress,City,State,Zip,Status,StartDate,CloseDate,ContractAmount,ScopeNotes,CreatedAt,WorkAuthorized,FolderStatus,BillingMethod,FeeType)
                    VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,1,'Pending',?,?)""", (no, cid, r.get("ProjectName"), r.get("ProjectType"), r.get("ProjectAddress"), r.get("City"), r.get("State"), r.get("Zip"),
                    r.get("Status") or "Active", iso(r.get("StartDate")), iso(r.get("CloseDate")), float(amt) if amt else None, r.get("ScopeNotes"), datetime.utcnow().isoformat(),
                    r.get("BillingMethod"), "T&M" if (r.get("BillingMethod") or "").upper().startswith("T") else "Fixed"))
                yr = 2000 + int(m.group(1)); n = int(m.group(2))
                c.execute("INSERT OR IGNORE INTO NumberSequences VALUES(?,0)", (yr,))
                c.execute("UPDATE NumberSequences SET LastNumber=MAX(LastNumber,?) WHERE Year=?", (n, yr))   # never reuse an imported number
                rep["projects_new"] += 1
        if apply: c.execute("COMMIT")
        else: c.execute("ROLLBACK")
    except Exception:
        c.execute("ROLLBACK"); raise
    finally: c.close()
    rep["applied"] = apply
    return rep
