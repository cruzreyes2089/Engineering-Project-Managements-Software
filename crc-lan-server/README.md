# The Mex Pipe (formerly CRC Practice Manager)

One PC (the **server PC**) holds the company data. Everyone else uses a web browser. Nothing is installed on employee PCs except one certificate.

Accounting stays in Manager.io. This app has no invoices, payments or financial reports.

**Which part do I need?**

| I want to... | Go to |
|---|---|
| Install the app for the first time | Part 1 |
| Let another PC use the app | Part 2 |
| Install a new version | Part 3 |
| Set up backups (do this early) | Part 4 |
| Move to a new server PC or recover from a crash | Part 5 |
| Connect Manager.io | Part 6 |
| Something is not working | Part 7 |
| Know the steps for daily work | `SOP.md` |

---

## Part 1 - First install (server PC, about 15 minutes)

Going live for real? Follow **GO_LIVE.md**. It has every step in order, with the shared folder, Manager.io and backups.

1. Unzip `CRC-Practice-Manager-Windows.zip` into a folder you will keep, for example `C:\CRC-App`.
2. Double-click `crc-server.exe`.
3. Answer the questions on the screen (company name, your login name, the folder for project files). Press Enter to accept the suggestion.
4. Write down the temporary password it shows. You will be asked to change it at first sign-in.
5. When it finishes, leave the black window open. **The app only works while this window is open.**
6. Open Chrome on the same PC and go to `https://localhost:8750`. Sign in.

Do it once, as Administrator, so the app starts by itself after a restart:

7. Close the black window. Open the `windows` folder next to `crc-server.exe` and double-click **Install or update.bat** (answer Yes). It copies the program to `C:\CRC-App`, makes CRC start at sign-in and opens the firewall. Run it again after every new build.

Expected result: after restarting the PC, `https://localhost:8750` opens without you starting anything.

Also turn on **BitLocker** for the server PC's drive (Windows Settings, Privacy and security, Device encryption). It protects the database file.

---

## Part 2 - Let another PC use the app (about 5 minutes per PC)

On the **server PC**:
1. Find the file `ca.crt`. The setup printed its location. It is usually in `C:\ProgramData\CRC\certs`.
2. Copy `ca.crt` and the app's `windows` folder to a USB stick.
3. Never copy `ca.key` or `server.key`. Those two files stay on the server PC.

On **each other PC**:
1. Double-click `ca.crt`, then **Install Certificate**, then **Local Machine**, then **Place all certificates in the following store**, then **Trusted Root Certification Authorities**, then Finish.
2. Open Chrome and go to `https://SERVERNAME:8750`. Replace SERVERNAME with the server PC's name (Settings, System, About, "Device name").
3. Sign in.

Expected result: the page opens with a padlock and no "Not secure" warning.

**Open in Windows and Open folder buttons:**
- **Server PC:** nothing to do. `Install or update.bat` sets them up, once the shared folder address is saved in Settings.
- **Every other PC:** double-click `windows\Set up Open in Windows.bat` once and type the shared folder address, for example `\\SERVERNAME\Projects`. Do it once for each person who signs in to that PC.
- The first time you press the button, Chrome asks permission to open Windows PowerShell. Tick **Always allow** and press **Open**.

---

## Part 3 - Install a new version

Your data is stored in `C:\ProgramData\CRC` and is not touched by an update. The installer closes that folder to other Windows users of the server PC. If the app shows an unexpected error, the details are in `C:\ProgramData\CRC\data\errors.log`.

The security certificate of the server renews by itself when the app starts in its last 60 days. Other PCs do not need anything.

1. Unzip the new `CRC-Practice-Manager-Windows.zip` into a **new folder** (not over `C:\CRC-App`).
2. Open its `windows` folder and double-click **Install or update.bat** (answer Yes).
3. Wait for the green **Done** message. Open pages show "A new version was installed": press **Reload now** and sign in. (Coming from a version before December 23, 2026, press **Ctrl + F5** once.)

Expected result: the page loads and your projects are still there.

