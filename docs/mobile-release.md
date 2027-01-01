# Release the mobile app to the stores

How to sign the [mobile app](mobile.md) and deliver it to testers through Google Play and
TestFlight. The GitHub Actions workflow **Mobile release**
([`mobile-release.yml`](../.github/workflows/mobile-release.yml)) builds, signs and uploads both
platforms. It runs only when someone starts it, and only uploads to testing: a person promotes a
build to the public stores in the Play Console and App Store Connect.

The signing keys are stored as secrets of the GitHub environment `mobile-release`, never in the
repository.

## Set up once

### GitHub

In the repository, **Settings → Environments → New environment**, named `mobile-release`. Limit
**Deployment branches** to `master` and, if you like, add required reviewers. Add the secrets
below to this environment.

### Android

1. Create the upload key and keep a copy, with its passwords, somewhere safe outside the repository:

   ```powershell
   keytool -genkeypair -keystore C:\secrets\ruentis-upload.jks -alias upload -keyalg RSA -keysize 4096 -validity 10000
   ```

2. In the [Play Console](https://play.google.com/console), create the app **Ruentis** and keep
   **Play App Signing** on. Google then holds the key that signs what people install, and a lost
   upload key can be replaced. A developer account costs a one-time fee, and Google verifies who
   you are first.
3. For uploads from the workflow: in the Google Cloud console, turn on the **Google Play Android
   Developer API** and create a service account with a JSON key. In the Play Console, under
   **Users and permissions**, invite its email address with the permission to release to testing
   tracks for this app only.
4. Google Play learns the package name from the first bundle, which has to be uploaded by hand:
   run the workflow with **Upload** off, download the `ruentis-android-aab` artifact and add it
   to a release under **Testing → Internal testing**.

| Secret | Contents |
| --- | --- |
| `ANDROID_KEYSTORE_BASE64` | The keystore file in Base64 |
| `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD` | As entered in step 1 |
| `ANDROID_GOOGLE_SERVICES_JSON` | `google-services.json` ([push notifications](mobile.md#set-up-push-notifications)). Optional: without it the build has no push |
| `PLAY_SERVICE_ACCOUNT_JSON` | The service account's JSON key (only for uploads) |

This copies a file as Base64, ready to paste as a secret:

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes('C:\secrets\ruentis-upload.jks')) | Set-Clipboard
```

### iOS

Needs a paid [Apple Developer Program](https://developer.apple.com/programs/) membership.

1. Under **Certificates, Identifiers & Profiles**, register the app group `group.com.ruentis.app` and three identifiers,
   all with **App Groups** turned on and set to that group:
   - `com.ruentis.app`, the app, also with **Push Notifications** and, since Phase 127, **Associated Domains**.
   - `com.ruentis.app.share`, the extension that receives what other apps share (Phase 142).
   - `com.ruentis.app.notice`, the extension that completes notifications from the push gateway (Phase 126).
2. Create an **Apple Distribution** certificate and export it with its private key as a `.p12` file
   with a password.
3. Create an **App Store Connect** distribution profile for each of the three identifiers, with that certificate. Use
   plain names (letters, digits, spaces). The workflow reads the names and the team from the profiles.
4. In [App Store Connect](https://appstoreconnect.apple.com/), create the app. Under **Users and
   Access → Integrations**, create an API key with the **App Manager** role.

| Secret | Contents |
| --- | --- |
| `IOS_CERTIFICATE_BASE64`, `IOS_CERTIFICATE_PASSWORD` | The `.p12` file in Base64, and its password |
| `IOS_PROFILE_BASE64` | The app's `.mobileprovision` file in Base64 |
| `IOS_SHARE_PROFILE_BASE64` | The share extension's `.mobileprovision` file in Base64 |
| `IOS_NOTICE_PROFILE_BASE64` | The notification extension's `.mobileprovision` file in Base64 |
| `APP_STORE_CONNECT_KEY` | The text of the `.p8` API key (only for uploads) |
| `APP_STORE_CONNECT_KEY_ID`, `APP_STORE_CONNECT_ISSUER_ID` | Shown next to the key |

A profile made before **Associated Domains** was turned on no longer fits: create it again and replace `IOS_PROFILE_BASE64`.

Also add the repository **variable** `APPLE_APP_ID`: the number under **App Information → Apple ID** in App Store
Connect. An app that is too old for a server then opens its store page.

The certificate and the profiles expire after a year. Renew them all and replace the secrets.

## Links that open the app

Links to `https://ruentis.app/open` open the app (Phase 127) once the website vouches for it. Until then they open the website, which
offers a button for the app. Fill in these settings of the website:

| Setting | Value |
| --- | --- |
| `AppLinks:AndroidPackage` | `com.ruentis.app` |
| `AppLinks:AndroidCertificateFingerprints:0` | The SHA-256 fingerprint under **Play Console → App signing → App signing key certificate** |
| `AppLinks:AppleAppIds:0` | The Apple team ID, a dot, and `com.ruentis.app` |

Then `https://ruentis.app/.well-known/assetlinks.json` and `https://ruentis.app/.well-known/apple-app-site-association` answer. Phones ask for them
when they install or update the app, so install it again to test.

## Make a build

**Actions → Mobile release → Run workflow.** Choose the platform and whether to upload. The signed
files are kept as artifacts for 30 days either way.

- The **version** (`1.3.0`) is in `mobile/app.config.ts` and `mobile/package.json`; a test checks
  that they agree. The **build number** is the workflow's run number, so every run has a new one.
  Use **Re-run failed jobs** when one platform failed. Start a new run after a build was uploaded.
- Until Google has reviewed the app for the first time, it accepts only **draft** releases: finish
  them in the Play Console. After that, choose **completed** and testers get the build directly.
- TestFlight shows a build after Apple has processed it. Internal testers can install it then;
  external testers wait for a beta review.

A signed bundle can also be built on your computer. Without the key, `bundleRelease` stops instead
of making a bundle the store would refuse:

```powershell
cd mobile
$env:RUENTIS_STORE_BUILD = '1'
$env:RUENTIS_BUILD_NUMBER = '2'
$env:RUENTIS_GOOGLE_SERVICES_FILE = 'C:\secrets\google-services.json'
$env:RUENTIS_KEYSTORE_FILE = 'C:\secrets\ruentis-upload.jks'
$env:RUENTIS_KEY_ALIAS = 'upload'
$env:RUENTIS_KEYSTORE_PASSWORD = '<password>'
$env:RUENTIS_KEY_PASSWORD = '<password>'
npx expo prebuild --platform android --clean
cd android
.\gradlew bundleRelease
```

`RUENTIS_STORE_BUILD=1` refuses the settings meant for development: plain `http://` servers and
the APNs sandbox.

## What to tell the stores

Facts about the app for the Data safety form (Google) and App Privacy (Apple). Check them against
the forms' current questions; the answers are yours to give.

- The app talks to the server the person enters, and to no server of Audorix unless Audorix runs
  that one. That server may pass notifications through Audorix's push gateway (below). It has no advertising or analytics.
- After a crash it can send a report to that server, only when the person agrees (Phase 146): the error, its place in the code,
  the kind of page, the phone's model and system version, and the app's version. The server does not store who sent it.
  Declare it as diagnostics that are optional and not linked to the person.
- To that server it sends: the email address and password at sign-in, messages, drafts, searches,
  the photos and files the person picks or shares from other apps, the time zone (with quiet hours) and the push token.
- While the app is open, the server shows contacts and people who share a chat that the person is online, typing, and which
  messages arrived and were read (Phase 140).
- Push notifications pass through Google (FCM) or Apple (APNs). With the push gateway (Phase 126), Audorix, Google and Apple get the
  phone's push token, a random number for the notification and the number of the server, but no text and no names; the phone gets
  the text from the server the person entered. A server with its own credentials sends the text through Google and Apple, unless
  **Show message text** is off.
- The push token therefore reaches a server of Audorix when the person's server uses the gateway. The gateway keeps only a
  fingerprint of it ([what the gateway learns](push-gateway.md#what-it-learns)).
- Connections are encrypted (HTTPS). Drafts and unsent messages stay in the app's own storage, are
  left out of Google's backup and are deleted at sign-out.
- Since Phase 133, the chat list and the newest messages of the chats opened on the phone stay in the app's own storage
  too, to be read offline. They are erased on signing out, when the session has ended and after 14 days without the
  server.
- Encryption: only HTTPS and the system's own, declared in the build as exempt.
- Permissions: notifications, the camera (for taking a photo) and the microphone (for voice notes), each asked for when it
  is first used, and on Android 12 and earlier access to photos when sending one. No location or contacts.
- The app lock (Phase 143) uses the phone's own check for fingerprint, face or PIN. The app learns only whether it succeeded;
  no biometric data reaches it or a server. iPhones ask for Face ID when the lock is first used.
- Voice notes and photos are user content: declare them as collected for the app's function, sent only to the server the
  person chose. Nothing is recorded in the background.
- Accounts are created on the server's page, which the app opens, or by a first sign-in with Google, Microsoft or Apple.
  For the stores, this counts as creating accounts in the app. People delete their account in the app, in **Settings**, or
  on the web, in their account settings.
- Signing in with Google, Microsoft, Apple or an organization happens in the phone's browser. The app does not see the
  password used there.

Both stores also need a privacy policy at a public address, a support address, screenshots, and
an explanation for reviewers with a working server and a test account, because the app does
nothing without a server.

## Before a public release

Testing tracks can start without these. The public stores cannot:

- [x] **Block and report in the app.** Apple (guideline 1.2) and Google (user-generated content
      policy) expect apps where people write to each other to offer blocking a person and
      reporting content. The app has both since Phase 131.
- [x] **Deleting the account in the app.** [Apple](https://developer.apple.com/support/offering-account-deletion-in-your-app/)
      and [Google](https://support.google.com/googleplay/android-developer/answer/13327111) expect it where accounts can be
      created. The app has it since Phase 134.
- [ ] Google also asks for a web address where people can request deletion without the app. The page is written:
      enter `https://ruentis.app/en/app/delete-account` in the Data safety form once the website is online.
- [ ] The review server offers **Sign in with Apple** if it offers Google or Microsoft
      ([App Review 4.8](https://developer.apple.com/app-store/review/guidelines/#login-services)). The app hides those two
      on iPhones otherwise.
- [ ] Somebody looks at the reports of the review server and of your own installation regularly:
      **Admin**, **Reports**, and the **Reports** tab of each organization. There is no email about them.
- [ ] Privacy policy approved, published and linked in both stores: `https://ruentis.app/en/app/privacy`. Support address:
      `https://ruentis.app/en/app/help`. Change the policy together with "What to tell the stores" above.
- [ ] A review server with a test account and example conversations, kept running.

## Release checklist

**Before the build**

- [ ] CI is green on `master`, and `CHANGELOG.md` describes the release.
- [ ] The version in `mobile/app.config.ts` and `mobile/package.json` is raised if the last one is
      already public.
- [ ] The app works with the servers of the last 12 months, and `released` in `mobile/src/versions.ts` is filled in for every
      released server version ([rules](development/app-versions.md)). For the first public app: Ruentis 2.0 is released.
- [ ] The certificate and all three profiles for iOS have not expired.

**On the test build, on a real Android phone and a real iPhone**

- [ ] Fresh install: enter the server address, sign in, sign out, sign in again.
- [ ] Scan the QR code on a server's `/get-app` page with the phone's camera: with the app, without it, and while signed in on another server.
- [ ] Open a link to a message in the phone's browser and choose **Open in the app**: with the app closed, on the other server, on a server the
      app does not know, and without the app. Do the same with an invitation link.
- [ ] Use two servers with different host names: switch, write drafts on both, get notifications from both with the app open and closed, tap
      the one from the server that is not open, and remove one. On an iPhone, try it with the push gateway as well.
- [ ] Sign in with each provider the server offers, and with an organization; cancel once; reset a password; create an
      account and delete it in the app.
- [ ] Against the oldest server the app still works with: sign in, write, open every screen. An older one shows the page about
      the server.
- [ ] Update over the previous build: still signed in, drafts still there.
- [ ] Send and receive messages, a photo and a file; open a thread; react; pin.
- [ ] Open a photo, enlarge it and swipe to the next one; play a video and a voice note from the web, also with an iPhone's
      silent switch on.
- [ ] Take a photo and record a voice note, and play both on the web; refuse the permissions once.
- [ ] Invite a phone whose app is closed to a private chat: the notification has no name and opens the invitation. End the chat: its messages
      and files are gone on both sides.
- [ ] Save a message, schedule one with a photo and set a reminder with a day and time of your own; close the app: the message goes
      out and the reminder's notification opens its message.
- [ ] Turn on the app lock: it asks at the start and after the chosen time, also with a photo open, and takes the PIN instead.
      The app switcher shows no chat. Change the photo and the password, and sign out another device.
- [ ] From other apps, share a photo, several photos, a PDF, a link and a text to a chat, with the app closed and open. Share
      once while signed out, and cancel once: the share does not come back.
- [ ] With somebody on the web: see each other online and typing, and **Delivered** and **Read** on both sides; look at a photo
      and a drawn picture beside the chats.
- [ ] As an available support agent with the app closed: a visitor's message arrives as **A customer is waiting**. Take the case,
      reply, add a note, hand it over and close it; the website shows only the reply.
- [ ] Create a group, join and leave a channel, accept an invitation.
- [ ] Open a formatted message from the web; type @ and mention somebody.
- [ ] Turn on airplane mode, send a message, turn it off: the message arrives once.
- [ ] A message deleted elsewhere, and a conversation you were removed from, disappear from the
      app, its search and its pins.
- [ ] With the app closed, a message arrives as a notification; tapping it opens the conversation.
- [ ] With the app closed, answer from the notification, and mark another as read: both show on the web.
- [ ] With the app open on one chat, a message in another shows a banner with a sound.
- [ ] On an iPhone, the icon shows the unread count, and it goes away after reading.
      Nothing arrives during quiet hours or after signing out.
- [ ] A plain `http://` address is refused.
- [ ] English and Spanish; light and dark; the largest text size.
- [ ] A tablet and a phone, upright and on their side; on an iPad also beside another app.
- [ ] TalkBack and VoiceOver: open a chat from the list, open a photo in a message, open a message's menu and send a message.

**Publish**

- [ ] Store listing, screenshots and privacy answers still match the app.
- [ ] Promote the tested build in the Play Console, as a staged rollout, and submit the same build
      in App Store Connect.
- [ ] Tag the commit it was built from, and write down the build number. Keep the build's source map with it: without it,
      [crash reports](#read-a-crash-report) cannot be read.
- [ ] Watch Android vitals and TestFlight or App Store crash reports for a few days before
      completing the rollout.

## Read a crash report

Administrators download the reports of the app under **Admin**, on the overview (Phase 146). The `stack` of a report has places in
the built code, such as `index.android.bundle:1:123456`. The source map of the same build turns them into files and lines:

```powershell
cd mobile
Get-Content stack.txt | npx metro-symbolicate android/app/build/generated/sourcemaps/react/release/index.android.bundle.map
```

`stack.txt` is the text of `stack`. The report's `appVersion` and `build` say which build it was; the map of another build gives
wrong lines. Each build overwrites the map, so copy it to a safe place with every store release.
