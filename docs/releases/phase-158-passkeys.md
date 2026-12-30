# Phase 158: Passkeys and security keys

Sign in with your fingerprint, face or PIN, or with a hardware key such as a YubiKey, instead of a password and a code.

## Adding a passkey

**My profile → Security → Passkeys → Add a passkey**, in the web app:

1. Enter a name, such as "Work laptop", and your current password. With
   [two-step sign-in](phase-155-codes-from-an-authenticator-app.md) you also need a code.
2. The browser asks where to keep the passkey: on this device, on your phone, in your password manager or on a security key.

You get an email whenever one is added or removed. You can have up to 20, and rename them at any time. "Also works on your other
devices" means that your password manager or your Google, Apple or Microsoft account shares it between your devices.

## Signing in

Choose **Sign in with a passkey** on the sign-in page. You need no email address, no password and no code.

In the mobile app, the same button opens the server's page in the phone's browser. After that you are back in the app, signed in.

**Your password keeps working.** Turn on two-step sign-in too: otherwise someone who steals the password can still sign in
with it alone.

## When something is lost

| What happened | What to do |
| --- | --- |
| You lost a device or security key | Remove its passkey under **Security**, and sign the device out under **Sessions** |
| You forgot your password | Reset it by email as usual. Your passkeys stay |
| You lost everything | An administrator resets it under **Admin → Users**, or the operator runs `turn-off-two-step <email>`. Both remove the passkeys too, and the person signs in with the password alone |

## When two-step sign-in is required

A passkey meets the [rules of an organization or installation](phase-156-two-step-rules.md), because it is a device plus a
fingerprint, face or PIN. Someone who has a passkey but no codes then has to sign in with the passkey; the password alone does not
open anything. They cannot remove their last passkey while the rule applies, unless they turn on codes first.

Member lists and **Admin → Users** show "Signs in with a passkey" or "With a passkey" for them.

## What it needs

- **The address in `App:PublicBaseUrl`, with HTTPS.** Passkeys belong to its domain. They are not offered when it is an IP address or
  has no HTTPS (only `localhost` works without), or when someone opens Ruentis at another address.
- **Changing that domain makes every passkey stop working.** People sign in with their password and add new ones. Tell them
  before you move, above all those without two-step codes when a rule requires two-step sign-in: an administrator has to reset them.
- An account with a password. Whoever signs in with Google, Microsoft, Apple or an organization's service uses the second step there.

## Upgrading

- New table `user_passkeys` (migration `Phase158Passkeys`). Make a backup as usual.
- There is nothing to configure if `App:PublicBaseUrl` is right.
- The button in the mobile app needs a new build. An older app keeps working without it.

## Known limits

- Passkeys are added in the web app, not in the mobile app.
- Removing a passkey in Ruentis does not delete it from the device or password manager. It stays in the list there, but does not
  work any more.
- Ruentis does not check which maker a security key comes from.
- Removing a passkey does not end sessions that are already signed in.

## For developers

- `PasskeyService` decides, and `IdentityPasskeys` stores and checks with the passkey support of ASP.NET Core Identity.
  See [ADR-063](../ADR.md#adr-063-passkeys-with-aspnet-core-identity-and-tickets-instead-of-cookies).
- `GET /api/v1/auth/config` has `passkeyDomain`; it is null when passkeys are not offered.
- Signing in: `POST /api/v1/auth/passkey/options`, then `POST /api/v1/auth/passkey`. For the app: `GET /api/v1/auth/passkey/app?app=…` opens
  the page, `POST /api/v1/auth/passkey/app` answers with the address that leads back.
- Managing: `/api/v1/users/me/passkeys`.
- Audit log: `auth.passkey_added` and `auth.passkey_removed`. A session signed in this way has the method `Passkey`.
- `PasskeyTests` uses `SoftwareAuthenticator`, a security key made of code. It checks that a changed, foreign, repeated or late
  answer is refused.
