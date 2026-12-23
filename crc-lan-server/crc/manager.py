"""Read-only link to Manager.io (Server Edition API v2). Nothing is ever written to Manager.
Auth: X-API-KEY header. Lists come back as {"salesInvoices":[...], "totalRecords":n, ...}."""
import json, re, time, urllib.error, urllib.parse, urllib.request

PNO = re.compile(r"(?<![\dA-Za-z])(\d{2}-\d{4})(?!\d)")
FIELDS = ["IssueDate", "Reference", "Customer", "Description", "Project", "InvoiceAmount", "BalanceDue", "Status"]

class ManagerError(Exception): pass

def money(v):
    if isinstance(v, dict): v = v.get("value")
    try: return float(v or 0)
    except (TypeError, ValueError): return 0.0

def text(v):
    if isinstance(v, dict): v = v.get("name") or v.get("code") or ""
    return (v or "").strip() if isinstance(v, str) else ""

def clean_base(url):
    u = (url or "").strip().rstrip("/")
    p = urllib.parse.urlparse(u)
    if p.scheme not in ("http", "https") or not p.netloc: raise ManagerError("Address must start with http:// or https://")
    if not u.endswith("/api2"): u += "/api2"
    return u

def _get(base, key, path, params, timeout=10):
    q = urllib.parse.urlencode(params, doseq=True)
    req = urllib.request.Request(f"{base}{path}?{q}", headers={"X-API-KEY": key, "Accept": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r: return json.loads(r.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        raise ManagerError("Manager rejected the access token (check the token)." if e.code in (401, 403) else f"Manager returned error {e.code}.")
    except (urllib.error.URLError, TimeoutError, OSError):
        raise ManagerError("Cannot reach Manager. Check that Manager Server is running and the address is right.")
    except ValueError:
        raise ManagerError("Manager sent a reply this app could not read.")

def fetch_all(base, key, path, listkey, fields=None, page=100, limit=5000):
    # listkey None = use whichever list the reply holds
    lk0 = listkey
    out, skip = [], 0
    while True:
        params = [("skip", skip), ("pageSize", page)] + [("fields", f) for f in (fields or [])]
        d = _get(base, key, path, params)
        if lk0 is None: listkey = next((k for k, v in d.items() if isinstance(v, list)), None)
        rows = d.get(listkey) or [] if listkey else []
        out += rows; skip += page
        if not rows or skip >= int(d.get("totalRecords") or 0) or len(out) >= limit: return out

def link(invoices, project_nos):
    """-> (by_project {no: [invoice]}, unlinked [invoice]). Order: Manager Project field, then a YY-NNNN in Description/Reference."""
    known = set(project_nos); by, un = {}, []
    for i in invoices:
        row = {"reference": i.get("reference"), "customer": text(i.get("customer")), "description": text(i.get("description")),
               "issueDate": i.get("issueDate"), "status": text(i.get("status")), "invoiced": money(i.get("invoiceAmount")), "due": money(i.get("balanceDue"))}
        no, how = None, None
        pj = text(i.get("project"))
        for cand in PNO.findall(pj):
            if cand in known: no, how = cand, "Manager project"; break
        if not no and pj in known: no, how = pj, "Manager project"
        if not no:
            for cand in PNO.findall(f"{row['description']} {text(i.get('reference'))}"):
                if cand in known: no, how = cand, "Description"; break
        row["matchedBy"] = how
        if no: by.setdefault(no, []).append(row)
        else: un.append(row)
    return by, un

def totals(rows):
    inv = round(sum(r["invoiced"] for r in rows), 2); due = round(sum(r["due"] for r in rows), 2)
    return {"invoiced": inv, "paid": round(inv - due, 2), "due": due, "count": len(rows)}

_cache = {}
def invoices(base, key, ttl=60):
    hit = _cache.get((base, key))
    if hit and time.time() - hit[0] < ttl: return hit[1]
    rows = fetch_all(base, key, "/sales-invoices", "salesInvoices", FIELDS)
    _cache[(base, key)] = (time.time(), rows); return rows


_lcache = {}
def lookup(base, key, ttl=60):
    """Names -> Manager keys (UUIDs). Manager's Batch Create needs the keys, not the names, for Customer, Account and Project.
    Returns ({customers, accounts, projects}, [problems]); anything that cannot be read is simply left out."""
    import time
    hit = _lcache.get((base, key))
    if hit and time.time() - hit[0] < ttl: return hit[1], hit[2]
    out = {"customers": {}, "accounts": {}, "projects": {}}; bad = []
    paths = {"customers": ["/customers"], "projects": ["/projects"],
             "accounts": ["/profit-and-loss-statement-accounts", "/profit-and-loss-accounts", "/chart-of-accounts", "/accounts"]}
    for what, cands in paths.items():
        last = None
        for path in cands:
            try:
                rows = fetch_all(base, key, path, None, None, page=100, limit=5000)
            except ManagerError as e: last = e; continue
            last = None
            for r in rows:
                nm = str(r.get("name") or r.get("Name") or "").strip(); k = r.get("key") or r.get("Key")
                if nm and k:
                    out[what][nm.lower()] = k
                    if what == "projects": out[what].setdefault(nm.split()[0].lower(), k)       # "26-0007 NTE Test" is found by "26-0007"
            break
        if last: bad.append(f"{what}: {last}")
    _lcache[(base, key)] = (time.time(), out, bad)
    return out, bad
