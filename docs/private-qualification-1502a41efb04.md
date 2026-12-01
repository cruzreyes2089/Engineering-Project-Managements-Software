# Private qualification handoff — 1502a41efb04

Frozen executable source: 1502a41efb0431e7888c3f392c5593adf36000d9
Source tree: e0309dff9f49a9fa71784d4dd15b17dc0f55dbef
Windows CI: https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46554463361
Result: SUCCESS; 196 schema tests, 3731 smoke checks, WPF desktop workflow regression PASS, both application and coordinator compiled without warnings/errors. Dependency review procedure and runner-local inventory passed.
Runner-local payload: 409 files, 152623441 bytes, inventory b7e249477f8c46e7f05dd62095cd881620625e2a8fcfbc8cd704b060f3cad500. This is not the digest of a future local installer. No independent binary review, physical installation, or release approval follows from CI.

## Qualified scope and known limitations

Engineering and administrative folders use the original assigned number, verified marker, approved root and year; safe descriptive suffixes may be renamed. Proposal-owned administration persists through project award, including independent proposal/project numbering. Manager.io remains authoritative for invoices, payments, receipts and accounting statements. CRC uses GET-only loopback reads, local customer mapping, explicit project-tagged invoice references, USD-only bounded invoice observations, and a period-based comparison of gross billed amounts and recorded direct costs. No external posting. Current acquisition limit is 100 invoices per business and a bounded timeout; above that limit or on incomplete evidence totals are unavailable, not zero. Receipt allocation and net accounting profit are not inferred. Cost CSV is local costs only. Live provider workflow and physical installed UI remain unqualified; use synthetic data only.

## Exact-candidate qualification

Use the frozen source commit, not the documentation branch head. Build locally in a fresh detached checkout using tools/release/Build-LocalQualificationCandidate.ps1 -ExpectedCommit 1502a41efb0431e7888c3f392c5593adf36000d9. On the dedicated Windows qualification account with active Defender, official NSIS, PowerShell 7, .NET SDK and Python, preserve the candidate directory and its separate build JSON. Run tools/security/Invoke-FinalPackageStaticScan.ps1 with those exact paths. Do not launch, distribute or sign authorization metadata yet. Do not delete, overwrite, or reuse the earlier d2bed7327fd3 candidate. Stop on OS warning, detection, or script failure.

At initial handoff, exact local build and scan evidence, independent security review/authorization, private synthetic installer acceptance and release decision were outstanding. See the subsequent evidence checkpoint below. The owner has previously declined paid independent review; this does not establish independent approval. Public release remains held; no main merge. The current local build record is not a GitHub provenance attestation. Actual license/redistribution review remains incomplete. This document is not approval to execute a package.

## Owner-reported exact candidate static scan — 2026-11-30 Pacific

The owner reported completed local build and matched Defender scan events for the frozen source. Observed local payload: 409 files, 152623357 bytes; layout valid; full payload matches its retained inventory; bytes unchanged across the scan. Defender engine 1.1.26100.4, definitions 1.463.549.0 (8 hours old), active antivirus/service/realtime protection; zero detections and remediations. All four executable observations NotSigned. No executable launched; no authorization issued. Retain original scan events and build record privately.

| Exact local candidate component | SHA-256 |
| --- | --- |
| Setup package | 802780c2059fba042f98bcb02c3200571d0c0f0027e55b0b8f5d5b9ca98104d1 |
| Coordinator | 23eb364c99e41d15ca2ec775e4e9fea103f3425e84d2268dbfe761a94d0a6e81 |
| Uninstaller | 23eb364c99e41d15ca2ec775e4e9fea103f3425e84d2268dbfe761a94d0a6e81 |
| Desktop entry point | 10c8089c91e1adcde8b32f932629dae9de6d16296d9dced6b5c3b347a68cb980 |
| Local payload inventory | a89f83fc10918e329cd6976d813af84f087009bec40c601084b2d99cf01a813e |

Reconciliation with CI run 46554463361: frozen source commit and desktop entry-point SHA-256 match, and file counts match. Local payload is 84 bytes smaller; inventory hash differs from hosted b7e249477f8c46e7f05dd62095cd881620625e2a8fcfbc8cd704b060f3cad500. The complete payloads are not demonstrated identical. The hosted binaries were not retained as downloadable artifacts. Subsequent inspection recovered the full original 409-file inventory from the CI job log; see the reconciliation checkpoint below. The cause of the differences is not yet established. The local self-consistency check is not independent provenance. Do not substitute the hosted inventory hash for the local hash or rebuild merely to repeat a clean scan.

