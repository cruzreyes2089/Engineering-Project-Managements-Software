# Part 16 — approved timesheet and flexible work schedule direction

Owner approved simplified manual timesheet, optional attendance, leave requests, and employee-specific work schedule requests, including 5/8, 4/10, and 9/80. Do not confuse calendar display weeks, legal workweeks, pay periods, project billing or scheduled availability.

## Implemented in this development batch

- My Timesheet opens a weekly read-only overview of current submitted and approved project and office time, read from one authorized database transaction. Detail records and corrections remain available. Individual entry saves use the existing submission lifecycle; this is not yet a draft/submit-week workflow.
- Dashboard prioritizes manual project/office entry. Attendance functionality remains in its tab. Company/employee-configurable attendance policy is not yet persisted.
- Pure core recurring schedule presets (5/8, 4/10 weekday off, 9/80 alternating Friday) and custom 7/14-day availability; explicit Monday cycle anchor. Effective-dated schedule resolution does not invent past schedules. Leave planning supports full/partial days, zero planned hours on off days and flags exceptions without denial.
- Regression cases for cycle repetition, exact minute totals, schedule history, leave estimate and own-record access. Automated results must be checked for the exact new commit.

## Remaining release-blocking integration

1. Persist effective-dated, permissioned employee work schedule assignments and requests with immutable approval/rejection/change evidence. Keep schedule approval separate from legal alternative-workweek qualification; no automatic exemption or legal workweek boundary assumptions. Default 5/8 as a suggestion for new configuration, not a retroactive assignment. Capture timekeeping method (hours only / manual work and meal periods / optional clock) independently. Manual work-period records and exception workflows must not be removed.
2. Implement weekly draft rows, atomic whole-week submission, manager review/return, auditable corrections, no double counting or loss of legacy facts. Existing project authorization must not be misused to suppress reporting of actual worked time; route unavailable/closed project and unexpected hours to review without automatically granting project authority. Preserve actual minutes independent of budget or overtime authorization.
3. Add employee schedule and leave request UI with appropriate role checks and effective dates; separate scheduled leave, actual leave used, paid/unpaid status, entitlement and balance. No medical detail in ordinary timesheet; protected leave must not be automatically denied based on schedule, discretionary policy or request timing. No automatic leave-balance deductions until policy and approvals validated.
4. Add pay-period reports independent of calendar weeks and actual workweek boundaries. Do not label excess hours as legally determined overtime or calculate payroll without independently verified classification, jurisdiction/workweek, AWS and manual work/meal period rules. No payroll posting in this batch.
5. Complete direct expense service and UI, confidential mileage, previously approved storage/agreement/workflow corrections, safe migration/backup and regression before a new qualified Windows installer. The current schema-53 installed candidate and synthetic test records remain unchanged. Do not merge or release production.

No actual employee, leave, accounting or payroll records are introduced by this change.


## Owner follow-up — missed clock-in / clock-out corrections

Owner approved manager correction of missed clock events. Existing permissioned service already supports correcting a closed or open interval (missed end), reconstructing a completely missed closed interval, immutable revisions and void evidence. Retain Work.Review + Work.Correct and project/employee read guards, no self-correction, explicit reason and confirmation, overlap/future/stale checks and UTC evidence. Do not automatically alter project time, office allocations or payroll.

This batch converts the manager review and entry UI to local computer time zone, with explicit offsets for ambiguous daylight-saving times and rejection of nonexistent wall times. Original and effective local timestamps remain distinguishable; UTC evidence unchanged. Employee may inspect their own correction revisions; cross-employee history denied. Regression cases added for ownership, local date filter and DST. Still required: employee-initiated persisted correction request and decision workflow, original/manual/void evidence in unified employee detail, optional company/employee timekeeping policy and protected pay-period correction review. Do not require employee clock events for ordinary design-firm timesheet use. No production migration or live employee data modified.


## Owner follow-up — local time throughout everyday business screens

Use the computer's configured local time zone for display and manual entry in the current desktop release. Show the date, local clock time and numeric offset where an audit instant can be ambiguous. Keep UTC instants internally for audit integrity, immutable history, signatures/hashes, interchange, security timers and elapsed intervals. Keep business date-only fields as dates, not converted instants. Do not reinterpret existing UTC records, change schema, alter signed evidence or backdate a business event. A future shared/multi-time-zone firm needs a separately configured firm/employee time-zone policy and reviewed legal workweek boundaries; do not infer one from Windows settings.