**What protects you:** the update first saves a copy of the database (`C:\ProgramData\CRC\before-update`, the last 5 are kept) and the old program (`C:\CRC-App.previous`). If the new version does not start, both are put back automatically. These copies are on the same disk, so they do not replace the backups in Part 4.

**New version starts but something is wrong?** Open `C:\CRC-App\windows` and double-click **Go back to previous version.bat**. Only the program goes back. Everything you entered stays.

---

## Part 4 - Backups (set up before you enter real data)

1. In the app go to **Settings**, then **Accounting and backups**, then **Backups**.
2. **Backup folder:** a folder on **another drive or another PC**. A backup on the same disk is lost with it.
3. **Passphrase:** at least 12 characters. **Write it on paper and keep it somewhere safe.** If it is lost, the backups cannot be opened. Nobody can recover it.
4. Click **Save**, then **Back up now**.

Expected result: the page shows **Last good backup** with today's date and time.

The app then backs up every night. Home shows a red warning if the last good backup is more than 2 days old.

- **The second copy is on another PC:** Windows must know a user name and password of that PC, or the copy stops after a restart. On the server PC open **Credential Manager**, **Windows Credentials**, **Add a Windows credential**. Address: the name of the other PC. If only the second copy fails, the first backup is still good, Home says so, and the app tries again every hour. Also check that file sharing is still on and that the network is set to **Private**: Windows turns sharing off on a Public network.
- **A file is open or locked:** it is skipped, everything else is backed up, and Home names the file. Close it and press **Back up now**.
- **The project drive is disconnected, or the backup drive is full:** the backup stops with an error. It never looks complete when it is not.

---

## Part 5 - New server PC or crash recovery

You need the newest `.crcbak` backup file and its passphrase.

**Practice run (no install, easy to remove):** run steps 1 to 3 below with `set CRC_HOME=C:\CRC-test\home` typed first and `--root "C:\CRC-test\files"`. Then start `crc-server.exe`, check, press Ctrl+C and delete the `C:\CRC-test` folder. Skip steps 4 to 7 for a practice run. The restored copy holds your private keys, so use a PC you trust.

1. On the new PC, unzip the program into any folder and double-click `crc-server.exe`.
2. When asked, type **2** (Restore from a backup file). Paste the path of the `.crcbak` file, type the passphrase and choose an empty folder for the files.
   **If your project folders survived the crash** (for example on another drive), give that same folder when asked for the files folder. When it says the folder already holds files, answer **Y**. Your files stay exactly as they are, and only the database is restored from the backup.
3. If it says the computer name is new, answer Yes to the new certificate.
4. Close the black window. Double-click **Install or update.bat** in the `windows` folder (start at sign-in and firewall).
5. (Advanced, instead of 1-3: open Command Prompt in the folder that contains `crc-server.exe` and run `crc-server.exe restore "<backup>" --root "<folder>"`.)
6. Start `crc-server.exe`, sign in, and check that your projects and documents are there.
7. In **Settings**, enter the backup passphrase again. It is never stored in the backup.

Expected result: the same projects, documents and users as before the crash. Other PCs need nothing if the server PC kept the same name.

---

## Part 6 - Manager.io

### Keep Manager running and reachable (once)
1. Find the file `windows\Setup Manager auto-start.bat` in the unzipped program folder.
2. Double-click it and answer **Yes** to the administrator question.
3. Restart the PC.

Expected result: from another PC, `http://SERVERNAME:5000` opens Manager.

If you start Manager by hand, use this exact form so other PCs can reach it:
`ManagerServer.exe --urls "http://*:5000"`

### Let the app read Manager.io
1. In Manager: **Settings, Access Tokens, New**. Keep the secret to yourself. Never paste it into a chat.
2. In the app: **Settings, Accounting and backups, Manager.io link**. Enter the address `http://localhost:5000/api2` and the token. **Save**, then **Test connection**.
3. In Manager put the project number (for example `26-0001`) in each invoice's **Project** field.

