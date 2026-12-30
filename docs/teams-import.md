# Moving from Microsoft Teams

Organization owners can bring in the channels of Microsoft Teams with their messages, threads and dates.

Microsoft has no download for this, unlike Slack. So you run a small PowerShell script on your own computer. You sign in at Microsoft,
the script reads the channels, and it writes one ZIP file. Ruentis never gets access to your Microsoft account.

**The script has not been tried with a real Microsoft 365 tenant yet.** Start with one small team.

## 1. Make the ZIP file

You need a computer with PowerShell: Windows has it, and [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell)
also runs on Mac and Linux.

1. In Ruentis, open the organization → **Settings** → **Import from Slack or Microsoft Teams** and select **Download the script for Teams**.
2. Open PowerShell in the folder with the script and prepare it once:

   ```powershell
   Install-Module Microsoft.Graph.Authentication -Scope CurrentUser
   Unblock-File .\export-teams.ps1
   ```

3. Run it. Without `-Team` it reads every team it can:

   ```powershell
   .\export-teams.ps1 -Team "Sales", "Support"
   ```

4. Sign in at Microsoft in the window that opens. The first time, a Microsoft 365 administrator has to agree that the script may read
   teams, channels, members and channel messages. It asks for no right to change anything.

The result is `teams-export.zip`. The script says at the end which channels it could not read. Microsoft limits how fast messages can be
read, so a large company needs hours. If it stops, run it again in the same folder: complete channels are not read again.
Delete the folder `teams-export` first if you want their newest messages.

**Both the folder and the ZIP file hold your company's messages. Delete them after the import.**

### Which teams it can read

- **Signed in as a person:** the teams that person is a member of, and only the private and shared channels they are in.
- **All teams:** an administrator registers an app in Microsoft Entra ID with a certificate and gives it these *application* permissions:
  `Team.ReadBasic.All`, `TeamSettings.Read.All`, `Channel.ReadBasic.All`, `ChannelMessage.Read.All`, `TeamMember.Read.All` and
  `ChannelMember.Read.All`. Connect with it before running the script, and remove the app afterwards:

  ```powershell
  Connect-MgGraph -ClientId <app> -TenantId <tenant> -CertificateThumbprint <thumbprint>
  .\export-teams.ps1
  Disconnect-MgGraph
  ```

Microsoft requires that the people whose messages are exported this way have an active Teams licence, so export before you cancel the licences.
See [Microsoft's page about exporting Teams content](https://learn.microsoft.com/microsoftteams/export-teams-content).

## 2. Import it

Invite your people first: authors are matched by their confirmed email address when the import runs.

Then upload the ZIP file on the same page. It is only checked, and you see what would be imported and what not. Choose the channels and the
workspace, and start. This works like the [Slack import](releases/phase-80-slack-import.md): existing channels never change, nothing is
imported twice, nobody gets notifications, and an import that stopped continues where it was.

## What comes over

| In Teams | Here |
| --- | --- |
| Standard channel of a public team | A public channel called "Team – Channel" |
| Channel of a private team, private or shared channel | A private channel. Also when the export does not say who could see it |
| Archived team or channel | An archived channel |
| Message with its time, and that it was edited | The same, marked "imported from Microsoft Teams" |
| Replies | A thread |
| Bold, italic, lists, quotes, code, links, emoji and mentions | The same. Mentions become text and notify nobody |
| Subject | A bold first line |
| Table, card | Its text |
| File | Its name and a link. The file stays in SharePoint and opens for whoever may open it there |
| Picture in a message | Only its name |
| Chats between people, meetings, tabs, reactions, deleted messages, system notes | Not imported. Chats are not even read |

Copy the files you still need from SharePoint before you close your Microsoft 365 account: the links stop working then.

## Limits

- The ZIP file can be 1 GB (`Imports:MaxFileBytes`). Export team by team, each with its own `-Folder`, if it is larger.
- One channel can have up to 2 million messages and replies. While such a channel is imported, the server needs a few GB of memory.
- A channel that was imported is not imported again, so messages written in Teams afterwards cannot be added to it.
