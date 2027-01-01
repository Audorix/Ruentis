# Phase 127: Setup without typing

**Goal:** a new person connects the app on their phone to the company's server without typing its address.

See [the guide](../mobile.md#connect-without-typing) and ADR-081 in the [decisions](../ADR.md).

## What is new

- **A page "Get the app for your phone"** on every server, at `/get-app`, with a QR code and an **Open in the app** button. The sign-in page
  and **My profile** lead to it, and nobody has to be signed in to see it.
- **The app asks first.** It shows the address and connects only after you agree. Signed in on another server? It says that connecting signs you
  out there, and does so only once the new server has answered.
- **Without the app,** the code leads to `ruentis.app`, which says where to get the app and keeps a button that opens it with the address.
- **Audorix does not learn the address.** It stands in the part of the link that browsers do not send.

## Upgrading

- Nothing to set. The server and its database do not change.
- The mobile app needs a new build. Older apps do not know the link.
- For the iPhone app, turn on **Associated Domains** for `com.ruentis.app`, create its profile again and replace the secret
  `IOS_PROFILE_BASE64`.
- The website needs its new version, and its `AppLinks` settings once the app is signed for the stores: see
  [links that open the app](../mobile-release.md#links-that-open-the-app). Until then, the code opens the website.

## How it was checked

- Tests of the web app, the app and the website cover the link, the page, the question and addresses that must be refused, such as look-alikes
  with letters from another alphabet. The iPhone project was generated once, and its settings name `ruentis.app`.
- The Android app was tried in an emulator with a running server: with the app closed and open, declined, with an address where nobody
  answers, signed in on another server, with the server in use, and with a second link while the first was being checked. Without the
  website's approval the same link opened the browser.
- The pages on a server and on `ruentis.app` were looked at in a browser, also in phone size.

**Not checked:** scanning the code with a real phone's camera, iPhones, and Google's and Apple's check of the website, which needs the signed app.
