# Schema 54 accounting qualification

Frozen candidate: d2bed7327fd35b4e4dd13b648d38d9d91ad20765. No authorization or permission changes are made by this document.

## Confirmed boundary
LocalPractice.Require blocks Accounting.* and historical import permissions for integrated workspaces and qualified schema54. Can delegates to Require. Fresh installed creation and reopen use the same qualified schema54 route as isolated fixtures. InstalledSchema53Tests asserts the accounting hold in both modes. A stale comment on OpenQualifiedSchema54Fixture incorrectly says installed authorization never calls it.

## Development sequence
1. Trace all accounting entry points, credential storage, business marker validation, directory mappings, posting approval, readback and recovery. Identify schema and UI dependencies before any permission change.
2. Preserve integrated acceptance isolation and default-deny accounting in installed workspaces. Define explicit verified accounting capability boundaries rather than infer permission from schema number or Administrator role. Keep historical import hold separate.
3. Qualify connection and read-only operations against a synthetic local Manager business before any mutating operation. No production credentials or data in tests.
4. Qualify invoice, receipt and payment operations separately: explicit approval, exact business identity, durable idempotency, readback, ambiguous outcome recovery, reconciliation, audit and denial cases. Previous sandbox benchmarks are historical evidence only.
5. Verify restart, backup and recovery of integration state and reject stale approvals or changed business identities. Preserve release authorization and independent security requirements.

## Acceptance
Existing hold tests must pass until a separately reviewed capability is implemented. Add negative tests for acceptance fixtures, unapproved installed workspaces, unauthorized staff, wrong business, expired approval, changed payload, duplicate and uncertain posting outcomes. Physical Windows and Manager.io testing remains required. No production posting or release is approved here.
