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
