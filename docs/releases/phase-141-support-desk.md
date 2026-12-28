# Phase 141: Support desk on the phone

People who answer website visitors can do it from the mobile app: see who is waiting, take a case, reply, write notes for the
team, hand over and close.

## What people see

- **Support inbox**, above the chats, for support agents, owners and administrators. It says how many customers wait for
  somebody to take them.
- **Your status.** **Available**, **Away** or **Offline**, the same as on the web.
- **Lists.** Your cases, those waiting, pending and resolved ones, with a search. Each case shows its number, subject, last
  message, tags, priority and when the first reply is due. **Take** makes a case yours. If somebody was faster, the app says so.
- **A case.** Everything the customer and the team wrote, with the team's notes in their place between the messages.
  Colleagues' answers stand on your side with their names.
- **Reply or note.** A switch above the message field. A reply goes to the customer, with files, voice notes and saved replies. An
  internal note has its own field and colour and keeps its own draft, so it cannot go to the customer by mistake.
- **Manage.** Status, who handles the case, priority, subject and tags. Giving a case to a colleague asks for a note, which is
  optional and only the team sees it.

Reading a case changes nothing. Your first reply makes you take part in it, as on the web, without making it yours.

## A customer is waiting

Automatic routing gives cases only to agents who are connected. The app is not connected while it is closed, so an available
agent with only the phone in their pocket heard nothing of a new customer.

Now such agents get the notification **A customer is waiting**. The case stays in the queue, and whoever opens it first can take
it. It goes to agents who are available, have room for another case and are not connected, once each time a case starts to
wait. **Alert me when a support case is assigned to me**, in the web's account settings, switches off both this and the
notification about cases assigned to you. Quiet hours apply. Browsers with push notifications get it too.

## Upgrading

Update the server before the app: opening a case needs the new server. There are no new settings, permissions or database
changes. The app needs a new build but no new packages.

## Known limits

- Capacity, reply targets, statistics, writing saved replies and support tickets stay on the web.
- A case nobody takes part in is read again every 30 seconds, because the server announces a visitor's messages only to people
  taking part. The inbox does the same.
- The server counts the app as connected for 5 seconds after it goes to the background. A case routed to you in those seconds is
  assigned to you without a notification.
- The app has no list of a customer's earlier cases.
- Notes need a connection. Replies wait in the outbox as in any chat, once you take part in the case.

## For developers

- `mobile/src/support/index.ts` has the rules (lists, order of messages and notes, saved replies, handoffs), and
  `src/app/support` the screens. The reply field is the chats' `Composer`; its `prepare` takes part in the case first.
- `GET /api/v1/support/conversations/{id}` returns one case as in the inbox. A notification knows only its id.
- The server queues the alert in `ConversationService.Support.cs` after routing found nobody, from the outbox item
  `case.waiting`. `NotificationService` sends it.

## To check on real phones

1. Be available, close the app and write as a visitor on the website: the notification arrives and opens the case.
2. Take a case on two phones at the same time: one gets it, the other says that somebody else has it.
3. Write a note and a reply, and check on the website that only the reply is there.
4. Hand a case to a colleague with a note.
