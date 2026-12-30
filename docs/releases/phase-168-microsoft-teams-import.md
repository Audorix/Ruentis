# Phase 168: Importing from Microsoft Teams

Organization owners can bring in channels from Microsoft Teams, in the same place and with the same check, report and safe retries as
from Slack. The [guide](../teams-import.md) has the steps, [ADR-071](../ADR.md#adr-071-microsoft-teams-is-exported-by-a-script-the-company-runs) the decisions.

## In short

- Microsoft has no export of channels to download. A script does it: you run it on your own computer and sign in at Microsoft. It only reads.
- The result is one ZIP file. Upload it unchanged; the server recognizes whether it comes from Slack or Teams.
- Messages, threads, times, formatting and authors come over. Files stay in SharePoint; messages keep a link. Chats are not read.
- Only standard channels of public teams become public. Everything else is private.
- The report also names channels that the script could not read.

## Upgrading

- New column `source` in `workspace_imports`, and a longer `source_key` in `imported_channels` (migration `Phase168TeamsImport`). Make a
  backup as usual. Earlier Slack imports stay as they are.
- The texts "imported from Slack" and "imported from Microsoft Teams" differ in the mobile app only after a new build. An older app says
  "Slack" for both.

## For developers

- `source` of an import and `importedFrom` of a message can now be `teams`.
- New reason `not_exported` in `report.skipped`: a whole channel is missing.
- The error `import_not_slack_export` now means "neither Slack nor Teams". Its name stays, because clients know it.

## Known limits

- **Not tried with a real Microsoft 365 tenant yet.** The script ran in Windows PowerShell 5.1 and PowerShell 7 against a stand-in that answers
  as Microsoft's documentation describes, and its ZIP files were imported.
- Reactions and pictures inside messages are not imported.
- Reading is slow for large companies, because Microsoft limits it.
