# Separate-profile private qualification plan — eb5178801c0d

Owner confirmed the retained schema-47 database contains synthetic records only. Local integrity_check passed, foreign_key_check returned zero and database hash was unchanged during inspection. Retain the existing installation, workspace, history and owner CNG key. Do not migrate or delete them.

Fresh schema-50 test requires a separate standard Windows account. The existing authorization script deliberately refuses the occupied owner profile. Do not remove that guard, export the nonexportable key, grant the test account access to the owner profile, or change security controls.

Handoff design: owner-side evidence preparation is separate from recipient-side install preflight. The owner must review the exact artifacts and sign only the existing install/launch evidence format using the original pinned key. The recipient must independently verify both signatures, all exact artifact hashes, full inventory and fresh local scan, and create a new private ACL-protected directory owned by the recipient. No private key transfer. Signed launch evidence is not machine-bound and must stay private. No installation until both stages are implemented and verified. No public release.

Acceptance order: clean profile preflight; exact artifact handoff; Standard fresh setup and recovery; separate Enhanced fresh setup; retain schema-47 installation for a separately authorized upgrade exercise. No production data or real Manager.io posting. Hosted build provenance remains outstanding. The current candidate is frozen and must not be rebuilt for this exercise.

Initial physical prerequisite: create a separate standard local Windows account named CRCQualification, sign in once, and report whether the five LocalApplicationData installation/workspace paths are absent. Do not copy or run application binaries yet.
