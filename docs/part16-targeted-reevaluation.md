# Part 16 targeted owner re-evaluation — private synthetic testing only

## Candidate gate

Source candidate: `fd40f97792ecdc50f999b61cc25f161d212ed1a4`. Windows CI: https://github.com/cruzreyes2089/Engineering-Project-Managements-Software/actions/runs/46332193681. This is a proposed pinned candidate, **not authorization to execute**. Confirm that exact run completed successfully before preparation; if not, stop and select a corrected passing source revision. Earlier Windows run 46330514414 failed in test compilation because of a duplicate local variable, corrected in a49a5fea. No regression pass is inferred from a successful desktop compile.

Use a separate clean source checkout and an isolated Windows standard user or VM with no access to real data, credentials or Manager.io. Retain the existing installed schema-53 workspace untouched. Follow existing owner-led security qualification and exact-byte transfer procedures; the scan is not independent security certification. No installer, production activation, release key changes, security exclusions, elevated application execution, or live posting. No testing from a moving branch.

## Preparation (only after CI and security prerequisites)

In a clean source checkout, verify the full commit and clean git status. Run the existing owner-led scan procedure with the exact source commit:

```powershell
git rev-parse HEAD
git status --porcelain --untracked-files=all
.\tools\security\Invoke-CandidateStaticScan.ps1 -ExpectedCommit fd40f97792ecdc50f999b61cc25f161d212ed1a4
```

The scan procedure publishes to a new artifacts/win-x64 directory, checks active Defender and current signatures, matches scan start and completion, and verifies file inventory. If any detection, warning requiring review, hash change, missing event, failed command, or permission error occurs, stop. Do not disable protections or bypass warnings. Retain the private scan record and exact payload inventory. If moving the payload to an isolated test profile, reverify exact bytes and scan the destination independently, following the prior owner-led qualification procedure. Disconnect networking before the internal workflow scenarios. Only launch the verified candidate as the isolated standard user after explicit owner acceptance of private unsigned-build risk.

## Integrated application re-evaluation

Launch the verified non-installed executable with `--integrated-acceptance-new`. Verify the title says SYNTHETIC INTEGRATED ACCEPTANCE and retain the displayed 32-character session ID. Reopen only with `--integrated-acceptance-session <session-id>`. Do not use no arguments, production flags, or real records.

Use two synthetic users: an owner/authorized reviewer and a linked employee with Work.Own and required project grants. Do not expand ordinary employee permission merely to complete testing. Use fictional clients and clearly synthetic PDF evidence (not a real contract or signature).

| ID | Scenario | Expected result |
|---|---|---|
| R01 | Create a Standard synthetic company, client, and associated employee accounts. | Minimal setup; employee can enter own work but cannot access administrative review or accounting. |
| R02 | Create minimal proposal, edit fee/address, complete screening and issue. Attempt acceptance without signed PDF, then attach one reviewed synthetic signed proposal or PSA. | No project without evidence; one pending project with retained agreement. Separate start authorization. |
| R03 | Open active project and optional planning. Add phase/task if needed. | Grids remain visible and usable; tasks optional for ordinary work entry. |
| R04 | Grant employee project time access. Enter 2.5 project hours and office hours using weekly entry. Save draft, sign out/close/reopen and submit. | Exact draft retained; no duplicate submission; project and office time separate. |
| R05 | Review submitted weekly work, then classify approved project time for billing. | Review and classification distinct; work approval does not silently set billing status. |
| R06 | Record task-free project expense, return and correct it, approve and classify. | Corrected record linked to original; only eligible approved expenses enter draft invoice. |
| R07 | Configure a synthetic mileage rate, enter business miles without amount or task, review and classify. Add future rate. | Historical rate unchanged; own reimbursement details separately accessible; no actual payment. |
| R08 | Employee requests short-notice vacation; manager opens pending inbox and approves. | Automatic scheduled leave appears without duplicate employee time entry, before weekly approval. |
| R09 | Approve unpaid leave and review time-off correction/cancellation. | Record-only unpaid leave; actual work remains unchanged; cancelled or corrected allocations not duplicated. |
| R10 | Close, reopen exact session and review records. | Drafts, history and company settings persist; title identifies exact test session. |

For each scenario report PASS, FAIL or BLOCKED and briefly describe the actual result. Screenshots may be supplied privately with synthetic data only. Stop on unexpected data access, incorrect financial calculation, loss of records, unexpected external connection or security warning.

## Separate configured-layout evaluation

The integrated synthetic workspace intentionally lacks installed storage, managed backup and live accounting capabilities. Those must be evaluated in the separate approved configured-layout candidate, not treated as failures of the integrated mode. Verify editable project/admin roots, yearly numbering and preferred folder template, proposal-owned administrative folder, pre-start conflict detection, contextual folder recovery, schedule and retention, and isolated recovery. Existing installed schema 53 is not to be migrated or overwritten during this evaluation. Production schema-54 activation, prospective backup-location changes, leave balances/accrual and final security/installation qualification remain outstanding. Do not merge or release the draft PR based on this limited evaluation.