This batch adds centralized local timestamp rendering for identified desktop timestamp columns and direct text outputs: attendance corrections, approval evidence, conflict and project history, documents, scope/task/lifecycle evidence, accounting connection and observed transactions, invoice history and backup history. Date-only and malformed timestamps are not silently interpreted as actual times. Internal UTC retention buckets, file identity, wire protocols and machine evidence remain unchanged. Other generated reports/exports and Windows physical display still need final review; do not claim full coverage or payroll readiness.

Weekly view now selects a specific actual local entry date in the displayed week and carries it into the project/office dialog; future dates cannot be selected from the weekly overview. Individual saves remain the existing submission lifecycle; whole-week drafts and approval still outstanding.

Backup view now shows authorized verified destination, latest active receipt time, next 24-hour eligibility in local time and explains idle sign-in requirement and external document exclusion. Eligibility is not a guaranteed scheduled execution or proof of a fresh verified backup; destination changes remain separately gated. New regression cases cover local timestamp conversion, daylight-saving overlap, unknown timestamps and backup destination authorization. No production release or existing data migration.


## Owner follow-up — simplify backup configuration

Replace the technical daily/weekly retention terminology with selectable days of the week, local time and number of recent automatic backups to keep. Suggested settings: Monday, Wednesday and Sunday at 11:59 PM, keep last seven automatic backups and catch up missed runs. These are suggestions, not an automatic change to an existing installation. The administrator must explicitly save a policy; the legacy policy remains in effect until then.

Implemented in the development branch: local weekday slot calculations, DST gap/overlap handling, bounded 30-minute execution window when catch-up is off, coalesced missed slots when catch-up is on, revision-checked administrator save, persistent audit-ledger settings included in database copies, backup status and settings dialog, count-based automatic cleanup only after a verified automatic replacement. Manual and unknown/legacy unclassified backups are never automatically removed. Existing retirement verification, restricted file checks and audit evidence remain in force. A manual backup after the scheduled instant satisfies that slot. Save does not immediately retire existing copies. No operating system scheduled task or unattended service has been installed. Current checks still require the running application and authorized idle signed-in session; the exact requested time is a scheduled target, not a guarantee. Closed-app backups, backup-root changes, full external document backup, safe multi-user execution and physical acceptance remain release considerations.

Added tests for local midnight crossover, schedule activation, disabled and catch-up policies, DST, validation, exact keep-last-N selection and persisted policy readback. Windows CI and physical verification of latest source remain required.


## Owner follow-up — optional dedicated computer/server backups

Support manual-only and running-app backup methods for small firms, with unattended backups as an optional dedicated Windows host deployment. UPS, controlled shutdown, automatic restart after power restoration, independently protected backup media and off-site copies are infrastructure recommendations, not features the application can guarantee. Never place the current live SQLite database on a shared network drive as a substitute for a qualified multi-user server.

This batch adds a protected local workspace-wide exclusive backup-operation file handle, shared by public managed manual backup, automatic slot execution and backup policy save. A process exit releases the handle; the empty coordination file persists. No password or elevated scheduler identity is stored. Existing session, file, integrity, audit and retention checks remain. Added independent-session contention tests. The UI presents the two currently supported methods and explicitly disables unattended mode pending qualification.

Unattended execution remains a separate release gate: design a least-privilege machine/service identity scoped to one verified workspace and authorized backup destination, with explicit administrator enrollment and revocation; use a signed, inventory-bound runner installed under the verified program boundary, not arbitrary command strings, stored application administrator credentials, or a bypass of Require/authorization. Coordinate runner, desktop, backup policy, installer/upgrade and restore operations; authenticate execution and retain durable slot/attempt evidence; publish only complete integrity-verified recovery copies and receipts. Verify missed-slot coalescing, interrupted staging, concurrent execution, service restart, unavailable storage, revoked enrollment, power-loss recovery, credential removal and recovery in isolated fixtures and physical Windows tests. Retain safe manual recovery even when unattended setup fails. Do not install an OS task, launch a background service, or enable unattended mode until the runner and authorization model have been qualified. This is not yet a server/multi-user deployment implementation.
