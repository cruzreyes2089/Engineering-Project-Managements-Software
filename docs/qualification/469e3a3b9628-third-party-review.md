# Third-party distribution evidence — frozen candidate 469e3a3b9628

Status: preliminary component inventory and upstream license review complete; exact local license materials, redistribution review and final SBOM outstanding. No release authorization. This record does not modify the accepted executable.

| Component | Version | Upstream reference | Review action |
|---|---|---|---|
| CRC Practice Manager | 469e3a3b9628 | Repository LICENSE (Apache-2.0) | Retain complete license and applicable attribution. |
| Microsoft.Data.Sqlite / Core | 10.0.15 | https://www.nuget.org/packages/Microsoft.Data.Sqlite/10.0.15 | Gallery declares MIT; confirm Core and actual package copyright/notice. |
| SQLitePCLRaw bundle/config/core/provider | 3.0.5 | https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3/3.0.5 | Upstream project describes Apache-2.0; verify each archive and its notices. |
| SQLite native e_sqlite3 | 3.53.4 | https://packages.nuget.org/packages/SQLite/3.53.4 | SourceGear distributes native builds. Verify package-specific license and included components; do not infer entire package terms from upstream SQLite public-domain source. |
| System.Security.Cryptography.ProtectedData | 10.0.15 | https://www.nuget.org/packages/System.Security.Cryptography.ProtectedData/10.0.15 | Direct persistence project dependency and smoke test inventory; reconcile actual runtime composition. |
| Microsoft Windows .NET and Windows Desktop runtime packs | 10.0.15 | https://github.com/dotnet/core/blob/main/license-information.md | Windows product distributions use .NET Library License; source MIT alone is insufficient. Collect actual runtime pack license and third-party notices, including host/coordinator inputs. |
| NSIS installer stub and components | Local compiler version to reconcile from retained build output | https://nsis.sourceforge.io/License | zlib/libpng generally; compression modules may carry bzip2 or CPL-1.0. Verify actual compression/stub inputs and applicable obligations. |
| Manager.io | External optional software | https://www.manager.io/ | Not bundled with CRC. Independent vendor terms; no affiliation claim. |

The accepted Windows CI job 143213959962 lists the above desktop NuGet dependencies and reports no vulnerable packages through its NuGet advisory check. This is not a complete transitive/native dependency security assessment. The CI inventory differs from the local inventory, so it cannot attest the local payload. The collector in tools/release/Collect-ReleaseEvidence-469e3a3b9628.py, pinned at a3043c755beb83d4e5633c563d8c062066c720b8, obtains local archive metadata and verbatim notice text where retained, hashes the exact local artifacts and copies the validated payload inventory into a new local evidence folder. It does not restore packages, run the app, rebuild or sign binaries, scan with antivirus, or establish complete SBOM/provenance. It is newly authored and has not been physically run or independently qualified. Any missing license files remain review items, not approval. Keep evidence local; share only the sanitized summary. No user database, API token or private approval folder is needed.

Next step: reconcile the output with actual runtime/host/embedded coordinator assets; retain full applicable text and review license conditions, then prepare a final release-specific SBOM/notice bundle. Public distribution remains held until applicable security, acceptance and authorization gates are met. No executable changes for branding.
