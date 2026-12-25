"""TLS certificates (private CA), encrypted backups (AES-256-GCM, scrypt), and host security checks."""
import datetime as dt, getpass, ipaddress, os, platform, shutil, ssl, struct, subprocess, tarfile
from pathlib import Path
from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
from cryptography.hazmat.primitives.kdf.scrypt import Scrypt
from cryptography.x509.oid import NameOID, ExtendedKeyUsageOID

# ---------- TLS: a private CA you install once on workstations, plus a server certificate ----------
def _key(): return ec.generate_private_key(ec.SECP256R1())
def _pem_key(k): return k.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8, serialization.NoEncryption())
def _write_secret(p: Path, data: bytes):
    fd = os.open(p, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "wb") as f: f.write(data)

def make_certs(out_dir, hosts, company="CRC"):
    """hosts: DNS names and/or IPs the server is reached by. Re-running keeps the CA so installed trust stays valid."""
    out = Path(out_dir); out.mkdir(parents=True, exist_ok=True); now = dt.datetime.now(dt.timezone.utc)
    ca_key_p, ca_crt_p = out / "ca.key", out / "ca.crt"
    if ca_key_p.exists() and ca_crt_p.exists():
        ca_key = serialization.load_pem_private_key(ca_key_p.read_bytes(), None); ca = x509.load_pem_x509_certificate(ca_crt_p.read_bytes())
    else:
        ca_key = _key(); name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, f"{company} Practice Manager Private CA")])
        ca = (x509.CertificateBuilder().subject_name(name).issuer_name(name).public_key(ca_key.public_key()).serial_number(x509.random_serial_number())
              .not_valid_before(now - dt.timedelta(minutes=5)).not_valid_after(now + dt.timedelta(days=3650))
              .add_extension(x509.BasicConstraints(ca=True, path_length=0), True)
              .add_extension(x509.SubjectKeyIdentifier.from_public_key(ca_key.public_key()), False)
              .add_extension(x509.KeyUsage(False, False, False, False, False, True, True, False, False), True).sign(ca_key, hashes.SHA256()))
        _write_secret(ca_key_p, _pem_key(ca_key)); ca_crt_p.write_bytes(ca.public_bytes(serialization.Encoding.PEM))
    sans = []
    for h in hosts:
        try: sans.append(x509.IPAddress(ipaddress.ip_address(h)))
        except ValueError: sans.append(x509.DNSName(h))
    if not sans: raise ValueError("Give at least one host name or IP address.")
    k = _key()
    crt = (x509.CertificateBuilder().subject_name(x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, hosts[0])])).issuer_name(ca.subject)
           .public_key(k.public_key()).serial_number(x509.random_serial_number()).not_valid_before(now - dt.timedelta(minutes=5))
           .not_valid_after(now + dt.timedelta(days=825)).add_extension(x509.SubjectAlternativeName(sans), False)
           .add_extension(x509.BasicConstraints(ca=False, path_length=None), True)
           .add_extension(x509.SubjectKeyIdentifier.from_public_key(k.public_key()), False)
           .add_extension(x509.AuthorityKeyIdentifier.from_issuer_public_key(ca_key.public_key()), False)
           .add_extension(x509.ExtendedKeyUsage([ExtendedKeyUsageOID.SERVER_AUTH]), False).sign(ca_key, hashes.SHA256()))
    _write_secret(out / "server.key", _pem_key(k)); (out / "server.crt").write_bytes(crt.public_bytes(serialization.Encoding.PEM))
    return out

def make_pfx(certs_dir, hosts, out_dir, password):
    """A second server certificate signed by the existing CA, as a password-protected PFX (for Kestrel apps such as Manager.io).
    Does not touch server.key/server.crt. The CA key never leaves certs_dir."""
    from cryptography.hazmat.primitives.serialization import pkcs12
    c = Path(certs_dir); ca_key = serialization.load_pem_private_key((c / "ca.key").read_bytes(), None); ca = x509.load_pem_x509_certificate((c / "ca.crt").read_bytes())
    sans = []
    for h in hosts:
        try: sans.append(x509.IPAddress(ipaddress.ip_address(h)))
        except ValueError: sans.append(x509.DNSName(h))
    if not sans: raise ValueError("Give at least one host name or IP address.")
    now = dt.datetime.now(dt.timezone.utc); k = _key()
    crt = (x509.CertificateBuilder().subject_name(x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, hosts[0])])).issuer_name(ca.subject)
           .public_key(k.public_key()).serial_number(x509.random_serial_number()).not_valid_before(now - dt.timedelta(minutes=5))
           .not_valid_after(now + dt.timedelta(days=825)).add_extension(x509.SubjectAlternativeName(sans), False)
           .add_extension(x509.BasicConstraints(ca=False, path_length=None), True)
           .add_extension(x509.SubjectKeyIdentifier.from_public_key(k.public_key()), False)
           .add_extension(x509.AuthorityKeyIdentifier.from_issuer_public_key(ca_key.public_key()), False)
           .add_extension(x509.ExtendedKeyUsage([ExtendedKeyUsageOID.SERVER_AUTH]), False).sign(ca_key, hashes.SHA256()))
    out = Path(out_dir); out.mkdir(parents=True, exist_ok=True)
    pfx = pkcs12.serialize_key_and_certificates(b"manager", k, crt, [ca], serialization.BestAvailableEncryption(password.encode()))
    _write_secret(out / "manager.pfx", pfx); return out / "manager.pfx"

