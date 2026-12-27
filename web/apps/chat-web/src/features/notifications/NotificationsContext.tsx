import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { navigate, useLocation } from '../../app/router';
import type { ConversationEntryResponse, ConversationSummaryResponse, MyGuestInvitationResponse, MyInvitationResponse, OpenReportsResponse, QuietHours } from '../../shared/api/contracts';
import { useAuth } from '../auth/AuthContext';
import { countUnreadMentions, listConversations } from '../conversations/conversationsApi';
import { blockedChanged, listBlocked, listRequests } from '../contacts/contactsApi';
import { countOpenReports } from '../moderation/moderationApi';
import { listMyGuestInvitations, listMyInvitations } from '../organizations/invitationsApi';
import { listReminders } from '../planning/planningApi';
import { listPrivateChats } from '../private/privateChatsApi';
import { useRealtime } from '../realtime/RealtimeContext';
import { toPlainText } from '../../shared/richText';

/**
 * Notifications (Phase 8, owner decision): unread badges and the tab title count, in-app toasts
 * for messages outside the open chat, and optional desktop notifications (profile setting plus
 * the browser's permission) while the page is hidden. Notification levels (Phase 17) apply:
 * "only mentions" notifies when you are mentioned, "nothing" never. Private
 * chat messages never show their text outside the private chat itself.
 */

export interface Toast {
  id: string;
  title: string;
  body: string;
  href: string;
  isPrivate: boolean;
}

interface NotificationsState {
  /** Unread messages across conversations that are not muted. */
  unread: number;
  /** Private chat invitations waiting for an answer. */
  invitations: number;
  /** Phase 130: contact requests waiting for your answer. */
  contactRequests: number;
  /** Phase 136: invitations to an organization, and as a guest to a room, waiting for your answer. */
  organizationInvitations: number;
  guestInvitations: number;
  /** Phase 17: mentions of you in unread messages. */
  mentions: number;
  /** Phase 20: reminders that came due and are not done yet. */
  dueReminders: number;
  /** Phase 131: ids of the people you blocked; their messages in groups and channels are hidden. */
  blocked: ReadonlySet<string>;
  /** Phase 131: reports waiting for your review. */
  openReports: OpenReportsResponse;
  toasts: readonly Toast[];
  dismiss: (id: string) => void;
}

const nobody: ReadonlySet<string> = new Set();
const noReports: OpenReportsResponse = { installation: 0, organizations: [] };
const noInvitations = { organizations: 0, guests: 0 };
const empty: NotificationsState = { unread: 0, invitations: 0, contactRequests: 0, organizationInvitations: 0, guestInvitations: 0, mentions: 0, dueReminders: 0, blocked: nobody, openReports: noReports, toasts: [], dismiss: () => undefined };

/** Whether a message mentions the user: by name, @everyone, or @here (only online people receive it live). */
export function mentionsUser(entry: ConversationEntryResponse, userId: string): boolean {
  const m = entry.mentions;
  return Boolean(m && (m.userIds.includes(userId) || m.everyone || m.here));
}
/** Minutes after midnight for "HH:mm", or null. */
function minutesOf(time: string): number | null {
  const match = /^(\d{2}):(\d{2})$/.exec(time);
  if (!match) return null;
  const minutes = Number(match[1]) * 60 + Number(match[2]);
  return minutes < 24 * 60 ? minutes : null;
}

/**
 * Phase 66: whether it is the person's quiet hours, read in their saved time zone (the browser's
 * if none). A period may run past midnight; the same start and end means never quiet.
 */
export function isQuietNow(quiet: QuietHours | undefined, now: Date = new Date()): boolean {
  if (!quiet?.enabled) return false;
  const start = minutesOf(quiet.start);
  const end = minutesOf(quiet.end);
  if (start === null || end === null || start === end) return false;
  let local: number;
  try {
    const parts = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hourCycle: 'h23', ...(quiet.timeZone ? { timeZone: quiet.timeZone } : {}) }).formatToParts(now);
    local = Number(parts.find((p) => p.type === 'hour')?.value) * 60 + Number(parts.find((p) => p.type === 'minute')?.value);
  } catch {
    local = now.getHours() * 60 + now.getMinutes();
  }
  return start < end ? local >= start && local < end : local >= start || local < end;
}

const NotificationsContext = createContext<NotificationsState>(empty);
const toastLifetimeMs = 6000;

export function desktopNotificationsSupported(): boolean {
  return typeof window !== 'undefined' && 'Notification' in window;
}

