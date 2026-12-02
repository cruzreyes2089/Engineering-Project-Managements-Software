"""Read-only evidence collector for the frozen private candidate. No build,
install, secret access, database access, or release authorization.
NuGet signature verification may contact certificate revocation endpoints.
Writes only a new sidecar folder outside the candidate and checkout.
"""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys
import zipfile
import xml.etree.ElementTree as ET
from datetime import datetime, timezone

COMMIT = "469e3a3b9628d21a08e85ed9292dabf810bf789f"
SHORT = COMMIT[:12]
EXPECTED = {
    "inventory.json": "f34797fd71441ffcf48d88d97389ac4c90e3261e910e3448b1b97e9f66c995aa",
    "CRC-Practice-Manager-Setup.exe": "916587b163cf3eb3a69ad64ec6b92a04905439caa1d6486bede2dc1ec88eca28",
    "CRC.InstallerCoordinator.exe": "57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a",
    "CRC.Uninstall.exe": "57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a",
    "payload/CRC.PracticeManager.exe": "925398d2b2f169a7b801ee8561d53e80061c9c7f0ec7aab4ae6b0ad916b29869",
}

def digest(p, algorithm="sha256"):
    h = hashlib.new(algorithm)
    with p.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()

def plain_file(p):
    st = p.lstat()
    if not stat.S_ISREG(st.st_mode) or getattr(st, "st_file_attributes", 0) & 0x400:
        raise ValueError("Not an ordinary file: " + p.name)
    return p

def json_read(p):
    return json.loads(plain_file(p).read_text(encoding="utf-8-sig"))

def write_json(p, data):
    with p.open("x", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, indent=2, ensure_ascii=True)
        f.write("\n")

