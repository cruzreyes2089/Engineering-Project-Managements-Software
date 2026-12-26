# The Mex Pipe - go-live test list

**Goal:** decide with evidence that this version is safe to use for real work.

## How to use this file
1. Open it in Notepad (right-click the file, **Open with**, **Notepad**, tick **Always**).
2. Do the steps under **Do**. Compare with **Expect**.
3. Type `x` inside the brackets: `[x] PASS` or `[x] FAIL`. Add the date.
4. If something fails, write what you saw under **Notes** and tell Claude. Do not skip it.
5. Use **fake data** (a client called "QA Test Client"). Do not use real clients yet.

**You need:** the server PC, one other PC, and two extra logins. Create them first in **Staff, + New employee**:
- `tester-staff` - access level **Staff**, **non-exempt** (leave "Exempt" unticked)
- `tester-mgr` - access level **Manager**

Write each temporary password on paper, sign in once, and set a new password of 12+ characters.

**Go-live rule:** all of Part A, Part B and Part F must PASS. Nothing in Parts C, D or E may be left as FAIL.

---

## Part A - Backup and restore (do this first)

### A1. Backup runs
- **Do:** Settings, Accounting and backups, Backups. Enter a folder on another drive or PC and a passphrase (12+ characters). Click **Save**, then **Back up now**.
- **Expect:** "Last good backup" shows today's date and time. A file ending in `.crcbak` is in that folder.
- [ ] PASS  [ ] FAIL   Date: ______   Notes:

### A2. Passphrase is written down
- **Do:** Write the passphrase on paper. Put it where another person you trust can find it.
- **Expect:** The paper exists. Without it, a backup cannot be opened.
- [ ] PASS  [ ] FAIL   Date: ______

