# The Mex Pipe - what is built, what is open

Last updated December 23, 2026, with the build that adds roles, permits, RFIs and disciplines.

## Staff: login and personal info are one list (one row per person, Access level in Edit); Install or update.bat and first-run restore added (not yet verified on Windows)

## 1. Built and tested by the automated test suite (80 tests) and a browser check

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
- Final pay: people who left are listed with unused vacation (earned day by day), unpaid hours and time off. Marking them paid keeps those hours out of the next payroll file.
- Late hours: hours or time off approved after their pay period was exported go out once with the next export, with overtime recalculated. Deactivated employees stay in payroll.

**Billing rates**
- Each person bills at their own rate; a person with no rate uses the company default. A project may carry one flat rate for everyone (optional). Draft invoices have one line per person, plus one line per billable expense at cost. The NTE cap uses each person's rate.

**Manager.io (accounting stays there)**
- Read-only link: invoiced, paid and balance per project.
- Auto-start script and firewall rule so other PCs can reach Manager.
- Draft invoices can be pasted into Manager's Batch Create (see "Verified on real PCs").

**Security and backups**
- HTTPS only with a private certificate authority. Strict browser security headers. Uploads of programs are blocked.
- Nightly encrypted backups (AES-256-GCM) with a second copy and a restore command. Locked files are skipped and listed; a missing drive or a full disk stops the backup.
- Updates save the database and the old program first, undo themselves if the new version does not start, and can be reversed later. GitHub Actions runs the real installer, including a broken update, for every build.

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
None.


## 6. Not planned
Importing old Access data: the owner starts with an empty company.
Reading Access forms and VBA code. The `.accdb` front-end is a binary file that cannot be read here, so screens were rebuilt from the tables and the standard operating procedures instead of copied. Tell Claude if a specific Access screen is missed.

## Added December 23, 2026
- **Roles screen** (Staff > Roles and permissions): 7 built-in roles that can be changed and reset, custom roles, 20 plain-language lines, and a read-only "Try this role". This closes the "editing roles and permissions" gap above.
- **Role repairs:** Office administrator, Bookkeeper and HR could not enter their own hours; Bookkeeper could not run the finance export; Manager / principal could not authorize work. All fixed, also in existing companies.
- **Discipline** on proposals and projects, **permit and plan check tracker**, **RFI and submittal log**, deadlines on Home.
- **New-version notice** in open browser pages. App name is a setting.

## Decided not to build
- Drawing issue log: plan check rounds and the Sent Out folder already show what went out and when. Revisit if contractors dispute which revision they received.
- Clear-test-data tool, Access import, separate Manager.io customer name.
- Phases, Gantt charts, invoicing (owner decisions). Client portal (would expose the server to the internet).

## Open before the first employee starts
- Check the Windows permissions of the shared **Administration** folder. The app hides contracts from staff, but Windows decides who can open the folder directly.

## Added after that, December 23, 2026
- Consultants: list, insurance and license dates, agreements per project, reminders on Home.
- Home is one to-do list and four numbers. Larger buttons in one style. Project and proposal windows group their buttons. Sub-tabs stay in place while scrolling.
- Known limit: "Go back to previous version" to the build of December 23 (d57204a) switches a few permissions back on in changed built-in roles. Check the roles after going back.

## Third build of December 23, 2026
- Dated pay and billing rates. Labor cost uses the cost rate on the day worked; approval stores the billing rate of the day worked.
- HR window: hiring and leaving checklists (editable in Settings), training with due dates, emergency contact.
- Project due date, project type, planned hours per person per week and the workload view.
- App name is final: The Mex Pipe. It shows in the top corner with the company name below it.
- Known limit: the previous version does not know dated rates. If you go back to it, project cost uses today's rate again until you update.

## Fourth build, December 23, 2026
- Restricted agencies, submittal checklists that learn, dated mileage rates, proposal follow-up and win rate, project board, project notes, folder access check.
- Fixed: on the Time page, adding a row erased hours that were typed but not saved. Typed hours are now kept, and saved as a draft when you leave the page.
- Fewer clicks: a full job went from 52 clicks to 40 (new client inside the proposal, windows stay open, authorize right after the contract, submit and approve in one go for a solo owner, same rows as last week).
- Not built: daily email (needs a stored mail password), outside access (use a VPN), client portal, Gantt charts, invoicing.

## Fifth build, December 23, 2026
- Proposal and project share name, address, discipline and type. An automated test changes every linked field and looks for the old value on every list.
- Restricted agency check on projects, not only on proposals and permits.
- Checklists by discipline and project type, with an item editor. Feasibility checklist on proposals.
- Filters: consultants (Active first), expenses (Pending review first). Sections that fold.
- Accessibility: larger text, headings, keyboard, screen reader labels. Checked with axe (WCAG 2.2 AA) on every screen. An automatic check does not replace a test by a person who uses a screen reader.

## Sixth build, December 24, 2026
- Proposal letter from the owner's Word template, lead source, estimated hours against approved hours, closeout checklist, site visits with a Word report, lessons from plan check, company renewals, office closed days.
- Standard task lists: on hold until the first hire (they repeat the checklists while one person does everything).
- Decided not to build: a log of every plan check comment (the letter is in Documents), photos in the database (backups would grow), paid holiday hours (needs a written policy first).

## Seventh build, December 25, 2026
- Project files window with the real folders: new folder, upload here, archive Current, move. The contract page is separate and no type is preselected.
- Repair folders now also restores folders missing from open projects. Before, it only retried folders that had failed.
- Not built: rename and delete from the app (done in Windows, so nothing is lost by a click).
