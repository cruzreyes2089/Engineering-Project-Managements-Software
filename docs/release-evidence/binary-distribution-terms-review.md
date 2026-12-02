# Draft binary distribution terms — NOT APPROVED FOR USE OR PUBLICATION

## Purpose and boundary

CRC Practice Manager is intended to be free of charge for business use. Its first-party source code remains licensed under Apache-2.0, as stated in the repository LICENSE. This draft applies only to a future qualified Windows binary distribution containing third-party redistributables. It does not modify, narrow or supersede rights under Apache-2.0 or other applicable open-source licenses, does not impose a fee or activation requirement, and is not authorization to distribute.

## Proposed recipient terms (draft for counsel)

1. **Separate component rights.** The first-party program remains available under Apache-2.0. Third-party software is provided under the applicable license terms and notices identified in the accompanying third-party license directory. Those terms control the components to which they apply. Nothing here restricts rights expressly granted by an applicable open-source license or mandatory law.
2. **Microsoft redistributable binaries.** The Microsoft components identified in the distribution's component inventory are licensed separately. The recipient must comply with the accompanying Microsoft .NET Library and Windows SDK terms applicable to those components. Use the redistributables as part of the application; do not offer them as standalone products. Preserve Microsoft and supplier copyright, patent and trademark notices. Do not imply Microsoft endorsement, circumvent component technical limitations, or attempt reverse engineering of separately licensed Microsoft binaries except where applicable law or governing third-party open-source terms permit it. Do not subject Microsoft's proprietary distributable code to license conditions that require source disclosure or modification rights. Distribution must comply with applicable law, including export restrictions and the applicable Windows platform restrictions.
3. **Warranty and liability.** Applicable third-party warranty exclusions and limitations remain in effect for their licensors and suppliers, subject to nonwaivable rights. CRC's own Apache-2.0 warranty and liability provisions remain applicable to the first-party work. No guarantee of compatibility, security, uninterrupted operation, professional compliance or availability of support is made.
4. **Privacy and external systems.** Windows and the Microsoft runtime may send diagnostics to Microsoft under their own privacy terms. The accounting connector is separately configured and Manager.io remains the authoritative accounting system. Do not state that no data ever leaves the machine; any final privacy claims must follow actual network review. The user remains responsible for backups and professional verification of project and financial records.
5. **Downstream distribution.** Distributors and external users must agree to the applicable third-party terms before receiving or using the covered distribution. The first-party source remains redistributable as permitted by Apache-2.0. A recipient who independently redistributes Microsoft components must satisfy the applicable redistribution requirements, including any indemnity and other obligations applicable to that recipient as distributor.

## Owner/counsel decisions required

- Identify the actual distributing legal entity and valid copyright notice; do not infer the contracting party from the application name.
- Review the Microsoft .NET Library and Windows SDK indemnity obligations borne by the distributor; the .NET Library terms exclude claims based solely on unmodified distributable code. Do not assume an end-user disclaimer removes the distributor's obligations.
- Confirm final recipient/distributor assent mechanism, enforceability and exact component scope. Provide the complete applicable license texts and notices before assent. No use of this draft as a substitute for upstream legal terms. No change to first-party licensing.
- Verify D3DCompiler_47_cor3.dll is the WPF redistributable variant of the listed Windows SDK D3D compiler and is included without modification. Confirm the SDK license entitlement and applicable classic Windows application conditions.
- Finalize NSIS version, stub and compression license for the prospective build. Explicit zlib configuration is proposed; that choice does not establish what the previous local installer used. Preserve applicable NSIS notices and identify any separately licensed embedded modules.
- Review actual external communication and legal notice requirements; do not claim approved final legal terms or legal advice.

## Authoritative review references

- https://github.com/dotnet/core/blob/main/license-information-windows.md
- https://dotnet.microsoft.com/en-us/dotnet_library_license.htm
- https://learn.microsoft.com/en-us/legal/windows-sdk/license
- https://learn.microsoft.com/en-us/legal/windows-sdk/redist
- https://nsis.sourceforge.io/License

These links are references, not the complete notice deliverable. Exact license texts and component evidence must be retained with the final candidate. Review counsel may change this draft. No assent UI, license approval or redistribution authorization is implemented by this documentation-only commit.
