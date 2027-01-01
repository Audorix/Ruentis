import type { CrashReport } from '../crashLog';
import type {
  AccountDeletionCheckResponse,
  AttachmentLimitsResponse,
  AttachmentResponse,
  AuthConfigurationResponse,
  AwaitingReplyItemResponse,
  ChannelDetailResponse,
  ChannelResponse,
  ContactRequestResponse,
  ContactResponse,
  ConversationDetailResponse,
  ConversationEntryResponse,
  ConversationHistoryResponse,
  ConversationSummaryResponse,
  CurrentUserResponse,
  DeletedMessagesResponse,
  MeetingNotesResponse,
  MentionPageResponse,
  MyGuestInvitationResponse,
  MyInvitationResponse,
  NativePushConfigurationResponse,
  NotificationLevel,
  OrganizationMembersResponse,
  OrganizationResponse,
  OrganizationSsoSignInResponse,
  ParticipantRole,
  PrivateAttachmentResponse,
  PrivateChatDetailResponse,
  PrivateChatResponse,
  PrivateMessageResponse,
  QuietHours,
  PinnedFileResponse,
  PinnedMessageResponse,
  ReactionResponse,
  ReportReason,
  SavedPageResponse,
  SavedReplyResponse,
  SearchResponse,
  SessionResponse,
  SupportConversationResponse,
  SupportHelpAvailabilityResponse,
  SupportHelpKind,
  SupportHelpResponse,
  SupportInboxPageResponse,
  SupportNoteResponse,
  SupportPriority,
  SupportStatus,
  SupportTagResponse,
  ThreadResponse,
  TranscriptionAvailability,
  TranslationAvailability,
  UserSummary,
  VoiceTranscript,
  WorkspaceMemberResponse,
  WorkspaceResponse,
} from '@contracts';
import { ApiClient, ApiError } from './client';
import { assignment, inboxQuery, type InboxFilter } from '../support';
import type { SaveNotes } from '../chat/notesDraft';
import { FileUpload } from './fileUpload';

const notesOf = (attachmentId: string) => `/api/v1/attachments/${encodeURIComponent(attachmentId)}/notes`;
const transcriptOf = (attachmentId: string) => `/api/v1/attachments/${encodeURIComponent(attachmentId)}/transcript`;

/** Whether the answer is a Ruentis server's configuration, of any version. */
export const isConfiguration = (config: AuthConfigurationResponse | undefined): config is AuthConfigurationResponse =>
  typeof config?.passwordMinimumLength === 'number';

/** Throws unless a Ruentis server answers at this address. */
export async function checkServer(address: string): Promise<void> {
  if (!isConfiguration(await ruentis.config(new ApiClient(address)))) throw new Error('not Ruentis');
}

