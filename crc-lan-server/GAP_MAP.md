# Status vs. Access database / handoff (honest)

## Working and tested here (27 automated tests; UI smoke-tested in Chromium)
- One central company; join = open URL; no client company creation; host-only init (NET-01)
- Global annual `YY-NNNN` numbering in a BEGIN IMMEDIATE transaction, idempotent retries, rejected numbers stay reserved, on-disk numbers never reused (NET-02, NET-06)
- Proposal -> project keeps the same number; one project/folder under concurrent/repeat accept; conflict screen (yes/no + note); signed agreement + explicit authorization before work (NET-03)
- Existing-folder adoption by `YY-NNNN` prefix, duplicate-prefix collision stops with an error; folder failure recorded and retried via reconcile (NET-04, NET-09)
- Roles/permissions seeded from your Access Roles/Permissions/RolePermissions (96 perms, 7 roles), enforced server-side per request; assignment-gated project visibility with effective dates; no existence leak; revoked users lose sessions instantly (NET-05 app layer, NET-08)
- Time entry -> manager approval, no self-approval, double-approval race safe, audit rows (NET-07, NET-10)
- Clients/contacts (phone `(XXX)XXX-XXXX`), employees+login with forced password change, expenses, two reports, dashboard, license alerts
- Documents: signed contracts, proposals, change orders and supporting files upload to the correct shared folder (Administration vs Projects), never overwrite, SHA-256 recorded, revisions supersede, archive keeps the file, restricted (Administration) documents hidden from staff; signed contract required before work can be authorized
- Scope changes (change orders): scope + client approval only (Identified -> Sent to client -> Approved/Declined/Withdrawn), numbered `<ProjectNo>-COn`, approval requires an uploaded signed change order and the Authorize permission, fee visible only to financial roles, race-safe, full history. No invoicing (Manager.io).
- Weekly timesheet grid: enter a week, submit the week, manager approves or returns the whole week (reason required); billable classification at approval; locked after submit; approved time off shown on the sheet; time-off requests (Vacation/Sick/Unpaid, private reason) must be decided before that week can be approved
- Self-approval: only while no other active user holds approval authority; ends automatically when a second reviewer exists; always audited
- Roles in the UI: Staff / Manager / Admin (specialized roles under "Specialized"); full 7 roles remain underneath
- Folder links: UNC share addresses in settings, Open folder + Copy path, workstation helper that only opens existing folders under allowed shares
- Time entry method per employee: reported time (default) or optional clock in/out; non-exempt staff are forced to clock; reported hours cannot exceed clocked hours; managers correct attendance with reason and audit (cannot correct their own)
- Project visibility: all staff see all projects by default (company setting), per-project "Restricted to team" switch; Administration documents always role-restricted
- Security: HTTPS-only with private CA, lockout, idle timeout, CSP/security headers, encrypted backups, host security check
- QA/QC: a review per package (`<ProjectNo>-QAn`): reviewer (must differ from preparer) logs findings, the assigned person responds, only the reviewer verifies or reopens (never their own resolution), sign-off blocked until every finding is verified, preparer cannot sign off own work (sole-signer exception audited), full history
- Reports: payroll-hours report per biweekly pay period (approved / pending / vacation / sick / unpaid, Final vs Not final; hours only, not payroll), time detail, project summary. Proposals hold data only (client, address, Fixed or T&M fee); the proposal document is written outside the app and uploaded to Documents
- Windows program: builds to a self-contained crc-server.exe (no Python needed); first-run wizard creates the company, folders and HTTPS certificates; optional firewall rule + start-at-boot; frozen build verified on Linux, Windows build runs in GitHub Actions
- Project team: one simple list of who can see a project and log time (no phases, tasks or staffing roles); removal takes effect immediately
- Backup (DB + external files, hashes) and isolated verify (NET-11)
- All 62 Access back-end tables exist in the server schema with your lookup data.

## Out of scope by owner decision (Manager.io is the accounting system)
Invoices, payments, A/R aging, overdue reminders, retainers/client advances, billing review, printable invoice and financial reports. Their Access tables remain in the schema, unused. CRC will only read verified data from Manager.io later (read-only, host-side).

## NOT built yet (CRC-side modules, tables exist)
schedule/workload, mileage, project parties, Manager.io read-only link (NET-14), legacy import, host update/rollback (NET-13).

## Not verifiable from the files given
The FE .accdb forms (66), VBA (63 modules) and report layouts are binary and cannot be read here. To build those workflows faithfully, export them from Access (`Application.SaveAsText acForm/acModule/acReport/acQuery`) or send the SOP-driven priorities.
## Not tested
Two real PCs, Windows share ACL enforcement, large concurrency beyond ~30 parallel writers, HTTPS.

## Owner decisions
No phases, tasks, staffing roles or setup wizard (keep it simple). Accounting stays in Manager.io.


## Added later
Mileage, project parties, workload view, Access CSV import (`import-legacy`), host update/rollback (`windows/update-host.ps1`, not yet run on a real Windows host).
Manager.io read-only link added (invoiced/paid/due per project, unlinked-invoice list). Still open: mileage-rate and T&M-rate settings screens (API only), Access form/report fidelity.

## Editing
Draft proposals, projects (name, address, fee, rate), employees (title, contact, license) are editable; project status (Active / On Hold / Completed / Closed) blocks new time when not Active; lists over 8 rows get a search box.

- Done: optional tasks, overtime (CA/Federal), leave balances, missing-timesheet reminders, activity log, global search, CSV exports, profitability estimate, Manager auto-start script.
- Not verified on Windows: setup-manager-autostart.ps1. Not built: pay-period flags, QA/QC "Deferred".
