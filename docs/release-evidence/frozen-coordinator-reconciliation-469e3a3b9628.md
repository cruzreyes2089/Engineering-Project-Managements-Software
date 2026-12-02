# Frozen coordinator evidence reconciliation

Source 469e3a3b9628d21a08e85ed9292dabf810bf789f. Owner-supplied CRC-Final-Component-Evidence-469e3a3b9628.json SHA256 cda3b762b68bdea53f68ac53e7bc1b2c3ca708eb37b26c66f3157502f2ec647a. All four recorded artifact hashes agree with previous evidence; both desktop inventories independently rehashed to the expected digest. 183 distinct bundle entries; 175 match desktop file names, sizes and SHA256 values, none first-party. These correspond to previously independently compared desktop third-party binaries (run 46826282317). Five entries are first-party binaries or generated metadata: CRC.InstallerCoordinator.dll, CRC.InstallerCoordinator.runtimeconfig.json, CRC.InstallerCoordinator.deps.json, PracticeManager.Core.dll and PracticeManager.Persistence.Sqlite.dll.

## Independent variant check — PASS

Verification commit b5744e86fca5322b73b5e1890984d06490f3d16d, [run 46828735918](https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46828735918), job 143280220313. Official archive hashes matched the independently verified archives; the following exact entries matched the reported local bundle entries:

| Binary | Package | Entry | SHA-256 |
|---|---|---|---|
| WindowsBase.dll | Microsoft.NETCore.App.Runtime.win-x64 10.0.15 | runtimes/win-x64/lib/net10.0/WindowsBase.dll | 79d27fe8e5f0b9eef211809d683141a7fbe1af2d920ca7e37456e9870856821e |
| SQLitePCLRaw.provider.e_sqlite3.dll | SQLitePCLRaw.provider.e_sqlite3 3.0.5 | lib/net8.0/SQLitePCLRaw.provider.e_sqlite3.dll | 1d4cb69b3aaf6a9cf40dfe179cc16dd678f12bc024b212d4297654e0a29e220d |
| System.Security.Cryptography.ProtectedData.dll | System.Security.Cryptography.ProtectedData 10.0.15 | lib/net10.0/System.Security.Cryptography.ProtectedData.dll | 15ccf395fa333502dedb81e4906345b18f1f620b23800a89038e6c75dce5568d |

178/178 reported third-party embedded entries reconciled. Five generated entries separately identified. No additional variant comparison needed for this inventory.

NSIS COPYING hash matches prior evidence. Current installed compiler and config hashes recorded by local collector; config reports no compressor directives, but historical effective settings and exact stub provenance not proven. No application rebuild, executable transfer or new installation. The owner evidence is a local observation, not independent authentication of the outer executable or an attestation of source-to-binary reproducibility. Complete SBOM, redistribution approval, and release authorization remain false.
