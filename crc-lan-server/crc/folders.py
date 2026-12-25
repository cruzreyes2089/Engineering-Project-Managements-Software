"""Idempotent folder provisioning. Identity is the immutable YY-NNNN prefix; suffix is free text."""
import os, re
from pathlib import Path

PROJECT_SUBS = ["Architectural DWGs", "Structural DWGs", "Calculations", "Reference Documents",
                "Construction Administration", "Plancheck Comment Responses", "QA-QC", "Sent Out", "Site Pictures"]
CURRENT_IN = ["Calculations", "Structural DWGs", "Architectural DWGs"]                  # work here lives in Current; older versions in dated folders
PROJECT_TREE = PROJECT_SUBS + [f"{s}/Current" for s in CURRENT_IN]
ADMIN_SUBS = ["Proposals", "Signed Contracts", "Issued Invoices", "Change Orders"]
BAD = re.compile(r'[<>:"/\\|?*\x00-\x1f]')

class FolderConflict(Exception): pass

RESERVED = {"CON", "PRN", "AUX", "NUL", *(f"COM{i}" for i in range(1, 10)), *(f"LPT{i}" for i in range(1, 10))}

def safe_suffix(text):
    s = BAD.sub(" ", text or "").strip().rstrip(". ")
    if s.split(".")[0].upper() in RESERVED: s = "_" + s
    return re.sub(r"\s+", " ", s)[:80]

def find_by_prefix(year_dir: Path, number: str):
    if not year_dir.is_dir(): return []
    return [p for p in year_dir.iterdir() if p.is_dir() and (p.name == number or p.name.startswith(number + " "))]

def ensure(root: Path, year: int, number: str, suffix: str, subs):
    """Return (path, created). Reuse the one existing folder with this prefix; refuse ambiguity."""
    year_dir = root / str(year)
    year_dir.mkdir(parents=True, exist_ok=True)
    hits = find_by_prefix(year_dir, number)
    if len(hits) > 1:
        raise FolderConflict(f"{len(hits)} folders share prefix {number} under {year_dir}: " + ", ".join(h.name for h in hits))
    if hits: path, created = hits[0], False
    else:
        name = f"{number} - {safe_suffix(suffix)}" if safe_suffix(suffix) else number
        path, created = year_dir / name, True
        path.mkdir(exist_ok=True)
    for s in subs: (path / s).mkdir(exist_ok=True)
    return path, created

def ensure_year_roots(prod: Path, admin: Path, year: int):
    for r in (prod, admin): (r / str(year)).mkdir(parents=True, exist_ok=True)

def max_existing(root: Path, yy: str):
    """Highest NNNN already used on disk for year prefix yy (adoption of existing repositories)."""
    best = 0
    for ydir in root.glob("*"):
        if not ydir.is_dir(): continue
        for p in ydir.iterdir():
            m = re.match(rf"^{yy}-(\d{{4}})(?:\s|$)", p.name)
            if m: best = max(best, int(m.group(1)))
    return best
