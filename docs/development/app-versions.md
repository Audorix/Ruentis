# App and server versions

One mobile app meets servers of many versions, because everybody runs their own. These are the rules for keeping them
working together, and what to do when the app starts to depend on something new. Decided in
[ADR-060](../ADR.md#adr-060-how-long-app-and-server-versions-work-together).

## The rule

- A new **app** works with every server released in the last **12 months**.
- A new **server** works with every app released in the last **12 months**.
- The first public app needs **Knock Twice 2.0**.
- Older than that, the app shows a page that says which side to update, and does nothing else.

## How it works

`GET /api/v1/auth/config` has an `app` object, readable before signing in:

| Field | Meaning |
| --- | --- |
| `apiLevel` | A number that rises when a release adds something the app depends on. Level 1 is Knock Twice 2.0. |
| `minimumVersion` | The oldest app this server works with. |
| `nextMinimumVersion`, `nextMinimumFrom` | The next change of it and its day, or null. |

The server's values are in `src/Api/Audorix.KnockTwice.Api/AppCompatibility.cs`. The app's are in `mobile/src/versions.ts`:
the list of levels, the level it needs, and the level a later app will need.

A level is used instead of the server's version, so that the version stays unknown to people who are not signed in.

## The app uses something new of the server

1. Raise `ApiLevel` by one, once for each server release, and add the level to `serverLevels` with the server version that
   will have it.
2. Hide what needs it on older servers: `serverHas(config, 2) && <NewThing />`. Do not let people tap something that fails.
3. When the server version is released, enter its day in `released`.

What depends on an installation's settings, such as translation, keeps its own answer from the server.

## The app stops working with old servers

1. A level may become necessary **12 months after its release**, at the earliest.
2. Before that, set `nextNeeded` in an app release, with the day. Administrators of older servers then see a notice.
3. On that day or later, raise `neededLevel` and remove the `serverHas` checks for it.

## The server stops working with old apps

1. An app version may become the minimum **12 months after its release**, at the earliest.
2. Before that, set `NextMinimumVersion` and `NextMinimumFrom` in a server release. People with older apps see a notice.
3. On that day or later, raise `MinimumVersion`.

Until then, do not remove or rename anything in `/api/v1` or the live events that an app of the last 12 months uses. New
fields and new kinds of entries are fine.

A security problem may need a faster change. Say so in the changelog.

`mobile/src/__tests__/versions-test.ts` checks that the two files agree, that this app and this server work together, and
that a level is not needed too early. The rule for `MinimumVersion` is not checked by a test.
