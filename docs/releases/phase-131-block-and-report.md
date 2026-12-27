# Phase 131: Block and report

People can report a message or a person, and block people in the mobile app as well as on the web. Reports have a place
where administrators review them. Both app stores expect this from apps in which people write to each other. See
[ADR-057](../ADR.md#adr-057-reports-and-hidden-messages) for the decisions.

> **Not tried on a real phone yet.** The checks to make are at the end of this page.

## Report

- **A message:** its menu (web) or a long press (app), then **Report**.
- **A person:** the contact's profile (web), or **⋮** beside a person in **Contacts** (app).
- Choose a reason: spam, harassment, hate, violence, sexual content or something else. A comment is optional.
- The form says who will see the report before it is sent, and offers to block the person as well.
- The reported person is not told.

## Who reviews

| Report | Goes to |
| --- | --- |
| From an organization's chats | The organization's owners and administrators: organization page, **Reports** |
| From an organization's chats, about one of its owners or administrators | The same, and the installation's administrators |
| From personal chats, or about a person outside any chat | The installation's administrators: **Admin**, **Reports** |

Reviewers see who reported whom, the reason, the comment and a copy of the reported message with the names of its files.
They do not see the conversation. The copy stays when the message is edited or deleted. Nobody sees reports about
themselves. A count in the navigation shows how many reports are open.

Reviewers can:

- **delete the message** for everybody
- **remove the person** from the organization, or end their guest access (organization)
- **disable the account** (installation administrators)
- **close the report** with a note for other reviewers

Each step is confirmed first and written to the audit log, without the name of the person who reported. A closed report
and its copy are erased after 90 days.

## Block

- The app can now block and unblock: the message menu, **⋮** in **Contacts**, and the **Blocked** tab there.
- **New for groups and channels, on the web too:** messages of a person you blocked, and quotes of them, show as "Message
  from a person you blocked". **Show** opens one of them.
- They send you no notifications: no alerts, no pushes and no emails.
- Nobody else notices, and nobody leaves a shared group.
- Website conversations are work and are not affected. An existing direct chat stays readable.

## API

- `POST /api/v1/reports`, `GET /api/v1/reports/open`
- `/api/v1/organizations/{id}/reports` and `/api/v1/admin/reports`: list, `close`, `delete-message`, and `remove-member`
  or `disable-account`
- New event on `/hubs/chat`: `ReportsChanged`

See the [API guide](../api/README.md#reports).

## Upgrading

There is one migration, `Phase131Reports`, which adds a table. There is nothing to set. The app's report form needs a
server with this version.

## Known limits

- Reviewers get no email or push about a new report. They see the count when they open Knock Twice.
- The person who reported is not told what was decided.
- Messages in private chats cannot be reported, because the server never stores them. The person can be.
- The app has no review page. Reviewers use the web.

## To check on real phones

1. Long press on a message, **Report** and **Block**, on a small Android phone and on an iPhone. The form opens after the
   menu has closed.
2. The comment field and the keyboard.
3. A blocked person writes in a shared group while the app is closed: no notification arrives.
4. TalkBack and VoiceOver: the reasons, the switch and **Show** are read out.
