# Phase 136: Groups, channels and invitations in the app

The mobile app creates and manages groups, finds and joins channels, and answers invitations. Invitations now also show
at once in the web app, and arrive as a notification while Knock Twice is closed.

> **Not tried on a real phone yet.** The checks to make are at the end of this page.

## What people see

- **New group** is under **Contacts**. A group is personal, with your contacts, or belongs to an organization, with its
  members.
- **Channels** above the chats lists the channels of a workspace: those to discover, those you joined, and archived ones.
  **Join** adds you and opens the channel.
- **Invitations** show as a line above the chats while any are waiting: to an organization, or as a guest to one room.
  Accept or decline them there.
- **Details** at the top of a conversation has:
  - what notifies you: all messages, only mentions, or nothing,
  - the people in a group or channel, with their roles,
  - for those who manage it: add and remove people, and change roles; in groups also the name and description,
  - **Leave** and **Archive**, which was at the top of the conversation before.
- Somebody who is removed while the chat is open is told so, and the copy on their phone is erased.

## Notifications for invitations

- They reach phones, and browsers with notifications turned on, while Knock Twice is closed.
- They go to the account with the invited address, once that address is confirmed. Nobody else learns of the invitation.
- They respect quiet hours, and are not sent while the person is online or when they blocked the person who invited them.
- A second invitation to the same organization or room within a day is not announced again.
- In the web app, **Organizations** and **Channels** show how many invitations are waiting, without reloading the page.

## Upgrading

The app needs a new build. The database does not change, and there is nothing to set. With an older server, invitations
show in the app when it is opened or refreshed, without a notification.

## Known limits

- Creating channels, their settings, teams, and inviting guests or people to an organization stay on the web.
- Notifications cannot be muted for a set time, only until you change it back.
- The list of channels does not change by itself while it is open; it does on coming back to it, or by pulling it down.

## To check on real phones

1. Create a personal group and one in an organization. Rename it, add and remove somebody, make them administrator, leave.
2. Join a channel and leave it again: it disappears from the chats.
3. With the app closed, invite the person to an organization and as a guest to a room: two notifications arrive, and
   tapping one opens **Invitations**. Accept one and decline the other.
4. Set a group to **Nothing**: no notification arrives for a new message.
5. Remove somebody from a group while they have it open.
6. Large text and a screen reader on **Details**, **Channels** and **New group**.
