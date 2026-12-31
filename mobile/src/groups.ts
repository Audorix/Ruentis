import type { ChannelResponse, ConversationDetailResponse, ConversationSummaryResponse, ChannelDetailResponse, OrganizationResponse, UserSummary } from '@contracts';
import { plain } from './people';

/** Phase 136: who takes part in a group or channel, and what you may change there, as on the web. */

export interface Member {
  user: UserSummary;
  role: 'owner' | 'administrator' | 'manager' | 'member' | 'guest';
  /** Responsible for a partner room. */
  host: boolean;
}

export interface Place {
  kind: 'group' | 'channel' | 'other';
  myRole: Member['role'];
  /** Adding and removing people; in a group its name and description too. */
  canManage: boolean;
  members: Member[];
}

/** What the details page shows. A channel's own answer says more than its conversation; without it, nothing can be changed. */
export function placeOf(detail: ConversationDetailResponse, channel: ChannelDetailResponse | null): Place {
  const { conversation, participants } = detail;
  if (conversation.type === 'channel') {
    const manager = (role: Member['role']): Member['role'] => (role === 'owner' || role === 'administrator' ? 'manager' : role);
    return {
      kind: 'channel',
      myRole: channel?.channel.myRole ?? manager(conversation.myRole),
      canManage: channel?.channel.canManage ?? false,
      members: channel
        ? channel.members.map((m) => ({ user: m.user, role: m.role, host: m.user.id === channel.channel.hostUserId }))
        : participants.map((p) => ({ user: p.user, role: manager(p.role), host: false })),
    };
  }
  return {
    kind: conversation.type === 'group' ? 'group' : 'other',
    myRole: conversation.myRole,
    canManage: conversation.type === 'group' && (conversation.myRole === 'owner' || conversation.myRole === 'administrator'),
    members: participants.map((p) => ({ user: p.user, role: p.role, host: false })),
  };
}

/** What you may do with one person: the roles to offer, and whether you may remove them. */
export function memberActions(place: Pick<Place, 'kind' | 'myRole' | 'canManage'>, member: Member, meId: string | undefined): { roles: Member['role'][]; remove: boolean } {
  if (!place.canManage || member.user.id === meId) return { roles: [], remove: false };
  // Phase 170: a bot never manages anything; whoever manages the place can take it out.
  if (member.user.bot) return { roles: [], remove: true };
  if (place.kind === 'channel') {
    return { roles: member.role === 'guest' || member.host ? [] : [member.role === 'manager' ? 'member' : 'manager'], remove: true };
  }
  const owner = place.myRole === 'owner';
  return {
    roles: owner ? (['owner', 'administrator', 'member'] as const).filter((r) => r !== member.role) : [],
    remove: owner || member.role === 'member',
  };
}

/** People to choose from, by name: without yourself, those already in, and deleted accounts. */
export function candidates(people: readonly UserSummary[], inside: ReadonlySet<string>, query: string): UserSummary[] {
  const text = plain(query.trim());
  const seen = new Set(inside);
  return people
    .filter((p) => {
      if (p.deleted || seen.has(p.id)) return false;
      seen.add(p.id);
      return plain(p.displayName).includes(text);
    })
    .sort((a, b) => a.displayName.localeCompare(b.displayName));
}

/** The channels of a workspace by what you can do with them, most recently active first. */
export function channelLists(channels: readonly ChannelResponse[], query: string) {
  const text = plain(query.trim());
  const found = channels
    .filter((c) => plain(c.name).includes(text) || plain(c.description ?? '').includes(text))
    .sort((a, b) => b.lastActivityAtUtc.localeCompare(a.lastActivityAtUtc));
  return {
    joined: found.filter((c) => c.joined && !c.archivedAtUtc),
    discover: found.filter((c) => !c.joined && !c.archivedAtUtc),
    archived: found.filter((c) => !!c.archivedAtUtc),
  };
}

/** Where to start looking for channels: where your most recently active one is, otherwise the first organization. */
export function startPlace(
  conversations: readonly Pick<ConversationSummaryResponse, 'type' | 'organizationId' | 'workspaceId' | 'lastActivityAtUtc'>[],
  organizations: readonly Pick<OrganizationResponse, 'id'>[],
): { organizationId: string; workspaceId: string | null } | null {
  const latest = conversations
    .filter((c) => c.type === 'channel' && organizations.some((o) => o.id === c.organizationId))
    .sort((a, b) => b.lastActivityAtUtc.localeCompare(a.lastActivityAtUtc))[0];
  if (latest) return { organizationId: latest.organizationId!, workspaceId: latest.workspaceId ?? null };
  return organizations[0] ? { organizationId: organizations[0].id, workspaceId: null } : null;
}
