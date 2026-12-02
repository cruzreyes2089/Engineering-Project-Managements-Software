# CRC Practice Manager — release readiness and frozen product baseline

## Decision and scope
Owner accepted both final accounting tests and agreed to continue release preparation, with no unnecessary feature expansion. Current installed product identity remains CRC Practice Manager. Suggested descriptive subtitle: Project & Practice Management Software — for engineering, architecture and professional services firms. Branding is a low-priority follow-up, not a condition of functional acceptance. Do not alter assembly/product ID, registry keys, folder roots, trust pin, installer paths, launch metadata or schema solely for branding. Alternative product names have not been legally or commercially cleared. This recommendation is not approval to rename or publish.

## Accepted revision and evidence
Source 469e3a3b9628d21a08e85ed9292dabf810bf789f; tree 39d8d0a0fdf2532da6a34c2357bb3caa1111aa09. Local inventory f34797fd71441ffcf48d88d97389ac4c90e3261e910e3448b1b97e9f66c995aa. CI run 46808938196/job 143213959962: 196 schema tests, 3797 native checks, WPF regression, zero compiler errors/warnings. Owner reported 26 earlier functional passes and 2 final accounting passes; earlier checks remain version-specific evidence, not a new 56-case acceptance. The exact scan and owner approval are private qualification evidence only. See [qualification history](1502a41efb04-final-handoff.md) and [operator handoff](469e3a3b9628-operator-handoff.md).

## Release gate reconciliation
| Gate | Evidence already retained | Remaining boundary |
|---|---|---|
| G1 scope/workflow | Defined private functional workflow accepted; exact CI green | No reopened features without documented regression; do not infer every legacy scenario passed. |
| G2 accounting | Actual read-only Manager authentication, invoice custom field and report/restart acceptance | Manager authoritative; no production posting, real-data reconciliation or unrestricted invoice volumes. |
| G3 legacy migration | Synthetic migration work retained | Access MIG-01/02/03 explicitly deferred; no actual migration claim. |
| G4 legal/documents | Signed synthetic agreement and start workflow | Actual counsel-approved documents, branding preferences and external delivery scope not qualified. |
| G5 desktop | Prior 26 checks and two final accounting tests | 56 retained original scenarios, three deferred; remaining applicable scenario-level evidence must be reconciled before public release. |
| G6 installation/recovery | Private install/updates, backup and isolated recovery; automated populated removal/reinstall | Physical distributed uninstaller still outstanding. Do not remove accepted working installation merely to test. |
| G7 security | Exact local Defender zero detections; source CI dependency advisory check; private owner authorization | Independent exact-artifact provenance/review, complete notices/SBOM, original warning resolution under public policy remain open. Unsigned is not a failed-signature fallback. |
| G8 public decision | Draft user/operator guidance | Public acceptance PUB-01–08, support/privacy and separate exact-artifact approval not closed. No production/public authorization. |

## Dependency evidence
Exact CI logs at job 143213959962 reported desktop resolved NuGet packages: Microsoft.Data.Sqlite and Microsoft.Data.Sqlite.Core 10.0.15; SQLite 3.53.4; SQLitePCLRaw.bundle_e_sqlite3, config.e_sqlite3, core and provider.e_sqlite3 3.0.5. Persistence project directly references System.Security.Cryptography.ProtectedData 10.0.15, also resolved in smoke-test inventory. CI provenance reports SDK 10.0.404, Microsoft.NETCore.App.Runtime.win-x64 and Microsoft.WindowsDesktop.App.Runtime.win-x64 10.0.15. NuGet vulnerable-package checks for desktop and smoke tests completed with no returned vulnerable packages at that run; no claim of exhaustive security or redistribution review. Source Apache-2.0 LICENSE exists. This inventory is not an artifact-bound SBOM or third-party notice bundle. Actual redistributable runtime/package license texts, installer compiler/stub terms and packaged notices must be verified from exact release inputs, with no assumption that source license covers third-party files.

## Draft release description (documentation only; not publication authorization)
CRC Practice Manager is a local Windows desktop application intended for professional-services practices. It integrates client/contact records, proposal and project management, configurable project folders, time/expense/mileage recording, work approval, billing preparation, operational reporting and database recovery. Optional verified Manager Desktop integration reads official invoice balances and associates invoices with the Project Number field, selecting the enrolled business across dynamically assigned local ports. No mandatory cloud account or paid activation is planned. Initial supported scope is one local firm workspace, not concurrent network/shared database operation. Official financial transactions remain in Manager. Current read-only invoice acquisition is limited to USD and up to 100 business invoices; incomplete reports are unavailable, not zero. Current outstanding balance is not a historical as-of balance. User is responsible for external document backups, legal agreements and authoritative accounting.

## Release preparation order
1. Preserve frozen private candidate and existing workspace. No rebuild or rescan of unchanged bytes, no repeat of passed accounting/functional tests, no reinstall merely to rebrand.
2. Reconcile remaining applicable release acceptance evidence (retain original IDs and explicit deferrals). Verify physical removal/reinstall only in separately authorized disposable context; preserve accepted workspace.
3. Finish exact-payload notices, SBOM/provenance, source/dependency and security review, privacy/support and clean-user deployment instructions. Do not distribute the private authorization folder or real data. Check private vulnerability reporting availability before publishing.
4. Present unresolved requirements and exact artifact for distinct owner release decision. No binary publication or production authorization by inference. If public installation/authorization needs a different artifact or authorization architecture, qualify that separately, not as a cosmetic rename.

Current disposition: accepted private synthetic functional baseline; public release held. No additional development requested for the approved accounting workflow.