### Draft invoices from your hours
1. In the app: **Reports, Finance export**, then **Export**.
2. Open the ZIP and open `manager-draft-invoices.csv` in Excel.
3. Select all cells, copy them, and paste them into Manager: **Sales Invoices, Batch Create**, step 3. Click **Next**, check the preview, then **Batch Create**.
4. If the import into Manager goes wrong, delete those invoices in Manager, then in the app use **Reports, Finance export, Undo export** on that batch and export again.
5. The client name in the app must match the Manager customer name **letter for letter**. The account name must match the revenue account entered in **Settings, Accounting and backups, Finance export**.

Billing rates: each person bills at their own rate. A project can have one flat rate for everyone, but leave it blank to use each person's own rate. An employee with no rate of their own uses the company default rate.

---

## Part 7 - Something is not working

| What you see | Do this |
|---|---|
| Other PCs cannot open the app | Is the black server window open on the server PC? If not, double-click `crc-server.exe`. |
| "Not secure" warning | Install `ca.crt` on that PC (Part 2). |
| Browser shows an old screen | Press Ctrl + F5. |
| Manager works only on the server PC | Close Manager, then start it with `ManagerServer.exe --urls "http://*:5000"` or run `Setup Manager auto-start.bat`. |
| Manager's `.exe` disappears | Your antivirus removed it. Restore it from quarantine, add an exclusion, and report a false positive to the antivirus company. |
| Manager Batch Create shows nothing | The file only had a header row. Re-export after approving billable hours on a T&M or NTE project. The export screen says why it was empty. |
| You forgot your password | Another administrator uses **Staff, then Reset password on that person's row**. |
| Backup warning on Home | Part 4. |

---

## Reference (for the person setting this up)

- **Numbers:** proposals are `P26-0001, P26-0002, ...`. A project gets its own number (`26-0001, 26-0002, ...`) when its proposal is accepted, so rejected proposals leave no gap in project numbers. Folders: a proposal gets one Administration folder named by its own number (`P26-0001 - address`). That same folder is used for the whole job. When you click Accepted, the project gets its own number (`26-0001`) and a Projects folder `Projects\2026\26-0001 - address`; the signed contract, change orders and invoices go into the proposal's Administration folder. The Projects tab shows the proposal number next to the project number, and the project's Folders button shows both paths.
- **Security in short:** HTTPS only with a private certificate authority, passwords of 12 or more characters, lockout after 5 failed sign-ins, 30-minute idle timeout, every request checked on the server, encrypted backups (AES-256-GCM). The app is not exposed to the internet. For remote work use a VPN.
- **Not covered by the app:** Windows folder permissions on the shared folders, malware on employee PCs, and an independent security review.
- **Importing your Access data:** export each table from Access as a delimited text file with field names in the first row, then on the server PC run `crc-server.exe import-legacy --clients Clients.csv --contacts Contacts.csv --projects Projects.csv` (add `--apply` to write). Project numbers must look like `YY-NNNN`.
- **Developer route (not needed for the Windows zip):** `pip install -r requirements.txt`, then `python -m pytest -q tests`. The Windows zip is built by the GitHub Actions workflow `Build Windows program`.
- **Other documents:** `SOP.md` (how the office works with the app, step by step), `QA_CHECKLIST.md` (how to test before going live) and `GAP_MAP.md` (what is built, what is open).

## Roles: who sees and does what

**Staff > Roles and permissions.** Give each person a role under **People** (Open, Edit, Role).

| Built-in role | For |
|---|---|
| Administrator | You. Everything, and the only role that manages logins, roles and settings |
| Manager / principal | Authorizes work, approves time and expenses, sees fees and profit |
| Project Manager | Runs projects and approves time. Does not see fees or proposals |
| Staff (engineer, architect, drafter) | Own time and expenses, projects, permits, RFIs. No fees |
| Office administrator | Clients, proposals, contracts, permits |
| Bookkeeper / accounting | Fees, payroll and the finance export |
| HR | Staff records and everyone's hours. No projects, no pay rates |

- **Try this role** shows you the app as that role sees it. Nothing can be saved until you press **Stop**. It affects only your browser tab.
- **Change permissions** adds or removes what a role can do, with tick boxes. It applies right away to everyone with that role. **Undo changes** puts a built-in role back.
- **Copy** or **New role** makes your own. The Administrator role cannot be changed, so nobody gets locked out.
- A custom role can never manage logins, roles or settings.

