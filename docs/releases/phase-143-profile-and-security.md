# Phase 143: Profile and security in the app

What people had to open the web for now works on the phone, and the app can be locked.

## Profile

**Settings → My profile** changes your display name, Display ID and photo. Pick a photo or take one, crop it with the phone's
own editor, or go back to your initials.

## Password and signed-in devices

- **Password** changes the password and signs you out everywhere else. People who sign in only with Google, Microsoft, Apple or
  an organization see how to add a password.
- **Where you are signed in** lists your devices with the sign-in and the last activity. End one of them, or all others.
  A phone that is signed out this way gets no more notifications.
- New sign-ins from the app are listed as **Knock Twice app on Android** or **on iOS**. They used to say "Browser".

## App lock

**Settings → Lock the app** asks for your fingerprint or face, or the phone's PIN.

- It locks when the app starts, and after you leave it: at once, or after 1, 5 or 15 minutes (1 minute at first).
- The chat you were in stays as it was, with what you typed. Messages that arrive while the app is locked do not count as read.
- Turning the lock on or off, or changing the time, asks for the owner too.
- The lock belongs to this phone and is off on others. Signing out removes it.
- Locked out? The lock page can sign you out. That deletes drafts and unsent messages on the phone.

## Hidden in the app switcher

**Hide chats in the app switcher** keeps messages out of the list of recent apps. It works without the lock, and turning the
lock on turns it on too. Screenshots stay possible, except on Android 12 and earlier, where the system offers only both together.

## Upgrading

The app needs a new build. It works with the server you have; an updated server also names the app in the list of devices. There
are no new settings or database changes.

New packages, both from Expo (MIT): `expo-local-authentication` and, on iPhones only, `expo-screen-capture`. iPhones ask once for
permission to use Face ID. Android gets the permissions for fingerprint and face, which it does not ask about.

## Known limits

- The lock keeps people out who hold your unlocked phone. It does not encrypt what the app keeps on the phone.
- Notifications still show messages, and can be answered, while the app is locked. **Show message text** turns the text off.
- With **At once**, choosing a photo or file in another screen of the phone also locks the app. Your place in the chat is kept.
- Drawn pictures and profile links are made on the web. The app shows a drawn picture and can remove it.
- Devices signed in before the server update keep their old name until they sign in again. This phone always says
  **Knock Twice app**.
- The iPhone part was not run: there was no Mac.

## For developers

- `mobile/src/appLock.ts` has the rules, `src/LockGate.tsx` the page in front of the screens, `src/phoneOwner.ts` the calls to
  the phone. Screens that mark messages as read ask `appLock.visible()` first and catch up with `useOnVisible`.
- `mobile/modules/app-privacy` is a small native module for Android's app switcher. `expo-screen-capture` is left out there
  (`expo.autolinking` in `package.json`), because it asks for access to photos, which Google Play restricts.
- `ClientDescription` on the server recognises the app by its `User-Agent`.

## To check on real phones

1. Turn the lock on and close the app: it asks at the next start, and no chat shows before.
2. Leave the app for less and for more than the chosen time, with a photo or a menu open.
3. Cancel the fingerprint, use the PIN instead, and try with a wrong finger several times.
4. Look at the app switcher with hiding on and off.
5. Remove the phone's screen lock, then open the app.
6. Change the photo, name and password, and sign out another device; look at it there.