export function NotificationsProvider({ children }: { children: ReactNode }) {
  const { t, i18n } = useTranslation();
  const { user } = useAuth();
  const { client } = useRealtime();
  const { pathname, query } = useLocation();
  const [conversations, setConversations] = useState<ConversationSummaryResponse[]>([]);
  const [invitations, setInvitations] = useState(0);
  const [contactRequests, setContactRequests] = useState(0);
  const [invited, setInvited] = useState(noInvitations);
  const [mentions, setMentions] = useState(0);
  const [dueReminders, setDueReminders] = useState(0);
  const [blocked, setBlocked] = useState<ReadonlySet<string>>(nobody);
  const blockedNow = useRef(blocked);
  blockedNow.current = blocked;
  const [openReports, setOpenReports] = useState<OpenReportsResponse>(noReports);
  const [toasts, setToasts] = useState<Toast[]>([]);
  const baseTitle = useRef(typeof document !== 'undefined' ? document.title : '');
  const where = useRef({ pathname, id: query.get('id') });
  where.current = { pathname, id: query.get('id') };
  const prefs = useRef(user?.preferences);
  prefs.current = user?.preferences;
  const known = useRef(new Map<string, ConversationSummaryResponse>());

  /** Request ids already seen, so only new ones are announced; null until first loaded. */
  const knownRequests = useRef<Set<string> | null>(null);

  /** Loads the contact requests for you and returns those that are new since the last time. */
  const loadRequests = useCallback(async () => {
    const incoming = (await listRequests()).filter((r) => r.direction === 'incoming');
    const before = knownRequests.current;
    knownRequests.current = new Set(incoming.map((r) => r.id));
    setContactRequests(incoming.length);
    return before ? incoming.filter((r) => !before.has(r.id)) : [];
  }, []);

  /** The same for invitations to organizations and rooms (Phase 136). */
  const knownInvitations = useRef<Set<string> | null>(null);
  const loadInvitations = useCallback(async () => {
    const [organizations, guests] = await Promise.all([listMyInvitations(), listMyGuestInvitations()]);
    const before = knownInvitations.current;
    knownInvitations.current = new Set([...organizations, ...guests].map((i) => i.id));
    setInvited({ organizations: organizations.length, guests: guests.length });
    const isNew = (i: { id: string }) => before !== null && !before.has(i.id);
    return { organizations: organizations.filter(isNew), guests: guests.filter(isNew) };
  }, []);
  const reloadInvitations = useCallback(() => void loadInvitations().catch(() => undefined), [loadInvitations]);

  const loadBlocked = useCallback(() => {
    listBlocked().then((people) => setBlocked(new Set(people.map((p) => p.user.id))), () => undefined);
  }, []);
  const loadReports = useCallback(() => {
    countOpenReports().then(setOpenReports, () => undefined);
  }, []);

  const reload = useCallback(() => {
    listConversations().then(
      (list) => {
        known.current = new Map(list.map((c) => [c.id, c]));
        setConversations(list);
      },
      () => undefined,
    );
    listPrivateChats().then(
      (chats) => setInvitations(chats.filter((c) => c.status === 'invited' && !c.isInitiator).length),
      () => undefined,
    );
    loadRequests().catch(() => undefined);
    countUnreadMentions().then(setMentions, () => undefined);
    listReminders().then((all) => setDueReminders(all.filter((r) => r.status === 'due').length), () => undefined);
  }, [loadRequests]);

  const dismiss = useCallback((id: string) => setToasts((current) => current.filter((x) => x.id !== id)), []);

  const notify = useCallback(
    (toast: Toast, desktopBody: string) => {
      const hidden = document.visibilityState === 'hidden';
      if (!hidden) {
        setToasts((current) => [...current.filter((x) => x.href !== toast.href), toast].slice(-3));
        setTimeout(() => dismiss(toast.id), toastLifetimeMs);
        return;
      }

      if (!prefs.current?.desktopNotifications || isQuietNow(prefs.current.quietHours) || !desktopNotificationsSupported() || Notification.permission !== 'granted') return;
      try {
        const notification = new Notification(toast.title, { body: desktopBody, tag: toast.href, ...(document.documentElement.lang ? { lang: document.documentElement.lang } : {}) });
        notification.onclick = () => {
          window.focus();
          navigate(toast.href);
          notification.close();
        };
      } catch {
        // Some browsers only allow notifications from a service worker; the badge still shows.
      }
    },
    [dismiss],
  );

  useEffect(() => {
    if (!user || !client) {
      setConversations([]);
      setInvitations(0);
      setContactRequests(0);
      knownRequests.current = null;
      setInvited(noInvitations);
      knownInvitations.current = null;
      setMentions(0);
      setDueReminders(0);
      setBlocked(nobody);
      setOpenReports(noReports);
      setToasts([]);
      return;
    }

    reload();
    loadBlocked();
    window.addEventListener(blockedChanged, loadBlocked);
    loadReports();
    reloadInvitations();
    let pending: ReturnType<typeof setTimeout> | undefined;
    const soon = () => {
      if (pending) return;
      pending = setTimeout(() => {
        pending = undefined;
        reload();
      }, 400);
    };

    const off = [
      client.onMessage((type, event) => {
        soon();
        if (type !== 'MessageCreated' || event.entry.actor?.id === user.id) return;
        const conversation = known.current.get(event.conversationId);
        // Phase 131: people you blocked do not notify you (website conversations are work and stay).
        if (conversation?.type !== 'website' && event.entry.actor && blockedNow.current.has(event.entry.actor.id)) return;
        const level = conversation?.notificationLevel ?? (conversation?.muted ? 'mentions' : 'all');
        const mentioned = mentionsUser(event.entry, user.id);
        // Levels (Phase 17): "mentions" notifies only when mentioned, "nothing" never.
        if (level === 'nothing' || (level === 'mentions' && !mentioned)) return;
        // Thread replies kept out of the conversation reach followers by push and email only (ADR-030), unless they mention you.
        if (event.entry.threadRootId && !event.entry.shownInConversation && !mentioned) return;
        const open = where.current.pathname === '/conversations' && where.current.id === event.conversationId;
        if (open && document.visibilityState === 'visible') return;
        const author = event.entry.actor?.displayName ?? t('conversations.someone');
        const title = mentioned
          ? t('notifications.mentionedBy', { name: author })
          : conversation?.type === 'group' ? t('notifications.inGroup', { name: author, group: conversation.title }) : author;
        const text = toPlainText(event.entry.body) || t('notifications.sentFiles', { count: (event.entry.attachments?.length ?? 0) + (event.entry.documents?.length ?? 0) || 1 });
        notify(
          { id: event.eventId, title, body: text, href: `/conversations?id=${encodeURIComponent(event.conversationId)}`, isPrivate: false },
          prefs.current?.notificationPreviews === false ? t('notifications.newMessage') : text,
        );
      }),
      client.onConversationUpdated(soon),
      client.onReconnected(() => {
        soon();
        loadBlocked();
        loadReports();
        reloadInvitations();
      }),
      client.onReportsChanged(loadReports),
      // Phase 130: somebody wants to add you as a contact (the contacts page shows it by itself).
      client.onContactsChanged(() => {
        loadBlocked();
        loadRequests().then(
          (added) => {
            if (where.current.pathname === '/contacts' && document.visibilityState === 'visible') return;
            for (const request of added) {
              const body = t('notifications.contactRequestFrom', { name: request.user.displayName });
              notify({ id: `contact-request-${request.id}`, title: t('notifications.contactRequest'), body, href: '/contacts?tab=requests', isPrivate: false }, body);
            }
          },
          () => undefined,
        );
      }),
      // Phase 136: somebody invites you to an organization or a room (its page shows it by itself).
      client.onInvitationsChanged(() => {
        loadInvitations().then(
          (added) => {
            const tell = (id: string, href: string, body: string) => {
              if (where.current.pathname === href && document.visibilityState === 'visible') return;
              notify({ id: `invitation-${id}`, title: t('notifications.invitation'), body, href, isPrivate: false }, body);
            };
            const nameOf = (i: MyInvitationResponse | MyGuestInvitationResponse) => i.invitedBy?.displayName ?? t('conversations.someone');
            for (const i of added.organizations) tell(i.id, '/organizations', t('notifications.invitationTo', { name: nameOf(i), organization: i.organizationName }));
            for (const i of added.guests) tell(i.id, '/channels', t('channels.guestInvitation', { name: nameOf(i), channel: i.channelName, organization: i.organizationName }));
          },
          () => undefined,
        );
      }),
      client.onPlanning((event) => event.kind === 'reminders' && soon()),
      // Phase 20: a reminder came due (also shown on the desktop when the page is hidden).
      client.onReminderDue((event) => {
        soon();
        const href =
          `/conversations?id=${encodeURIComponent(event.conversationId)}&message=${encodeURIComponent(event.messageId)}` +
          (event.threadRootId ? `&thread=${encodeURIComponent(event.threadRootId)}` : '');
        const body = event.excerpt ? `${event.authorName ?? t('conversations.someone')}: ${event.excerpt}` : t('planning.reminderFrom', { name: event.authorName ?? t('conversations.someone') });
        notify(
          { id: `reminder-${event.reminderId}`, title: t('planning.reminderTitle'), body, href, isPrivate: false },
          prefs.current?.notificationPreviews === false ? t('planning.reminderFrom', { name: event.authorName ?? t('conversations.someone') }) : body,
        );
      }),
      // Phase 66: a support case was assigned to you (its own alert, which people can turn off).
      client.onSupportAssigned((event) => {
        if (prefs.current?.supportAssignmentAlerts === false) return;
        const href = `/support?org=${encodeURIComponent(event.organizationId)}&id=${encodeURIComponent(event.conversationId)}`;
        const open = where.current.pathname === '/support' && where.current.id === event.conversationId;
        if (open && document.visibilityState === 'visible') return;
        const body = event.title || t('notifications.websiteChat');
        notify(
          { id: `assigned-${event.conversationId}-${Date.now()}`, title: t(event.routed ? 'notifications.supportRouted' : 'notifications.supportAssigned'), body, href, isPrivate: false },
          body,
        );
      }),
      client.onPrivateChat((event) => {
        soon();
        if (event.status !== 'invited') return;
        // The invitation toast (PrivateChatInvites) covers the visible page; desktop only when hidden.
        if (document.visibilityState === 'hidden') {
          notify({ id: `invite-${event.chatId}`, title: t('notifications.privateInvite'), body: '', href: `/private?id=${encodeURIComponent(event.chatId)}`, isPrivate: true }, '');
        }
      }),
      client.onPrivateMessage((event) => {
        if (event.message.authorId === user.id) return;
        const open = where.current.pathname === '/private' && where.current.id === event.chatId;
        if (open && document.visibilityState === 'visible') return;
        const author = event.message.author?.displayName ?? t('conversations.someone');
        notify(
          {
            id: event.message.id,
            title: t('notifications.privateFrom', { name: author }),
            body: t('notifications.privateHidden'),
            href: `/private?id=${encodeURIComponent(event.chatId)}`,
            isPrivate: true,
          },
          t('notifications.privateHidden'),
        );
      }),
    ];
    return () => {
      clearTimeout(pending);
      window.removeEventListener(blockedChanged, loadBlocked);
      off.forEach((o) => o());
    };
  }, [user, client, reload, loadBlocked, loadReports, loadRequests, loadInvitations, reloadInvitations, notify, t]);

  // Reading a conversation changes the counts; refresh when the open conversation changes.
  useEffect(() => {
    if (user && client) reload();
  }, [pathname, user, client, reload]);

  const unread = useMemo(() => conversations.filter((c) => !c.muted && !c.personallyArchived).reduce((sum, c) => sum + c.unreadCount, 0), [conversations]);

  // A language change resets the document title (i18n), so the count is put back after it too.
  useEffect(() => {
    const base = t('app.documentTitle') || baseTitle.current || 'Knock Twice';
    document.title = unread > 0 ? `(${unread > 99 ? '99+' : unread}) ${base}` : base;
  }, [unread, i18n.language, t]);

  const value = useMemo(
    () => ({
      unread, invitations, contactRequests, organizationInvitations: invited.organizations, guestInvitations: invited.guests,
      mentions, dueReminders, blocked, openReports, toasts, dismiss,
    }),
    [unread, invitations, contactRequests, invited, mentions, dueReminders, blocked, openReports, toasts, dismiss],
  );
  return <NotificationsContext.Provider value={value}>{children}</NotificationsContext.Provider>;
}

export function useNotifications(): NotificationsState {
  return useContext(NotificationsContext);
}

/** In-app toasts for messages that arrive outside the open conversation. */
export function NotificationToasts() {
  const { t } = useTranslation();
  const { toasts, dismiss } = useNotifications();
  return (
    <div className="cx-toasts" role="region" aria-label={t('notifications.label')} aria-live="polite">
      {toasts.map((toast) => (
        <div key={toast.id} className={`cx-toast${toast.isPrivate ? ' is-private' : ''}`}>
          <button
            type="button"
            className="cx-toast-body"
            onClick={() => {
              dismiss(toast.id);
              navigate(toast.href);
            }}
          >
            <strong className="d-block text-truncate">{toast.title}</strong>
            {toast.body && <span className="cx-toast-text">{toast.body}</span>}
          </button>
          <button type="button" className="btn-close btn-sm" aria-label={t('notifications.dismiss')} onClick={() => dismiss(toast.id)} />
        </div>
      ))}
    </div>
  );
}
