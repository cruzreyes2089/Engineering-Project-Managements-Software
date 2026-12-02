# Frozen-source reproducibility result

Original application source: 469e3a3b9628d21a08e85ed9292dabf810bf789f.
Workflow commit d223868dee67069e41fbd04134edbdd8df28e0cb.
[Run 46830477003](https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46830477003), job 143286001791, completed successfully.

Two clean checkouts of the exact source, in different directories on the same Windows-hosted runner, produced identical hashes. SDK 10.0.404, runtime 10.0.15, NSIS 3.10 compiler 913ac7636eec910061c737a120c067ce9a77dbc2e69fac8d8117761376f271c3. ContinuousIntegrationBuild, Deterministic, normalized PathMap, SOURCE_DATE_EPOCH, NSIS /NOCONFIG, explicit zlib and SetDateSave off.

| Artifact | Both hosted builds SHA-256 | Existing local match |
|---|---|---|
| Desktop inventory | 1849016ff73e0259883add8e02657cfddacb181046d745bbed4f5b2f6e722569 | No |
| Desktop launcher | 925398d2b2f169a7b801ee8561d53e80061c9c7f0ec7aab4ae6b0ad916b29869 | Yes |
| Coordinator (also uninstaller) | 57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a | Yes |
| NSIS 3.10 package | edef338ef794c469b8007f9b76f49b92f29cbce59d9a82942cfa8279bcb0468f | No |

The normalized desktop inventory contains 409 files totaling 152669525 bytes. 403 entries match the original local inventory; the same three first-party DLLs and three PDBs differ. Matching coordinator digest now establishes equality to hosted compilation of the frozen source, but not a signed provenance attestation for the old installer. Reproducibility under these tested conditions is not independent-machine reproducibility, independent security clearance or authorization.

## Prospective qualification candidate

Workflow 935c5066ec63a00daa52ae7754ff76aa8912e6bb / [run 46831452784](https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46831452784) uses official NSIS 3.13 ZIP with publisher SHA-256 ba63dffc4410ee89193e1cb5a41989991bd77c61068da17e3156d136b7b0b3d8, verifies compiler and notice hashes, enforces the previously reproduced desktop inventory and coordinator, fixes compression to zlib and signs build attestations for exact prospective installer, inventory, launcher and coordinator using pinned GitHub actions/attest. The workflow source commit is on the evidence branch; the product checkout is explicitly the original frozen application commit. The result had not yet been observed at the time of this record. No executable upload, release, install or application code change.

Do not substitute the prospective build for the existing local one. After successful hosted attestation, exact local reconstruction (if approved for isolated qualification) must use the same pinned toolchain and controls and verify all attested hashes before any authorization. Public binary distribution and production use remain held. A public build attestation is not a Windows-trusted Authenticode signature, a Defender scan or an independent security review. Preserve the existing privately tested installation.

## Stop conditions

Do not repeat the 400 desktop or 178 coordinator package comparisons if the normalized inventory and coordinator hashes remain exactly those verified; retain earlier binary mapping and update the six first-party records. Do not repeat feature acceptance merely for a build-path normalization. Perform only new-artifact-bound scan and authorized isolated installation, data persistence, removal/reinstall and recovery checks. No physical execution until relevant gates are met; no bypass of browser/Windows security controls. Legal/redistribution review and independent public-release security review and warning disposition remain external requirements, not closed by another build. No further exploratory build loop absent a concrete discrepancy.

## Hosted prospective attestation — subsequent result

Direct publisher/mirror downloads in runs 46831452784 and 46831656962 failed the required ZIP hash before compiler execution. No checksum changed. Workflow commit 563ac7eceb949afe81f4545d3f2f7ec8ac01b212 instead used the embedded upstream ZIP from Chocolatey nsis.portable 3.13.0, without running its scripts. [Run 46832076608](https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46832076608), job 143291383122, completed successfully. Publisher archive SHA256 ba63dffc4410ee89193e1cb5a41989991bd77c61068da17e3156d136b7b0b3d8; compiler SHA256 4ec390d0f96f9728507fbc2f4e91311dd90bfc6c8ddfe2159357b3651ae151c0; COPYING SHA256 388357c1215ff403c5ebde3a5ecd273e68f8b79a579996775245d1ee65442aba. Exact NSIS 3.13 archive and compiler checks passed. [Attestation 75063566](https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/attestations/75063566) created for four subjects and signature submitted to Rekor per job log.

| Prospective artifact | SHA256 |
|---|---|
| Setup | 1e9780c727512570a6bd00a8b417d4423ffe99a2be4767d2a5b5902f905fa8e4 |
| Inventory | 1849016ff73e0259883add8e02657cfddacb181046d745bbed4f5b2f6e722569 |
| Launcher | 925398d2b2f169a7b801ee8561d53e80061c9c7f0ec7aab4ae6b0ad916b29869 |
| Coordinator (same bytes intended for uninstaller) | 57266563d5e2879b66fcd6961b7b3470d6358cfba30ffc789e8f98091382931a |

Normalized desktop inventory and coordinator match the reproducibility run, so no further NuGet comparison is required for these hashes. Local reproduction and exact candidate Defender scan script prepared at commit df579ae9cba13de51f497072ba4be17ec8ae8aa4. Script has not been executed on local Windows; actual reproduction, local attestation-subject verification, scan, authorization and narrow physical acceptance remain open. Attestation creation confirmed, not an independent verification of a received local artifact. No release authorization. Do not change the working installation.
