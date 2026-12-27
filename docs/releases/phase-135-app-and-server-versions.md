# Phase 135: App and server versions

The mobile app checks whether it and the server work together. When one of them is too old, it says which one to update.
See [App and server versions](../development/app-versions.md) for the rules and
[ADR-060](../ADR.md#adr-060-how-long-app-and-server-versions-work-together) for the reasons.

> **Not tried on a real phone yet.** The checks to make are at the end of this page.

## What people see

- **App too old:** a page says which version the server needs and opens the store.
- **Server too old:** a page says which version of Knock Twice the app needs, and to ask the person who runs the server.
- Both pages have **Check again**, and check by themselves when the app comes back to the front. Messages not sent yet stay
  on the phone.
- **Soon too old:** a notice above the chats says from which day on. The one about the server is shown to administrators
  only.
- **Settings** shows the version of the app.

## The rule

App and server work together for **12 months** after a release. The first public app needs **Knock Twice 2.0**, the next
release of the server.

## Upgrading

The app needs a new build. The database does not change, and there is nothing to set.

- Servers on **1.2.1 and older** get the page about the server. A server built from the source before this phase does too.
- For iPhones, give the build `KNOCKTWICE_APPLE_APP_ID`, the app's number in App Store Connect. Without it, the page asks
  people to open the App Store themselves.

## Known limits

- Without a connection, the app cannot ask the server, and opens with the chats kept on the phone.
- App builds from before this phase do not check anything.
- Nothing is hidden for older servers yet, because every server the app works with has everything it uses. Later phases do
  this with the new API level.

## To check on real phones

1. Connect to a server on 1.2.1: the page about the server appears. **Change server** leads to the address.
2. Upgrade that server and tap **Check again**: the app continues.
3. On a test server, set `MinimumVersion` in `AppCompatibility.cs` higher than the app: the page about the app appears, over
   an open chat too, and **Update the app** opens the store. The back button leaves the app.