### A3. Restore on a clean PC
- **Do:** Use a PC you trust, because the restored copy contains your private keys. No install is needed. Copy the program ZIP and the `.crcbak` file to it and unzip the ZIP into `C:\CRC-test\app`. Open Command Prompt **in the folder that contains `crc-server.exe`** (not the backup's folder): in File Explorer click that folder's address bar, type `cmd`, press Enter. Run:
  `set CRC_HOME=C:\CRC-test\home`
  `crc-server.exe restore "D:\path\to\backup.crcbak" --root "C:\CRC-test\files"`
  Type the passphrase. Then run `crc-server.exe` in the same window (click **Cancel** on a firewall prompt) and open `https://localhost:8750` (a certificate warning is normal here: **Advanced**, **Proceed**). Do not run `integrate` and do not install `ca.crt`.
- **Expect:** "Restored." with counts, then you can sign in with your normal login and see the same clients, projects, documents and logins.
- **Clean up:** press Ctrl+C in the server window, delete the whole `C:\CRC-test` folder, and empty the Recycle Bin.
- [ ] PASS  [ ] FAIL   Date: ______   Notes:

### A4. A damaged backup is refused
- **Do:** Copy the `.crcbak` file. Open the copy in Notepad, delete a few characters, save. In Command Prompt (opened in the folder that contains `crc-server.exe`) run `crc-server.exe verify-backup "<the damaged copy>" --workdir "<an empty folder>"` and type the passphrase.
- **Expect:** It prints an error and does not restore anything.
- [ ] PASS  [ ] FAIL   Date: ______

---

## Part B - Computers, network and security

### B1. Second PC can use the app
- **Do:** On the other PC install `ca.crt` (README.md, Part 2). Open `https://SERVERNAME:8750` in Chrome. Sign in as `tester-staff`.
- **Expect:** A padlock with no "Not secure" warning. The Home page opens.
- [ ] PASS  [ ] FAIL   Date: ______

### B2. Two people at once
- **Do:** Sign in as `tester-staff` on the other PC and as the owner on the server PC. Both enter a time entry at the same moment. (Staff cannot add clients. Only the owner or a manager can.)
- **Expect:** Both save. No error like "server busy".
- [ ] PASS  [ ] FAIL   Date: ______

### B3. The server PC restarts by itself
- **Do:** Restart the server PC. Wait 3 minutes. Do **not** start anything. On the other PC open the app.
- **Expect:** The app opens and the data is intact.
- [ ] PASS  [ ] FAIL   Date: ______

### B4. Manager is reachable after a restart
- **Do:** After the restart from B3, on the other PC open `http://SERVERNAME:5000`.
- **Expect:** Manager's sign-in page opens.
- [ ] PASS  [ ] FAIL   Date: ______

### B5. A Staff login sees only what it should
- **Do:** Sign in as `tester-staff`. Look at the top menu and at Reports.
- **Expect:** There are no **Settings** or **Staff** tabs. No fee or cost columns appear. Another employee's expenses are not listed.
- [ ] PASS  [ ] FAIL   Date: ______

### B6. Wrong passwords lock the account
- **Do:** Sign in as `tester-staff` with a wrong password 5 times.
- **Expect:** The account is locked for about 15 minutes. Even the correct password is refused during that time.
- **Then unlock:** as the owner open **Staff**. That person's Sign-in column says **LOCKED**. Click **Unlock** (or **Reset password**, which also unlocks). The correct password now works. If you do nothing, the lock ends by itself after 15 minutes.
- [ ] PASS  [ ] FAIL   Date: ______

### B7. A deactivated person is thrown out
- **Do:** Keep `tester-staff` signed in on the other PC. On the server PC use **Staff, then Deactivate on that person's row** for that login. On the other PC click any tab.
- **Expect:** The other PC returns to the sign-in page, and the login no longer works. (Reactivate it afterwards.)
- [ ] PASS  [ ] FAIL   Date: ______

### B8. The two private keys stay on the server PC
- **Do:** Search the other PC, the USB stick and any shared folder for `ca.key` and `server.key`.
- **Expect:** Not found anywhere except the server PC's certificate folder.
- [ ] PASS  [ ] FAIL   Date: ______

### B9. Antivirus leaves the programs alone
- **Do:** After the restart in B3, check that `crc-server.exe` and `ManagerServer.exe` are still in their folders.
- **Expect:** Both are present. If one is missing, restore it from the antivirus quarantine and add an exclusion.
- [ ] PASS  [ ] FAIL   Date: ______

---

## Part C - Clients, proposals and projects

### C1. Client with two contacts
- **Do:** Clients, **+ New client**, name "QA Test Client". In the Contacts block enter one person (first row = primary) and click **+ Add another contact**. Enter a second row with Firm "Test Architects" and Role Architect. Click **Add client**. Then type "architects" in the Search box.
- **Expect:** The button says "Contacts (2)" right away. Only this client stays in the list while the search says "architects". Open Contacts and add one more: the count becomes 3 without a refresh.
- [ ] PASS  [ ] FAIL   Date: ______

### C2. Fixed-fee proposal becomes a project
- **Do:** Proposals, **+ New proposal**. Client "QA Test Client", any title and address, fee type Fixed, fee 5000. Create it. Click **Conflict screen**, tick every box, then **Issue**, then **Accepted**.
- **Expect:** The proposal number looks like `P26-0001` and the status is Accepted. The project appears in Projects with its own number (`26-0001`), the proposal number in the Proposal column and the client's name. Folders show "Ready". On the server the proposal has one Administration folder (`P26-0001 - ...`) that stays for the whole job. After acceptance the project also has `Projects\2026\26-0001 - ...`. The signed contract goes into `Administration\2026\P26-0001 - ...\Signed Contracts`. The Projects tab shows the proposal number beside the project number.
- [ ] PASS  [ ] FAIL   Date: ______

### C3. Work cannot start without the signed contract
- **Do:** When you click **Accepted** on a proposal, a popup offers **Upload contract now** or **Later**. Choose **Later** for this test. On that project (in the Projects tab) click **Authorize work**. A red message appears at the top and the project's Documents panel opens with type **Signed Contract** selected. Drag a PDF into the dashed box (or choose it), click **Upload**, then click **Authorize work** again.
- **Expect:** The first try is refused (the message says where to upload). The second works and the status becomes Active. The signed contract is uploaded on the **project**, never on the proposal.
- [ ] PASS  [ ] FAIL   Date: ______

### C4. Time-and-materials and not-to-exceed proposals
- **Do:** Create one T&M proposal (leave the flat rate blank) and one NTE proposal with a cap of 1000. Accept both and authorize them.
- **Expect:** The NTE project shows "cap used %". After hours worth 800 are logged it shows a warning at 80%, and again at 100%.
- [ ] PASS  [ ] FAIL   Date: ______

### C4b. No gaps in project numbers
- **Do:** Create three proposals. Reject the middle one (with a reason). Accept the other two.
- **Expect:** The projects are numbered one after the other (for example 26-0003 and 26-0004), with no missing number between them.
- [ ] PASS  [ ] FAIL   Date: ______

### C5. Reject, reopen and close a proposal
- **Do:** Create a draft proposal. Click **Rejected** with no reason. Then give a reason. As an administrator click **Reopen**. Then click **Close** with a reason.
- **Expect:** Rejecting without a reason is refused. Reopen returns it to Draft. Close works and asks for a reason.
- [ ] PASS  [ ] FAIL   Date: ______

### C6. Cancel a project
- **Do:** Projects, **Status**, choose **Cancelled**, enter a reason.
- **Expect:** The status shows Cancelled. New time cannot be entered on it. Existing hours stay on record.
- [ ] PASS  [ ] FAIL   Date: ______

---

## Part D - Time and approvals

### D1. Enter a week
- **Do:** Sign in as `tester-staff`. Time, **Add project**, choose the C2 project. Enter 4 hours on Monday, Tuesday and Wednesday. Click **Save**, then **Submit week**.
- **Expect:** The row total is 12. The **Total** row is visible at the bottom of the grid. The status says "Submitted - awaiting approval" and the boxes are locked.
- [ ] PASS  [ ] FAIL   Date: ______

### D2. Fix a wrong project before submitting
- **Do:** In a new week add the wrong project and enter hours. Click **Clear row** on it, then **Save**.
- **Expect:** The row and its hours are gone.
- [ ] PASS  [ ] FAIL   Date: ______

### D3. Manager returns the week
- **Do:** Sign in as `tester-mgr`. Approvals, open the week, click **Return for changes** with a note.
- **Expect:** `tester-staff` sees "Returned for changes" and your note. The hours can be edited and submitted again.
- [ ] PASS  [ ] FAIL   Date: ______

### D4. Manager approves the week
- **Do:** Submit again. As `tester-mgr` approve it.
- **Expect:** The status becomes Approved. The hours appear as Approved in Reports, payroll report.
- [ ] PASS  [ ] FAIL   Date: ______

### D5. Reopen an approved week
- **Do:** Approvals, **Approved weeks**, click **Reopen** with a reason.
- **Expect:** The week goes back to the employee as a draft. Without a reason it is refused.
- [ ] PASS  [ ] FAIL   Date: ______

### D6. You may approve your own time only while you are the only approver
- **Do:** While `tester-mgr` is deactivated, sign in as the owner, enter and submit time, and approve it yourself. Then reactivate `tester-mgr` and try again.
- **Expect:** The first approval works. After `tester-mgr` is active again, approving your own time is refused.
- [ ] PASS  [ ] FAIL   Date: ______

### D7. Time off
- **Do:** As `tester-staff` request 1 day of vacation. As `tester-mgr` approve it.
- **Expect:** The vacation balance on Home drops by 8 hours.
- [ ] PASS  [ ] FAIL   Date: ______

### D8. A forgotten clock-out is flagged
- **Do:** In Staff set `tester-staff` to **Use clock in/out**. They click **Clock in** and never clock out. Look at Reports, payroll report for that pay period.
- **Expect:** The row shows a "missing clock-out" flag and is "Not final".
- [ ] PASS  [ ] FAIL   Date: ______

---

## Part E - Expenses

### E1. Edit, delete, review
- **Do:** As `tester-staff` add an expense of 12.50. Click **Edit**, change it to 15. Add another and **Delete** it. As an administrator mark the first one **Reviewed**.
- **Expect:** Edit and Delete work before review and disappear after it. An administrator can **Remove review** to unlock it.
- [ ] PASS  [ ] FAIL   Date: ______

### E2. Mileage
- **Do:** Expenses, **Record mileage**, 10 miles.
- **Expect:** The amount is 10 times the mileage rate in Settings (for 0.70 per mile, $7.00).
- [ ] PASS  [ ] FAIL   Date: ______

---

## Part F - Money checks (use a calculator)

### F1. Payroll hours match
- **Do:** For `tester-staff` add up the approved hours you entered. Open Reports, payroll report.
- **Expect:** Same total (12 hours if you followed D1).
- [ ] PASS  [ ] FAIL   Date: ______

### F2. California overtime
- **Do:** As `tester-staff` (non-exempt) enter 10 hours on one weekday and 13 hours on another. Submit, approve, and open the payroll report.
- **Expect:** The 10-hour day shows 8 regular and 2 at 1.5x. The 13-hour day shows 8 regular, 4 at 1.5x and 1 at 2x. Compare with your payroll provider.
- [ ] PASS  [ ] FAIL   Date: ______

### F3. Labor cost
- **Do:** Make sure `tester-staff` has a cost rate (Staff, Edit). Open Projects, **Accounting** on the C2 project.
- **Expect:** Labor cost equals approved hours times the cost rate (12 hours at 50 is $600).
- [ ] PASS  [ ] FAIL   Date: ______

### F4. Two rates on one T&M project
- **Do:** Give two employees different rates (for example 200 and 120). Approve 2 hours for the first and 5 for the second on the T&M project. Reports, **Finance export**, Export.
- **Expect:** In `manager-draft-invoices.csv` one invoice has two lines: 2 at 200 and 5 at 120. Quantity times price adds up to $1,000. (Leave the project's flat rate blank: a flat rate puts everyone on one line.)
- [ ] PASS  [ ] FAIL   Date: ______

### F5. The second export does not repeat items
- **Do:** Export again for the same period.
- **Expect:** The app asks you to tick **Re-export**, and the new ZIP does not contain the items exported before. The screen says why there are 0 draft invoices.
- [ ] PASS  [ ] FAIL   Date: ______

### F6. Manager accepts the draft invoice
- **Do:** In CRC click **1. New clients and projects for Manager.io** and import the customers, then the projects, into Manager. Then click **2. Hours, expenses and invoices**. If CRC lists something not found in Manager, choose **Go back and fix**. Paste `manager-draft-invoices.csv` into Sales Invoices, Batch Create. Click **Next**, then **Batch Create**.
- **Expect:** The preview shows the Customer, Account and Project filled in, and the due date (not just "Net"). The invoice total is $1,000.00 and it is not marked "Paid in full".
- [ ] PASS  [ ] FAIL   Date: ______   Notes:

### F7. CRC agrees with Manager
- **Do:** In Manager put the CRC project number in the invoice's Project field. In CRC open Projects, **Accounting**.
- **Expect:** "Invoiced" equals the Manager invoice total.
- [ ] PASS  [ ] FAIL   Date: ______

---

## Part G - Ease of use (watch, do not help)

Ask two employees to do these on their own while you watch.

- [ ] They enter and submit a week of time in under 5 minutes.
- [ ] They find an expense, fix a mistake, and find a task assigned to them.
- Write down every place they hesitate or ask a question:

---

## Part H - Decisions to record

- [ ] Overtime rule (California or Federal) confirmed with the payroll provider
- [ ] Pay period start date is correct (Settings, Payroll and leave)
- [ ] A cost rate is entered for every employee
- [ ] Who is the backup administrator? Name: ______
- [ ] Where the backup passphrase is kept: ______

---

## Result

| Part | All PASS? |
|---|---|
| A Backup and restore | |
| B Computers and security | |
| C Clients, proposals, projects | |
| D Time and approvals | |
| E Expenses | |
| F Money checks | |

- **GO** only if A, B and F are all PASS and no test in C, D or E is a FAIL.
- Known gaps accepted by the owner: see `GAP_MAP.md`.
- Signed: ____________   Date: ______

## Retest after the Dec 21 build
- **Proposals:** T&M hides the estimate box; NTE shows cap + rate; Fixed shows fee only. One search box only.
- **Projects:** one **Open** button per row; the panel holds all actions and forms open as pop-ups (Esc or Close). Default list hides Completed and Cancelled; use the Show filter. Status badge is large and coloured.
- **Cancelled project:** Open > Status > pick Active (or Pending Authorization if never authorized) with a reason.
- **Time (D6):** Staff > owner row > "Owner: approves own time", then approve your own submitted week (recorded in the activity log).
- **Time (D4 and Staff):** Staff > "Does not record time" on the IT master account. It leaves Time, Reports and Workload.
- **Approvals:** reopened weeks show under "Sent back to employee" until resubmitted. Time off rows show the balance.
- **Time (D7):** Time off panel shows vacation/sick left. Settings > "Leave counted" = full year or accrues evenly.
- **Reports:** Status column per employee; Export CSV warns when anything is not approved.
- **Attendance (D8):** Correct opens one form; Cancel aborts.

## Retest after the Dec 22 build
- **Pop-ups:** the Close button sits inside the pop-up, top right.
- **Staff:** one Open button per row; every action is in the pop-up. Add employee: new-employee message shows the temporary password as plain text.
- **Time method:** change your own "Does not record time"; the Time tab disappears or returns at once, no refresh.
- **Reports:** five tabs (Finance export, Hours, Project summary, Workload, Manager invoices); wide tables scroll inside their card.
- **Approvals:** "Expenses and mileage to review" with an Approve button. Expenses page keeps Edit, Delete and Remove review.
- **Mileage:** Edit changes date, project and miles before review (original rate kept).
- **Attendance:** switch an employee to clock in/out; weeks entered before the switch still submit.
- **Top tabs** stay visible while scrolling.

## Retest after the leave and report build
- **Settings > Payroll and leave:** Leave counted (annual, daily, per pay period), Unused hours at year end (expire, limit, all), Carryover limit, Maximum balance. Save, leave the page, return: values stay.
- **Time page and Approvals:** balance line shows carried-over hours and "at maximum balance" when capped.
- **Reports > Hours:** weekly group headers; columns Approved, Awaiting approval, Not submitted; "?" = awaiting approval, "d" = not submitted.

## Retest after the expense-approval and time-off build
- [ ] Menu order: Home, Clients, Proposals, Projects, Time, Attendance (if clock users exist), Expenses, Approvals, Reports, Staff, Settings.
- [ ] Management / Principal and Financial / Accounting see Approvals and can approve expenses; Engineer cannot.
- [ ] Your own expense cannot be approved while another approver exists (unless your Owner flag is on).
- [ ] Approvals > "Approved expenses and mileage": Reopen returns the item to "to review"; refused after export.
- [ ] Approvals > "Approved time off (not yet ended)": Cancel asks for a reason, marks it Cancelled, balance is restored.
- [ ] Expenses form label reads "I paid personally: reimburse me".

## Retest after the proposals, billable, approvals-tabs and leave-payout build
- [ ] Proposals: one Open button per row; the pop-up holds Conflict screen, Edit, Issue, Documents, Accepted, Rejected, Close. Clients unchanged.
- [ ] Expenses form: space above Save; "Charge to client" box on expense and mileage. Saving it with no project is refused.
- [ ] Column reads "Emp. reimb." plus a "Bill client" column (Expenses and Approvals).
- [ ] Approvals > Expenses and mileage tab: "Bill client" Yes/No next to each item; Approve saves the choice. Items with no project show "no project".
- [ ] Approvals has two tabs, Expenses and mileage / Time, with counts. Time holds time off, timesheets, sent back, approved time off, approved weeks.
- [ ] Make an employee non-exempt (Clock) in Staff: the Attendance tab appears without refreshing.
- [ ] Settings > Payroll and leave: separate Vacation and Sick year-end rules, limit and maximum balance. Sick: Carry over all + maximum balance.
- [ ] Vacation = Pay out: Reports > Leave payout lists unused hours per employee. Mark paid, Undo, Export CSV. Marking is refused until December of that year.
- [ ] Time page balance line says unused vacation hours are paid out at year end.

## Retest after the billable-by-approver build
- [ ] Engineer: the expense and mileage forms have no "Charge to client" box. Bill client shows "-" until the item is approved.
- [ ] Approver (Management, Financial, Administrator) sets Bill client at approval; the Finance export shows it.
- [ ] Settings > Vacation year end has no Expire option. If the old setting was Expire, the box asks you to choose a rule; saving without one is refused.

## Retest after the time-card and expense-project build
- [ ] Approvals > Expenses: the "Bill client" Yes/No box is a real drop-down (not text). Items with no project show "no project".
- [ ] Expenses list: Status shows a coloured badge (Approved green, Pending review amber).
- [ ] Expense and mileage forms: Project is required (Choose... / Overhead (no project) / projects). No "Charge to client" box anywhere on entry or edit.
- [ ] Billable can only be set at approval, and only on items that have a project.
- [ ] Staff > Mark non-exempt (time card): that person's Time page shows Start, End and Unpaid lunch rows above the projects, plus "Worked" and "Unassigned" rows at the bottom.
- [ ] "Fill unassigned" on a project/activity row puts each day's unassigned hours on that row.
- [ ] Submit is refused if a day has hours but no card, or the card hours and assigned hours differ by more than 15 minutes. The message says how many hours remain.
- [ ] Approvals > Time > Review week shows each day's start, end, lunch, worked and assigned hours.
- [ ] Reports > Hours: a day over 6 h with under 30 min lunch shows a "meal period needed" note in Flags (it does not block Final).
- [ ] No Attendance tab unless someone is set to clock in/out (hidden option, available by API only).

## Retest after the time-page, billing and export fixes
- [ ] Switching tabs never shows unfiltered data first (Proposals shows only Open by default, no flash).
- [ ] Approvals: "Bill" is a checkbox for project items; none for overhead items.
- [ ] Time (non-exempt): order is Worked (time card) > projects/activities (scrolls) > Assigned/Unassigned > Time off. "or" between Add project / Add activity; explanation at top; buttons "Fill gaps" and "Clear" fit.
- [ ] Saved project rows show number and address like new rows.
- [ ] Submit is refused for a week with project hours but no card, and when card and assigned hours differ by more than 15 min.
- [ ] Staff edit: label reads "Use company default billing rate"; unchecked shows the person's rate.
- [ ] Reports > Project summary: T&M and NTE projects show Est. revenue = hours x rate, no false LOSS.
- [ ] Finance export has no project-totals.csv; manager-draft-invoices.csv has Reference (project-Bbatch); Customer/Account/Project hold Manager keys when names match; README lists names not found in Manager.

## Retest after the billable-default, Manager import and time-page polish build
- [ ] Time (card): add row has "OR"; the guide is a short list on the right; project rows show the number with the address in small text underneath.
- [ ] Time (card): a day with over 6 h worked and lunch under 30 min gets a red lunch box and a note after saving; an estimated regular / OT / DT line shows under the table.
- [ ] Approvals > Time: review shows the same estimate and meal note. Billable box is unchecked for Fixed-fee (disabled, "Fixed fee"), checked for T&M and NTE. Approving a Fixed-fee week leaves its hours non-billable.
- [ ] Reports: tabs are Finance export, Hours, Project summary, Workload, Leave payout. Unlinked Manager invoices (if any) show under Project summary. Summary columns: Est. revenue, Labor cost, Expenses, Est. margin.
- [ ] Staff, Reports and Settings open without waiting several seconds.
- [ ] Staff: no Delete button; Deactivate remains.
- [ ] Reports > Finance export > "1. New clients and projects for Manager.io" downloads a ZIP with only the customers and projects missing in Manager. Import them in Manager (Customers, then Projects, Batch Create), then "2. Hours, expenses and invoices".
- [ ] Manager draft invoices have DueDate (Settings > Finance export, default 30 days) and Reference; Customer, Account and Project are filled in Manager's Batch Create preview.

## Retest after the Manager lookup fix
- [ ] "1. New clients and projects for Manager.io" downloads a ZIP (no "accounts 404" error).
- [ ] Draft invoices: the README in the ZIP lists any name not found. If the account is listed, paste its key in Settings > Finance export (Account key) and export again.
- [ ] Time page guide is shorter (two columns).

## Retest after the undo-export build
- [ ] Export with a client that is not in Manager: a message lists what is missing, and no hours are marked exported.
- [ ] Reports > Finance export > Past exports: **Undo export** asks for a reason and a confirmation. The hours count under "not yet exported" goes back up.
- [ ] Undo is refused while Manager still has an invoice whose Reference ends in that batch number (for example `26-0001-B4`).
- [ ] An undone batch shows who, when and why, and has no Download button.

## Retest after the expense-lines and NTE-cap build
- [ ] Approve an expense with **Bill** ticked on a T&M project, then export: the draft invoice has the labor lines plus one line for the expense at cost.
- [ ] A billable expense on a Fixed-fee project makes a draft invoice with only the expense line.
- [ ] An NTE project whose exported labor passes its cap shows a warning with the amounts. **Export anyway** still works, and the README in the ZIP repeats the warning. (Expenses do not count toward the cap.)

## Retest after the late-hours build
- [ ] Approve hours in a pay period that was already exported. Reports > Finance export shows them in red under "Late hours to pay", and Home says "late hours to pay".
- [ ] The next export has `payroll-late-hours.csv` with those hours (overtime recalculated for that week). The export after that does not repeat them.
- [ ] Deactivate an employee who has approved hours in the period: they are still in the payroll file, flagged "deactivated employee".
- [ ] Staff login: the Projects tab has no Fee column.
- [ ] Reports > Finance export > **1. New clients and projects for Manager.io** downloads a ZIP.
- [ ] Clients with only one client in the list: the contacts pop-up does not open by itself.

## Retest after the safe-update and final-pay build
- [ ] **Install or update.bat** ends with a green Done. `C:\CRC-App.previous` and a dated folder in `C:\ProgramData\CRC\before-update` exist.
- [ ] Redo **B3** (restart, CRC opens by itself) and **B9** (antivirus left the programs alone), because the installer changed.
- [ ] Staff > Open > Deactivate asks for the last day worked. Home then shows "Final pay due".
- [ ] Reports > Leave and final pay: the person shows unpaid hours and unused vacation. **Mark paid** clears it, and the next payroll file leaves those hours out. **Undo** brings it back.

## Retest after the roles, permits and RFI build
- [ ] The browser tab and sign-in page show the new name. Settings > Company > Names changes it.
- [ ] Staff > Roles and permissions: press **Try this role** on each role and look around. Saving anything is refused. **Stop** brings you back.
- [ ] Copy **Staff**, name it, tick one more line, save. Give it to tester-staff on the Staff page. Sign in as tester-staff: the extra item is there.
- [ ] Open a project > Edit: set the **Discipline**. The Projects list filter **Discipline** finds it.
- [ ] Project > **Permits**: add a permit, press **Submitted (round 1)**, then Edit the round and fill Comments received and a past Our response due. Home shows it as late.
- [ ] Project > **RFIs and submittals**: add an RFI due tomorrow. Home shows it. Answer it: it leaves Home.
- [ ] Reports > Finance export: the two buttons read "1. New clients and projects for Manager.io" and "2. Hours, expenses and invoices (ZIP)".

## Retest after the Home, buttons and consultants build
- [ ] Settings > Company > Names: set the company name to your firm's name. The top of the page changes.
- [ ] Scroll down in Approvals, Reports, Staff and Settings: the sub-tabs stay visible.
- [ ] Home: every line in the to-do list opens the right place.
- [ ] Staff > Roles and permissions > Change permissions on Staff: remove one item, save, sign in as tester-staff and see that it is gone. **Undo changes** brings it back.
- [ ] Consultants: add a firm with insurance that expired last week. Add it to an active project without a signed date. Home shows both problems.
- [ ] Sign in as a Project Manager: the consultant's agreed fee is not shown.

## Retest after the HR, rates and workload build
- [ ] Note a project's labor cost in **Accounting**. Add a new cost rate for tester-staff that starts next Monday. The project's labor cost is unchanged.
- [ ] Staff > New employee: leave the checklist box ticked. Home shows "Hiring checklist". Tick items, mark one **Not needed**.
- [ ] Add a training due next week: Home shows it. Add the same training with today's completed date: it leaves Home.
- [ ] Projects > Workload ahead: plan 50 h for one person next week. The week turns red and Home says there is too much planned.
- [ ] Sign in as tester-staff: Projects > My planned hours shows only their own row.
- [ ] Project > Edit: set a due date within 14 days and a type. Home shows the due date and the **Type** filter finds the project.

## Live test on the office PC, December 23, 2026 (by Claude, project 26-0011 "LIVE TEST building", now Cancelled)
Passed: proposal to authorized project with contract upload, folders, due date, permit round, RFI and submittal, scope change, consultant with expired insurance, planned hours, pay rate change and removal, hiring checklist, training, expense, document download, search, manual backup, Manager.io connection, permission change and reset, all six roles with Try this role.
Fixed afterwards, retest once:
- [ ] Times (documents, activity log, exports) show local time.
- [ ] QA/QC: the reviewer cannot answer a finding, only verify it.
- [ ] Try the Staff role, open a project, QA/QC: no "Not permitted" message.
- [ ] A proposal's button now says **Withdraw** instead of a second Close.
- [ ] A person set to "Does not record time" is not in Workload ahead.

## Retest after the board, checklist and agency build
- [ ] Settings > Projects and rates > Restricted agencies: add your employer. Make a proposal with an address in that city: it cannot be issued until you write a reason.
- [ ] New proposal > Client > "+ New client...": the client and contact are created with the proposal.
- [ ] Upload a signed contract right after accepting: the app offers to authorize the work.
- [ ] Time: type hours, add another project: the hours stay. Click another page: "saved as a draft".
- [ ] Projects > Board: drag a card. Record a permit submittal: the card moves to "In plan check".
- [ ] Project > Submittal checklist: start it, tick some items, then record a submittal: the app warns about open items.
- [ ] Settings > Projects and rates > Mileage rate: add 0.76 from 2026-07-01. A trip today uses it.
- [ ] Settings > Company > Check who can open the Administration folder: read the result.

## Retest after the linked fields and checklists build
- [ ] Project > Edit: change the address. The proposal shows the new one. Proposal > Edit: change the Project Name. The project shows it.
- [ ] Project > Edit: type an address in a restricted city. The app asks for the reason before it saves.
- [ ] Proposal > Feasibility checklist: start it, mark one Problem with a note. Accept the proposal: the project has the same checklist.
- [ ] Settings > Checklists: add an item for Sign only. A sign project offers it, a residential project does not.
- [ ] Approvals and Settings: close and open a section, press F5: it stays as you left it.
- [ ] Consultants show Active first. Expenses show Pending review first.

## Live test on the office PC, December 23, 2026, second job (by Claude, project 26-0012 "LIVE TEST 2 renamed", now Cancelled)
Passed: new client inside the proposal, restricted city blocked without a full reason (proposal and permit), feasibility checklist carried to the project, issue, follow-up, accept, contract, authorize, due date, permit round, board moves, submittal checklist warning, RFI, note, team, task, QA review, scope change, expense, mileage, own expense cannot be approved, rename from the proposal shows everywhere.
Fixed afterwards, retest once:
- [ ] Project in a restricted city > **Change the reason**: the new reason shows right away.

## Test of the sixth build
- [ ] Settings > Company > Word templates: upload your proposal template. It says 14 fields found.
- [ ] Proposal > Proposal letter: the Word file has the client, address, dates and fee. Search for `<<` and see what is left to write.
- [ ] New proposal with a lead source and 40 estimated hours. After acceptance the project shows the 40 hours. Change them on the project: the proposal follows.
- [ ] Project > Site visits: add a visit with a follow-up date of tomorrow. Home shows it. Press Word report.
- [ ] Project > Permits: add a lesson. Open a permit from the same agency in another project: the lesson is there.
- [ ] Project > Status > Completed: the app asks about the closeout checklist.
- [ ] Settings > Company > Company renewals: add one that expires next month. Home shows it.
- [ ] Settings > Payroll and leave > Office closed days: add the usual holidays. The Time page says Closed on those days.

## Live test on the office PC, December 24, 2026 (by Claude, project 26-0013 "LIVE TEST 3 warehouse", now Cancelled)
Passed: proposal with lead source and hours, letter from the real template (all 14 fields filled), dates carried to the issued proposal, hours linked both ways, site visit and Word report, permit lesson, lesson to checklist, closeout question, renewal and follow-up on Home, closed days, two proposal templates.
Added afterwards, test once:
- [ ] Settings > Company > Word templates: **Replace** a template. Add a second proposal template: the app asks which one to use.
- [ ] Add two Site visit report templates: the project's Site visits page lets you choose.
- [ ] New proposal, tick **The client is the property owner**: the letter shows the client as the owner.
- [ ] Settings > Company > Proposal and site visit fields: add "Parcel number". A new proposal shows it, and `[[PARCEL_NUMBER]]` in the Word template is filled.
- [ ] Settings > Checklists > Hiring and leaving checklists: add, edit, move and remove an item.

## Test of the project files window (use the real shared drive)
- [ ] Projects > Folders > Repair folders. Open Documents > Calculations: there is a Current folder.
- [ ] Upload two files in Current. Press Archive Current. In Windows, the dated folder has the copy and Current still has the files.
- [ ] Upload one of them again and choose Archive Current, then replace. The old version is in the dated folder.
- [ ] Open a file from Current in Excel or AutoCAD, then press Archive Current. It either works or names the file to close. No half-made folder is left.
- [ ] Upload a PDF in the wrong folder, then Move it.
- [ ] Sign in as staff: the page Contract, proposal and invoices is not there.

## Live test of the Project files window, December 25, 2026 (by Claude, project 26-0013, Cancelled)

- PASS: Create Current, upload, Archive Current, Archive then replace, Keep both, dated folder, Move, download of an old version, no preselected type on the private page.
- PASS: paths outside the project folder and names Windows does not allow are refused.
- Watch: the first archive took about 17 seconds, once. The next three took 0.1 second. Cause not known.
- Done by the owner: staff sign-in PASS. Archive with Excel open: it archived without a warning; now it asks first. Open in Windows FAIL: the link was never set up on the server PC; now the installer does it.
- PASS (owner, December 25, 2026): Open in Windows opens the folder.
- [ ] After the update: with a file from Current open in Excel, Archive Current names the file and asks first.
- [ ] Backup: leave an Excel file from Current open and press Back up now. It finishes, and either copies the file or lists it. Close Excel, back up again: no warning on Home.

## Code audit, December 25, 2026 (by Claude)

Read: all server code, the Windows scripts, and the parts of the screen code that save or show data. Tools: ruff, bandit, pip-audit, eslint, 10,000 requests with bad input to every route and role, HTML in every text on every screen, double clicks, lost connection. Every problem has a test in tests/test_audit.py or tests/test_backup.py.

- [ ] Restore the newest backup on the clean PC into a different folder (for example another drive). Open a project, Documents, Calculations: the files are listed and one opens.
- [ ] On the Time page type hours on an active project, put that project On Hold in another tab, then add office hours and save. It saves.
- [ ] On the server PC, sign in to Windows as another person without administrator rights: C:\ProgramData\CRC does not open.

## Live test on the office PC, December 25, 2026 (by Claude, version 1bd7bcc38c, project 26-0014 "LIVE TEST 4 renamed", now Cancelled)

- PASS, 63 checks: proposal, restricted agency, Word letter, acceptance, contract, authorization, linked fields, files, permit, plan check, RFI, site visit, change order, tasks, three checklists, QA, planned hours, 13-hour day with California overtime, approval, locked week, payroll split, expenses, mileage, time off, reopen, removing hours on a project On Hold, completion, backup, permissions. Every screen opened as administrator, staff, manager and bookkeeper without an error.
- Watch: the first call to Manager.io after a long rest answered "Cannot reach Manager". The next 7 worked.
- Removed after the test: its hours and expenses.
- [ ] By the owner: practice restore on the clean PC, restart of the server PC, backup with an Excel file open, a second PC.
- PASS (owner, December 25, 2026): practice restore on the clean PC. After a restart the app did not start there, because Install or update.bat had not been run on it. The restore window and the start window now say so.
- [ ] Second backup copy on another PC: after a restart of the server PC, Back up now still copies the file there (Credential Manager holds the sign-in).
- PASS (owner, December 25, 2026): backup with an Excel file open; the second copy works again after file sharing was turned on; a second PC opens the app.
- PASS (Claude, signed in as tester-staff, 25 checks): permissions, draft saved when leaving, connection lost and hours kept, time card with lunch, mismatch refused, submit, locked week, own expenses, file upload, no contracts. The week of December 21 was left submitted for a manager to approve.
- PASS (owner, December 25, 2026): after a restart the app starts by itself. All five owner tests are done.
