# The Mex Pipe: Standard Operating Procedures

| | |
|---|---|
| **Applies to** | Everyone who uses The Mex Pipe |
| **Program build** | December 25, 2026 |
| **Owner of this document** | The company Administrator |
| **Review** | Every 6 months, and after each new version |

Words in **bold** are the names you see on the screen. `>` means "then press". You only see the pages and buttons that your role allows.

## Find your procedure

| I want to... | SOP |
|---|---|
| Know what to do each day, week and month | 1 |
| Sign in, or fix a password | 2 |
| Send a proposal | 3 |
| Turn a proposal into a project | 4 |
| Submit plans and answer plan check | 5 |
| Save calculations and drawings | 5A |
| Record a site visit | 6 |
| Enter time, expenses or time off | 7 |
| Approve time and expenses | 8 |
| Run payroll hours and invoices | 9 |
| Finish a project | 10 |
| Hire someone, or close their access | 11 |
| Change forms, templates and checklists | 12 |
| Check backups, or install a new version | 13 |
| Fix a problem | 14 |

## Rules that always apply

1. **No work before the signed contract is uploaded.** The app will not let anyone authorize the project without it.
2. **Always type the city in the address.** The restricted agency warning reads the address.
3. **Never use an employer's internal information.** This includes lessons learned and checklists.
4. **Write a true reason.** The activity log keeps every reason for a restricted agency.
5. **Never type** Social Security numbers, medical information or passwords into any field.
6. **Everyone uses their own login.** Do not share it.
7. **Invoices and payments are made in Manager.io**, never in this app.

---

## SOP 1. Routine

| When | Who | What |
|---|---|---|
| Every day | Everyone | Open **Home**. Do the red items first. Enter today's hours. |
| Every day | Administrator | If Home shows a backup warning, do SOP 13 the same day. |
| Every Friday | Everyone | **Time > Submit week**. |
| Every Monday | Manager | **Approvals**: decide time off, timesheets and expenses. |
| Every Friday | Administrator | Weekly copies: SOP 13, **Every week**. |
| Every Monday | Manager | **Projects > Board**: move the cards that changed. Follow up on open proposals. |
| End of pay period | Administrator | SOP 9. |
| Every month | Administrator | **Reports > Project summary**: look for projects near their hours or budget. |
| Every 3 months | Administrator | Do a practice restore of a backup (SOP 13). |
| Every January | Administrator | Update the mileage rate and add the office closed days for the year. |

---

## SOP 2. Sign in

1. Open Chrome and go to `https://SERVERNAME:8750` (ask the Administrator for the server name).
2. Type your user name and password, then **Sign in**.
3. The first time, choose a new password of 12 characters or more.

- Each browser tab needs its own sign-in.
- The app signs you out after 30 minutes without use. Save before you leave your desk.
- Five wrong passwords lock the login. An Administrator uses **Staff > Reset password** on your row.

**Result:** Home opens and shows your to-do list.

---

## SOP 3. Proposal

**Who:** Administrator, or a role that can edit proposals.

1. **Proposals > + New proposal.** Choose the client, or **+ New client...**.
2. Fill in Project Name, address with the city, discipline, type, lead source, estimated hours and fee.
3. Tick **The client is the property owner** only if it is true. If not, type the owner under **More for the letter**.
4. **Create proposal.** The app gives the number, for example `P27-0001`, and makes its folder.
5. **Feasibility checklist > Start checklist.** Mark each item OK, Problem or Not needed. Do this before you set the final fee.
6. **Conflict screen:** answer every item. If the address is in a restricted agency, write the full reason. If you are not sure, choose **Place on HOLD** and stop.
7. **Proposal letter > Create Word letter.** Choose the template if the app asks. The file goes to **Downloads**.
8. In Word, search for `<<` and complete every place you find. Write the scope and the terms. Save as PDF.
9. **Documents:** upload the PDF, type **Proposal**.
10. **Issue:** check the date it is valid until and the follow-up date. Then send the PDF from your own email. The app does not send it.

**If you are not finished:** upload the Word file in **Documents**. Each click on **Create Word letter** makes a new copy without your changes.

**After you send it**

| The client says | Do this |
|---|---|
| Nothing yet | **Follow up**: write what happened and the next date |
| Wants changes | **Revise**, edit, make a new letter, **Issue** again |
| No | **Rejected**, with the reason |
| Yes | SOP 4 |

**Result:** the proposal shows **Issued** and the PDF you sent is in Documents.

---

## SOP 4. Start a project

1. Open the proposal, then **Accepted**. The app creates the project with its own number, for example `27-0001`, and its folders.
2. **Documents > Contract, proposal and invoices:** upload the signed contract, type **Signed Contract**.
3. **Authorize work.** People can now record time.
4. **Edit:** set the due date. Check the discipline and type, because the checklists use them.
5. **Team:** add the people who will work on it.
6. **Consultants:** if you use outside firms, add what they do, their fee and their due date.
7. **Restrict to team** only if the rest of the office must not see it.

**If the scope grows:** **Scope changes > Add**, then **Mark as sent to client**, then **Client approved** with the signed change order. Do not start the extra work before that.