## Permits, RFIs and submittals

Open a project, then **Permits** or **RFIs and submittals**.

- **Permits:** add the agency, then one line per submittal. The status (In review, Comments to answer, Approved) works itself out from the dates.
- **RFIs and submittals:** numbered by themselves (`RFI-001`, `SUB-001`), with who answers and when it is due. Save the files in the project folder.
- **Home** lists what is late, due within 7 days or assigned to you, agencies that are past their date, and permits that expire within 30 days.

## App name

**Settings > Company > Names** sets the company name shown at the top of every page. App name there changes the name on the browser tab and sign-in page. Folders such as `C:\CRC-App` and `C:\ProgramData\CRC` keep their names so updates and backups keep working.

## Consultants

1. **Consultants** page: add each outside firm once, with its contact, license and insurance dates.
2. Open a project, then **Consultants**: add the firm, what it will do, the agreed fee and when its work is due.
3. Home reminds you about unsigned agreements, late work, and insurance or licenses that expire within 30 days on open projects.

Only roles that see fees see the agreed fee. The project's Accounting window shows it next to the total cost, but does not add it, because the consultant's bills belong in Manager.io.

## Hiring, HR and pay rates

- **Staff > Open > HR and training:** hiring and leaving checklists, training with the next due date, emergency contact. Dates only: never type Social Security numbers or medical information.
- The hiring checklist starts when you add a person. The leaving checklist starts when you deactivate one. Home shows what is left and what is late.
- **Settings > Checklists** changes the lists. They are a starting point for California, not legal advice.
- **Staff > Open > Pay and billing rates:** for a raise press **+ New rate** and give the start date. Hours worked before that day keep the old rate, so finished projects do not change. **Correct** is only for typing mistakes.

## Due dates and workload

- **Projects > Open > Edit:** due date and type (Residential 1-2 units, Multifamily 3+ units, Commercial, Sign, Other). Home warns 14 days ahead.
- **Projects > Workload ahead:** planned hours for each person for six weeks, out of the hours they have. Approved time off is taken out. Red means too much. Press **Plan** to set hours.
- Staff see only their own planned hours. **Staff > Open > Edit > Hours a week** is for part-time people.

## Restricted agencies

**Settings > Projects and rates > Restricted agencies:** list the city or agency you work for, one per line. A proposal or project whose address, name or client names one shows a warning. It cannot be issued or accepted until the conflict screen is cleared **with a written reason**. A permit with that agency needs a reason in Notes. Always include the city in the address, because that is what the app looks at.

## Feasibility and submittal checklists

- **Feasibility:** open a proposal, **Feasibility checklist > Start checklist**. Mark each item OK, Problem or Not needed and write a note. It stays with the project after the proposal is accepted.
- **Submittal:** open a project, **Submittal checklist > Start checklist**. If you record a submittal while items are open, the app asks first.
- **What you get:** General items, plus the items of the project's discipline, and only those that match its project type. Set both with **Edit** first. If you change them later, the checklist offers the items that are missing.
- **Change the lists:** **Settings > Checklists > Project checklists**. Each item has one discipline and a tick for each project type. From a project, **+ Add item** can also add it to the standard list. Projects that already started keep what they have.

- **Closeout:** use it before you mark a project Completed. The app asks if items are still open.

## Proposal letter from Word

1. In your Word file type fields where the app must write, for example `[[CLIENT_NAME]]` or `[[TOTAL_FEE]]`. The old Access fields such as `[[CRC_CLIENT_NAME]]` work too.
2. **Settings > Company > Word templates:** type a name, choose the file, **Add template**. Keep one for each kind, for example Structural and Building design. With more than one, the app asks which to use. **Download** and **Replace** change an existing one.
3. Open a proposal, **Proposal letter**, check the two dates, **Create Word letter**. The file goes to your Downloads folder. Every click makes a new copy without your changes, so upload an unfinished Word file in **Documents** to keep it.
4. In Word, search for `<<`. Those are the parts the app cannot know, such as the scope. Finish the letter and save it as PDF.
5. Upload the PDF in the proposal's **Documents**, type Proposal.

Templates are stored in the database, so backups include them. Never put your own template in this public repository.

