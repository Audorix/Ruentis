# Administration redesign (2026-12): delivery record

Recorded per [Implementation §12.5](../IMPLEMENTATION.md). Date: 2026-12-29. Requested by the project owner,
who supplied the design package. Only the web app's presentation changed: no API, database, permission or
server rule. The prototype was a visual reference; its sample data and code were not used.

## What changed

| Area | Files (`web/apps/chat-web/src`) |
| --- | --- |
| Frame: compact rail, grouped side menu, bar with place, environment, version and theme; a drawer on small screens | `features/admin/AdminShell.tsx`, `adminRoute.ts`, `ui.tsx`, `admin.css`, `app/AppShell.tsx`, `shared/components/NavIcon.tsx` |
| One file for each page, in place of one file of 2,500 lines | `AdminPage.tsx` (access check and choice of page), `OverviewPage`, `UsersPage`, `OrganizationsPage`, `GroupsPage`, `RolesPage`, `BrandingPage`, `SettingsPage` with `settings.ts`, `ReportsPage`, `AuditPage` |
| Providers: list with states and filters, details beside it | `features/admin/providers/` |
| Question before leaving with unsaved changes, also for the back button | `app/router.tsx`, `ui.tsx` |
| Texts in English and Spanish; old styles removed | `i18n/locales/admin/`, `styles/design.css`, `styles/theme.css` |

## Behaviour that stays the same

| Page | Permission to see it | Permission to change it | Kept |
| --- | --- | --- | --- |
| Overview | `installation.read` | `installation.manage` | Counts, warnings, backup reports, app crashes, demo data where it is enabled |
| Users | `users.read` | `users.manage` | Search, filter, sort, pages, all account actions with their questions; effective access with `permissions.read` |
| Organizations | `organizations.read` | `organizations.manage` | Search, sort, members, rename, delete |
| Groups | `groups.read` | `groups.manage`, for roles also `roles.manage` | Create, members, roles, `?role=` from the roles page |
| Roles & permissions | `roles.read` | `roles.manage` with `permissions.manage` and `permissions.read` | Built-in roles, comparison, catalog, custom roles; Deny wins over Allow |
| Providers | `providers.read` | `providers.manage` | Every field, test without saving, locks, restart notice, AI profiles, search index, file migration |
| Branding | `settings.read` | `settings.manage` | Key, status, removal |
| Settings | `settings.read` | `settings.manage` | Every setting, see below |
| Reports | `users.manage` | `users.manage` | Open and closed, every moderation action |
| Audit log | `audit.read` | – | Search, filters, dates, sort, details, refresh |

Links such as `/admin?tab=settings&group=audit` still work. New ones are `provider=`, `view=`, `role=` and `group=`
for the open entry. A page without permission is not in the menu, and its address opens the first allowed page.

New behaviour, as the design asks: unsaved changes are kept while moving between setting categories and asked about
before leaving; a change to how long data is kept is shown once more before saving; a provider counts as operational only
after a successful test of its saved values while the page is open.

## Settings

All 33 settings the server reports are on the pages. For each of them:

- **Where the value comes from** is shown under it: built-in default, settings file, changed here, environment or
  command line.
- **Editable** with `settings.manage`, unless the value comes from the environment or the command line. Those are locked,
  also when the sources are hidden.
- **Checked by the server** together with the other settings; nothing is saved if one value is refused.
- **After saving** the value applies at once on every server and the audit log gets an entry. "Reset to default"
  appears only for values changed here.

