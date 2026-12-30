# Phase 165: Groups from your directory

Groups in Microsoft Entra ID, Okta or another directory with SCIM 2.0 can now decide what people get in Ruentis: administrator of the
organization, a group with roles, and workspaces.

An owner chooses this under **Organization → Settings → Members from your directory → Groups from the directory**. The
[guide](../directory-sync.md#groups) has the details.

## In short

- A group gives nothing until an owner says what.
- Before saving, you see who gets or loses what. If something changes in between, you look again.
- Whoever joins the group gets it at once, and whoever leaves loses it.
- What you gave someone by hand stays. Groups never make owners and never change them.
- The audit log has an entry for every right given or taken away.

## Upgrading

- New tables `directory_groups`, `directory_group_members`, `directory_group_workspaces` and `directory_grants`, and a new column in
  `organization_directories` (migration `Phase165DirectoryGroups`). Make a backup as usual.
- Nothing changes until your directory sends groups and an owner chooses what they give. Switch on groups in the directory if you switched
  them off for Phase 164.
- A group can be sent with everyone in it. If your reverse proxy limits request bodies, allow at least 2 MB for `/api/scim/`.

## Known limits

- **Not tried with a real Entra ID or Okta tenant yet.** The tests send the requests described in the documentation of both. Try it with one
  small group first.
- A directory group can give one group with roles, not several. Groups that belong to a workspace cannot be chosen.
- The support role is still given in Ruentis.
- Groups inside groups are not supported.
- The preview lists the first 200 changes, and counts all.