## Project files

**Projects > Open > Documents** shows the real folders of the project. Files saved from Windows are there too.

- Open the folder where the file belongs, then **Upload here**. The window says where the files will go.
- **+ New folder** suggests today's date. You can type any name.
- **Calculations**, **Structural DWGs** and **Architectural DWGs** have a **Current** folder for the version in use. **Archive Current** copies it to a folder with the date. You keep working in Current. For another folder, make a folder named `Current` and it works the same way.
- If you upload a file that is already in Current, the app offers to archive first and then replace it. It never deletes or overwrites the only copy.
- **Move** puts a file in the right folder. People can move the files they uploaded. Managers can move all. To rename or delete a file, use Windows.
- Contract, proposal, change orders and issued invoices are on their own page, in the private Administration folder.
- For a project made before this version: **Folders > Repair folders** adds the Current folders to all open projects.
- Drawings: an archived drawing that uses a reference file from Current shows the new reference. Keep a PDF of each issued set in the dated folder.

## Your own fields on proposals and site visits

- **Settings > Company > Proposal and site visit fields.** Add a field, choose the kind of answer and, if you want, the discipline it is for. It shows on the form and works in Word with the code shown under its name.
- Renaming a field keeps its Word code, so your templates keep working.
- Removing a field keeps the answers you saved. Add it again with the same name and they come back.
- Optional built-in fields can be hidden. Client, name, address, discipline, type and fee stay, because the rest of the app needs them.
- Hiring and leaving checklists are edited the same way in **Settings > Checklists**.

## Lead source, estimated hours, site visits, lessons, renewals, closed days

- **Lead source:** on each proposal. **Proposals > Where your work comes from** shows which sources bring jobs you win.
- **Estimated hours:** enter them on the proposal. The project shows approved hours next to the estimate, and Home warns at 80%. Hours of approved scope changes are added to the estimate. For a new proposal the app shows what similar finished projects took.
- **Site visits:** in a project. Write what you saw and what to follow up. **Word report** makes a report you can finish, sign and send. Add your own report types in Settings > Company > Word templates. Keep the photos in the project's Site Pictures folder.
- **Lessons learned:** under Projects, or inside a permit. Open a permit and you see the lessons from that agency. **Add to checklist** puts one on the submittal checklist. Use only your own projects, never an employer's internal information.
- **Company renewals:** Settings > Company. Insurance, business license and filings, with a reminder on Home. Only administrators see it.
- **Office closed days:** Settings > Payroll and leave. Shown on the Time page and taken out of the workload. It does not pay holiday hours, and a vacation request across a closed day still counts that day.

## One fact, one place

- Project Name, address, discipline and type are the same fact on the proposal and on the project. Change either one and the other follows.
- The fee is separate on purpose: the proposal keeps what you offered. Use a scope change for new fees.
- Folder names keep the number and name they were created with, so links do not break.
- If you rename a client, rename it in Manager.io too. The exports match customers by name.
- Moving a project into a restricted agency asks for a written reason, the same as a proposal.

## Reading and finding things

- In Approvals and Settings, click a section title to hide or show it. The browser remembers. Only finished lists and Settings start closed; work to do is never hidden.
- Expenses show **Pending review** first, Consultants show **Active** first. Change it under **Show**.
- Text follows the size set in the browser (Ctrl and +). Every screen works with the keyboard and was checked against WCAG 2.2 AA with axe, in light and dark.

## Board and notes

- **Projects > Board:** one card per open project. Drag it or use its menu. Cards move by themselves when a permit is submitted, gets comments or is approved. Change the columns in **Settings > Projects and rates**.
- **Project > Notes:** short dated notes. The newest shows on the board card.

## Proposals: follow-up and win rate

When you issue a proposal the app sets a reminder 7 days later (you can change it). Home shows it. **Follow up** records what the client said and sets the next date. The top of the page shows open value and win rate for 12 months.

## Who can open the Administration folder

The app hides contracts and fees from staff, but Windows decides who can open the folder itself. **Settings > Company > Check who can open the Administration folder** asks Windows and tells you if it is too open and how to fix it. Do this before your first hire.
