# Phase 129: Links into the app

**Goal:** a link to a message or an invitation opens in the mobile app, whichever server it belongs to.

See [the guide](../mobile.md#links-to-messages-and-invitations) and ADR-083 in the [decisions](../ADR.md).

## What is new

- **Open in the app.** On a phone, the page a link leads to offers the app, also on the sign-in page. The app switches to the right server and
  shows the message. A server it does not know is asked about first; the message opens after signing in.
- **Copy invitation link** under the open invitations of an organization and of a partner room. Ruentis sends no email about invitations, so
  this is what you send.
- **In the app:** **Copy link** in a message's menu, and links to your own servers open in the app instead of the browser.

## Upgrading

- Nothing to set, and the database does not change.
- The mobile app needs a new build. Older apps open the server from such a link, but not the message.
- The website needs its new version, which passes the message on. For links that skip its page, see
  [links that open the app](../mobile-release.md#links-that-open-the-app).

## How it was checked

- Tests of the web app, the app and the website cover where the offer appears, what the app opens, and links it must refuse.
- The Android app was tried in an emulator with two running servers: a message link for an unknown server with the app closed, an invitation
  link for a second one, links that switch servers with the app open and closed, a link tapped in a chat, a copied link, a chat the person is
  not in, and a notification from the other server.
- The web pages were looked at in a browser in phone size: the sign-in page, a chat, the organizations and the invitation link.

**Not checked:** iPhones, real phones, and the way through `ruentis.app`, which needs its new version online and the signed app.
