"""List components declared by the actual published desktop dependency manifest.

This is a read-only redistribution-review input, not an SBOM certification,
license conclusion, binary signature check, or authorization to distribute.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import sys

MAX_BYTES = 2 * 1024 * 1024
MAX_COMPONENTS = 2000
IDENTITY = re.compile(r"[A-Za-z0-9_.+-]{1,160}/[A-Za-z0-9_.+-]{1,100}")
TYPES = {"project", "package", "runtimepack"}
PROJECTS = {"CRC.PracticeManager", "PracticeManager.Core", "PracticeManager.Persistence.Sqlite"}

def require(ok, message):
    if not ok:
        raise ValueError(message)

def unique(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, "Duplicate manifest key")
        result[key] = value
    return result

def inventory(raw):
    require(isinstance(raw, bytes) and 0 < len(raw) <= MAX_BYTES, "Invalid manifest size")
    root = json.loads(raw.decode("utf-8"), object_pairs_hook=unique)
    require(isinstance(root, dict), "Invalid manifest object")
    runtime = root.get("runtimeTarget")
    require(isinstance(runtime, dict) and runtime.get("name") == ".NETCoreApp,Version=v10.0/win-x64",
            "Unexpected target")
    target_name = runtime["name"]
    targets, libraries = root.get("targets"), root.get("libraries")
    require(isinstance(targets, dict) and isinstance(libraries, dict), "Missing resolved libraries")
    target = targets.get(target_name)
    require(isinstance(target, dict) and 0 < len(target) <= MAX_COMPONENTS
            and 0 < len(libraries) <= MAX_COMPONENTS, "Invalid resolved component count")
    require(set(target) <= set(libraries), "Missing library metadata")
    rows = []
    seen = set()
    own = set()
    for identity in sorted(libraries, key=str.casefold):
        require(IDENTITY.fullmatch(identity) is not None and identity.casefold() not in seen,
                "Invalid or duplicate component identity")
        seen.add(identity.casefold())
        name, version = identity.split("/")
        metadata = libraries[identity]
        require(isinstance(metadata, dict) and metadata.get("type") in TYPES, "Unknown library type")
        kind = metadata["type"]
        require(kind != "project" or name in PROJECTS, "Unreviewed project component")
        if kind == "project":
            own.add(name)
        assets = target.get(identity, {})
        require(isinstance(assets, dict), "Invalid asset group")
        counts = {}
        for asset_kind in ("runtime", "native", "resources", "runtimeTargets"):
            group = assets.get(asset_kind, {})
            require(isinstance(group, dict) and len(group) <= 4000, "Invalid asset entries")
            counts[asset_kind] = len(group)
        rows.append({"name": name, "version": version, "type": kind,
                     "inResolvedTarget": identity in target, "declaredAssetCounts": counts,
                     "redistributionReview": "ProjectLicenseApplies" if kind == "project" else "Required"})
    require(own == PROJECTS, "Missing first-party project identity")
    require(any(row["type"] == "runtimepack" for row in rows), "Missing self-contained runtime packs")
    require(any(row["type"] == "package" for row in rows), "Missing NuGet package components")
    return {"format": "CRC-Public-Dependency-Inventory-v1",
            "dependencyManifestSha256": hashlib.sha256(raw).hexdigest(),
            "runtimeTarget": target_name, "componentCount": len(rows),
            "components": rows, "licenseReviewComplete": False,
            "physicalPayloadCoverageProven": False, "releaseAuthorized": False}

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    args = parser.parse_args()
    try:
        with args.manifest.open("rb") as stream:
            raw = stream.read(MAX_BYTES + 1)
        report = inventory(raw)
    except (OSError, ValueError, UnicodeError, RecursionError, TypeError):
        print("Public dependency inventory rejected; review manifest schema or availability.", file=sys.stderr)
        return 2
    print(json.dumps(report, sort_keys=True, separators=(",", ":")))
    return 0

if __name__ == "__main__":
    sys.exit(main())
