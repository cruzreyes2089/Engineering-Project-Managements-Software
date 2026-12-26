# Go-live checklist

For a PC that held a practice copy and now becomes the real server, with a new empty company and a new Manager.io business. About 90 minutes. Do the parts in order and tick each step.

**Three rules**
- Enter no test records in the real system. Numbers have no gaps, so a test project stays forever.
- Type passwords only on the screens that ask for them. Never in a chat or an email.
- `ca.key`, `server.key` and the backup passphrase never leave the server PC, except the passphrase written on paper.

---

## Part A. Prepare (10 min)

- [ ] 1. Choose the start date. Projects are numbered by year: a start in January gives the first project number of the new year.
- [ ] 2. Correct your Word proposal template and save it. Read it once as if you were the client.
- [ ] 3. Copy to a USB drive: the newest program ZIP, the Word template, and the Manager Server ZIP.
- [ ] 4. On the **test** PC: **Settings > Company > Names**, change the app name to `TEST The Mex Pipe`. Nobody will confuse the two.

## Part B. Remove the practice copy from the new server (5 min)

- [ ] 1. Close the black program window.
- [ ] 2. In File Explorer type `C:\ProgramData` in the address bar and press Enter. Rename the folder `CRC` to `CRC-old-practice`. If Windows says it is in use, restart the PC, close the black window and try again.
- [ ] 3. Delete the folder where you restored the practice files, for example `C:\Restore Test`.
- [ ] 4. Press Start, type `certlm.msc`, open it. Go to **Trusted Root Certification Authorities > Certificates**. Delete the entry whose name ends in `Practice Manager Private CA`. The new company gets its own.

## Part C. Install and create the company (15 min)

- [ ] 1. Unzip the program into a new folder and double-click `crc-server.exe`.
- [ ] 2. Type **1** for a new company and answer the questions:
  - **Company name:** the exact legal name, as it must appear on letters.
  - **Owner user name:** your own name, not "admin". The activity log shows who did what.
  - **Temporary password:** 12 or more characters. Nothing shows while you type.
  - **Folder for files:** `C:\CRC Engineering`, or a folder on a second drive. Not inside Documents, Desktop or OneDrive.
  - **Other names:** leave blank.
- [ ] 3. Press Enter to start. When the sign-in page opens, close the black window.
- [ ] 4. Open the `windows` folder and double-click **Install or update.bat**. Answer Yes. Wait for the green **Done**.
- [ ] 5. In `C:\ProgramData\CRC\certs`, double-click `ca.crt`, then **Install Certificate > Local Machine > Place all certificates in the following store > Trusted Root Certification Authorities > Finish**. Close and reopen Chrome.
- [ ] 6. Open `https://localhost:8750`, sign in and choose your real password.

## Part D. Share the project folder (10 min)

- [ ] 1. **Windows Settings > Network & internet**, click the connection, choose **Private network**.
- [ ] 2. **Advanced network settings > Advanced sharing settings**: under Private networks turn on **File and printer sharing**.
- [ ] 3. Right-click `C:\CRC Engineering\Projects` > **Properties > Sharing > Advanced Sharing**. Tick **Share this folder**, name it `Projects`.
- [ ] 4. Press **Permissions**. Remove **Everyone**. Add only the Windows users who work on projects, with **Change**.
- [ ] 5. Do **not** share `Administration` (contracts and fees) while you work alone.
- [ ] 6. In the app: **Settings > Company > Shared folder addresses**. Projects: `\\SERVERNAME\Projects` with the name of this PC (Windows Settings > System > About > Device name). Leave Administration empty. Save.
- [ ] 7. On the same page press **Check who can open the Administration folder**. It must not say that anyone can open it.
- [ ] 8. Run **Install or update.bat** once more. It must say **Open in Windows is ready on this PC**.

## Part E. Settings in the app (20 min)

| Page | Fill in |
|---|---|
| Settings > Company | Names, Word template (upload it), company renewals, your own fields |
| Settings > Projects and rates | Restricted agencies **first**, conflict checklist, default hourly rate, mileage rate, board columns |
| Settings > Checklists | Read the lists once, remove what you do not use |
| Settings > Payroll and leave | Pay period start, overtime rule, vacation and sick rules, office closed days |
| Staff (in the top menu, not in Settings) | Your own record: license and expiration date, cost rate and billing rate |

- [ ] 1. All pages filled in.
- [ ] 2. A **second administrator login** with a different password, kept in a safe place. If you lose yours, this is the way back in.

## Part F. Manager.io (15 min)

- [ ] 1. Unzip Manager Server into `C:\Manager`.
- [ ] 2. In the program's `windows` folder double-click **Setup Manager auto-start.bat**. Answer Yes.
- [ ] 3. Open `http://localhost:5000`. Under **Users**, set a password for the administrator now.
- [ ] 4. **Businesses > Add Business > Create New Business**.
- [ ] 5. In the business: **Settings > Access Tokens > New**. Copy the secret.
- [ ] 6. In the app: **Settings > Accounting and backups > Manager.io link**. Address `http://localhost:5000/api2`, paste the token, **Save**, **Test connection**.
- [ ] 7. **Finance export** on the same page: the name of your income account, exactly as in Manager.io.

## Part G. Backups (10 min)

- [ ] 1. **Settings > Accounting and backups > Backups.** Folder on another drive, second copy on another PC, **Keep** 30.
- [ ] 2. A **new** passphrase of 12 or more characters. Write it on paper and keep it away from the office PC.
- [ ] 3. **Save**, then **Back up now**. It must show today's date and time, without red text.
- [ ] 4. **Manager.io is not in this backup.** Once a week open the business in Manager.io, press **Backup** and save the file next to the others.
- [ ] 5. Once a week copy the newest backups to a USB drive that you unplug.

## Part H. Other PCs (5 min each)

- [ ] 1. Copy only `ca.crt` and the `windows` folder to a USB drive. Install `ca.crt` as in Part C, step 5. It is a new certificate: the one from the test does not work here.
- [ ] 2. Open `https://SERVERNAME:8750` and sign in. There must be no security warning.
- [ ] 3. Double-click **Set up Open in Windows.bat** and type `\\SERVERNAME\Projects`.

## Part I. Last check (5 min)

- [ ] 1. Turn on BitLocker or Device encryption for the server's drive. Save the recovery key somewhere else.
- [ ] 2. Restart the server. Without starting anything, the app and Manager.io open.
- [ ] 3. **Home** shows no backup warning.
- [ ] 4. When everything works for a week, delete `C:\ProgramData\CRC-old-practice`. It still holds keys and test data.

**You are live. Enter your first real client.**
