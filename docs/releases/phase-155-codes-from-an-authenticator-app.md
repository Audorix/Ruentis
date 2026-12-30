# Phase 155: Codes from an authenticator app

Someone who learns your password can no longer open your account with it. Signing in also asks for a code from an app on your
phone, if you turn this on.

## Turning it on

**My profile → Security → Two-step sign-in → Turn on**, in the web app:

1. Confirm your password.
2. Scan the QR code with an authenticator app, such as Google Authenticator, Microsoft Authenticator or 1Password. You can type
   the key instead, or open the app directly when you are on your phone.
3. Enter the code the app shows. Your other devices are signed out, and you get an email.
4. Save the ten recovery codes. They are shown only once.

The code used for turning it on does not work again. For the next sign-in, wait for the next one (up to 30 seconds).

## Signing in

- After the password, the web app and the mobile app ask for the 6-digit code.
- **No phone at hand?** Use a recovery code. Each works once. The page shows how many are left and creates new ones.
- **Wrong codes** count like wrong passwords: after five, the account is locked for 15 minutes (`Identity:MaxFailedAccessAttempts`,
  `Identity:LockoutDuration`).
- **A new password** does not switch it off: after a password reset, signing in still asks for the code.
- Google, Microsoft, Apple and an organization's own sign-in do not ask. They have their own second step. Accounts without a
  password see this in place of the button.

Turning it off, and new recovery codes, need the password and a code.

## Phone and recovery codes lost

The operator of the server turns it off. The person then signs in with the password alone and gets an email:

```sh
dotnet Audorix.Ruentis.Api.dll turn-off-two-step someone@example.org
```

With Docker, run it in the `api` container: `docker compose … exec api dotnet Audorix.Ruentis.Api.dll turn-off-two-step someone@example.org`.

Make sure first that the request really comes from that person. This also lets the last administrator back in.

## Upgrading

No new settings and no database changes. Update the server and the web app together. The mobile app needs a new build:
an older one shows a message in place of asking for the code, so people who use it should wait before turning this on.

**Going back to 2.0.0** switches the second step off in effect: that version does not know it and only asks for the password.

New package: `uqr` (MIT) draws the QR code in the browser. The key is not sent to any other service.

## Known limits

- It is turned on and off in the web app. The mobile app only asks for the code.
- Every sign-in asked for a code. Remembering a device came with [Phase 157](phase-157-remembered-devices.md). Requiring it and resetting it for others came with
  [Phase 156](phase-156-two-step-rules.md).
- The clocks of phone and server may differ by up to 30 seconds.
- The key and the recovery codes are encrypted in the database, but the key for that is in the same database until Phase 159.

## For developers

- `TwoStepService` has the rules, `IdentityTwoStepCredentials` stores and checks, `TotpCodes` computes the codes (RFC 6238).
- Everything is kept in `user_tokens`, so deleting an account removes it. The last used 30-second step is stored: a code works
  once. Of two requests with the same code, the account's concurrency stamp lets one through.
- `POST /api/v1/auth/login` answers 401 `two_step_required` when the password is right and the code is missing. The client
  repeats the request with `code`. Nothing is kept between the two.
- The setup key travels in an encrypted ticket for 15 minutes and is stored only with the first correct code.
- Audit log: `auth.two_step_enabled`, `auth.two_step_disabled`, `auth.two_step_recovery_codes_replaced`; sign-ins say whether the
  app or a recovery code was used, and failed ones say `wrong_code`.