Static scan observation: PASS as reported, not independent security approval. The original report explicitly states independent verification of artifact bytes, expected-record authenticity, and unchanged security controls is false/not established; releaseAuthorized=false. Exact candidate security review and authorization, physical acceptance, licensing and release remain held. No release signing or launch authorized by this record. No additional source development or repeat regression/scan needed absent a changed artifact or identified defect.

## Supplemental preflight and independent-review handoff

The owner supplied the full preflight for the same scan ID {DDB679F3-70F4-408B-B79D-45EBDA2E293E}: AMRunningMode Normal, IsTamperProtected True, AMProductVersion 4.18.26100.4, definition update 2026-11-30 11:59:32 local. All five hashes match the earlier scan record. This is supplemental owner-reported evidence, not a second scan or independent verification.

No repeat build, scan or regression is requested. Preserve the exact retained candidate and separate build evidence. The next required input is a real independent review disposition for this candidate, not another self-attestation. A qualified unpaid reviewer may satisfy the independence requirement if the review is adequate; no paid service is required by this handoff. The reviewer should examine the exact source and candidate hashes above, the original blocked archive/vendor-warning history, dependency and runtime inventory, credential and read-only API boundaries, storage/ACL and backup/restore controls, installer authorization and recovery paths, and the unresolved 84-byte payload difference against CI. Record findings, remediation/retest evidence where necessary, reviewer identity/date/scope, and explicit disposition on isolated synthetic execution of this exact unsigned candidate. Retain actual reviewer evidence privately. Independent approval has not been obtained. No owner-only or AI self-review substitutes for that requirement; no change to the security gate or public distribution status.

## Recovered CI inventory and targeted reconciliation

The full original manifest was recovered from the BEGIN/END CRC DEVELOPMENT BUILD INVENTORY markers in job 142325913155 (run 46554463361). It is retained unchanged as [1502a41efb04-ci-inventory.json](qualification/1502a41efb04-ci-inventory.json), 409 entries, 152623441 bytes aggregate, published expected SHA-256 b7e249477f8c46e7f05dd62095cd881620625e2a8fcfbc8cd704b060f3cad500. Verify the manifest hash against the original CI log before comparing. Compare exact path, file size and SHA-256 against the retained scanned local inventory a89f83fc10918e329cd6976d813af84f087009bec40c601084b2d99cf01a813e. Report differences only. Neither binary tree should be changed, executed, rebuilt or rescanned for this comparison. No independent approval follows even from a matching set of hashes; this is a narrower provenance investigation.

## File-level reconciliation — owner-reported comparison

Both original inventory fingerprints were verified by the comparison procedure. The 12 difference rows represent six paths; the other 403 of 409 files match by path, size and SHA-256. The only reported differences are three first-party managed assemblies and their corresponding portable debug-symbol files:

| Path | CI bytes | Local bytes | CI SHA-256 | Local SHA-256 |
| --- | ---: | ---: | --- | --- |
| CRC.PracticeManager.dll | 730624 | 730624 | c7424caf8ee78f53e355bc06a9212200f0c2d3d6e71bbddc945025bfdb956694 | 0f9b8308dc5333e17b726c7fdc078ec62bcc609a949f7ab687273fb2fe085474 |
| CRC.PracticeManager.pdb | 161292 | 161264 | aeff1a312aa99aaed73477d30f55b8d3cec832a50528687485b86d446cf9ca13 | 10a12a04f2997878c691e0611db3f6a74b5e29a8a32bf78be3a2d32fcd1f9f8b |
| PracticeManager.Core.dll | 752128 | 752128 | 4ce3a86676f34488c734e28195905fd871c4d971f3f13b3c67859d91cad6066e | 6fa355a56ee905211f2f0fc49fffd66f9025a455d1c5ec514829e3a79fb3108c |
| PracticeManager.Core.pdb | 141168 | 141140 | 3712a6881f5c373e15e3a57ac7a6947f7a020cd2e11adbdbe1c731b01e100eaa | c23793da54636c5ce435c13e97e467f7d8c3a09bc3ad8b7d02591616cf2a7781 |
| PracticeManager.Persistence.Sqlite.dll | 1672704 | 1672704 | d3c7e4205798fa2f140d32b4e6b79a9ce3801c513a40788bdb570bf70ec1ce07 | 355c716d8774be4079dd5facf28d0ccdad9d34962d5588ee107207f3e8cdd4ea |
| PracticeManager.Persistence.Sqlite.pdb | 518880 | 518852 | ca9fbaa331fe192c10e751a9f22e28f7b6a32a808b9c84b5afe6c07426d5554f | 65a10b96d2a1ed514312a70f643549f4f32b465f9c1d3f4af34e0e3666297656 |

