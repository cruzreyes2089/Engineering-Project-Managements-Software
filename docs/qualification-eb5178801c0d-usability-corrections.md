# Consolidated physical acceptance corrections — candidate eb5178801c0d

Status: owner-approved scope; implementation and regression pending. Keep original installed candidate and schema-47 test installation intact. No production release or new build authorization.

Physical observations: Standard company creation, client, two proposals numbered 26-0001 and 26-0002, accepted project 26-0001, simplified screening/setup/navigation, attendance and dashboard counts passed by owner report. Project folders not yet verified. Project time entry currently requires assigned started task. Phase preliminary design dated 2026-11-28 to 2026-11-28; attempted Structural Design task ends 2026-11-30 and is correctly refused as outside phase. This is schedule validation, not evidence of database failure. Backup/isolated restore/persistence pending.

Approved consolidated scope:
- Remove dashboard Record office time shortcut; retain optional non-project recording in My time & expenses.
- Replace test folder controls with production-facing create/open/status/path; configure company-wide root and customizable preferred template once. Automatically provision on authorized activation when opted in; handle failure with retry and no duplicate project, overwrite or path traversal. Retain explicit permissions and safe local root checks. Existing folder links must not silently move when settings change.
- Default simple time entry: authorized active project, predefined/custom activity, work date, duration, description. Detailed planning optional; do not merely remove UI gates or create fake task-start records. Review storage and service contracts, migration, project/employee access, scope restrictions, time approvals, audit, reporting and billing before enabling direct time. No retroactive authorization or bypass of additional-scope restrictions. Preserve old records.
- Provide configurable suggested phase/activity library; do not seed every project with every task. Detailed task planning should default dates within selected phase, show valid range, and validate inline before save; retain phase containment rule. Time entry save disabled if required information is absent. Prefer hours/minutes over raw estimated minutes in UI.
- Dashboard count issue closed by updated screenshot; leave numbering and accepted proposal workflow unchanged.

Regression: test independent annual numbering, authorization and access denial, approved base/additional scope boundaries, historical time and approval/billing totals, task dates, custom templates, idempotent folder creation and failure recovery, backup/restore and restart. Do not mark implementation or acceptance complete on this document alone. New executable bytes require fresh qualification.