**Result:** the project shows **Active**.

---

## SOP 5. Plan check

1. Open the project, then **Submittal checklist > Start checklist**. Work through every item.
2. **QA/QC:** have a second person review the plans, if you have one.
3. **Permits > + Add permit:** agency, permit type and number. Read **Lessons from this agency**.
4. Press **Submitted (round 1)**: the date sent and the date you expect an answer.
5. When comments arrive, press **Edit** on that round and add the date and when your response is due. In **Documents > Plancheck Comment Responses** make a folder for the round, for example `2026-12-25 Round 1`, and upload the letter there.
6. Answer every comment. In the checklist use **Check again for the next round**, then press **Resubmitted**.
7. When the permit is approved, press **Edit permit** and add the date.
8. **+ Add lesson** for anything they asked that you did not expect.

Questions from the contractor go in **RFIs and submittals**, with who answers and the due date.

**Result:** the project board moves the card by itself: In plan check, Corrections, Approved / construction.

---

## SOP 5A. Calculations and drawings

1. Open the project, then **Documents**, then the folder: Calculations, Structural DWGs or Architectural DWGs.
2. Work only in **Current**.
3. **Before** you change a version that was issued or checked, press **Archive Current**. Save your open files first: the copy holds only what was last saved, and the app warns you if a file is open. Keep the date and add a reason if it helps, for example `2026-12-25 Plan check 1`.
4. Make the change in **Current**.
5. When you issue drawings, save a PDF of the full set in the dated folder and in **Sent Out**.

Never work in a dated folder. If you upload a file that is already in Current, choose **Archive Current, then replace**.

**Result:** Current is always the latest version, and every older version is in its dated folder.

---

## SOP 6. Site visit

1. Open the project, then **Site visits > + New visit**.
2. Write the date, who was there, what you saw and what has to be followed up, with a date.
3. **Photos folder > + New folder**, for example `2026-12-25 Visit 1`. Open it and upload the photos.
4. If the client or the city needs a report, choose the type and press **Word report**. Add the photos, sign it, and save it as PDF.
5. **Reports folder:** upload the PDF. Start its name with the date.
6. Press **Follow-up done** when it is done.

**Result:** the visit is on record, and Home reminds you of the follow-up.

---

## SOP 7. Time, expenses and time off

**Time**
1. **Time:** choose the project or office activity and type the hours for each day. **Save**.
2. Hourly (non-exempt) employees also enter start, end and lunch.
3. On Friday, **Submit week**.

**Expenses and mileage**
1. **Expenses > Record expense** or **Record mileage**. Choose the project, or Overhead.
2. If you paid with your own money, tick **I paid personally: reimburse me**.
3. Keep the receipt.

**Time off**
1. **Time > Request time off.** Choose the type and dates.
2. Wait for approval on the same page.
3. You can cancel a request yourself until the first day. After that, ask your approver.

If a week comes back with a note, correct it and submit it again.

---

## SOP 8. Approvals

**Who:** Manager or Administrator. The app does not let you approve your own time or expenses unless you are marked as the owner.

1. **Approvals > Time.** Decide **time off requests first**.
2. **Review** each timesheet. Check hours per project and any overtime or meal period note.
3. **Approve week**, or **Return for changes** and say what to fix.
4. **Approvals > Expenses and mileage:** compare each with its receipt, then approve it.

**Made a mistake?** Open the finished list at the bottom of the page and press **Reopen**. Expenses already exported are locked: use **Undo export** first.

**Result:** Home shows no timesheets or expenses to review.

---

## SOP 9. Payroll hours and invoices

**Payroll hours**
1. Finish SOP 8 first.
2. **Reports > Hours:** check each person's regular, overtime, vacation and sick hours. Fix anything under **Flags**.
3. **Reports > Finance export.** It must say **ready to export**. Do not use **Override** unless you know why someone is not ready.
4. Press **2. Hours, expenses and invoices (ZIP)**. Give the payroll file to whoever runs payroll.

**Invoices in Manager.io**
1. If there are new clients or projects, first press **1. New clients and projects for Manager.io** and add them there.
2. Open `manager-draft-invoices.csv` from the ZIP. Copy everything into Manager: **Sales Invoices > Batch Create**. Check the preview before you accept.
3. Fixed fee projects are invoiced by hand in Manager. Put the project number in the invoice's **Project** field.

Client names must be the same in both programs, letter for letter. If you rename a client in one, rename it in the other.

**Wrong import?** Delete those invoices in Manager. Then in the app use **Undo export** on that batch and export again.

**Someone left?** Use **Reports > Leave and final pay** on the last day. Confirm the deadline with your payroll provider.

---

## SOP 10. Close a project

1. **Closeout checklist > Start checklist.** Complete it, including the final invoice in Manager.io.
2. Check that all time and expenses are approved.
3. **Status > Completed.** The app asks if checklist items are still open.
4. Look at the approved hours next to the estimate. Use it to price the next similar job.

**Result:** the project leaves the board and counts in "similar finished projects".

---

## SOP 11. People