def ssl_context(cert_dir):
    c = Path(cert_dir); ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER); ctx.minimum_version = ssl.TLSVersion.TLSv1_2
    ctx.load_cert_chain(c / "server.crt", c / "server.key"); return ctx

# ---------- encrypted backups: chunked AES-256-GCM, key from passphrase via scrypt ----------
MAGIC, CHUNK = b"CRCBAK1\0", 4 * 1024 * 1024
def _kdf(pw: str, salt: bytes) -> bytes: return Scrypt(salt=salt, length=32, n=2**15, r=8, p=1).derive(pw.encode())

def encrypt_file(src, dst, passphrase):
    if len(passphrase) < 12: raise ValueError("Backup passphrase must be at least 12 characters.")
    salt, prefix = os.urandom(16), os.urandom(8); aes = AESGCM(_kdf(passphrase, salt)); i = 0
    with open(src, "rb") as f, open(dst, "wb") as o:
        o.write(MAGIC + salt + prefix)
        chunk = f.read(CHUNK)
        while True:
            nxt = f.read(CHUNK); last = not nxt
            o.write(struct.pack(">I", len(chunk) + 16) + aes.encrypt(prefix + struct.pack(">I", i), chunk, b"L" if last else b"M"))   # last-flag in AAD blocks truncation
            if last: break
            chunk, i = nxt, i + 1

def decrypt_file(src, dst, passphrase):
    with open(src, "rb") as f, open(dst, "wb") as o:
        if f.read(8) != MAGIC: raise ValueError("Not a CRC encrypted backup.")
        salt, prefix = f.read(16), f.read(8); aes = AESGCM(_kdf(passphrase, salt)); i = 0; saw_last = False
        while True:
            h = f.read(4)
            if not h: break
            if saw_last: raise ValueError("Backup has trailing data.")
            blob = f.read(struct.unpack(">I", h)[0]); n = prefix + struct.pack(">I", i)
            try: o.write(aes.decrypt(n, blob, b"M"))
            except Exception:
                try: o.write(aes.decrypt(n, blob, b"L")); saw_last = True
                except Exception: raise ValueError("Wrong passphrase or damaged backup.")
            i += 1
        if not saw_last: raise ValueError("Backup is truncated.")

def longp(p):
    """The same path in the form that lets Windows go past 260 characters."""
    s = os.path.abspath(str(p))
    if os.name != "nt" or s.startswith("\\\\?\\"): return Path(p)
    return Path("\\\\?\\UNC\\" + s[2:] if s.startswith("\\\\") else "\\\\?\\" + s)

def pack_encrypted(folder, dest_file, passphrase):
    tmp = Path(str(dest_file) + ".tar")
    with tarfile.open(tmp, "w") as t: t.add(folder, arcname=Path(folder).name)
    part = Path(str(dest_file) + ".part")
    try: encrypt_file(tmp, part, passphrase); os.replace(part, dest_file)      # a half-written file must not count as a backup, even after a power cut
    finally: tmp.unlink(missing_ok=True); part.unlink(missing_ok=True)
    shutil.rmtree(folder)    # plaintext copy removed once the encrypted file exists

def unpack_encrypted(src, dest_dir, passphrase):
    dest_dir = longp(dest_dir); dest_dir.mkdir(parents=True, exist_ok=True); tmp = dest_dir / "_dec.tar"
    try:
        decrypt_file(src, tmp, passphrase)
        with tarfile.open(tmp) as t: t.extractall(dest_dir, filter="data")
    finally: tmp.unlink(missing_ok=True)
    return next(p for p in dest_dir.iterdir() if p.is_dir())

# ---------- host checks ----------
def security_check(data_dir, cert_dir=None):
    res = []; d = str(Path(data_dir).resolve())
    res.append(("Data folder is local (not a network share)", not d.startswith("\\\\") and not d.startswith("//")))
    res.append(("Data folder is not in a cloud-sync folder", not any(x in d.lower() for x in ("onedrive", "dropbox", "google drive", "sharepoint", "icloud"))))
    res.append(("TLS certificate present", bool(cert_dir) and (Path(cert_dir) / "server.crt").exists()))
    if platform.system() == "Windows":
        try:
            out = subprocess.run(["manage-bde", "-status", Path(d).anchor.rstrip("\\")], capture_output=True, text=True, timeout=20).stdout
            res.append(("Drive is BitLocker-encrypted (needs admin to check)", "Fully Encrypted" in out or "Protection On" in out))
        except Exception: res.append(("Drive is BitLocker-encrypted (could not check; run as Administrator)", False))
    else: res.append(("Disk encryption (BitLocker) check runs on Windows hosts only", False))
    if cert_dir and (Path(cert_dir) / "server.key").exists() and platform.system() != "Windows":
        res.append(("Private key file readable only by owner", (Path(cert_dir) / "server.key").stat().st_mode & 0o077 == 0))
    return res
