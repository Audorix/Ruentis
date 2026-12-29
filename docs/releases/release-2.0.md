# Ruentis 2.0

The text for the GitHub release `v2.0.0`.

---

The first version under the name **Ruentis**. Until 1.2.1 the product was called Knock Twice.

**Coming from 1.2.1?** Read [Upgrade to 2.0](https://github.com/Audorix/Ruentis/blob/v2.0.0/docs/upgrade-to-2.0.md) and make a
backup first. The upgrade changes the database, and the backup is the only way back.

## New

- **Company documents:** link files from OneDrive, SharePoint and Google Drive, or keep documents on your company drive (pilot).
- **Customer support:** support cases in two languages, Zendesk tickets, service accounts and webhooks.
- **Translation and speech to text** with an AI provider your organization chooses. Both are off until an owner switches them on.
- **Partner rooms** for clients and suppliers. Guests can only be invited there.
- **Your messages:** import from Slack, export of conversations, an archive, saved searches, voice notes, and 30 days to
  restore a deleted message.
- **Reporting and blocking** of messages and people.
- **A new administration**, and a Docker quick start where you choose the database.
- **A mobile app** for Android and iOS. It is in the source code and not in the app stores yet.

## Good to know

- The images are now `audorix/ruentis-api` and `audorix/ruentis-web`. Every 2.x version is also published under the old names.
- The old technical names work in every 2.x version and end with 3.0.
- The license is MIT with one added condition: a small copyright notice stays visible.
- This version fixes packages with known vulnerabilities. Servers without Docker need the ASP.NET Core 10.0.16 runtime.

All changes: [CHANGELOG](https://github.com/Audorix/Ruentis/blob/v2.0.0/CHANGELOG.md#200---2026-12-29)
