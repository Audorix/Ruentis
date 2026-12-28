# Phase 139: Photos, sound and video in the app

Photos, voice notes and videos open in the mobile app instead of in another one, and the app can take photos and record
voice notes.

## What people see

- **Photos** open on the whole screen. Two fingers or a double tap enlarge them, and the other photos of the same message are
  a swipe away. **Share** hands a photo to another app, or saves it.
- **Voice notes and other sound** play in the chat: play and pause, going to another place, and 1.5 and double speed. One
  plays at a time, and it stops when you leave the chat.
- **Videos** play on the whole screen.
- **+ → Take a photo** opens the camera. The photo is sent like any other file, and is not added to the phone's photos.
- **The microphone** takes the place of **Send** while the field is empty. It records a voice note of up to 5 minutes. After
  **Stop** you can listen to it, record it again or discard it; nothing leaves the phone until **Send**.
- Files a phone cannot play say so, and still open in another app.

The phone asks for the camera and the microphone the first time each is used. After a refusal, the app says where to allow
it. Nothing plays or records in the background.

## Voice notes from the web

Chrome and Edge recorded voice notes in a format that iPhones cannot play (WebM). They now record AAC, as Safari and the app
do. Firefox cannot, so its voice notes still open in another app on an iPhone, and so do older ones.

## Upgrading

- The app needs a new build. The server needs no update for it, but voice notes from the web play on iPhones only after one.
- There is no database change and no new setting. An installation that lists `Attachments:AllowedExtensions` itself must have
  `m4a` there; without it, the app says that the server takes no voice notes, and browsers record as before.
- **Before publishing in the stores:** the app now has the camera and microphone permissions. Update the privacy answers in
  both stores ([Publishing the mobile app](../mobile-release.md)).

## Known limits

- A file is downloaded whole before it plays, so a large video takes a moment. The phone's players cannot use the app's
  session, and there are no public links to files.
- Videos have no preview picture in the chat, and the length of a voice note shows once it was played.
- A recording that was not sent is lost when you leave the chat.
- If Android closes the app while the camera is open, which happens on phones with little memory, the photo has to be taken
  again.

## For developers

- `src/app/media.tsx` is the viewer, with `ZoomablePicture.tsx`; `chat/playback.ts` is the app's one player, `AudioPlayer.tsx`
  its controls, and `VoiceNote.tsx` records. The rules without a screen are in `mediaRules.ts`.
- New packages: `expo-audio`, `expo-video` and `expo-keep-awake`. Their background modes are switched off in `app.config.ts`.
- `api/fileUpload.ts` writes the upload itself. Expo's form sends the type Android gives a file, and Android calls `.m4a`
  "audio/mpeg", which the server refuses. This also corrects `.m4a` files picked with **+**.
- `plugins/withOptionalCamera.js` keeps the app available in Google Play for devices without a camera or microphone.

## Checked

Tried in an Android 15 emulator against a local server: a 48-megapixel photo, swiping, enlarging and sharing; a video; sound in
AAC and WebM, and a file that cannot be played; taking and sending a photo; refusing and allowing the microphone; recording,
listening, cancelling, sending, leaving the app during a recording, and sending without a connection; a banner over an open
photo. The emulator ran without sound, so nobody has heard a recording. Pinching with two fingers was not tried, and nothing
was tried on an iPhone.

## To check on real phones

1. Open a large photo, enlarge it, and swipe between several.
2. Play a voice note recorded in Chrome, in Safari and on the other kind of phone; on an iPhone also with the silent switch on.
3. Record a voice note and take a photo, and open both on the web. During a recording, take a call.
4. Refuse the camera and the microphone, then allow them in the phone's settings.
