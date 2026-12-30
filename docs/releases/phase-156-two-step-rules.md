# Phase 156: Requiring two-step sign-in, and help for a lost phone

An organization can now require [two-step sign-in](phase-155-codes-from-an-authenticator-app.md) from its members, and an installation
from its administrators. Both start on a day you choose, so people have time to set it up. An administrator can reset it for
someone who lost their phone.

## Requiring it in an organization

**Organization → Settings → Two-step sign-in**, for people who manage the organization:

1. Set it up for your own account first. The page refuses the rule otherwise.
2. Turn on **Members must use two-step sign-in** and choose the day.
3. Decide whether **Signing in with another service is enough** (on by default). It covers Google, Microsoft, Apple and the
   organization's own sign-in (SSO).

Until that day, members who still have to do something see a reminder on every page, in the web app and the mobile app. From
that day on they can only set it up, sign out, manage their own account or leave the organization. Once it is set up,
Ruentis opens again.

The rule holds back the whole app, not only the organization's chats, because messages, search and notifications mix
everything a person can see. **Guests are not included.** People who manage members see on the **Members** page who uses it.

## Requiring it from administrators

**Admin → Settings → Sign-up & access**. Choose the day, and whether another sign-in service is enough. An empty day
switches the rule off.

It applies to everybody who can open a part of the administration, also through a group. From that day on, the
administration stays closed for them until they set it up. Their chats keep working.

## Who uses it, and resetting it

Under **Admin → Users**, the details of a person say whether two-step sign-in is on, and the list can be filtered by it.

**Reset two-step sign-in** is for someone who lost their phone and the recovery codes:

- Make sure first that the request really comes from that person.
- They are signed out everywhere, get an email and can sign in with the password alone.
- The audit log records who did it (`admin.user.two_step_reset`).
- Nobody can reset their own. Owners of an organization cannot reset it either: the account may belong to other
  organizations too.

If a rule applies to that person, they set it up again right after signing in.

**The last administrator lost their phone:** the operator of the server runs
[`turn-off-two-step`](../installation.md#someone-lost-their-phone-and-recovery-codes). The administrator signs in with the password, sets
it up again, and the administration opens.

## Upgrading

- The database gets three new columns (migration `Phase156TwoStepRules`). Make a backup as usual.
- Both rules are off until someone turns them on.
- Update the server and the web app together. The mobile app needs a new build: an older one only shows errors when a rule
  holds the person back.
- **Sign-ins from before the upgrade do not count.** Ruentis did not record then how a person signed in. When a rule applies, they
  are asked to sign in once more, even if their two-step sign-in is on.
- **Going back** to an earlier version switches the rules off in effect.

## Known limits

- Ruentis cannot see whether Google, Microsoft, Apple or an organization's own service asks for a second step. If you are not
  sure, turn that option off. People without a password then have to create one first.
- Days begin at midnight UTC.
- With several API servers, a new rule can take up to 15 seconds to reach the others.
- In the mobile app, two-step sign-in is still set up in the phone's browser.
- Every sign-in asked for a code. Remembering a device came with [Phase 157](phase-157-remembered-devices.md).

## For developers

- `TwoStepRuleService` decides, `EfTwoStepRuleStore` reads, and `TwoStepRuleMiddleware` holds requests back with 403
  `two_step_setup_required`. The realtime hub is covered too. Endpoints that stay open are marked with `AllowedWithoutTwoStep`.
- `user_sessions.sign_in_method` says how each session began: `Password`, `TwoStep`, `Provider` or `Unknown` (older sessions).
- `GET /api/v1/users/me` has `twoStepRule` when something is left to do: the action (`setUp`, `signInAgain` or `addPassword`), the
  day, and what is blocked.
- New: `PUT /api/v1/organizations/{id}/two-step` and `POST /api/v1/admin/users/{id}/reset-two-step`.
- Sessions that meet the rules are remembered for 15 seconds. Blocked ones never are, so the app opens at once after the setup.
