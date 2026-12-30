# Phase 157: Remembered devices, and emails about new ones

People with [two-step sign-in](phase-155-codes-from-an-authenticator-app.md) no longer need a code every time on their own computer
or phone. Everyone gets an email when someone signs in to their account on a device they have not used before.

## Skipping the code on your own device

When Ruentis asks for the code, tick **Don't ask for a code on this device for 30 days**. Until then, signing in there only takes
the password. The mobile app has the same switch. Do not use it on a shared computer.

The 30 days count from the code, not from the last sign-in. After that, Ruentis asks for a code once more.

**My profile → Security → Remembered devices** shows where no code is asked, and until when. **Forget** asks for a code there
again; the person stays signed in on that device.

Ruentis also forgets devices by itself:

| What happens | What is forgotten |
| --- | --- |
| You sign out a device under **My profile → Sessions** | That device |
| You sign out all other sessions, or change your password | Every device except this one |
| Your password is reset by email, or an administrator resets your two-step sign-in or ends your sessions | Every device |
| You turn two-step sign-in off | Every device |
| You sign out on the device itself | Nothing |

A remembered device meets the [rules of an organization or installation](phase-156-two-step-rules.md) that require two-step sign-in.

## Email about a new device

The email names the browser and system, such as "Firefox on Windows", and the time in UTC. If it was not you, change your
password and sign out that device; the email links to the list. It covers every way to sign in: password, Google, Microsoft,
Apple, an organization's own sign-in, and the mobile app.

The first sign-in to a new account sends no email. A browser counts as new again after its cookies are deleted, and so does
every private window.

## Settings

Both are under **Admin → Settings → Sign-up & access → Devices** and apply at once.

| Setting | Default | |
| --- | --- | --- |
| `Identity:RememberedDeviceDays` | `30` | 0–365 days. `0` asks for a code at every sign-in. A lower number also applies to devices that are already remembered. |
| `Identity:NewDeviceEmail` | `true` | `false` sends no email about new devices. |

## Upgrading

- New table `user_devices` and column `user_sessions.device_id` (migration `Phase157RememberedDevices`). Make a backup as usual.
- **Everyone gets one email per device after the upgrade**, at the next sign-in there, because Ruentis did not know their devices
  before. Tell your people, or turn the email off for the first weeks.
- The switch in the mobile app needs a new build. An older app keeps working and asks for a code every time.

## Known limits

- The email has no place and no IP address. Ruentis does not store IP addresses.
- If the mail server does not answer, the first sign-in on a device can take up to 10 seconds longer. It still works, but
  that email is not sent again.
- The list of remembered devices is in the web app. The mobile app has only the switch.
- Someone who can copy the cookies of a browser can copy the remembered device too. They still need the password.

## For developers

- `DeviceService` decides and `EfDeviceStore` reads. The device proves itself with a random secret in the cookie
  `chatx.device.<end of the person's id>` (HttpOnly, 400 days, only sent to `/api/v1/auth`). The database holds its SHA-256 hash.
- `POST /api/v1/auth/login` takes `rememberDevice`, which only counts together with a valid `code`. `GET /api/v1/auth/config` has
  `rememberedDeviceDays`.
- New: `GET` and `DELETE /api/v1/users/me/two-step/devices`, and `DELETE /api/v1/users/me/two-step/devices/{id}`.
- Audit log: `auth.device_forgotten`, and `second_step: remembered_device` on a sign-in without a code.
- Devices nobody signed in on for 400 days are deleted, and all of them when the account is deleted.
- `RememberedDeviceTests` checks that a stolen password alone does not open an account on another device, after a password reset,
  or with an expired or forgotten device.