/** The calls the app makes, typed with the web app's contracts. */
export const ruentis = {
  /** Answers only on a Ruentis server: used to check the address before signing in. */
  config: (api: ApiClient) => api.get<AuthConfigurationResponse>('/api/v1/auth/config'),

  async me(api: ApiClient): Promise<CurrentUserResponse | null> {
    try {
      return (await api.get<CurrentUserResponse>('/api/v1/users/me')) ?? null;
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) return null;
      throw error;
    }
  },

  /** `code`: the second step (Phase 155), after the answer `two_step_required`. */
  async signIn(api: ApiClient, email: string, password: string, code?: string, rememberDevice?: boolean): Promise<CurrentUserResponse> {
    const user = await api.send<CurrentUserResponse>('POST', '/api/v1/auth/login', { email, password, rememberMe: true, code, rememberDevice });
    api.resetCsrf();
    return user!;
  },

  /** Exchanges the code from the phone's browser for a session (Phase 134). */
  async completeAppSignIn(api: ApiClient, code: string, verifier: string): Promise<CurrentUserResponse> {
    const user = await api.send<CurrentUserResponse>('POST', '/api/v1/auth/app/session', { code, verifier });
    api.resetCsrf();
    return user!;
  },

  /** The organization that signs in addresses of this email domain; only the domain is sent. */
  organizationSso: async (api: ApiClient, domain: string) =>
    (await api.get<OrganizationSsoSignInResponse>(`/api/v1/auth/organization-sso?domain=${encodeURIComponent(domain)}`))!,

  deletionCheck: async (api: ApiClient) => (await api.get<AccountDeletionCheckResponse>('/api/v1/users/me/deletion'))!,

  async deleteAccount(api: ApiClient, confirmation: { password?: string; confirmEmail?: string }): Promise<void> {
    await api.send('POST', '/api/v1/users/me/deletion', confirmation);
    api.resetCsrf();
  },

  async signOut(api: ApiClient): Promise<void> {
    try {
      await api.send('POST', '/api/v1/auth/logout');
    } finally {
      api.resetCsrf();
    }
  },

  conversations: async (api: ApiClient) => (await api.get<ConversationSummaryResponse[]>('/api/v1/conversations')) ?? [],

  // People, contacts and requests (Phase 130).
  contacts: async (api: ApiClient) => (await api.get<ContactResponse[]>('/api/v1/contacts')) ?? [],

  contactRequests: async (api: ApiClient) => (await api.get<ContactRequestResponse[]>('/api/v1/contacts/requests')) ?? [],

  /** Anyone by exact email address; names only match people in your organizations. */
  findPeople: async (api: ApiClient, query: string) => (await api.get<UserSummary[]>(`/api/v1/users/search?q=${encodeURIComponent(query)}`)) ?? [],

  /** Asking someone who already asked you makes you contacts at once. */
  requestContact: async (api: ApiClient, userId: string) =>
    (await api.send<{ status: 'pending' | 'accepted' }>('POST', '/api/v1/contacts/requests', { userId }))!.status,

  acceptContact: (api: ApiClient, requestId: string) => api.send('POST', `/api/v1/contacts/requests/${encodeURIComponent(requestId)}/accept`),

  declineContact: (api: ApiClient, requestId: string) => api.send('POST', `/api/v1/contacts/requests/${encodeURIComponent(requestId)}/reject`),

  cancelContactRequest: (api: ApiClient, requestId: string) => api.send('DELETE', `/api/v1/contacts/requests/${encodeURIComponent(requestId)}`),

  /** Phase 131: people you blocked. */
  blockedPeople: async (api: ApiClient) => (await api.get<ContactResponse[]>('/api/v1/contacts/blocked')) ?? [],

  block: (api: ApiClient, userId: string) => api.send('POST', `/api/v1/contacts/${encodeURIComponent(userId)}/block`),

  unblock: (api: ApiClient, userId: string) => api.send('DELETE', `/api/v1/contacts/${encodeURIComponent(userId)}/block`),

  /** Reports a message, or with only a person that person. */
  report: (api: ApiClient, report: { conversationId: string | null; messageId: string | null; userId: string; reason: ReportReason; comment: string | null }) =>
    api.send('POST', '/api/v1/reports', report),

  organizations: async (api: ApiClient) => (await api.get<OrganizationResponse[]>('/api/v1/organizations')) ?? [],

  organizationMembers: async (api: ApiClient, organizationId: string) =>
    (await api.get<OrganizationMembersResponse>(`/api/v1/organizations/${encodeURIComponent(organizationId)}/members`))?.members ?? [],

  /** Opens the direct chat, or creates it: personal with a contact, inside the organization with a colleague. */
  openDirect: async (api: ApiClient, userId: string, organizationId: string | null) =>
    (await api.send<ConversationSummaryResponse>('POST', '/api/v1/conversations/direct', { userId, organizationId }))!,

  // Groups (Phase 136 in the app).
  /** Personal among contacts, or inside an organization among its members; you become its owner. */
  createGroup: async (api: ApiClient, title: string, userIds: readonly string[], organizationId: string | null) =>
    (await api.send<ConversationSummaryResponse>('POST', '/api/v1/conversations/groups', { title, userIds, organizationId }))!,

  updateGroup: (api: ApiClient, conversationId: string, changes: { title: string; description: string }) => api.send('PUT', conversation(conversationId), changes),

  addParticipants: (api: ApiClient, conversationId: string, userIds: readonly string[]) => api.send('POST', `${conversation(conversationId)}/participants`, { userIds }),

  removeParticipant: (api: ApiClient, conversationId: string, userId: string) => api.send('DELETE', `${conversation(conversationId)}/participants/${encodeURIComponent(userId)}`),

  setParticipantRole: (api: ApiClient, conversationId: string, userId: string, role: ParticipantRole) =>
    api.send('PUT', `${conversation(conversationId)}/participants/${encodeURIComponent(userId)}`, { role }),

  leaveGroup: (api: ApiClient, conversationId: string) => api.send('POST', `${conversation(conversationId)}/leave`),

  setNotificationLevel: (api: ApiClient, conversationId: string, notificationLevel: NotificationLevel) => api.send('PUT', `${conversation(conversationId)}/settings`, { notificationLevel }),

  // Channels (Phase 136 in the app).
  workspaces: async (api: ApiClient, organizationId: string) => (await api.get<WorkspaceResponse[]>(`${organization(organizationId)}/workspaces`)) ?? [],

  workspaceMembers: async (api: ApiClient, organizationId: string, workspaceId: string) =>
    (await api.get<WorkspaceMemberResponse[]>(`${organization(organizationId)}/workspaces/${encodeURIComponent(workspaceId)}/members`)) ?? [],

  /** The channels you can see in a workspace, joined or not. */
  channels: async (api: ApiClient, organizationId: string, workspaceId: string) =>
    (await api.get<ChannelResponse[]>(`${organization(organizationId)}/workspaces/${encodeURIComponent(workspaceId)}/channels`)) ?? [],

  channel: async (api: ApiClient, channelId: string) => (await api.get<ChannelDetailResponse>(channel(channelId)))!,

  joinChannel: (api: ApiClient, channelId: string) => api.send('POST', `${channel(channelId)}/join`),

  leaveChannel: (api: ApiClient, channelId: string) => api.send('POST', `${channel(channelId)}/leave`),

  addChannelMembers: (api: ApiClient, channelId: string, userIds: readonly string[]) => api.send('POST', `${channel(channelId)}/members`, { userIds }),

  removeChannelMember: (api: ApiClient, channelId: string, userId: string) => api.send('DELETE', `${channel(channelId)}/members/${encodeURIComponent(userId)}`),

  setChannelManager: (api: ApiClient, channelId: string, userId: string, manager: boolean) =>
    api.send('PUT', `${channel(channelId)}/members/${encodeURIComponent(userId)}`, { manager }),

  // Invitations addressed to you (Phase 136 in the app): to an organization, or as a guest to one room.
  invitations: async (api: ApiClient) => (await api.get<MyInvitationResponse[]>('/api/v1/organizations/invitations')) ?? [],

  guestInvitations: async (api: ApiClient) => (await api.get<MyGuestInvitationResponse[]>('/api/v1/guest-invitations')) ?? [],

  acceptInvitation: (api: ApiClient, invitationId: string) => api.send('POST', `/api/v1/organizations/invitations/${encodeURIComponent(invitationId)}/accept`),

  declineInvitation: (api: ApiClient, invitationId: string) => api.send('POST', `/api/v1/organizations/invitations/${encodeURIComponent(invitationId)}/decline`),

  /** Returns the room you may enter now. */
  acceptGuestInvitation: async (api: ApiClient, invitationId: string) =>
    (await api.send<{ conversationId: string }>('POST', `/api/v1/guest-invitations/${encodeURIComponent(invitationId)}/accept`))!.conversationId,

  declineGuestInvitation: (api: ApiClient, invitationId: string) => api.send('POST', `/api/v1/guest-invitations/${encodeURIComponent(invitationId)}/decline`),

  history: async (api: ApiClient, conversationId: string, before?: string) =>
    (await api.get<ConversationHistoryResponse>(
      `${conversation(conversationId)}/history${before ? `?before=${encodeURIComponent(before)}` : ''}`,
    )) ?? { items: [], nextCursor: null, hasMore: false },

  /** The same client message id on every retry: the server stores the message once. */
  send: async (api: ApiClient, conversationId: string, message: OutgoingMessage) =>
    (await api.send<ConversationEntryResponse>('POST', `${conversation(conversationId)}/messages`, {
      clientMessageId: message.clientMessageId,
      body: message.body,
      replyToId: message.replyToId ?? null,
      attachmentIds: message.attachmentIds ?? [],
      threadRootId: message.threadRootId ?? null,
      alsoInConversation: message.alsoInConversation ?? false,
      mentionUserIds: message.mentionUserIds ?? [],
    }))!,

  // Edit, delete, restore and forward (Phase 132 in the app).
  edit: async (api: ApiClient, conversationId: string, messageId: string, body: string) =>
    (await api.send<ConversationEntryResponse>('PUT', message(conversationId, messageId), { body }))!,

  deleteMessage: (api: ApiClient, conversationId: string, messageId: string) => api.send('DELETE', message(conversationId, messageId)),

  /** What you deleted here and can still restore; nobody else sees it. */
  deletedMessages: async (api: ApiClient, conversationId: string) =>
    (await api.get<DeletedMessagesResponse>(`${conversation(conversationId)}/deleted-messages`)) ?? { windowDays: 0, items: [] },

  restore: async (api: ApiClient, conversationId: string, messageId: string) =>
    (await api.send<ConversationEntryResponse>('POST', `${message(conversationId, messageId)}/restore`))!,

  /** Sends a copy to another conversation. The same client message id on every retry, so there is one copy. */
  forward: (api: ApiClient, conversationId: string, messageId: string, copy: { targetConversationId: string; clientMessageId: string; comment?: string }) =>
    api.send('POST', `${message(conversationId, messageId)}/forward`, copy),

  /** One message, for the quote above the text field when it is not loaded. */
  message: async (api: ApiClient, conversationId: string, messageId: string) =>
    (await api.get<{ items: ConversationEntryResponse[] }>(`${message(conversationId, messageId)}/context?size=0`))?.items.find((e) => e.id === messageId) ?? null,

  /** This phone has the messages up to there (ADR-023). */
  markDelivered: (api: ApiClient, conversationId: string, sequence: number) => api.send('POST', `${conversation(conversationId)}/delivered`, { sequence }),
  markRead: (api: ApiClient, conversationId: string, sequence: number) => api.send('POST', `${conversation(conversationId)}/read`, { sequence }),

  detail: async (api: ApiClient, conversationId: string) => (await api.get<ConversationDetailResponse>(conversation(conversationId)))!,

  // Files (Phase 7 endpoints).
  limits: async (api: ApiClient) => (await api.get<AttachmentLimitsResponse>('/api/v1/attachments/limits'))!,

  /** Uploads a picked file as a multipart form, like the web app. */
  async upload(api: ApiClient, conversationId: string, file: LocalFile): Promise<AttachmentResponse> {
    return (await api.send<AttachmentResponse>('POST', `${conversation(conversationId)}/attachments`, new FileUpload(file.name, () => file.blob.bytes())))!;
  },

  attachment: async (api: ApiClient, attachmentId: string) => (await api.get<AttachmentResponse>(attachment(attachmentId)))!,

  /** Removes an upload that was not sent. */
  discardUpload: (api: ApiClient, attachmentId: string) => api.send('DELETE', attachment(attachmentId)),

  contentPath: (attachmentId: string) => `${attachment(attachmentId)}/content`,

  // Reactions and threads (Phase 16).
  setReaction: async (api: ApiClient, conversationId: string, messageId: string, emoji: string, reacted: boolean) =>
    (await api.send<ReactionResponse[]>('PUT', `${message(conversationId, messageId)}/reactions`, { emoji, reacted })) ?? [],

  thread: async (api: ApiClient, conversationId: string, messageId: string, before?: string) =>
    (await api.get<ThreadResponse>(`${message(conversationId, messageId)}/thread${before ? `?before=${encodeURIComponent(before)}` : ''}`))!,

  markThreadRead: (api: ApiClient, conversationId: string, messageId: string, sequence: number) =>
    api.send('POST', `${message(conversationId, messageId)}/thread/read`, { sequence }),

  followThread: (api: ApiClient, conversationId: string, messageId: string, following: boolean) =>
    api.send('PUT', `${message(conversationId, messageId)}/thread/follow`, { following }),

  // Pins for everyone (Phases 18 and 71).
  pins: async (api: ApiClient, conversationId: string) => (await api.get<PinnedMessageResponse[]>(`${conversation(conversationId)}/pins`)) ?? [],

  filePins: async (api: ApiClient, conversationId: string) => (await api.get<PinnedFileResponse[]>(`${conversation(conversationId)}/pins/files`)) ?? [],

  /** The person's own archive (Phase 77); nobody else sees it. */
  setArchived: (api: ApiClient, conversationId: string, archived: boolean) =>
    api.send('PUT', `${conversation(conversationId)}/archived`, { archived }),

  setPinned: (api: ApiClient, conversationId: string, messageId: string, pinned: boolean) =>
    api.send('PUT', `${message(conversationId, messageId)}/pin`, { pinned }),

  setFilePinned: (api: ApiClient, conversationId: string, attachmentId: string, pinned: boolean) =>
    api.send('PUT', `${conversation(conversationId)}/files/${encodeURIComponent(attachmentId)}/pin`, { pinned }),

  // Translation (Phases 88 and 89).
  translation: async (api: ApiClient, conversationId: string) => (await api.get<TranslationAvailability>(`${conversation(conversationId)}/translation`)) ?? null,

  /** For this person only, on all their devices. */
  setAutomaticTranslation: async (api: ApiClient, conversationId: string, automatic: boolean) =>
    (await api.send<TranslationAvailability>('PUT', `${conversation(conversationId)}/translation`, { automatic }))!,

  translate: async (api: ApiClient, conversationId: string, messageId: string, targetLanguage: string) =>
    (await api.send<{ translation: string }>('POST', `${message(conversationId, messageId)}/translate`, { targetLanguage }))!.translation,

  // Voice notes as text (Phase 92).
  transcription: async (api: ApiClient, conversationId: string) => (await api.get<TranscriptionAvailability>(`${conversation(conversationId)}/transcription`)) ?? null,

  transcript: async (api: ApiClient, attachmentId: string) => (await api.get<VoiceTranscript>(transcriptOf(attachmentId)))!,

  askForTranscript: async (api: ApiClient, attachmentId: string) => (await api.send<VoiceTranscript>('POST', transcriptOf(attachmentId)))!,

  cancelTranscript: async (api: ApiClient, attachmentId: string) => (await api.send<VoiceTranscript>('POST', `${transcriptOf(attachmentId)}/cancel`))!,

  // Phase 94: for whoever sent the recording or manages the conversation.
  correctTranscript: async (api: ApiClient, attachmentId: string, body: { revision: number; text?: string; lines?: string[]; approve: boolean }) =>
    (await api.send<VoiceTranscript>('PUT', transcriptOf(attachmentId), body))!,

  approveTranscript: async (api: ApiClient, attachmentId: string, revision: number, approved: boolean) =>
    (await api.send<VoiceTranscript>('PUT', `${transcriptOf(attachmentId)}/approval`, { revision, approved }))!,

  // Meeting notes (Phase 95).
  notes: async (api: ApiClient, attachmentId: string) => (await api.get<MeetingNotesResponse>(notesOf(attachmentId)))!,

  writeNotes: async (api: ApiClient, attachmentId: string) => (await api.send<MeetingNotesResponse>('POST', notesOf(attachmentId)))!,

  cancelNotes: async (api: ApiClient, attachmentId: string) => (await api.send<MeetingNotesResponse>('POST', `${notesOf(attachmentId)}/cancel`))!,

  saveNotes: async (api: ApiClient, attachmentId: string, body: SaveNotes) => (await api.send<MeetingNotesResponse>('PUT', notesOf(attachmentId), body))!,

  deleteNotes: (api: ApiClient, attachmentId: string, revision: number) => api.send('DELETE', `${notesOf(attachmentId)}?revision=${revision}`),

  // Drafts (Phase 20): one per conversation and thread, shared by every device.
  drafts: async (api: ApiClient) => (await api.get<DraftResponse[]>('/api/v1/drafts')) ?? [],

  /** Empty text without a reply target removes the draft. */
  saveDraft: (api: ApiClient, conversationId: string, draft: { body: string; replyToId?: string | null; threadRootId?: string | null }) =>
    api.send('PUT', `${conversation(conversationId)}/draft`, { body: draft.body, replyToId: draft.replyToId ?? null, threadRootId: draft.threadRootId ?? null }),

  // Saved messages (Phase 18), scheduled messages and reminders (Phase 20); Phase 145 in the app.
  setSaved: (api: ApiClient, conversationId: string, messageId: string, saved: boolean) => api.send('PUT', `${message(conversationId, messageId)}/saved`, { saved }),
  saved: async (api: ApiClient, before?: string | null): Promise<SavedPageResponse> =>
    (await api.get<SavedPageResponse>(`/api/v1/saved${before ? `?before=${encodeURIComponent(before)}` : ''}`)) ?? { items: [], nextCursor: null, hasMore: false },

  schedule: async (api: ApiClient, conversationId: string, message: Omit<OutgoingMessage, 'clientMessageId'> & { sendAtUtc: string }) =>
    (await api.send<ScheduledMessageResponse>('POST', `${conversation(conversationId)}/scheduled`, message))!,
  scheduled: async (api: ApiClient) => (await api.get<ScheduledMessageResponse[]>('/api/v1/scheduled')) ?? [],
  changeScheduled: async (api: ApiClient, id: string, body: string, sendAtUtc: string) =>
    (await api.send<ScheduledMessageResponse>('PUT', `/api/v1/scheduled/${encodeURIComponent(id)}`, { body, sendAtUtc }))!,
  /** Cancels a waiting message, or removes one that could not be sent. */
  removeScheduled: (api: ApiClient, id: string) => api.send('DELETE', `/api/v1/scheduled/${encodeURIComponent(id)}`),

  remind: (api: ApiClient, conversationId: string, messageId: string, remindAtUtc: string) =>
    api.send('POST', `${message(conversationId, messageId)}/reminder`, { remindAtUtc }),
  reminders: async (api: ApiClient) => (await api.get<ReminderResponse[]>('/api/v1/reminders')) ?? [],
  /** Done, or cancelled before its time. */
  removeReminder: (api: ApiClient, id: string) => api.send('DELETE', `/api/v1/reminders/${encodeURIComponent(id)}`),

  // Phase 146: only after the person agreed.
  reportCrash: (api: ApiClient, report: CrashReport) => api.send('POST', '/api/v1/app-crashes', report),

  // Search (Phase 14): every word may be the start of a word; newest first.
  async search(api: ApiClient, query: string, options: { hasFiles?: boolean; cursor?: string | null } = {}): Promise<SearchResponse> {
    const params = [`q=${encodeURIComponent(query)}`];
    if (options.hasFiles !== undefined) params.push(`hasFiles=${options.hasFiles}`);
    if (options.cursor) params.push(`cursor=${encodeURIComponent(options.cursor)}`);
    return (await api.get<SearchResponse>(`/api/v1/search?${params.join('&')}`)) ?? { items: [], nextCursor: null };
  },

  // Activity (Phases 17 and 65).
  mentions: async (api: ApiClient, before?: string | null) =>
    (await api.get<MentionPageResponse>(`/api/v1/mentions${before ? `?before=${encodeURIComponent(before)}` : ''}`)) ?? { items: [], nextCursor: null, hasMore: false },

  unreadMentions: async (api: ApiClient) => (await api.get<{ unread: number }>('/api/v1/mentions/unread'))?.unread ?? 0,

  needsReply: async (api: ApiClient) => (await api.get<AwaitingReplyItemResponse[]>('/api/v1/activity/needs-reply')) ?? [],

  // Push to this phone (Phase 74).
  pushConfiguration: async (api: ApiClient): Promise<NativePushConfigurationResponse> =>
    (await api.get<NativePushConfigurationResponse>('/api/v1/notifications/devices')) ?? { platforms: [], gatewayServer: null },

  registerDevice: (api: ApiClient, platform: 'android' | 'ios', token: string, key?: string) =>
    api.send('POST', '/api/v1/notifications/devices', { platform, token, ...(key ? { key } : {}) }),

  unregisterDevice: (api: ApiClient, platform: 'android' | 'ios', token: string) => api.send('POST', '/api/v1/notifications/devices/remove', { platform, token }),

  /** Quiet hours, previews and the reading language (Phases 15, 66 and 89); returns the updated user. */
  savePreferences: async (api: ApiClient, change: { quietHours?: QuietHours; notificationPreviews?: boolean; translationLanguage?: string }) =>
    (await api.send<CurrentUserResponse>('PUT', '/api/v1/users/me/preferences', change))!,

  // Profile and security (Phase 143 in the app).
  saveProfile: async (api: ApiClient, displayName: string, handle?: string) =>
    (await api.send<CurrentUserResponse>('PUT', '/api/v1/users/me', handle === undefined ? { displayName } : { displayName, handle }))!,
  savePhoto: async (api: ApiClient, photo: LocalFile) =>
    (await api.send<CurrentUserResponse>('POST', '/api/v1/users/me/photo', new FileUpload(photo.name, () => photo.blob.bytes())))!,
  /** Takes away a photo or a drawn picture. */
  useInitials: async (api: ApiClient) => (await api.send<CurrentUserResponse>('DELETE', '/api/v1/users/me/photo'))!,
  changePassword: (api: ApiClient, currentPassword: string, newPassword: string) => api.send('POST', '/api/v1/users/me/password', { currentPassword, newPassword }),
  sessions: async (api: ApiClient) => (await api.get<SessionResponse[]>('/api/v1/auth/sessions')) ?? [],
  endSession: (api: ApiClient, id: string) => api.send('DELETE', `/api/v1/auth/sessions/${encodeURIComponent(id)}`),
  endOtherSessions: (api: ApiClient) => api.send('POST', '/api/v1/auth/sessions/revoke-others'),

  // Temporary private chats (Phase 144 in the app).
  privateChats: async (api: ApiClient) => (await api.get<PrivateChatResponse[]>('/api/v1/private-chats')) ?? [],
  startPrivateChat: async (api: ApiClient, userId: string, organizationId?: string) =>
    (await api.send<PrivateChatResponse>('POST', '/api/v1/private-chats', organizationId ? { userId, organizationId } : { userId }))!,
  privateChat: async (api: ApiClient, id: string) => (await api.get<PrivateChatDetailResponse>(privateChat(id)))!,
  acceptPrivateChat: async (api: ApiClient, id: string) => (await api.send<PrivateChatResponse>('POST', `${privateChat(id)}/accept`))!,
  /** Ends the chat or takes back the invitation (who started it), or declines it. */
  endPrivateChat: (api: ApiClient, id: string) => api.send('DELETE', privateChat(id)),
  sendPrivateMessage: async (api: ApiClient, id: string, message: { clientMessageId: string; body: string; attachmentIds: string[] }) =>
    (await api.send<PrivateMessageResponse>('POST', `${privateChat(id)}/messages`, message))!,
  uploadPrivateFile: async (api: ApiClient, id: string, file: LocalFile) =>
    (await api.send<PrivateAttachmentResponse>('POST', `${privateChat(id)}/attachments`, new FileUpload(file.name, () => file.blob.bytes())))!,
  privateContentPath: (id: string, fileId: string) => `${privateChat(id)}/attachments/${encodeURIComponent(fileId)}/content`,

  // The support desk (Phase 141 in the app).
  supportInbox: async (api: ApiClient, organizationId: string, filter: InboxFilter) =>
    (await api.get<SupportInboxPageResponse>(`${organization(organizationId)}/support/inbox?${inboxQuery(filter)}`))!,

  supportAgents: async (api: ApiClient, organizationId: string) => (await api.get<{ agents: SupportAgentResponse[] }>(`${organization(organizationId)}/support/agents`))?.agents ?? [],

  setAvailability: (api: ApiClient, organizationId: string, availability: SupportAvailability) =>
    api.send('PUT', `${organization(organizationId)}/support/me/availability`, { availability }),

  savedReplies: async (api: ApiClient, organizationId: string) => (await api.get<SavedReplyResponse[]>(`${organization(organizationId)}/support/saved-replies`)) ?? [],

  supportTags: async (api: ApiClient, organizationId: string) => (await api.get<SupportTagResponse[]>(`${organization(organizationId)}/support/tags`)) ?? [],

  supportCase: async (api: ApiClient, id: string) => (await api.get<SupportConversationResponse>(supportCase(id)))!,

  /** The whole history for support staff, taking part or not. */
  supportHistory: async (api: ApiClient, id: string, before?: string) =>
    (await api.get<ConversationHistoryResponse>(`${supportCase(id)}/history${before ? `?before=${encodeURIComponent(before)}` : ''}`)) ?? { items: [], nextCursor: null, hasMore: false },

  /** Whether AI can draft texts in the case, and who would receive it (Phase 97). */
  caseHelp: async (api: ApiClient, id: string) => (await api.get<SupportHelpAvailabilityResponse>(`${supportCase(id)}/help`))!,
  /** Takes up to a minute. Nothing is sent to the customer or saved. */
  draftForCase: async (api: ApiClient, id: string, kind: SupportHelpKind, language: string) => (await api.send<SupportHelpResponse>('POST', `${supportCase(id)}/help`, { kind, language }, 75000))!,

  /** Internal: the customer never sees them. */
  supportNotes: async (api: ApiClient, id: string) => (await api.get<SupportNoteResponse[]>(`${supportCase(id)}/notes`)) ?? [],

  addSupportNote: async (api: ApiClient, id: string, body: string) => (await api.send<SupportNoteResponse>('POST', `${supportCase(id)}/notes`, { body }))!,

  /** To answer without becoming responsible for the case. */
  joinCase: async (api: ApiClient, id: string) => (await api.send<SupportConversationResponse>('POST', `${supportCase(id)}/join`))!,

  /** Refused when somebody else was faster. */
  claimCase: async (api: ApiClient, id: string) => (await api.send<SupportConversationResponse>('POST', `${supportCase(id)}/claim`))!,

  assignCase: async (api: ApiClient, id: string, change: ReturnType<typeof assignment>) => (await api.send<SupportConversationResponse>('PUT', `${supportCase(id)}/assignee`, change))!,

  /** One of its properties; the customer sees none of them. */
  changeCase: async (
    api: ApiClient,
    id: string,
    change: { status: SupportStatus } | { priority: SupportPriority } | { subject: string | null } | { tags: readonly string[] },
  ) => (await api.send<SupportConversationResponse>('PUT', `${supportCase(id)}/${Object.keys(change)[0]}`, change))!,

  /** Marks what you were sent, up to the sequence, as answered without a reply. */
  markReplyDone: (api: ApiClient, conversationId: string, sequence: number) =>
    api.send('PUT', `${conversation(conversationId)}/reply-done`, { sequence }),
};

