# CRC Practice Manager - what is built, what is open

Last updated with the build that adds per-person billing rates and the rewritten README and QA list.

## Staff: login and personal info are one list (one row per person, Access level in Edit); Install or update CRC.bat and first-run restore added (not yet verified on Windows)

## 1. Built and tested by the automated test suite (79 tests) and a browser check

**Company, numbers, folders**
- One central company on the server PC. Other PCs just open the web address.
- Yearly numbers `YY-NNNN`, handed out one at a time even when several people work at once. A rejected or expired proposal keeps its number (never reused). Numbers already on disk are never reused.
- Folders are created by the server. Existing folders are adopted by their number prefix. A failed folder is retried.
- **Separate numbers:** a proposal is `P26-0003`; a project gets the next project number (`26-0001`) when the proposal is accepted. A rejected or expired proposal therefore leaves no gap in project numbers. A project cancelled before authorization keeps its number and shows as Cancelled. Proposals made before this change keep their old number when accepted.
- A proposal has one Administration folder named by its own number (`P26-0001 - address`) and the job keeps using it: signed contract, change orders and invoices go there. At acceptance the project gets its own number (no gaps) and a Projects folder named by the project number. The Projects tab shows both numbers.

**People and permissions**
- Seven roles (96 permissions) imported from Access, checked on the server for every request. Menu shows Staff / Manager / Admin, with specialized roles underneath.
- Self-approval of your own time is allowed **only while no other active person has approval rights**, so the owner can approve while working alone. It stops automatically when a second approver exists. Every use is logged.
- Passwords of 12 or more characters, forced change of temporary passwords, lockout after 5 failures, idle timeout, deactivation ends sessions.
- The last active Administrator cannot be demoted or deactivated.

**Clients and proposals**
- Clients with contacts. Proposals hold data only (client, address, Fixed / T&M / NTE fee); the written proposal is uploaded to Documents.
- Conflict screen is a checklist that an administrator can edit or turn off.
- Reject needs a reason. Issued proposals expire. Administrators can reopen or close them.

**Projects**
- Accepting a proposal creates the project and its folders. A signed contract must be uploaded before work can be authorized.
- Project status including Cancelled (reason required). Restricted-to-team switch. Team list, parties, optional tasks (shown on the employee's Home), scope changes (scope and approval only), QA/QC reviews.
- Documents button: records the signed contract, proposal, change orders and other controlled files in the right folder (never overwritten, fingerprint recorded). Everyday drawings can be saved straight into the folder.

**Time**
- Weekly grid with add project, add activity, clear row, always-visible totals, submit, return, approve, reopen.
- Clock in/out is optional per employee; non-exempt staff are forced to clock. Missing clock-out and mismatched hours are flagged.
- Time off with vacation and sick balances. Missing-timesheet reminders on Home.
- Overtime for non-exempt staff: California (default), Federal, or none. Hours report only, not payroll.

**Expenses and mileage**
- Edit or delete until reviewed. Reviewed items are locked once exported.

**Reports and exports**
- Payroll hours per pay period, time detail, project summary (budget status and profitability estimate), activity log, global search, CSV exports.
- Finance export (one ZIP): payroll hours, late payroll hours, expenses and mileage, project hours, and `manager-draft-invoices.csv`. Each item is exported once. An export can be undone while Manager holds no invoice from it. It stops first if a name, account or rate is missing, or an NTE project passes its cap.
- Late hours: hours or time off approved after their pay period was exported go out once with the next export, with overtime recalculated. Deactivated employees stay in payroll.

**Billing rates**
- Each person bills at their own rate; a person with no rate uses the company default. A project may carry one flat rate for everyone (optional). Draft invoices have one line per person, plus one line per billable expense at cost. The NTE cap uses each person's rate.

**Manager.io (accounting stays there)**
- Read-only link: invoiced, paid and balance per project.
- Auto-start script and firewall rule so other PCs can reach Manager.
- Draft invoices can be pasted into Manager's Batch Create (see "Verified on real PCs").

**Security and backups**
- HTTPS only with a private certificate authority. Strict browser security headers. Uploads of programs are blocked.
- Nightly encrypted backups (AES-256-GCM) with a second copy and a restore command.
- Windows build is produced and smoke-tested by GitHub Actions.

## 2. Out of scope by owner decision
Invoices, payments, A/R, billing review, printable invoices and financial reports. Manager.io does these. CRC only reads from Manager and produces draft-invoice lines to paste into it.

## 3. Verified on real PCs so far (by the owner)
- CRC opens on the server PC over HTTPS without a "Not secure" warning.
- Manager runs with `--urls "http://*:5000"` and listens on all addresses; a request from `desktop-ig33bj2.local` appeared in its log.
- Manager Batch Create accepts the CRC column names, including a second invoice line (`Lines.2.*`). A two-line test invoice totalled $1,000.00.
- In that test the Customer and Account did not match Manager's names, so they stayed blank and Manager treated the invoice as paid in full. **The CRC client name must equal the Manager customer name exactly.**
- Dec 23, 2026: unedited CRC draft invoices import into Manager with Customer, Account, Project and due date filled in, including two rates and an expense line (QA F4 to F7).

## 4. Not verified yet (the QA list covers each one)
- Restore on a clean PC (QA A3), and a restore refusing a damaged file (A4).
- A second employee PC with the certificate installed (B1) and two people working at once (B2).
- Server and Manager starting by themselves after a restart (B3, B4). The Manager startup task was missing once and has to be recreated with `Setup Manager auto-start.bat`.
- Windows folder permissions on the Administration folder.
- Manager over HTTPS (optional test, not needed).

## 5. Open decisions
1. **Editing roles and permissions.** There is no screen for it yet. Recommendation: not before go-live. A wrong permission can expose fees or lock people out, and the seven roles cover a small firm. If needed later: copy a role, change grouped permissions, administrators only, logged.
2. **Manager customer name.** Today the CRC client name is used as the Manager customer name, so the two lists must use identical names (your test: Manager has `test client`, CRC has `client 2` and `simple Design`). Recommendation: rename the customer in Manager to match CRC rather than keep two names. Add an optional "Manager customer name" per client only if you need different names.

3. **Update with rollback (requirement NET-13).** `Install or update CRC.bat` replaces the program without first saving the old program or a copy of the database. `update-host.ps1` does both but has never been run on a real PC.
4. **Access data import.** `import-legacy` works on test files only. The real Clients, Contacts and Projects have not been imported.
5. **Final pay.** The Leave payout report lists active employees only, so unused vacation owed to someone who leaves is not listed.

## 6. Not planned
Reading Access forms and VBA code. The `.accdb` front-end is a binary file that cannot be read here, so screens were rebuilt from the tables and the standard operating procedures instead of copied. Tell Claude if a specific Access screen is missed.
