# Phase 172: Ready for an outage

Ruentis works in an office network without internet. This was tested with the internet cut. The [guide](../standby-chat.md) prepares the
server, the network and the people, and has a checklist for a practice run.

## In short

- **Tested without any way out**, with files on the server's disk and on an S3-compatible server in the same network: signing in, staying
  signed in, messages arriving in an open window, files, search, new groups and website chat. The server was restarted during the outage.
- **Administrators see who depends on another sign-in service:** Admin → Users → **No password or passkey**.
- **Signing in no longer waits for the mail server.** On a new device it took up to 10 seconds when the mail server did not answer. It
  now waits 2 seconds at most, and the email about the new device goes out in the background.
- **Fixed:** when the same recovery code was sent twice at the same moment, the sign-in could end in a server error.

## The test

`scripts/outage-test.sh` starts a throwaway installation with Docker in a network without a way out: PostgreSQL, Ruentis, HTTPS with a
certificate authority of its own, and an S3-compatible server (SeaweedFS). Outside services are set up, but accept connections and never
answer, as often happens in an outage: the mail server, Turnstile, Google sign-in and browser notifications. Every step has to finish
within 5 seconds.

## Upgrading

Nothing to do. There is no new setting and no change to the database.

## Known limits

- Notifications to phones and closed browsers go through Google, Apple and other browser makers, and stop without internet.
- "Forgot your password?" with Turnstile answers after 10 seconds that it is not available.
- Not tested: a real office network with its own DNS, phones on its Wi-Fi, and the mobile app with a server that is cut off. The practice
  run in the guide covers these.
- If the server stops within a minute after a sign-in while the mail server is slow, the email about the new device is not sent.