export type SupportAvailability = 'available' | 'away' | 'offline';

/** An agent's availability, connection and load (the web app's business API; not in the shared contracts file). */
export interface SupportAgentResponse {
  user: UserSummary;
  availability: SupportAvailability;
  online: boolean;
  capacity: number;
  openCases: number;
  pendingCases: number;
}

/** A saved draft (the web app's planning API; not in the shared contracts file). */
export interface DraftResponse {
  conversationId: string;
  threadRootId: string | null;
  body: string;
  replyToId: string | null;
  updatedAtUtc: string;
}

/** A message that goes out later, or one that could not be sent at its time (web Phase 20). */
export interface ScheduledMessageResponse {
  id: string;
  conversationId: string;
  conversationType: string | null;
  conversationTitle: string | null;
  body: string;
  sendAtUtc: string;
  status: 'pending' | 'failed';
  failureCode: string | null;
  fileCount: number;
  threadRootId: string | null;
  replyToId: string | null;
}

export interface ReminderResponse {
  id: string;
  conversationId: string;
  conversationType: string;
  conversationTitle: string | null;
  entry: ConversationEntryResponse;
  remindAtUtc: string;
  status: 'pending' | 'due';
}

export interface OutgoingMessage {
  clientMessageId: string;
  body: string;
  /** The message it answers with a quote. */
  replyToId?: string | null;
  attachmentIds?: string[];
  /** Participants whose "@Name" is in the text; the server reads @everyone and @here itself. */
  mentionUserIds?: string[];
  threadRootId?: string | null;
  alsoInConversation?: boolean;
}

/** A picked photo or document, still on the device. */
export interface LocalFile {
  uri: string;
  name: string;
  type: string;
  size?: number;
  /** The file's content (an expo-file-system `File`, read when the request is sent). */
  blob: { bytes: () => Promise<Uint8Array> };
  /** Phase 142: removes the app's own copy of a shared file once it is no longer needed. */
  discard?: () => void;
}

const conversation = (id: string) => `/api/v1/conversations/${encodeURIComponent(id)}`;
const message = (conversationId: string, messageId: string) => `${conversation(conversationId)}/messages/${encodeURIComponent(messageId)}`;
const privateChat = (id: string) => `/api/v1/private-chats/${encodeURIComponent(id)}`;
const organization = (id: string) => `/api/v1/organizations/${encodeURIComponent(id)}`;
const supportCase = (id: string) => `/api/v1/support/conversations/${encodeURIComponent(id)}`;
const channel = (id: string) => `/api/v1/channels/${encodeURIComponent(id)}`;
const attachment = (id: string) => `/api/v1/attachments/${encodeURIComponent(id)}`;
