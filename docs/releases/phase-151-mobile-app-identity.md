# Phase 151: The mobile app becomes Ruentis

The mobile app has its new name, icon, colours and permanent identifier. It has never been in a store, so nothing had to
stay compatible: the old name is gone from the app, its code and its build.

## What changed

| | Before | Now |
| :-- | :-- | :-- |
| Name | Knock Twice | **Ruentis** |
| Identifier on Android and iPhone | `com.audorix.knocktwice` | **`com.ruentis.app`** |
| Extension that receives shared files (iPhone) | `com.audorix.knocktwice.share` | `com.ruentis.app.share` |
| App group (iPhone) | `group.com.audorix.knocktwice` | `group.com.ruentis.app` |
| Link scheme | `knocktwice://` | `ruentis://` |
| Build settings | `KNOCKTWICE_…` | `RUENTIS_…` |

- **Icon** from [brand/](../../brand/README.md), also in one colour for Android phones set to icons like that, and in the
  status bar.
- **Colours** of the web app in light and dark. The light teal and red are slightly darker than there, because they also
  stand on message bubbles. A test checks that all text can be read. Private chats stay violet.
- **Logo** on the first screen and on the sign-in page. Texts keep the font of the phone, which follows the person's own
  settings for size and boldness.
- **Server:** it returns people to `ruentis://` after signing in with a browser, and sends iPhone notifications to
  `com.ruentis.app` unless `Notifications:Apns:BundleId` says otherwise.

The Docker settings `KNOCKTWICE_PORT` and `KNOCKTWICE_MAIL_PORT` are part of released versions. They change in Phase 153.

## For people who test the app

The new app is a different app for the phone. It is installed beside the old one and starts empty:

1. Send or copy what is still unsent in the old app.
2. Sign out in the old app and remove it.
3. Install the new one and sign in. The server must be of the same state: an older one returns to the old app after
   signing in with a browser.

## Open for the owner

Each step needs an account of the company. The guides are [Release the mobile app](../mobile-release.md) and
[push notifications](../mobile.md#set-up-push-notifications).

- [ ] **Apple:** register the app group and the two identifiers, create the certificate, profiles and the key for
      notifications, and create the app in App Store Connect.
- [ ] **Google Play:** create the app Ruentis, make the upload key and add the first bundle by hand. Google takes the
      identifier from it.
- [ ] **Firebase:** add an Android app with the package `com.ruentis.app` and give the build its `google-services.json`. A file
      made for the old identifier does not work.
- [ ] **GitHub:** the secrets of the environment `mobile-release`. Their names have not changed.
- [ ] **Website:** once the Android signing key and Apple team exist, set `AppLinks` with `com.ruentis.app`.