| Category | Setting | Key | Allowed | Unit | Applies |
| --- | --- | --- | --- | --- | --- |
| Sign-up & access | Who can create an account | `Identity:RegistrationMode` | open, invitation, closed | – | At once |
| Sign-up & access | Anyone can create organizations (otherwise administrators only) | `Organizations:AllowCreation` | on or off | – | At once |
| Sign-up & access | People can find each other by exact email address | `Discovery:AllowEmailLookup` | on or off | – | At once |
| Sign-up & access | People can search colleagues by name | `Discovery:AllowOrganizationDirectory` | on or off | – | At once |
| Features | Private chats | `PrivateChats:Enabled` | on or off | – | At once |
| Features | File attachments | `Attachments:Enabled` | on or off | – | At once |
| Features | Website chat | `Widgets:Enabled` | on or off | – | At once |
| Features | Message search | `Search:Enabled` | on or off | – | At once |
| Features | Offer AI provider to organizations | `AI:OfferToOrganizations` | on or off | – | At once |
| Features | Email notifications | `Notifications:EmailEnabled` | on or off | – | At once |
| Features | Push notifications | `Notifications:PushEnabled` | on or off | – | At once |
| Limits | Unread email delay | `Notifications:EmailDelay` | 0 to 86400 | seconds | At once |
| Limits | Minimum email interval | `Notifications:EmailInterval` | 0 to 604800 | seconds | At once |
| Limits | Maximum file size | `Attachments:MaxFileSize` | 1024 bytes to 5120 MB | MB | At once |
| Limits | Attachments per message | `Attachments:MaxPerMessage` | 1 to 50 | files | At once |
| Limits | Storage per person | `Attachments:UserQuota` | from 0 bytes | MB | At once |
| Limits | Slack export to import (0 = off) | `Imports:MaxFileBytes` | 0 bytes to 10240 MB | MB | At once |
| Limits | Attached files in one export | `Exports:MaxFileBytes` | 0 bytes to 4096 MB | MB | At once |
| Limits | Allowed file types | `Attachments:AllowedExtensions` | file types the server knows | – | At once |
| Limits | Maximum message length | `Messaging:MaxLength` | 1 to 20000 | characters | At once |
| Limits | Message editing window | `Messaging:EditWindow` | 0 to 604800 | seconds | At once |
| Limits | Maximum group size | `Conversations:MaxGroupParticipants` | 2 to 10000 | members | At once |
| Limits | Maximum file size | `PrivateChats:MaxFileSize` | 1024 bytes to 1024 MB | MB | At once |
| Limits | File memory per chat | `PrivateChats:MaxBytesPerChat` | 1024 bytes to 1024 MB | MB | At once |
| Languages | Default language | `Localization:DefaultLanguage` | en, es | – | At once |
| Languages | Available languages | `Localization:SupportedLanguages` | at least one of en, es | – | At once |
| Audit retention | Keep audit records | `Audit:RetentionDays` | 7 to 3650 | days | Review, then at once |
| Data retention | Delete anonymous website visitors inactive for (days, 0 = never) | `Retention:VisitorInactiveDays` | 0 to 3650 | days | Review, then at once |
| Data retention | Delete accounts never confirmed after (days, 0 = never) | `Retention:UnconfirmedAccountDays` | 0 to 3650 | days | Review, then at once |
| Data retention | Delete messages and their files older than (days, 0 = keep for ever) | `Retention:MessageDays` | 0 to 36500 | days | Review, then at once |
| Data retention | Delete signed-out and expired sign-in sessions after (days, 0 = keep) | `Retention:ClosedSessionDays` | 0 to 3650 | days | Review, then at once |
| Data retention | Deleted messages can be restored for (days, 0 = erase at once) | `Retention:DeletedMessageDays` | 0 to 365 | days | Review, then at once |
| Data retention | Exports can be downloaded for (days) | `Exports:AvailableDays` | 1 to 90 | days | Review, then at once |

In data retention 0 keeps the data, except for deleted messages, where 0 erases them at once. The page says so
beside each number.

## Provider fields

They come from the server and are saved in the settings file; they apply after a restart, which the page says. Secrets are
never shown, only whether one is set.

| Group | Fields |
| --- | --- |
| email | `Email:Provider`, `Email:FromAddress`, `Email:FromName`, `Email:Smtp:Host`, `Email:Smtp:Port`, `Email:Smtp:Security`, `Email:Smtp:Username`, `Email:Smtp:Password` (secret), `Email:Postmark:ServerToken` (secret), `Email:Postmark:MessageStream` |
| captcha | `Captcha:Provider`, `Captcha:Turnstile:SiteKey`, `Captcha:Turnstile:SecretKey` (secret) |
| storage | `Storage:Provider`, `Storage:Local:Path`, `Storage:S3:Endpoint`, `Storage:S3:Region`, `Storage:S3:Bucket`, `Storage:S3:AccessKeyId`, `Storage:S3:SecretAccessKey` (secret), `Storage:S3:ForcePathStyle`, `Storage:S3:Prefix`, `Storage:AzureBlob:ConnectionString` (secret), `Storage:AzureBlob:Container`, `Storage:AzureBlob:Prefix` |
| scanning | `Scanning:Provider`, `Scanning:ClamAv:Host`, `Scanning:ClamAv:Port` |
| search | `Search:Provider`, `Search:OpenSearch:Url`, `Search:OpenSearch:IndexName`, `Search:OpenSearch:Username`, `Search:OpenSearch:Password` (secret) |
| queue | `SupportQueue:Provider`, `SupportQueue:Redis:ConnectionString` (secret), `SupportQueue:Redis:StreamPrefix` |
| ai | `AI:Translation:Provider`, `AI:Translation:Endpoint`, `AI:Translation:Model`, `AI:Translation:ApiKey` (secret), `AI:Translation:MaxOutputTokens` |
| speech | `AI:Speech:Provider`, `AI:Speech:Endpoint`, `AI:Speech:Model`, `AI:Speech:ApiKey` (secret) |

## Checks

- Web tests 254 of 254, with 7 new ones for this design: unsaved changes and the back button, the retention review, reset
  and locks, provider links and filters, the drawer and its focus, provider states, and an older server without search. Tests of
  the old layout were adapted where only the layout had changed.
- Type check clean. Start of the web app 178.6 kB of 180 kB: little room is left.
- Server unit tests 535 of 535 and architecture tests 53 of 53. The server's integration tests were not run again, because no server
  code changed.
- In a browser on a throwaway installation with invented people: all pages at 1440 and 390 pixels in dark and light;
  all pages at 1024 pixels in Spanish; the tables also at 768; a selection of pages at 1280. No page is wider than the
  window at the sizes checked.
- Really used there: saving a setting, the question before leaving, the retention review, a storage test, keyboard
  through the menu and the users page. As an Auditor every field is locked; a person without a role gets no access.
- Not tried in the browser, only covered by tests or unchanged code: file migration, rebuilding the search index, AI
  profiles, a valid branding key, and reports with content.

Found and corrected on the way: the permission catalog had no text for the area "Messages".
