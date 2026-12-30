# Phase 163: Outside security test

**Prepared; the test itself is still to be done** by people who did not work on Ruentis. They get a [brief](../security-test.md) and a
script that sets up an installation for them. Before that we looked for the likely weak spots ourselves and fixed what we found.

## What was wrong and is fixed

**Signing in**

- Whoever ran an organization's own sign-in could open every existing account with an email address of that organization. Now each person
  connects that sign-in to their account once, while signed in the usual way, and gets an email about it.
- A Microsoft account with an address nobody had checked could open the account with that address. Now such an address is confirmed by email.
- Someone could create an account with another person's address and wait for them to confirm it. The link now also asks for the password.
- Google, Microsoft, Apple and organization sign-in could create accounts although registration was closed or by invitation only.
- After signing in with one of them, a prepared link could lead to another website.
- Wrong passwords when changing the password or deleting the account did not count towards the lock-out.

**Who sees what**

- People who were removed from an organization, or whose access to a website case had ended, could still get notifications and emails with
  a part of new messages.
- They could join again just by signing in, if their email domain joins automatically, and kept the rights of its access groups.
- Someone who invites people could give them a higher role than their own. Who manages users could make an administrator of the
  installation, and who manages groups could add themself to one with more rights.

**What the server reads and calls**

- The address of an organization's sign-in service, and those for browser notifications, could point into the server's own network.
- Prepared Slack exports, office files and emails could keep the server busy or fill its memory.
- The web pages now have a Content-Security-Policy: scripts only from the installation itself.
- `node-forge` in the mobile project is updated.

## Upgrading

There is no database change.

- **Organization sign-in:** members who already use it notice nothing. Someone with an account who uses it for the first time sees a page
  to connect it.
- **An identity provider in your own network** needs `Integrations__AllowPrivateNetworks=true`. That applies to webhooks and AI providers
  of all organizations too.
- **Closed registration** now also applies to Google, Microsoft and Apple. Invited people can still join.
- **Confirmation links** that are on their way ask for the password.
- **Your own nginx settings:** take over the `Content-Security-Policy` lines from `docker/nginx/default.conf`.

Look once at **Admin → Users** and at the members of your organizations: is there anyone with a role or group you did not give them?

## Known limits

They are in the [brief](../security-test.md#what-we-know-already), so that the testers do not spend time on them.

## For developers

- [ADR-068](../ADR.md#adr-068-other-peoples-sign-in-services-do-not-open-existing-accounts); API: `auth/organization-sso/connect`, `password`
  in `auth/confirm-email`.
- `OpenEndpointTests` holds the reviewed list of endpoints that work without signing in. A new one fails the test until it is added.
- Requests to addresses that people enter go through `PublicHttp`.
