# The Mex Pipe (formerly CRC Practice Manager) - standing decisions (read first)

Internal practice-management app for CRC Engineering: Flask + SQLite LAN server, browser UI, Windows build via GitHub Actions. Replaces a split Access database (FE_V2_PRODUCTION + BE). Must run on any Windows PC; other companies may use it, so keep it configurable and friendly.

## Rules from the owner
- Accounting is Manager.io (Server Edition). Build NO invoices, payments, A/R, billing or financial reports. Read-only link to Manager is allowed.
- No fee phases, Gantt charts or setup wizard. The board columns (Projects.Stage) only show where work stands. Keep it simple and intuitive. Planning is only: project due date, planned hours per person per week, workload view (approved December 23, 2026).
- Pay and billing rates are dated (EmployeeRates). Always read a rate through people.rate_sql with the day worked, never from Employees directly.
- Mileage is dated too: use mileage_rate(day driven).
- A restricted agency (Settings.RestrictedAgencies) always needs a written reason, even when the conflict screen is off. Never put a real agency name in the code: this repository is public.
- Typed hours on the Time page must never be lost: any re-render has to go through keep()/TSAVE.
- HR holds dates only (checklists, training, emergency contact). Never store Social Security numbers, medical information or ID copies.
- Proposals hold data only (client, address, Fixed or T&M fee). The app fills the owner's Word template with that data (crc/letters.py); scope and terms are written in Word, never in the app. The final PDF is uploaded to Documents.
- Word templates live in the database (LetterTemplates). Never commit the owner's template, name, license or address: this repository is public.
- Change orders: scope and approval side only.
- Project files (crc/files.py, files.js): the disk is the truth, ProjectDocuments only adds who and which revision. Calculations and both DWG folders work in `Current`; older versions are dated copies (copy, never rename). The app never deletes or overwrites the only copy. Never preselect a document type.
- The firm adds its own fields (CustomFields/CustomValues in crc/firm.py) only on proposals and site visits, the two forms that fill Word letters. A renamed field keeps its Code; a removed field keeps its answers. Only the fields in OPTIONAL may be hidden.
- Lists in Settings are edited item by item (Add, Edit, Remove), never as text with symbols.
- Office closed days are information and workload only; no paid holiday hours without a written policy. Site visit photos stay in the project folder. Lessons learned are only from the firm's own projects. Standard task lists: only after the first hire.
- Clock in/out is a per-employee option; weekly time report is the default; non-exempt staff are forced to clock.
- Staff see all projects by default; a Restricted switch limits a project.
- Numbers: proposals `PYY-NNNN`; projects `YY-NNNN` assigned at acceptance (no gaps); proposal folder is Administration only.
- Conflict screen is a configurable checklist; admins can turn it off (Settings.RequireConflict).
- Do not just agree with the owner. Challenge ideas, stay on task, no going in circles. Responses: concise, bullets/tables, no pleasantries.
- App name is The Mex Pipe (final). It is a setting (Settings.AppName). Keep internal names (crc-server.exe, C:\CRC-App, C:\ProgramData\CRC, Windows task name): "Go back to previous version" depends on them.
- Built-in roles can be changed and reset, except Administrator; an edited role is marked RoleEdited:<name> in Settings and start-up repairs must skip it. Custom roles are made from the plain-language list in crc/extras.py CAPS. No custom role may manage logins, roles or settings.
- Consultants (outside firms): list, insurance dates and agreed fee per project only. Their bills belong in Manager.io.
- Every project can have a discipline (Structural, Architectural, both, Other). No drawing issue log, no Access import, no clear-test-data tool.
- Proposal and project share Project Name, address, discipline, type and estimated hours (LINKED in app.py): both sides always change together. Fees never sync. A new shared or copied field needs a line in tests/test_links.py.
- Checklist items (Settings.CheckItems) have one discipline and the project types they apply to (none = all). Kinds: Submittal and Closeout (project), Feasibility (proposal, then its project).
- Accessibility: text in rem (never under 13px), contrast AA, every control labelled, real headings, keyboard works. Run axe on changed screens, light and dark.
- Lists that grow start filtered to what needs work; only finished lists (FOLDSHUT in office.js) and Settings pages with several sections can fold. Never fold work to do.
- Develop with Claude Code as commits on the repo.

## Security (keep in force)
- HTTPS only with a private CA; only ca.crt goes to client PCs. Never share ca.key / server.key.
- Never ask for or accept passwords or the Manager token in chat. If one is exposed, rotate it.
- Business dates always come from business_today(), never from utcnow(). Numbers a person typed go through crc.number (it replaces float() in every module): no nan, no infinity.
- Unexpected errors: errors.log next to the database, never with what was typed. Restore must keep every stored path right (restore.move_paths): a new column that holds a full path is added there.
- Backups (cli.copy_files): skip and report a locked file, but stop on any other error. Never report a backup as good when a main folder is missing, and never leave an unencrypted copy.
- Server-side permission check on every request; 12+ char passwords; lockout; encrypted backups.
- Do not install unvetted third-party tools or skills.

## Workflow
- Source in crc-lan-server/. Work on branch `development/lan-server`; never touch `main`.
- Run `python -m pytest -q tests` before every push (all must pass).
- Push, wait for the Actions Windows build, report the run URL.
- Host update: unzip the build into a NEW folder, run windows\Install or update.bat, press Reload now in open pages.
- See README.md and GAP_MAP.md for features and open gaps.
