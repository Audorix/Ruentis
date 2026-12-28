# Phase 142: Sharing into the app

Knock Twice now stands in the phone's share sheet. Send a photo, a file, a link or a text from any other app to a chat.

## What people see

1. In another app, choose **Share** and then **Knock Twice**.
2. Pick a chat. The screen shows what is being shared and has a search.
3. The chat opens with the text in its message field and the files attached. Change or add something and press **Send**.

- Nothing is sent, and no file leaves the phone, before a chat is picked. The message goes out with **Send**.
- Text is added below a draft that is already there.
- Several photos or files can be shared at once, up to the server's limit for one message.
- Photos in the iPhone's HEIC format are turned into JPEG on the phone, because servers and many browsers do not take HEIC.
- Shared while signed out, it waits until the person has signed in, as long as the app stays open.
- The app does not open a shared link, so the website does not learn from it that somebody shares its address.

Website conversations and archived channels are not in the list, as when forwarding a message.

## Upgrading

The server needs no update. The app needs a new build, with one new package: `expo-image-manipulator` (MIT).

**iPhone builds need new set up at Apple first.** The share sheet starts a small extension with an identifier and a
provisioning profile of its own. Register both identifiers with the app group, create both profiles again and add the
secret `IOS_SHARE_PROFILE_BASE64`: see [Release the mobile app](../mobile-release.md#ios). Without it, the release workflow
stops and says so.

## Known limits

- The iPhone part was not run: there was no Mac. The tests generate its Xcode project and check signing, app group and name.
- The share sheet lists the app, not single chats.
- If one shared file is too large, or there are too many, none is attached. The app says why.
- Sharing needs a connection for files. Text works offline and waits in the outbox after **Send**.
- On Android, text that an app sends along with a photo is not taken over, only the photo.
- On iPhones, the way the extension opens the app is common but not offered by Apple for this purpose. If an iOS version stops
  it, the share waits until the person opens the app.

## For developers

- `expo-sharing` receives the share. `mobile/src/incomingShare.ts` reads it, keeps copies in the app's cache and hands them to
  the chat's `Composer`; `src/IncomingShares.tsx` opens `src/app/share.tsx` once the person is signed in.
- The copies are erased after the upload, when the person cancels, at sign-out and when the app starts.
- `mobile/plugins/withIncomingShares.js` adds checks to Android's `MainActivity`: a share is not taken twice when the app is
  opened again from the recent apps, a shared text file arrives as a file, and another app cannot make Knock Twice attach one of
  its own private files.
- `mobile/plugins/withStoreSigning.js` signs the app and the extension, each with its own profile.

## To check on real phones

1. Share one photo, several photos, a PDF, a link and a selected text, with the app closed and with it open.
2. Share while signed out, sign in, and pick the chat.
3. Share to the chat that is open, with something typed in it already.
4. Cancel, then open the app from the recent apps: the share does not come back.
5. On an iPhone, share a photo from Photos: it arrives as JPEG.