All 84 bytes of aggregate size difference are accounted for by the three PDBs (28 bytes each). The actual source Directory.Build.props enables deterministic compilation, but does not explicitly set PathMap or ContinuousIntegrationBuild. Both publish commands target Release/win-x64/self-contained. Different build roots affecting debug paths and related assembly identities are a plausible hypothesis, not established causation. Identical DLL lengths do not establish identical IL, metadata or resources. Do not classify the differences as harmless without evidence. The 403 matching files include the desktop apphost; the local package and coordinator have not been compared with corresponding hosted executable bytes. No executable code was changed by this documentation update.

Disposition: comparison complete; discrepancy narrowed but not fully explained. Preserve the scanned candidate. No repeat generic scan or regression requested. Independent reviewer should assess the six differences and actual local source/build evidence, or obtain reproducible independently reviewed build evidence. Do not confuse a reviewer handoff with an independent approval or authorize public release.

## Historical build reproduction — PASS

GitHub Actions run 46576348385, job 142399670862, completed successfully. Exact frozen source 1502a41efb0431e7888c3f392c5593adf36000d9, SDK 10.0.404, same historical runner checkout path. All 409 published files reproduced with zero path/size/SHA-256 differences against the original CI inventory. The pinned read-only inspection script (commit 61616698ae46a43c12081cfbf16d5c2ffd7411d0, Git blob c5fc4f9918538852f0696cd9abab855aa306481a) successfully inspected the three exact reproduced DLLs without loading or executing them. The original observations are retained at [1502a41efb04-ci-managed-observation.json](qualification/1502a41efb04-ci-managed-observation.json), commit c0ea2e7f50acc65b37ad0eacb35528c2cfa6a1bf, blob e45caa51040b261630d955fc3ccbf0322dded795.

Next targeted evidence: apply the identical pinned inspector to the three retained local scanned DLLs after checking their original exact local hashes, and compare method counts, raw method bodies, metadata normalized only for module MVID, managed resources, and pre-metadata .text region. Matching these observations would significantly narrow the discrepancy; it does not cover all PE sections, prove full binary equivalence, explain PDB differences independently, or substitute for independent security review. No new package, scan, or application execution authorized.

## Local managed-code inspection and exact reproduction experiment

Owner supplied static observations for the three exact scanned DLL fingerprints; retained in [local-managed-observation.json](qualification/1502a41efb04-local-managed-observation.json), commit 1b85cb0d62bc601571db89cc9393f9a8a42a30e6. Against the exact CI reference, all 12,129 raw method bodies (2,082 desktop, 4,859 core, 5,188 persistence) and all managed resource hashes match. Method counts and pre-metadata text region lengths match. Desktop pre-metadata region hash matches; core and persistence pre-metadata region hashes differ. Metadata after normalization of only the module MVID differs in all three. Therefore full PE equivalence is not established.

A final targeted hosted experiment (workflow introduced at 9c7f50fcaa23b70ecbb9032676e10b8929803596) directly publishes the unchanged frozen source using SDK 10.0.404 in a disposable synthetic checkout path matching the reported qualification checkout. It reconstructs the expected local 409-file inventory using the original CI manifest and six verified deltas, requires the reconstructed inventory SHA-256 to match the owner-reported local inventory hash, and compares every reproduced file. This is a test of the build-location hypothesis, not a claim that the path is known to be the original build path. If successful, it establishes independently reproduced desktop payload bytes against the reported inventory; it does not establish exact outer installer/coordinator provenance, independent security approval or release authorization. If unsuccessful, retain the current evidence and refer the unresolved differences to the reviewer rather than repeat generic tests. No changes to the owner's candidate, no executable uploads or launches.

## Exact local desktop payload reproduction — PASS; discrepancy closed

Run 46577176290 / job 142402475264 completed successfully. The disposable runner checked out frozen source 1502a41efb0431e7888c3f392c5593adf36000d9, published with SDK 10.0.404 from the matching synthetic qualification path, and verified the reconstructed inventory against the previously reported exact local inventory SHA-256 a89f83fc10918e329cd6976d813af84f087009bec40c601084b2d99cf01a813e. Observed 409 files, zero mismatches, including all six first-party assembly/symbol files. The 84-byte difference between the historical CI build and local build is resolved through full hash reproduction of both desktop payloads under their respective checkout paths. No repeat payload build, scan, static managed inspection or comparison is required unless the retained candidate changes or the reviewer identifies a concrete issue. The experiment did not reproduce the installer container, coordinator or uninstaller; their exact local fingerprints and clean scan remain owner-reported evidence. No independent human security approval or vendor warning disposition follows.

Current decision: frozen source and candidate retained, stop the iterative provenance experiments. Proceed to the independent-review handoff in [private qualification final handoff](qualification/1502a41efb04-final-handoff.md). No authorization to launch or release.
