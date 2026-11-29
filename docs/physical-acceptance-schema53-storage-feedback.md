# Schema-53 physical acceptance — storage usability corrections

Installed exact source 6d5781842fab6b0219fda14421104ed44d8ddd74. Owner and recipient qualification succeeded; user reported installer exit 0 and supplied screenshots of native startup, Standard policy/schema 53, dashboard and active automatic backup. Current test installation remains unchanged.

## Consolidate before final internal-use release

1. New companies: preselect automatic engineering folder provisioning and annual organization. Keep an explicit opt-out and authorized-start gate. Do not override existing company preferences.
2. Initial workspace setup: prompt for project, administration and backup roots together; default automatic administrative folder provisioning when configured. Allow safe creation of a new empty protected directory via existing WorkspaceConfidentiality helper; never silently alter existing ACLs. Use exact chosen root, avoid repeated appended default directory names. The reported engineering root contains repeated 'CRC Practice Manager Projects' components; cause not yet confirmed.
3. Company & backups: show current backup location, permit administrator-approved prospective change to a separate supported protected local root; retain historical recovery paths and receipts, no automatic movement/deletion. Handle unavailable original destinations and maintain retention/restore integrity. Do not casually modify fixed workspace identity roots; new preference binding must be audited and verified. External project/admin documents remain outside database backups.
4. Administrative root save currently rejects ordinary inherited-permission folders; screenshot shows generic 'Administrative storage must be separate from engineering projects and have restricted permissions.' Code requires an existing explicitly protected empty nonoverlapping root. Improve UI with specific error and safe new-folder creation, not relaxed confidentiality. Root ACL is likely but not proven cause of screenshot refusal.

Batch fixes after the remaining workflow acceptance tests, not another installer build now. These are business usability defects, not new commercial release infrastructure. No actual company records or production accounting access authorized.