def collect():
    if os.name != "nt" or os.environ.get("USERNAME") != "CRCQualification53":
        raise ValueError("Use the existing CRCQualification53 build account.")
    home = Path.home()
    candidate = home / ("CRC-Final-Candidate-" + SHORT)
    checkout = home / ("CRC-Release-" + SHORT)
    out = home / ("CRC-Release-Evidence-" + SHORT + "-v2")
    if out.exists():
        raise ValueError("Evidence directory already exists; preserve it.")
    head = subprocess.check_output(["git", "-C", str(checkout), "rev-parse", "HEAD"], text=True).strip()
    if head != COMMIT:
        raise ValueError("Checkout mismatch.")
    if subprocess.check_output(["git", "-C", str(checkout), "status", "--porcelain", "--untracked-files=no"], text=True).strip():
        raise ValueError("Tracked source changed; do not use a modified validator.")
    for rel, expected in EXPECTED.items():
        if digest(plain_file(candidate / rel)) != expected:
            raise ValueError("Exact artifact digest mismatch: " + rel)
    # Reuse the frozen source's complete static payload validator. This is not a new antivirus scan.
    subprocess.run([sys.executable, str(checkout / "tools/release/validate_install_payload.py"),
                    str(candidate / "inventory.json"), "--expected-sha256", EXPECTED["inventory.json"],
                    "--payload-root", str(candidate / "payload")], check=True)
    manifest = json_read(candidate / "inventory.json")
    packages = {}
    cache_roots = set()
    issues = []
    for project in ("PracticeManager.Desktop", "PracticeManager.InstallerCoordinator", "PracticeManager.Persistence.Sqlite"):
        p = checkout / "src" / project / "obj" / "project.assets.json"
        if not p.exists():
            issues.append("Missing original assets file: " + project)
            continue
        data = json_read(p)
        cache_roots.update(Path(x) for x in data.get("packageFolders", {}))
        for key, info in data.get("libraries", {}).items():
            if info.get("type") != "package":
                continue
            if not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.+-]+", key):
                raise ValueError("Unexpected package identifier")
            name, version = key.split("/")
            normalized = name.lower() + "/" + version.lower()
            entry = packages.setdefault(normalized, {"name": name, "version": version, "projects": [], "assetsSha512": info.get("sha512")})
            if entry["assetsSha512"] != info.get("sha512"):
                issues.append("Conflicting restore hash: " + key)
            entry["projects"].append(project)
    # Runtime pack identifiers corroborated by CI provenance; exact package
    # cache bytes and license evidence still need to be collected locally.
    for name in ("Microsoft.NETCore.App.Runtime.win-x64", "Microsoft.WindowsDesktop.App.Runtime.win-x64", "Microsoft.NETCore.App.Host.win-x64"):
        packages.setdefault(name.lower()+"/10.0.15", {"name": name, "version": "10.0.15", "projects": ["runtime/host pack candidate"], "assetsSha512": None})
    cache_roots.add(home / ".nuget" / "packages")
    out.mkdir()
    notices = out / "notices"
    notices.mkdir()
    shutil.copyfile(checkout / "LICENSE", notices / "CRC-LICENSE.txt")
    components = []
    verification = out / "nuget-verification"
    verification.mkdir()
    dotnet_env = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    sdk = subprocess.check_output(["dotnet", "--version"], cwd=checkout, text=True, env=dotnet_env).strip()
    if not sdk.startswith("10."):
        raise ValueError("Use the existing .NET 10 SDK.")
    sdk_listing = subprocess.check_output(["dotnet", "--list-sdks"], cwd=checkout, text=True, env=dotnet_env)
    sdk_roots = [Path(m.group(1)).parent for line in sdk_listing.splitlines() if (m := re.fullmatch(r"\S+ \[(.+)\]", line.strip()))]
    for key, entry in sorted(packages.items()):
        print("Checking:", key, flush=True)
        name, version = key.split("/")
        paths = [root / name / version / (name + "." + version + ".nupkg") for root in sorted(cache_roots) if (root / name / version / (name + "." + version + ".nupkg")).is_file()]
        if not paths:
            entry["status"] = "not retained"
            # The SDK can provide the host pack already extracted under
            # dotnet/packs rather than as a global NuGet archive.
            if name == "microsoft.netcore.app.host.win-x64":
                roots = [root / "packs" / "Microsoft.NETCore.App.Host.win-x64" / version for root in sdk_roots]
                pack = next((p for p in roots if p.is_dir()), None)
                if pack is not None:
                    dest = notices / (name + "-" + version)
                    dest.mkdir()
                    entry["noticeFiles"] = []
                    for p in sorted(pack.iterdir()):
                        if p.is_file() and re.search(r"(?i)(license|licence|notice|copying|copyright|redist)", p.name) and p.stat().st_size <= 8*1024*1024:
                            plain_file(p)
                            local = dest / p.name
                            shutil.copyfile(p, local)
                            entry["noticeFiles"].append({"packagePath": p.name, "evidenceFile": str(local.relative_to(out)).replace("\\", "/"), "sha256": digest(local)})
                    entry["status"] = "installed host pack observed"
                    apphost = pack / "runtimes" / "win-x64" / "native" / "apphost.exe"
                    if apphost.is_file():
                        entry["hostTemplateSha256"] = digest(plain_file(apphost))
                    if not entry["noticeFiles"]:
                        issues.append("Host pack notice text not located: " + key)
                    issues.append("Host pack archive absent; installed pack observed, provenance unresolved: " + key)
                else:
                    issues.append("Host pack archive and exact installed pack unavailable: " + key)
            else:
                issues.append("Package archive unavailable: " + key)
            components.append(entry)
            continue
        archive = plain_file(paths[0])
        sha = digest(archive)
        if any(digest(plain_file(p)) != sha for p in paths[1:]):
            issues.append("Conflicting package cache copies: " + key)
            entry["status"] = "conflicting bytes"
            components.append(entry)
            continue
        entry["packageSha256"] = sha
        entry["packageSha512"] = digest(archive, "sha512")
        import base64
        expected512 = entry["assetsSha512"]
        raw512 = base64.b64encode(bytes.fromhex(entry["packageSha512"])).decode()
        entry["archiveSha512Base64"] = raw512
        # Assets store NuGet's package content hash, not necessarily the
        # entire ZIP's SHA-512. SDK 10 emits the native calculated hash.
        with zipfile.ZipFile(archive) as z:
            signed = ".signature.p7s" in z.namelist()
        entry["hasSignatureEntry"] = signed
        log = verification / (name + "-" + version + ".txt")
        try:
            check = subprocess.run(["dotnet", "nuget", "verify", str(archive), "--all", "--verbosity", "detailed"],
                                   cwd=checkout, env=dotnet_env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                   text=True, encoding="utf-8", errors="replace", timeout=180)
            output = check.stdout
            log.write_text(output, encoding="utf-8")
            entry["nativeVerificationExitCode"] = check.returncode
            hashes = re.findall(r"(?im)^\s*Content hash:\s*([A-Za-z0-9+/]{86}==)\s*$", output)
            entry["nugetContentSha512"] = hashes[0] if len(set(hashes)) == 1 else None
            entry["nativeVerificationLogSha256"] = digest(log)
            entry["nativeWarnings"] = sorted(set(re.findall(r"(?im)^\s*(?:warn|warning)\s*:\s*(NU\d{4})", output)))
            if entry["nativeWarnings"]:
                issues.append("Native verification warnings: " + key + " (" + ", ".join(entry["nativeWarnings"]) + ")")
            entry["signatureVerificationPassed"] = signed and check.returncode == 0
            if signed and not entry["signatureVerificationPassed"]:
                issues.append("Native package signature verification did not pass: " + key)
            if not signed:
                issues.append("Package is unsigned; provenance review required: " + key)
        except subprocess.TimeoutExpired:
            entry["nativeVerificationExitCode"] = None
            entry["signatureVerificationPassed"] = False
            issues.append("Native package verification timed out: " + key)
        content_hash = entry.get("nugetContentSha512")
        if not signed and content_hash is None:
            content_hash = raw512
        entry["restoreHashMatches"] = None if not expected512 else content_hash == expected512.removeprefix("sha512-")
        if expected512 and entry["restoreHashMatches"] is not True:
            issues.append("Native content hash missing or does not match restore: " + key)
            entry["status"] = "content hash unresolved"
            components.append(entry)
            continue
        if signed and not entry.get("signatureVerificationPassed"):
            # Preserve metadata/notice evidence only after content match;
            # signature verification remains an independent open issue.
            entry["status"] = "archive observed; signature unresolved"
        else:
            entry["status"] = "archive observed"
        entry["noticeFiles"] = []
        dest = notices / (name + "-" + version)
        dest.mkdir()
        with zipfile.ZipFile(archive) as z:
            nuspec = [i for i in z.infolist() if i.filename.lower().endswith(".nuspec") and "/" not in i.filename]
            if len(nuspec) != 1 or nuspec[0].file_size > 1024*1024:
                issues.append("Package metadata unavailable: " + key)
            else:
                root = ET.fromstring(z.read(nuspec[0]))
                meta = root.find("{*}metadata")
                lic = meta.find("{*}license") if meta is not None else None
                entry["declaredLicense"] = {"type": lic.attrib.get("type"), "value": lic.text} if lic is not None else None
                if meta is not None:
                    for field in ("copyright", "licenseUrl", "repository"):
                        n = meta.find("{*}"+field)
                        if n is not None:
                            entry[field] = n.text or n.attrib
            total = 0
            declared_file = (entry.get("declaredLicense") or {}).get("value") if (entry.get("declaredLicense") or {}).get("type") == "file" else None
            for i in z.infolist():
                base = i.filename.rsplit("/", 1)[-1]
                if i.is_dir() or not (i.filename == declared_file or re.search(r"(?i)(license|licence|notice|copying|copyright|redist)", base)):
                    continue
                if not re.fullmatch(r"[A-Za-z0-9_.+-]{1,120}", base) or i.file_size > 8*1024*1024 or total+i.file_size > 32*1024*1024:
                    issues.append("Notice needs manual review: " + key)
                    continue
                data = z.read(i)
                total += len(data)
                local = dest / (str(len(entry["noticeFiles"])+1).zfill(3) + "-" + base)
                with local.open("xb") as f:
                    f.write(data)
                entry["noticeFiles"].append({"packagePath": i.filename, "evidenceFile": str(local.relative_to(out)).replace("\\", "/"), "sha256": hashlib.sha256(data).hexdigest()})
        if not entry["noticeFiles"]:
            issues.append("No embedded notice text collected: " + key)
        components.append(entry)
    nsis = Path(os.environ.get("ProgramFiles(x86)", r"C:\Program Files (x86)")) / "NSIS"
    nsis_files = []
    if nsis.is_dir():
        for p in nsis.iterdir():
            if p.is_file() and re.search(r"(?i)(license|licence|copying|notice)", p.name) and p.stat().st_size <= 8*1024*1024:
                plain_file(p)
                dest = notices / ("NSIS-" + p.name)
                shutil.copyfile(p, dest)
                nsis_files.append({"name": p.name, "sha256": digest(dest)})
    if not nsis_files:
        issues.append("NSIS license text not located in installed compiler root; review required")
    shutil.copyfile(candidate / "inventory.json", out / "exact-payload-inventory.json")
    # Build a component-level evidence manifest, not a falsely complete
    # artifact SBOM: single-file coordinator dependency closure and notices
    # still need reconciliation and redistribution review.
    record = {"format": "CRC-Release-Dependency-Evidence-v2", "sourceCommit": COMMIT,
              "collectedUtc": datetime.now(timezone.utc).isoformat(), "artifactHashes": EXPECTED,
              "payloadFiles": manifest["fileCount"], "payloadBytes": manifest["bytes"],
              "components": components, "nsisNoticeFiles": nsis_files, "issues": issues,
              "exactArtifactHashesMatched": True, "fullPayloadMatchesInventory": True,
              "independentProvenanceVerified": False, "completeSbom": False,
              "redistributionApproved": False, "releaseAuthorized": False}
    record["sdk"] = sdk
    record["priorEvidencePreserved"] = True
    write_json(out / "dependency-evidence.json", record)
    print(json.dumps({"format": record["format"], "sourceCommit": COMMIT,
                      "payloadFiles": record["payloadFiles"], "payloadBytes": record["payloadBytes"],
                      "componentsObserved": len(components),
                      "archivesObserved": sum(c.get("status", "").startswith("archive observed") for c in components),
                      "restoreHashesMatched": sum(c.get("restoreHashMatches") is True for c in components),
                      "signatureVerificationsPassed": sum(c.get("signatureVerificationPassed") is True for c in components),
                      "hostPackObserved": any(c.get("status") == "installed host pack observed" for c in components),
                      "noticeFilesCollected": sum(len(c.get("noticeFiles", [])) for c in components)+len(nsis_files)+1,
                      "issues": issues, "releaseAuthorized": False}, indent=2))
    print("Evidence retained locally:", out)

if __name__ == "__main__":
    try:
        collect()
    except Exception as exc:
        print("EVIDENCE COLLECTION STOPPED:", exc, file=sys.stderr)
        sys.exit(1)
