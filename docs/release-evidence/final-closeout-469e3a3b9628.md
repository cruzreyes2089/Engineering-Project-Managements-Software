# Final closeout — exact candidate 469e3a3b9628

**Private synthetic qualification: retained. Public distribution: HOLD.** No rebuild, install, uninstall, signing, publication, or source feature work performed in this evidence branch.

## Evidence accepted for this candidate

- Source commit 469e3a3b9628d21a08e85ed9292dabf810bf789f; [Windows regression](https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46808938196) completed successfully. Owner reported 26 prior private acceptance checks plus two accounting/reconnection checks for this final candidate; exact final scan reported zero detections and unchanged 409-file payload. These are owner qualification observations, not third-party security approval.
- [Official NuGet archive verification](https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46823147233): 12 archives; 11 archive digest matches and host template match.
- [Desktop archive-entry reconciliation](https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46826282317): 400 third-party entries, zero unmatched; nine generated files.
- [Coordinator variant reconciliation](https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46828735918): all three variants matched; 175 other third-party entries match desktop; five generated entries. Uninstaller has identical recorded coordinator digest. The component evidence BOM in this directory consolidates these results without declaring an installer-wide complete SBOM.
- NSIS license notice matched the retained owner hash; current compiler and configuration observations do not prove the historical stub/actual compressor.

## Redistribution review — material exception

The runtime packages' declared MIT license is not the sole license governing every shipped binary. Microsoft's [Windows license information](https://github.com/dotnet/core/blob/main/license-information-windows.md) identifies coreclr.dll, Microsoft.DiaSymReader.Native.amd64.dll, PresentationNative_cor3.dll, vcruntime140_cor3.dll and wpfgfx_cor3.dll (all observed in the desktop inventory), as well as runtime contained in single-file binaries, as subject to the [Microsoft .NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm). D3DCompiler_47_cor3.dll is subject to the [Windows SDK License](https://learn.microsoft.com/legal/windows-sdk/license). Preserve the upstream binary rights/notices separately from Apache-2.0 licensing of CRC source. The .NET Library terms include application-only redistribution, recipient protective terms and indemnity; review these and applicable Windows SDK terms with owner/counsel before distributing. No claim that copying notices or free distribution alone meets these requirements. The private evidence record is not an EULA or legal opinion.

MIT/Apache-2.0 expression-only packages require applicable license text and attribution; retain collected archive notices and original SQLite license. NSIS COPYING covers zlib/libpng, bzip2, CPL-1.0 and exceptions; identify exact historical compression/stub and applicable notices/source obligations before public release. Build-only/meta packages are distinguished from observed shipped files by the evidence BOM. Review nested runtime constituents and upstream notices and publish applicable terms with final distribution, not by modifying the frozen candidate.

## Release blockers and sequence

1. Do not repeat accepted functional or dependency checks. Preserve the exact candidate and its local evidence; private testing waiver did not waive production/public review. No production use is authorized.
2. Close redistribution scope and terms; record exact installer stub and applicable notice obligations. No silent change to first-party license or free-use scope.
3. Exact GitHub build provenance is still absent for the locally built candidate. Successful source CI and official dependency comparisons are not a GitHub attestation for local first-party bytes. Do not retrospectively label them as such. Either establish existing exact artifact provenance under the approved policy, or explicitly approve one new provenance-qualified candidate and narrowly repeat only artifact-bound scan/installation verification. Do not rebuild the frozen candidate or publish held binaries to obtain provenance.
4. Independent security review and original warning disposition still required under public policy, with no paid service under the owner budget; private owner waiver cannot serve as public approval. Retain vendor/reviewer evidence; no warning bypass.
5. Physical removal/data retention remains outstanding; do not uninstall the working qualification installation. Use a separately authorized disposable synthetic installation and preserve verified recovery data. No retest of unrelated features.
6. Once all applicable release gates are satisfied, retain final signed authorization, end-user terms/notices, exact checksums, user guide and release decision; no automatic release or main merge.

No open code defect demonstrated by these dependency observations. Completion is now an evidence and release-policy decision, not an invitation to add features or rerun earlier checklists.
