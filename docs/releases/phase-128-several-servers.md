# Phase 128: Several servers in one app

**Goal:** people who work with several companies use one app for all of them, without signing out.

See [the guide](../mobile.md#several-servers) and ADR-082 in the [decisions](../ADR.md).

## What is new

- **A list of servers** in the settings: add, switch and remove, up to 10. With more than one, a bar above the chats shows which server is open
  and how many messages are unread on the others.
- **Everything is separate:** sign-ins, drafts, unsent messages, and the chats kept for reading without a connection. Signing out leaves the
  open server only.
- **Notifications from all of them,** with the name of the server. Tapping one opens that server, also when the app was closed. While the app is
  open, messages that wait on the other servers are sent too.
- **A QR code or link adds a server.** It no longer signs you out of the one you use.
- **The app lock covers all servers,** also while the open one asks to sign in.

## Upgrading

- The mobile app needs a new build. The server you use, your sign-in, drafts and unsent messages stay.
- Update the servers as well: only then do their notifications say where they are from. Nothing to set, and the database does not change.
- Two addresses with the same host name cannot be used together, because a phone keeps one sign-in per name.

## How it was checked

- Tests of the app cover the list, the change from one server to several, notifications and their secrets, a server that is not on the screen,
  and signing out of or removing one. Server tests cover what a notification says about its server.
- The Android app was tried in an emulator with two running servers and a stand-in for the push gateway: adding by link, switching, a draft
  that stays with its server, a message written while its server was stopped, notifications with the app open and closed, tapping the one from the other server,
  signing out of one, removing one, a second address with the same name, the lock, and the update from an older app with a draft.

**Not checked:** iPhones. Their helper for notifications changed too and has not been compiled yet, which needs a Mac. Also open: real phones, and
notifications through Google and Apple.
