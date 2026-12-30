# Phase 164: Members from your directory

Microsoft Entra ID, Okta or another directory with SCIM 2.0 can add, rename and remove the members of an organization. When someone
leaves the company, their access ends and they are signed out everywhere.

An owner connects it under **Organization → Settings → Members from your directory**. The [guide](../directory-sync.md) has the steps for
Entra ID and Okta, and says what happens to accounts.

## In short

- The organization needs a verified domain. The directory can only add people with an address in it.
- People without an account get one. Those with one keep it as it is, and only become members.
- An account the directory created is disabled when the person leaves, unless they use it in another organization.
- New people get no email. They sign in with the organization's single sign-on, or choose a password with **Forgot your password?**
- An organization always keeps an owner: the directory cannot remove the last one.

## Single sign-on

Since Phase 163, people connect the organization's sign-in to an existing account themselves. Accounts the organization's own directory
created do not need that step the first time, as long as the person has no password or other sign-in yet.

## Upgrading

- New tables `organization_directories` and `directory_people` (migration `Phase164DirectorySync`). Make a backup as usual.
- Nothing changes until an owner connects a directory.
- If your reverse proxy passes on only certain paths, `/api/scim/` must be among them. The Docker setup already does this.

## Known limits

- **Not tried with a real Entra ID or Okta tenant yet.** The tests send the requests described in the documentation of both. Try it with one
  person first.
- Groups are not taken over. They come with Phase 165.
- A changed email address is stored for the directory, but the address of the account stays. People can keep signing in with it.
- It is set up in the web app, not in the mobile app.
