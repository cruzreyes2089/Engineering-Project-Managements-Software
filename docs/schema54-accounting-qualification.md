# Schema 54 accounting qualification — read-only scope

Frozen candidate: d2bed7327fd35b4e4dd13b648d38d9d91ad20765. The frozen installer remains unchanged. Source changes require consolidated Windows testing and separate release qualification.

## Architecture decision

CRC Practice Manager prepares internal billing worksheets, tracks work and project costs, and reports project financial performance. Manager.io is the authoritative accounting system. Users create and issue official invoices, enter receipts and payments, and reconcile accounts in Manager.io. CRC does not transmit financial mutations to Manager.io.

The experimental native POST transport and its tests were removed from the active branch; historical implementation remains at b58ec0ecf586d87b178f987573f2e94920a93ad3. Retain historical local draft and rehearsal records and schema compatibility. Do not enable the offline posting journal in installed workspaces or present it in installed navigation.

## Installed capability boundary

Only a verified release-bound fresh schema54 workspace may access the explicitly allowed accounting connection test, local credential management, and local identity enrollment permissions, subject to normal session and role authorization. Integrated and configured acceptance fixtures retain their external-accounting hold. All other installed Accounting.* permissions remain denied by default, as do historical import permissions. The existing read-only API transport uses fixed GET routes on literal loopback. The current marker workflow remains synthetic qualification only.

## Remaining work

1. Verify installed connection setup, credential removal, marker enrollment and denied posting paths with synthetic data and automated tests. Keep the existing security and release authorization gates.
2. Qualify read-only customer and project associations with stable identity, then enable only the necessary permissions. Do not treat customer-level totals as project-specific.
3. Provide currency-aware financial retrieval and clear incomplete/stale-data reporting. Keep official balances and financial statements in Manager.io.
4. Present contract value, internal billing worksheets, confirmed externally issued invoice amounts, outstanding balance and project costs in Project billing. Distinguish worksheet estimates from accounting records; avoid double-counting project expenses and accounting expenses.
5. Verify backup and restart, staff access denial, read-only transport, user-facing workflow, and package qualification. No production data or credentials in tests; no production release authorization granted by this document.

Previous automated baseline: 3659 checks, owner reported PASS at 71c109fd119b5201ae89f34043c69915426d0b4a. The current architecture change is not yet tested.
