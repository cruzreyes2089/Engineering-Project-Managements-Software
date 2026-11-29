# CRC Practice Manager — user guide (pre-release draft)

CRC Practice Manager is free open-source practice management software intended for engineering, architecture and related professional services firms. No executable is currently approved for public release. This guide describes the intended qualified release and existing user-facing workflows, not instructions to run unsigned development builds.

## Before installing

The initial target is Windows 11 x64. No shared-network database or multi-PC concurrent-use claim is made. Confirm supported OS and storage requirements in the final release notes. Download only from the official project release page after publication. Check the exact release checksum and the expected publisher shown in release documentation; stop if Windows or antivirus warns. Do not disable protection, install a trust certificate, or download from unofficial mirrors. The original held archive is not a supported installation.

## First use

1. Install under your ordinary Windows user account using the approved installer. No developer tools are intended to be required.
2. Open CRC Practice Manager and select Set up your practice. Enter your own firm name, client number prefix, administrator username, and unique password (14–256 characters). Retain credentials securely; do not share the administrator account.
3. Sign in. Create clients and contacts under Clients & contacts. Use Projects & proposals to record proposals, approvals and project authorization. Do not start work before the required agreement and conflict review.
4. Use My work and My time & expenses to record assignments, actual time and expenses. Authorized reviewers approve factual entries separately from billing classification. Use Invoice drafts for preparation, not a claim of issued invoices or recognized revenue.
5. Review Reports with the relevant permission. Company & backups is for authorized administration and recovery. Optional accounting connection requires separate configuration and qualification; continue using your authoritative accounting system for unqualified operations.

This sequence must be verified on an actual approved installer. Some setup details (branding, production storage, firm metadata editing and legal templates) are still incomplete. The project does not provide legal, accounting or engineering professional advice. Final release notes must state any remaining limitations.

## Protecting your records

Keep your unique password private, keep Windows and antivirus current, and restrict operating-system access to business files. Do not put a live workspace on a shared drive or synchronized folder unless a supported configuration is explicitly qualified. Use the application recovery copy workflow, record its verification result and maintain a separate protected backup. Restore to a separate file or qualified recovery workspace first; never overwrite the active database or reopen a newer schema with older software. A copy stored on the same disk is not disaster recovery. Uninstall must retain business data; qualify this before relying on it. Do not delete data folders manually to troubleshoot.

## Updates and support

Manually obtain an approved update from the official release page; close the app, verify publisher and hashes and retain a verified recovery copy. Do not run an update after a warning. Report normal usability defects with synthetic reproduction steps, version and non-sensitive error details. For security issues use the private channel in SECURITY.md; do not upload databases, client files, credentials, raw financial responses or private logs. A public support or response-time guarantee has not been established.

## Licensing

The application is under Apache-2.0; third-party components have their own license terms. Optional third-party accounting products are independent and may have separate costs. The final release must include the actual license and notice bundle. No paid license activation is planned. This document is not a release authorization or warranty.
