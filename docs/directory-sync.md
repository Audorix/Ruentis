# Members from your directory (SCIM)

Your company's directory, such as Microsoft Entra ID or Okta, can manage who belongs to an organization in Ruentis. People you assign
there become members. When you remove or block someone, their access ends and they are signed out everywhere.

Any directory that supports SCIM 2.0 can be used. This is about *who is a member*. How people sign in is a separate setting:
**Organization single sign-on**, on the same page. The two work well together.

## Before you start

- You are an **owner** of the organization. Administrators cannot connect a directory, because it can also remove owners.
- The organization has a **verified domain** (**Organization → Settings**). The directory can only add people with an address in one of
  its verified domains.
- Ruentis has a public address with HTTPS that the directory can reach. In a private network, Microsoft and Okta offer an agent.
- Registration is **Open** or **Invitation only** (**Admin → Settings**). With closed registration, the directory can add only people who
  already have an account.

## Connecting

Under **Organization → Settings → Members from your directory**, choose **Connect a directory**. You get an address, such as
`https://chat.example.com/api/scim/v2`, and a secret token. The token is shown once. Treat it like an administrator's password.

### Microsoft Entra ID

1. In the Entra admin center, open **Enterprise applications → New application → Create your own application**, and choose the kind
   that is not in the gallery.
2. Open **Provisioning** in it and choose automatic provisioning. Enter the address as **Tenant URL** and the token as **Secret token**.
   Choose **Test connection**.
3. Under **Mappings**, leave **Provision Microsoft Entra ID Groups** on if you want to use [groups](#groups). Switch it off otherwise.
4. Check the mapping for people. `emails[type eq "work"].value` must contain the address people use in Ruentis. Without it, `userName` is used.
5. Under **Users and groups**, assign the people, or groups with the people directly in them. Try one with **Provision on demand**, then start provisioning.

Entra ID sends changes at intervals, usually about every 40 minutes. When someone must lose access at once, use **Provision on demand** for
that person, or remove them in Ruentis yourself.

### Okta

1. Add an app that supports SCIM 2.0 with a token in the header, or switch on SCIM provisioning in your own app integration.
2. Enter the address as **SCIM connector base URL**, `userName` as **Unique identifier field for users**, and the token as bearer token.
   Test it.
3. Under **To App**, switch on **Create Users**, **Update User Attributes** and **Deactivate Users**.
4. Assign the people.
5. If you want to use [groups](#groups), choose them under **Push Groups**.

## What happens to people

| In the directory | In Ruentis |
| --- | --- |
| Someone is assigned, without an account | An account is created, and they are a member in the first workspace |
| Someone is assigned who has an account with that address | Their account becomes a member. They keep their name, password and role |
| The name changes | It changes in Ruentis too, if the directory created the account |
| Someone is switched off, unassigned or deleted | The membership ends, with workspaces, teams, channels, access groups and the support role. They are signed out on all devices. What they wrote stays |
| The same person is switched on again | They are a member again, in the first workspace, with what their groups give |

**The account itself.** If the directory created the account and it is not used in another organization, it is disabled when the person
leaves, and enabled when they return. Accounts that people made themselves are never disabled: they lose access to your organization only.

**First sign-in.** Ruentis sends new people no email. Tell them the address:

- With the organization's own single sign-on, they just sign in with it.
- Otherwise they choose **Forgot your password?** on the sign-in page and set a password.

**People you invited yourself**, such as partners, are not touched. The directory only manages the people it sent.

**Roles and workspaces** you give in Ruentis, or through groups of the directory.

## Groups

A group of the directory can give its people:

- **Administrator of the organization.** Owners are only made by hand.
- **A group with roles**, one of those you made for the organization.
- **Workspaces**, as a member or an administrator.

The directory sends the groups. They appear under **Groups from the directory** and give nothing until you say so:

1. Choose **Change** next to the group and pick what it gives.
2. Choose **Show what changes**. You see who gets or loses what. Nothing has happened yet.
3. Choose **Save and apply**. If something changed since you looked, Ruentis asks you to look again.

From then on, whoever joins the group in the directory gets the same, and whoever leaves it loses it.

- **Only what the directory gave is taken away.** A role or workspace you gave someone by hand stays, also when a group gives it too.
- **Someone in several groups** gets everything these groups give, and keeps what another of their groups still gives.
- **If you take something away by hand** that a group gives, the person gets it back with the next change to their groups. Change the
  group instead.
- **If a group is deleted in the directory**, its people lose what it gave.
- **Owners stay owners**, whatever group they are in.
- Every new member is in the first workspace, with or without groups.
- Groups inside groups are not supported. Assign the groups that contain the people directly.

## When something is refused

The directory shows the reason in its provisioning log.

| Reason | What to do |
| --- | --- |
| The address is not in a verified domain | Verify the domain, or leave the person out |
| Nobody has confirmed the address of an existing account | The person chooses **Forgot your password?** once. After that the directory can add them |
| Registration is closed | An installation administrator chooses **Invitation only** |
| The person is the only owner | Make someone else an owner first. Ruentis never leaves an organization without one |

## Token, disconnecting and the record

- **Make a new token** when someone who knew it leaves, or when it may have become known. The old one stops working at once.
- **Disconnect** ends the connection. Members keep everything they have, and you manage them yourself from then on. What you chose for the
  directory's groups is deleted.
- If you remove a member by hand, the directory can bring them back with its next change. Remove them in the directory.
- The audit log records when a directory is connected or disconnected, everyone it adds or removes, what you
  chose for a group, and every right a group gave or took away.
- After restoring an older backup, start a full synchronization in the directory: people who left since then are members again until it runs.

## For developers

The endpoints are below `/api/scim/v2`, with `Authorization: Bearer ktdr_…`:

- `Users`: `GET` (with `filter`, `startIndex`, `count` up to 200), `POST`, `PUT`, `PATCH` and `DELETE`.
- `ServiceProviderConfig`, `ResourceTypes` and `Schemas`: `GET`.
- `Groups`: the same. `PATCH` answers 204. `excludedAttributes=members` leaves the people out.

Filters can compare `id`, `userName`, `externalId` and `emails[type eq "work"].value` with `eq`, joined by `and`; for groups `id`, `displayName`, `externalId` and `members`. Kept are `userName`,
`externalId`, `displayName`, `name`, the work address and `active`; other attributes, also passwords, are ignored. Errors use the format of
RFC 7644. A group cannot contain someone the directory has not sent, and names of groups are unique in an organization. A body can have 256 KB, for groups 2 MB, and one address can send 3,000 requests a minute.
