# CRC Practice Manager - central LAN server

## Quick start on Windows (no Python needed)
1. Get `CRC-Practice-Manager-Windows.zip` (built by the GitHub Actions workflow `Build Windows program`, or run `build_windows.ps1` on any Windows PC with Python).
2. Unzip on the SERVER computer, double-click `crc-server.exe`. First run asks a few questions (company, owner login, files folder) and creates the company, folders and HTTPS certificates. Run once as Administrator (or later `crc-server.exe integrate`) to add the LAN-only firewall rule and start-at-boot.
3. Copy `ca.crt` (path shown at the end of setup) to each employee PC and install it as a Trusted Root Certification Authority. Turn on BitLocker.
4. Employees open `https://SERVERNAME:8750` in any browser. Nothing else to install.
The sections below are the manual/developer route.


One host computer runs the server and owns the only database. Employees use a browser at `http://HOST:8750`.
No database or numbering exists on employee PCs. Company creation is possible only on the host (`crc init`).

## Host setup (Windows 11, one time)
1. Install Python 3.12+ from python.org. Then in this folder: `pip install -r requirements.txt`
2. Pick a server-LOCAL data folder (not a share, not OneDrive): `D:\CRC-Data`. Pick the shared files root, e.g. `D:\CRC Engineering`.
3. Create the company once: `python -m crc.cli init --data D:\CRC-Data --company "CRC Engineering" --root "D:\CRC Engineering" --admin owner`
   (creates `Projects\` and `Administration\`; adopts any existing `YY-NNNN` folders so numbers are never reused.)
4. Share `D:\CRC Engineering\Projects` (employees: Modify). Share `Administration` only with managers (see `windows\setup-host.ps1`, run as Administrator; it also opens the firewall for the LAN only).
5. Create the HTTPS certificates (names/IPs staff will type): `python -m crc.cli make-cert --out D:\CRC-Data\certs --host crc-server --host 192.168.1.10`
   Install `D:\CRC-Data\certs\ca.crt` once on every workstation (double-click > Install > Local Machine > Trusted Root Certification Authorities). Never share `ca.key` or `server.key`.
6. Turn on BitLocker for the host drive (Windows Settings > Privacy & security > Device encryption / BitLocker). The app does not encrypt the database file itself.
7. Check: `python -m crc.cli security-check --data D:\CRC-Data --certs D:\CRC-Data\certs` (run as Administrator so BitLocker can be checked).
8. Start: `windows\run-server.bat` (serves https://HOST:8750; it refuses to start without TLS unless you pass `--insecure-dev`).
9. Owner signs in, changes the temporary password, creates employees (Staff tab). Each gets a one-time temporary password and must change it.
10. Employees open `https://HOSTNAME:8750` in a browser. Nothing to install.

Folders are created by the server; employees open them through the shared UNC path (e.g. `\\HOST\Projects\2026\26-0001 - ...`). File access is enforced by Windows share/NTFS permissions; the app enforces who may see project/folder records. Confirm NTFS ACLs on `Administration` yourself.

## Open-folder buttons (each workstation, once, no admin needed)
In the app: Staff tab > Shared folder addresses (e.g. `\\HOST\CRC Projects`, `\\HOST\CRC Administration`). Then on each PC run in PowerShell:
`windows\install-folder-links.ps1 -Shares '\\HOST\CRC Projects','\\HOST\CRC Administration'`
"Open folder" then opens Explorer. The helper only opens existing folders under those shares, never files or programs. Without it, use "Copy path".

## Backup / restore check
`python -m crc.cli backup --data D:\CRC-Data --dest E:\CRC-Backups` asks for a passphrase (12+ chars; set `CRC_BACKUP_PASSPHRASE` for scheduled runs). Result is one AES-256-GCM encrypted `.crcbak` (DB snapshot + Projects/Administration + hashes). A lost passphrase cannot be recovered.
`python -m crc.cli verify-backup E:\CRC-Backups\backup-YYYYMMDD-HHMMSS.crcbak --workdir E:\restore-test` decrypts into an isolated folder and checks integrity and hashes in isolation (never touches live data).
Schedule the backup with Windows Task Scheduler. Copy backups off the host.

## Tests
`pip install pytest` then `python -m pytest tests` (27 tests: concurrency, numbering, idempotency, permissions, year boundary, folders, backup, real HTTP).

## Security
- **In transit:** HTTPS only (TLS 1.2+, private CA you install once). The server will not start without it.
- **At rest:** BitLocker on the host drive protects the database and files. Backups are separately AES-256-GCM encrypted. (The SQLite file itself is not app-encrypted; without BitLocker anyone with the disk can read it.)
- **Accounts:** scrypt password hashes, 12-character minimum, forced change of temporary passwords, lockout after 5 failures (15 min), 30-minute idle timeout, sessions revoked when a user is deactivated or reset, roles re-checked from the database on every request.
- **Browser:** strict Content-Security-Policy (no inline scripts), no framing, no sniffing, no caching of API data, HSTS.
- **Files:** executable/script uploads blocked, no overwrite, SHA-256 recorded and re-checked on download, path containment enforced; Administration documents are checked server-side per role.
- **Do not** expose the server to the internet or port-forward it. For remote work use a VPN.
- **Not covered:** Windows share/NTFS permissions (configure with `windows\setup-host.ps1` and verify), malware on workstations, an independent security review. This has not been penetration-tested.


## Importing your existing Access data (clients, contacts, projects)
In Access, export each table: External Data > Export > Text File > Delimited, tick "Include field names on first row".
On the host (dry run first; nothing is written without `--apply`):

    crc-server.exe import-legacy --clients Clients.csv --contacts Contacts.csv --projects Projects.csv
    crc-server.exe import-legacy --clients Clients.csv --contacts Contacts.csv --projects Projects.csv --apply

Project numbers must look like `YY-NNNN`. Imported numbers are never reused (the yearly counter moves past them). Re-running is safe.

## Updating the host
Download the new `CRC-Practice-Manager-Windows.zip`, then run `update-host.ps1 -Zip <zip>` as Administrator from the program folder.
It stops the server, makes an encrypted backup, keeps the old program as `<folder>.previous`, installs the new one and checks it starts.
If the check fails it restores the old program automatically. The data folder is never replaced.

## Mileage, project parties, workload
Expenses > Record mileage (miles x the company rate; an administrator sets the rate under the settings API). Projects > Parties records client, owner, designer, contractor with a contact. Reports > Workload shows hours per employee for the last four weeks.

## Manager.io link (read-only)
Manager Server stays your accounting system; this app only reads from it and never writes to it.
1. In Manager: Settings > Access Tokens > New. Keep the secret.
2. In this app (as an administrator): Staff > Manager.io link. Enter the address (for example `http://localhost:5000/api2`) and the token, Save, then Test connection.
3. In Manager, set each invoice's **Project** to the CRC project number (for example `26-0001`), or put the number in the invoice **Description**.
4. Projects > Accounting shows invoiced, paid and balance due. Reports lists Manager invoices that match no project.
The token is stored on the server only (use BitLocker on the host) and is never sent back to a browser.


## Adding an employee PC (one script)
On the host, make one Windows account for file access (`net user crcfiles * /add`) and give it **Modify** on the Projects folder.
Copy the program's `windows` folder and the host's `ca.crt` to a USB stick (keep `ca.crt` one folder above `windows`, or next to the script). On each PC, right-click `windows\setup-client.ps1` > Run with PowerShell and run, for example:

    .\setup-client.ps1 -Server DESKTOP-IG33BJ2 -Share '\\DESKTOP-IG33BJ2\Projects'

It installs the certificate, saves the share login in Credential Manager and enables the Open folder buttons. Then open `https://DESKTOP-IG33BJ2:8750`.


## Clients, contacts and conflict screen
- Clients: **Edit** changes company, name, contact details, address, status, notes. **Contacts** lists, adds, edits, removes people and sets the primary contact (a contact on an active project cannot be removed).
- Proposals: **Conflict** opens a checklist (default 4 statements, editable by an administrator on the Staff screen). All boxes must be ticked to clear; HOLD needs a note. The result, who and when are stored. Editing client, title, address, owner or designer after clearance resets it to re-screen.
- All questions use in-page boxes (no browser pop-ups).


## Automatic backups
Staff > Backups (administrators): set a backup folder on **another drive or PC**, an optional second copy, how many to keep, the hour, and a passphrase (12+ characters, cannot be recovered - write it down). The host then makes an encrypted backup every night (catches up if the PC was off) containing the database, all project files, and the certificates/config. **Back up now** runs one immediately. Home shows a red warning to administrators when no backup is set up or the last good one is 2+ days old.
Restore: install the program on the new PC, then `crc-server.exe verify-backup <file.crcbak> --workdir <empty folder>`; copy `crc.db` to `C:\ProgramData\CRC\data`, the `certs` folder and `config.json` to `C:\ProgramData\CRC`, and the Projects/Administration folders back to their paths.


## Rules brought over from the Access system
- **Fee types:** Fixed, T&M, and Not-to-exceed (hourly with a cap; the Projects list shows how much of the cap the logged hours use at the project rate and flags 80% / 100%).
- **Proposals:** rejecting needs a reason. Issuing sets a *Valid until* date (default 30 days, editable). When the date passes, an issued proposal becomes **Expired** automatically (audited); it can be re-issued with a new date. An administrator can **Close** a draft, issued or expired proposal with a reason (not an accepted one).
- **Time:** an approved week can be **reopened** (Approvals > Approved weeks) with a reason; it returns to the employee as a draft to correct and resubmit. Audited.
- **Storage:** the Production and Administration folders must be different and not inside one another (checked at setup).


## Moving the host to a new computer (or recovering after a crash)
Needs the latest `.crcbak` file and its passphrase.
1. Install: unzip the program to `C:\CRC-App` on the new PC. Do **not** run the setup wizard.
2. Restore (Command Prompt in that folder):
   `crc-server.exe restore "E:\CRC-Backups\backup-YYYYMMDD-HHMMSS.crcbak" --root "C:\CRC Engineering"`
   It asks for the passphrase, verifies the backup, puts the database, certificates, config and all project files in place, and prints what to do next. It refuses to overwrite an existing setup or non-empty folders.
3. If it prints a note that the computer name is new: `crc-server.exe reissue-cert` (add `--host OTHERNAME` for extra names). The **same CA** is kept, so PCs that already installed `ca.crt` keep working. Restart the server afterwards.
4. Windows parts (not in the backup): as Administrator run `crc-server.exe integrate` (firewall + start-at-boot as SYSTEM), create the `crcfiles` account, and share the Projects and Administration folders again (see the share steps above).
5. Start the server, sign in, then: Staff > Shared folder addresses (if the name changed), Staff > Backups (re-enter the passphrase; it is never stored in the backup), Staff > Manager.io link (check).
6. Employee PCs: nothing if the computer name is unchanged. If it changed, run `windows\setup-client.ps1 -Server NEWNAME` once on each PC to refresh the folder links.


## Added in the latest batch
- **Tasks (optional):** Projects > Tasks. Assigned tasks appear on the employee's Home with a Complete button.
- **Attendance** tab shows only when at least one active employee is non-exempt or on Clock.
- **Overtime (non-exempt only)** in the payroll report: Staff > Payroll and leave rules (California default, Federal, or none). Hours report only; verify with payroll. Alternative workweek schedules are not handled.
- **Home reminders:** missing timesheets (approvers see who; employees see their own) and leave balances (vacation/sick; company default or per employee in Staff > Edit).
- **Settings** tab (administrators): company rules, payroll and leave, Manager link and backups, activity log. **Staff** tab: people and logins. Employee cost rate: Staff > Edit.
- **Activity log** (Settings), **global search** (header box), **CSV export** for Projects and Expenses.
- **Profitability** (Projects > Accounting): management estimate = approved hours x cost rate + expenses vs Manager invoiced; not accounting.
- **Manager auto-start:** double-click `windows/Setup Manager auto-start.bat` (asks for Administrator rights, finds ManagerServer.exe itself, creates the startup task and firewall rule). Re-run it if the rule disappears.
- **Expenses:** the owner (or an expense administrator) can edit or delete an expense until it is reviewed; deletes are logged. An administrator can remove a review to unlock it. Mileage: delete and re-enter.
- **Proposals:** administrators can **Reopen** a Rejected, Closed or Expired proposal as a Draft (reason required; re-screen conflicts, then issue again).
- **Cancelling a project:** Projects > Status > Cancelled (reason required). Works before or after authorization. Hours and expenses stay on record; new time is blocked. The accepted proposal stays as history.
- **Pay-period flags** (Reports > payroll): for clock in/out staff, missing clock-out, corrected punches, and clocked vs entered time differing by more than 0.25 h. Flagged rows are "Not final".
- **Finance export** (Reports, needs expense-admin and time-report rights): one ZIP with payroll hours for a pay period plus every reviewed expense and mileage item not exported before. Exported expenses are locked; exported weeks cannot be reopened; every batch is kept for re-download. Home shows what is waiting. Finance enters the data into Manager.io; this app does no accounting.
- **HSTS** is now off by default (Settings > Company > Browser security) so Manager on the same computer name works. Turning it off makes browsers forget it.
