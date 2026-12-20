# CRC Practice Manager - first-version QA/QC checklist

Purpose: decide with evidence whether this build is a good first version (v0.9 release candidate).
Rule: every item is PASS / FAIL with a date and initials. Anything FAIL is fixed or accepted in writing before go-live.

## A. Already automated (re-run on every build)
- [ ] `python -m pytest -q tests` all pass (54 at last count)
- [ ] GitHub Actions Windows build green, PowerShell scripts parse
- [ ] Browser smoke scripts: sign-in, clients, proposals, expenses, time, reports, settings, finance export

## B. Not automated - must be done on real Windows PCs
### B1. Install and network
- [ ] Clean install on the host from the zip (not over an old copy); first sign-in forces a new password
- [ ] `ca.crt` installed on a second PC; Chrome shows the lock with no warning at https://<host>:8750
- [ ] Third PC (different user) can sign in; two users working at the same time
- [ ] Host IP changes (DHCP): app still reachable by computer name
- [ ] Host restart: server starts again and data is intact
- [ ] Windows Firewall rule survives a restart; Manager rule and startup task survive a restart

### B2. Backup and restore (the most important drill)
- [ ] Set backup folder on another drive/PC and passphrase; run a backup; backup file appears
- [ ] Write the passphrase down; confirm a second person can find it
- [ ] Restore onto a clean PC (or clean folder) with `crc-server.exe restore`; log in; projects, documents and users are all there
- [ ] Corrupt a copy of a backup: restore refuses it

### B3. Workflow end to end (use realistic fake data)
- [ ] Client + 2 contacts -> proposal (Fixed) -> conflict screen -> issue -> accept -> project created, folders created
- [ ] Same with T&M and NTE; NTE cap warning at 80 % and 100 %
- [ ] Proposal expires; Reopen; Reject needs a reason; Close
- [ ] Authorize work; project cancel (before and after authorization)
- [ ] Employee: week entry, add project, add activity, Clear row, Save, Submit
- [ ] Manager: approve, return with reason, reopen an approved week
- [ ] Clock in/out employee (non-exempt): forgot clock-out -> flag appears in payroll
- [ ] Time off: request, approve, balance changes
- [ ] Expenses: add, edit, delete, mileage, mark reviewed, remove review
- [ ] Task assigned: appears on employee Home; Complete works
- [ ] Scope change + approval; QA/QC review on a project
- [ ] Documents upload and folder buttons open the right folder on a client PC

### B4. Money and reports (check by hand with a calculator)
- [ ] Payroll report totals equal approved hours for a sample employee
- [ ] California overtime example: 10 h day, 12 h+ day, 7th day, 45-hour week (compare to your payroll provider)
- [ ] Project summary: labor cost = hours x cost rate; budget % and margin correct for Fixed, T&M, NTE
- [ ] Finance export ZIP: opens in Excel; totals agree with screens; second export does not repeat items
- [ ] Manager link: invoices match Manager for 2 projects

### B5. Security
- [ ] Employee (Staff role) cannot see Staff/Settings, others' expenses, financial columns, restricted projects
- [ ] Direct URL test: Staff role calling an admin API returns 403 (try `/api/audit`, `/api/backup`)
- [ ] Failed sign-ins lock the account; password rules enforced
- [ ] `ca.key` and `server.key` are not on any client PC or in any backup shared outside the firm
- [ ] Deactivated user cannot sign in; active session ends
- [ ] Antivirus does not quarantine crc-server.exe (add exclusion if needed)
- [ ] Optional: independent review of the code and a vulnerability scan by someone other than the author

### B6. Usability (watch two employees, no help from you)
- [ ] They can enter a week of time and submit in under 5 minutes
- [ ] They can find an expense, fix a mistake, find their task
- [ ] Write down every place they hesitate

## C. Decisions to record
- [ ] Overtime rule (California / Federal) confirmed with payroll provider
- [ ] Pay period anchor date correct
- [ ] Cost rates entered for every employee
- [ ] Who is the backup administrator

## D. Go / no-go
- Go-live only when: section B2 all PASS, B4 all PASS, B5 all PASS, and no open FAIL in B3.
- Known gaps accepted: see GAP_MAP.md.
