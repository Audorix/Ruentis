# Phase 126: Servers use the push gateway

**Goal:** a company with its own server gets notifications on phones with the app from the stores, without Google and Apple credentials,
and without anyone else reading what they say.

See [the choices](../mobile.md#set-up-push-notifications), [the push gateway](../push-gateway.md) and ADR-080 in the
[decisions](../ADR.md).

## What is new

- **A choice for administrators** under **Admin → Settings → Features → Notifications on phones**: through Audorix's push gateway, with
  this server's own credentials, or none. Under it stands what each choice sends where, whether it works, and how many phones are registered.
- **The server registers itself** at the gateway, and signs off when you choose something else. When the gateway is away, notifications wait
  and follow later, unless they are too old by then.
- **The phone gets the text from your server.** It has a key of its own, which opens only its own notifications. Until the phone asks, the
  text waits encrypted in the database.
- **"New message"** appears when the phone cannot reach your server. A message deleted meanwhile is not shown; an iPhone says "New message" then.
- **An extension for iPhones** completes a notification before it is shown. On Android the app's background task does it.

## Upgrading

- Nothing changes until you choose the gateway: the setting starts with this server's own credentials, as before.
- **The gateway is not running yet**, so choosing it now sends nothing.
- The database gets two tables and a column; that happens at the first start.
- The mobile app needs a new build. Older apps get nothing through the gateway, and keep working with a server's own credentials.
- To build the iPhone app, register the identifier `com.ruentis.app.notice` with Apple and add the secret `IOS_NOTICE_PROFILE_BASE64`: see
  [Release the mobile app](../mobile-release.md#ios). Without it, the release workflow stops.

## How it was checked

- `PhoneGatewayTests` run a server and the real gateway together, with an invented Google, on SQLite and PostgreSQL: Google gets only a
  number, wrong keys open nothing, and deleted messages and ended sessions show nothing. Also: a gateway that is away, that forgot or
  blocked the server, another choice, and phones that are gone or change hands.
- Tests of the app cover the key, the text, the order of messages, "New message" and signing out. Another generates the iPhone project and
  checks that the extension is in it and signed with its own profile.
- The Android app was tried in an emulator against a running server, with a stand-in for the gateway and Google's delivery imitated: with
  the app in the background and with its process ended, the message appeared with its text; without a connection to the server, "New message".

**Not checked:** real Google and Apple services and phones. The iPhone extension was never compiled or run, because that needs a Mac.
