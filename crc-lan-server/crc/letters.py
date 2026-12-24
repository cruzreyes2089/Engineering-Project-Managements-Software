"""Fill a Word template (.docx) with data from the app: every [[FIELD]] in the text, headers and footers is replaced. Nothing else in the file is touched."""
import io, re, zipfile
from xml.sax.saxutils import escape, unescape

MAX_FILE, MAX_OPEN = 10 * 1024 * 1024, 60 * 1024 * 1024
PART = re.compile(r"^word/(document|header\d*|footer\d*)\.xml$")
FIELD = re.compile(r"\[\[\s*([A-Za-z0-9_ ]{2,40}?)\s*\]\]")
PARA = re.compile(r"<w:p[ >](?:(?!<w:p[ >]).)*?</w:p>", re.S)
TEXT = re.compile(r"<w:t(?: [^>]*)?>([^<]*)</w:t>")
key = lambda s: re.sub(r"^CRC_", "", re.sub(r"\s+", "_", s.strip()).upper())      # [[CRC_CLIENT_NAME]], [[CLIENT_NAME]] and [[client name]] are the same field


class BadTemplate(ValueError): pass


def _open(data):
    if len(data) > MAX_FILE: raise BadTemplate("The template is larger than 10 MB.")
    try: z = zipfile.ZipFile(io.BytesIO(data)); names = z.namelist()
    except zipfile.BadZipFile: raise BadTemplate("This is not a Word .docx file. In Word use Save As, Word Document (*.docx).")
    if "word/document.xml" not in names: raise BadTemplate("This is not a Word .docx file. In Word use Save As, Word Document (*.docx).")
    if any("vbaproject" in n.lower() for n in names): raise BadTemplate("The template has macros. Save it as a normal Word Document (*.docx).")
    if sum(i.file_size for i in z.infolist()) > MAX_OPEN: raise BadTemplate("The template is too large when opened.")
    return z


def _para(m, put):
    """Word often cuts [[FIELD]] into several pieces of text. Join the pieces of one paragraph, replace, and write each value where its field started, so it keeps that look."""
    p = m.group(0); ts = list(TEXT.finditer(p))
    if not ts: return p
    texts = [unescape(t.group(1), {"&quot;": '"', "&apos;": "'"}) for t in ts]; full = "".join(texts); hits = list(FIELD.finditer(full))
    if not hits: return p
    starts = []; n = 0
    for t in texts: starts.append(n); n += len(t)
    new = [""] * len(texts); pos = 0
    def keep(a, b):                                                       # untouched text stays in its own piece
        for i, t in enumerate(texts):
            s, e = max(a, starts[i]), min(b, starts[i] + len(t))
            if s < e: new[i] += t[s - starts[i]:e - starts[i]]
    for h in hits:
        keep(pos, h.start()); i = max(k for k in range(len(texts)) if starts[k] <= h.start() and (texts[k] or k == 0)); v = put(key(h.group(1)))
        new[i] += h.group(0) if v is None else v; pos = h.end()
    keep(pos, len(full))
    out, last = "", 0
    for t, v in zip(ts, new):
        parts = re.sub(r"[\x00-\x08\x0b\x0c\x0e-\x1f]", "", v).replace("\r\n", "\n").split("\n")
        out += p[last:t.start()] + "<w:br/>".join(f'<w:t xml:space="preserve">{escape(q)}</w:t>' for q in parts); last = t.end()
    return out + p[last:]


def fields(data):
    """The fields used in a template."""
    seen = []
    def put(k): seen.append(k) if k not in seen else None; return None
    z = _open(data)
    for n in z.namelist():
        if PART.match(n): PARA.sub(lambda m: _para(m, put), z.read(n).decode("utf-8"))
    return seen


def fill(data, values):
    """(new file, fields without a value, fields the app does not know). A field without a value becomes <<COMPLETE: NAME>> so it cannot be missed."""
    empty, unknown = [], []
    def put(k):
        if k not in values:
            if k not in unknown: unknown.append(k)
            return None
        v = str(values[k] if values[k] is not None else "").strip()
        if not v:
            if k not in empty: empty.append(k)
            return f"<<COMPLETE: {k.replace('_', ' ')}>>"
        return v
    z = _open(data); out = io.BytesIO()
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as w:
        for i in z.infolist():
            if i.is_dir(): continue
            b = z.read(i.filename); w.writestr(i.filename, PARA.sub(lambda m: _para(m, put), b.decode("utf-8")).encode("utf-8") if PART.match(i.filename) else b)
    return out.getvalue(), empty, unknown