**Hire**
1. **Settings > Company > Check who can open the Administration folder.** Fix it before the first employee starts.
2. **Staff > New employee + login.** Choose the role. Use **Roles and permissions > Try this role** if you are not sure what it shows.
3. Mark hourly people as **non-exempt**. If you are not sure, ask your payroll provider first.
4. Give the temporary password in person.
5. **Open > Pay and billing rates > + New rate.**
6. **Open > HR and training:** complete the hiring checklist and the emergency contact.
7. On their PC, install the certificate (README, Part 2).

**Raise:** use **+ New rate** with its start date. Never use **Correct** for a raise, because it changes past work.

**Leaving**
1. On the last day, in **Staff**, press **Deactivate** and enter the last day worked. This closes the login and starts the leaving checklist.
2. Complete the checklist, including final pay.
3. Change any password that person knew.

The checklists are a starting point for California, not legal advice.

---

## SOP 12. Change forms, templates and checklists

**Who:** Administrator.

| Change | Where |
|---|---|
| A field on the proposal or site visit form | **Settings > Company > Proposal and site visit fields** |
| A Word template | **Settings > Company > Word templates**: **Download**, edit, **Replace** |
| Feasibility, submittal or closeout items | **Settings > Checklists > Project checklists** |
| Hiring and leaving items | **Settings > Checklists > Hiring and leaving checklists** |
| Restricted agencies, rates, mileage, board columns | **Settings > Projects and rates** |
| Insurance and license dates of the company | **Settings > Company > Company renewals** |
| Office closed days | **Settings > Payroll and leave** |

1. Decide if most jobs need it. If only one does, write it in Word instead.
2. Make the change.
3. For a template, make one test letter and read it before you use it with a client.

---

## SOP 13. Backups and new versions

**Backups**
1. **Settings > Accounting and backups > Backups.** Use a folder on another drive or PC, never the same disk.
2. The passphrase is written on paper, away from the office PC. Without it nobody can open a backup.
3. The backup runs once a day at the hour you chose. If the server PC was off, it runs soon after the app starts. Keep **30** backups.
4. Each backup holds the app's data **and a full copy of the Projects and Administration folders**. Check the free space on the backup drive every month: every backup kept is a full copy.
5. Close drawings and calculations at the end of the day. A file that is locked is skipped, and everything else is backed up. **Home** then shows a warning, and **Settings > Accounting and backups** lists the files. Close them and press **Back up now**. The warning goes away after a backup with nothing skipped.
6. **Second copy not made:** the first backup is still good, and the app tries again every hour. On the server PC and on the other PC check that the network is **Private** and that **File and printer sharing** is on.
7. Every 3 months do the practice run in README, Part 5.

**Every week**
1. Check that **Last good backup** shows today or yesterday, without red text.
2. **Manager.io is not in this backup.** In Manager.io open the business, press **Backup** and save the file in the backup folder.
3. Copy the newest `.crcbak` file and the Manager.io file to a USB drive, then **unplug it**.

**New version**
1. Ask everyone to save their work.
2. Press **Back up now**.
3. Download the new ZIP and unzip it into a **new** folder.
4. Open its `windows` folder and double-click **Install or update.bat**. Answer Yes. Wait for the green **Done**.
5. In open pages press **Reload now** and sign in. Open one project to check.

**Something is wrong after the update?** Open `C:\CRC-App\windows` and double-click **Go back to previous version.bat**. Your data stays.

---

## SOP 14. Problems

| What you see | Do this |
|---|---|
| The page does not open | Check that the server PC is on and the program is running |
| "Not secure" warning | Install the certificate on that PC (README, Part 2) |
| The page looks old after an update | Ctrl + F5 |
| A button is missing | Your role does not allow it. Ask the Administrator |
| A list looks empty | Change **Show** to All |
| "Restricted agency" message | Stop. Write a true reason, or do not take the job |
| "Upload the signed contract first" | **Documents > Contract, proposal and invoices**, type **Signed Contract** |
| Backup warning on Home | SOP 13, the same day |
| "Your hours are not saved yet" | Do not close the page. When the connection is back, open **Time** again and press **Save** |
| A file "is open in another program" | Save and close it in Excel or AutoCAD, then try again |
| Other PCs cannot open the app or the folders | On the server PC set the network to **Private** and turn on **File and printer sharing** |
| The app does not start after a restart | On the server PC run **Install or update.bat** once |
| "Cannot reach Manager" | Wait a few seconds and try again. If it stays, check that `http://localhost:5000` opens on the server PC |
| "The app could not finish this" | Write down what you pressed. The Administrator sends `C:\ProgramData\CRC\data\errors.log` to support |

If it is not here, write down the exact message and what you pressed, and tell the Administrator. **Settings > Activity log** shows who changed what.

---

## Changes to this document

| Date | Change | By |
|---|---|---|
| December 24, 2026 | First version | |
| December 25, 2026 | Current and dated folders (SOP 5A), photos and reports folders | |
| December 25, 2026 | Weekly copies, second backup copy (SOP 13), time off that already started (SOP 7), new messages (SOP 14) | |
