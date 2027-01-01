import startEn from '../../web/apps/chat-web/src/i18n/locales/en.json';
import startEs from '../../web/apps/chat-web/src/i18n/locales/es.json';
import pagesEn from '../../web/apps/chat-web/src/i18n/locales/pages/en.json';
import pagesEs from '../../web/apps/chat-web/src/i18n/locales/pages/es.json';
import reportsEn from '../../web/apps/chat-web/src/i18n/locales/moderation/en.json';
import reportsEs from '../../web/apps/chat-web/src/i18n/locales/moderation/es.json';
import languageNames from '../../web/apps/chat-web/src/shared/translationLanguages.json';
import type { AiReceiver, ConversationEntryResponse, ConversationSummaryResponse, ReportReason, UserSummary } from '@contracts';
import { ApiError } from './api/client';
import type { Receipt } from './receipts';

/** The web app splits a group between what it needs at the start and what a page loads later; here they are one again. */
function join<A extends object, B extends object>(start: A, pages: B): A & B {
  const all = { ...start } as Record<string, unknown>;
  for (const [key, value] of Object.entries(pages)) {
    const present = all[key];
    all[key] = typeof present === 'object' && present !== null && typeof value === 'object' && value !== null ? join(present, value) : value;
  }
  return all as A & B;
}

const webEn = join(startEn, pagesEn);
const webEs = join(startEs, pagesEs);

/** The app's own texts; error messages come from the web app's translations. */
const texts = {
  en: {
    appName: 'Ruentis',
    serverTitle: 'Your Ruentis server',
    serverHelp: 'Enter the address you use to open Ruentis in a browser.',
    serverLabel: 'Server address',
    serverPlaceholder: 'chat.example.com',
    serverInvalid: 'Enter an address such as chat.example.com.',
    serverNotFound: 'No Ruentis server answered at this address.',
    serverScan: 'To fill it in without typing, open Ruentis on your computer, choose "Get the app for your phone" and point the phone\'s camera at the code.',
    connect: {
      title: 'Connect to this server?',
      text: 'A link or QR code opened the app with this address. Connect only if it is the address of your organization: you will enter your password there.',
      unprotected: 'The connection to this address is not encrypted.',
      others: 'You stay signed in on your other servers.',
      thenChat: 'After you sign in, the chat from the link opens.',
      thenInvitations: 'After you sign in, your invitations open.',
      connect: 'Connect',
      notNow: 'Not now',
      invalid: 'This link has no server address the app can use. Scan the code again, or enter the address yourself.',
    },
    /** Phase 128: several servers in one app. */
    servers: {
      title: 'Servers',
      help: 'Tap a server to see its chats. You stay signed in on the others and get their notifications too.',
      open: 'Open now',
      switch: 'Switch',
      show: (server: string) => `Go to ${server}`,
      elsewhere: (n: number) => `${n} unread elsewhere`,
      signedOut: 'Signed out',
      ended: 'Session ended',
      add: 'Add a server',
      addTitle: 'Add another Ruentis server',
      full: (max: number) => `The app can keep ${max} servers. Remove one to add another.`,
      sameName: (server: string) => `${server} is already in your list and has the same name. A phone keeps one sign-in per name, so remove that one first.`,
      remove: 'Remove',
      removeLabel: (server: string) => `Remove ${server}`,
      removeTitle: (server: string) => `Remove ${server}?`,
      removeSignedIn: 'You are signed out there, and its chats leave this phone. Nothing is deleted on the server.',
      removeSignedOut: 'It leaves the list on this phone. Nothing is deleted on the server.',
      removeUnsent: (n: number) => (n === 1 ? 'A message that was not sent yet is deleted.' : `${n} messages that were not sent yet are deleted.`),
    },
    continue: 'Continue',
    signInTitle: 'Sign in',
    email: 'Email',
    password: 'Password',
    signIn: 'Sign in',
    changeServer: 'Change server',
    or: 'or',
    organizationSignIn: 'Sign in with your organization',
    organizationSignInEmail: 'Enter your work email address above first.',
    providersOnWeb: 'This server offers other ways to sign in on the web only. To use the app, set a password with “Forgot your password?”.',
    chats: 'Chats',
    blocked: 'Blocked',
    supportWaiting: (count: number) => (count === 1 ? '1 waiting' : `${count} waiting`),
    supportTake: 'Take',
    supportSaved: 'Saved replies',
    supportNoSavedReplies: 'No saved replies yet. They are written on the web, in the support inbox.',
    supportNobodyWaits: 'Nobody is waiting.',
    supportAwayHint: 'New conversations are assigned to you while the app is open. When it is closed, you get a notification that a customer is waiting.',
    supportManage: 'Manage',
    supportManageTitle: 'Manage case',
    supportOpenCase: 'Open in the support inbox',
    supportStatus: 'Status',
    supportFrom: (name: string) => `Started in ${name}`,
    moreNamed: (name: string) => `More for ${name}`,
    unblockNamed: (name: string) => `Unblock ${name}`,
    noChats: 'No conversations yet. Write to a contact or a colleague, or find someone new.',
    newChat: 'New chat',
    colleagues: 'Colleagues',
    otherPeople: 'Other people',
    requested: 'Request sent',
    peopleSearch: 'Name or exact email',
    peopleEmpty: 'No contacts yet. Type an email address above to find someone.',
    writeTo: (name: string) => `Write to ${name}`,
    addNamed: (name: string) => `Add ${name} as a contact`,
    acceptNamed: (name: string) => `Accept the request from ${name}`,
    declineNamed: (name: string) => `Decline the request from ${name}`,
    cancelNamed: (name: string) => `Cancel your request to ${name}`,
    archiveTitle: 'Archive',
    archiveLink: (n: number) => `Archive (${n})`,
    archiveAdd: 'Archive',
    archiveRestore: 'Unarchive',
    archiveHint: 'Only you see this archive. A new message brings a conversation back, unless you muted it.',
    archiveEmpty: 'Your archive is empty.',
    signOut: 'Sign out',
    loading: 'Loading…',
    messagePlaceholder: 'Write a message',
    send: 'Send',
    sending: 'Sending…',
    notSent: 'Not sent. Tap for options.',
    waitingToSend: 'Waiting for the connection. It is sent when the app is back online.',
    notSentTitle: 'Message not sent',
    tryAgain: 'Try again',
    deleteMessage: 'Delete',
    draft: 'Draft',
    unsentCount: (count: number) => (count === 1 ? '1 message not sent' : `${count} messages not sent`),
    deleted: 'This message was deleted.',
    attach: 'Attach',
    photos: 'Photos and videos',
    camera: 'Take a photo',
    share: 'Share',
    playNamed: (name: string) => `Play ${name}`,
    pauseNamed: (name: string) => `Pause ${name}`,
    playPosition: 'Position',
    playSpeed: (speed: number) => `Speed: ${speed}. Changes it`,
    pictureOf: (n: number, count: number) => `Picture ${n} of ${count}`,
    cannotShow: 'This picture cannot be shown here. Share opens it in another app.',
    cannotPlayAudio: 'This phone cannot play this recording. Tap its name to open it in another app.',
    cannotPlayVideo: 'This phone cannot play this video. Share opens it in another app.',
    permissionTitle: 'Not allowed yet',
    cameraDenied: "Allow the camera for Ruentis in the phone's settings to take photos.",
    microphoneDenied: "Allow the microphone for Ruentis in the phone's settings to record voice notes.",
    microphoneUnavailable: 'Recording did not work. Another app may be using the microphone.',
    nothingRecorded: 'Nothing was recorded. Try again.',
    voiceNotAllowed: 'This server does not accept voice notes from phones.',
    documents: 'Files',
    cancel: 'Cancel',
    close: 'Close',
    uploading: 'Uploading…',
    scanning: 'Checking the file…',
    uploadFailed: 'Not uploaded. Tap to remove.',
    removeFile: (name: string) => `Remove ${name}`,
    openFile: (name: string) => `Open ${name}`,
    openWith: 'Open with',
    tooLarge: (size: string) => `Files can be up to ${size}.`,
    tooMany: (count: number) => `You can send up to ${count} files at once.`,
    messageActions: 'Message actions',
    replyInThread: 'Reply in thread',
    pin: 'Pin for everyone',
    unpin: 'Unpin',
    pinFile: (name: string) => `Pin ${name} for everyone`,
    unpinFile: (name: string) => `Unpin ${name}`,
    pinned: 'Pinned',
    pins: 'Pins',
    noPins: 'Nothing is pinned yet.',
    pinnedMessages: 'Messages',
    pinnedFiles: 'Files',
    pinnedBy: (name: string) => `Pinned by ${name}`,
    reaction: (emoji: string, count: number, mine: boolean) => `${emoji} ${count}${mine ? ', including you' : ''}`,
    thread: 'Thread',
    replies: (count: number) => (count === 1 ? '1 reply' : `${count} replies`),
    newReplies: (count: number) => `${count} new`,
    follow: 'Follow',
    unfollow: 'Unfollow',
    alsoInConversation: 'Also send to the conversation',
    noReplies: 'No replies yet.',
    lock: {
      section: 'Privacy',
      setting: 'Lock the app',
      help: "Unlock Ruentis with your fingerprint or face, or the phone's PIN. You can still answer from notifications while it is locked.",
      after: 'Lock after leaving the app for',
      delays: { 0: 'At once', 60: '1 minute', 300: '5 minutes', 900: '15 minutes' } as Record<number, string>,
      hide: 'Hide chats in the app switcher',
      hideHelp: 'The list of recent apps shows no messages.',
      hideHelpOldAndroid: 'The list of recent apps shows no messages. On this version of Android, it also blocks screenshots.',
      needsPhoneLock: "Set up a screen lock in the phone's settings first: a fingerprint, a face or a PIN.",
      prompt: 'Unlock Ruentis',
      title: 'Ruentis is locked',
      page: "Use your fingerprint or face, or the phone's PIN.",
      phoneUnlocked: "The phone no longer has a screen lock. Set one up in the phone's settings, or sign out.",
      unlock: 'Unlock',
      signOutWarning: 'Sign out of Ruentis on this phone? Drafts and unsent messages on it are deleted.',
      signOutEverywhere: 'Sign out of all your servers on this phone? Drafts and unsent messages on it are deleted.',
    },
    profile: { choosePhoto: 'Choose a photo', name: 'Display name' },
    devices: {
      thisApp: 'Ruentis app',
      endOne: (name: string) => `Sign out ${name}?`,
      endOthers: 'Sign out everywhere else?',
      endHint: 'You can sign in there again at any time.',
    },
    privateChat: {
      thisPhone: 'On this phone only',
      howToStart: 'Open “Details” in a chat with one person, or the menu beside a name in Contacts, and choose “Private chat”.',
    },
    crash: {
      title: 'The app closed unexpectedly',
      question: 'Send a report to your Ruentis server? Its administrators can pass it on, so the problem can be fixed.',
      contents: 'It says what went wrong, on which kind of page, and which phone and app version you use. Quoted text and addresses are taken out; “Show the report” shows all of it. The server does not keep who sent it.',
      show: 'Show the report',
      hide: 'Hide the report',
      remember: 'Remember my answer',
      send: 'Send report',
      dontSend: 'Do not send',
      later: 'Ask me next time',
      setting: 'Crash reports',
      choices: { ask: 'Ask me', always: 'Always send', never: 'Never send' },
      settingHelp: 'When the app closes unexpectedly, a report can go to your Ruentis server. Quoted text and addresses are taken out, and the server does not keep who sent it.',
      pageTitle: 'Something went wrong',
      page: 'Ruentis could not show this page. What you wrote but did not send is still on this phone.',
      reopen: 'Open Ruentis again',
    },
    unreadCount: (n: number) => `${n} unread`,
    chooseChat: 'Choose a chat',
    chooseChatHelp: 'It opens here, beside your list.',
    savedTab: 'Saved',
    savedEmpty: 'You have not saved any messages yet. Hold a message and choose “Save”.',
    scheduledEmpty: 'Nothing scheduled. Write a message, then hold “Send” or tap “+” and choose “Send later…”.',
    remindersEmpty: 'No reminders. Hold a message and choose “Remind me…”.',
    writeFirst: 'Write something first.',
    fileOnly: 'Sent a file',
    shareTitle: 'Share to a chat',
    shareHint: 'Pick a chat. You can still change the message there before you send it.',
    shareFiles: (count: number) => `${count} files`,
    shareIncomplete: 'Some of what you shared could not be read.',
    shareUnreadable: 'What you shared could not be read. Save it on the phone and share it from there.',
    shareNoChats: 'No chat with this name.',
    openDocument: (name: string, drive: string) => `Open ${name} in ${drive}`,
    partnerRoom: 'Partner room',
    partnerRoomNotice: 'Partner room: shared with people outside the organization.',
    edited: 'edited',
    imported: (source: string) => `imported from ${importSource(source)}`,
    automated: 'automatic',
    olderMessages: 'Older messages',
    reconnecting: 'Reconnecting…',
    offline: 'Offline. Messages will update when the connection is back.',
    notKeptMessage: 'That message is not saved on this phone. Try again when the connection is back.',
    notKept: 'This chat is not saved on this phone. It appears when the connection is back.',
    sessionEnded: 'Your session has ended. It expired, or it was ended on another device. Please sign in again.',
    sessionEndedUnsent: (n: number) => (n === 1 ? 'A message is still waiting. It is sent after you sign in again.' : `${n} messages are still waiting. They are sent after you sign in again.`),
    someone: 'Someone',
    event: 'Conversation updated',
    messageGone: 'That message is no longer available.',
    copyText: 'Copy text',
    copied: 'Text copied.',
    openLink: (address: string) => `Open ${address}`,
    quoteOf: (name: string, excerpt: string) => `Reply to ${name}: ${excerpt}. Shows the message`,
    search: 'Search',
    searchPlaceholder: 'Search messages and file names',
    searchHint: 'Type at least two characters. Every word counts and may be the start of a word; accents and capitals do not matter.',
    searchAll: 'All',
    searchMessages: 'Messages',
    searchFiles: 'Files',
    noResults: (query: string) => `No messages match "${query}".`,
    loadMore: 'Load more',
    inThread: 'in a thread',
    activity: 'Activity',
    mentions: 'Mentions',
    unread: 'Unread',
    needsReply: 'Needs my reply',
    mentionsEmpty: 'Nobody has mentioned you yet.',
    unreadEmpty: 'No unread conversations.',
    needsReplyEmpty: 'Nothing is waiting for your reply.',
    needsReplyHint: 'Direct messages, mentions of you by name and replies to you from the last 30 days that you have not answered. Writing in the conversation answers them.',
    reason: { direct: 'wrote to you', mention: 'mentioned you in', reply: 'replied to you in' } as Record<string, string>,
    waiting: (count: number) => (count === 1 ? '1 message' : `${count} messages`),
    unreadMessages: (count: number) => (count === 1 ? '1 unread message' : `${count} unread messages`),
    markRead: 'Mark as read',
    markAllRead: 'Mark all as read',
    reply: 'Reply',
    replyDone: 'Done, no reply needed',
    directMessage: 'Direct message',
    muted: 'muted',
    newGroup: 'New group',
    findByName: 'Find by name',
    selectedPeople: (n: number) => (n === 1 ? '1 person selected' : `${n} people selected`),
    editGroup: 'Edit name and description',
    makeRole: { owner: 'Make owner', administrator: 'Make administrator', manager: 'Make manager', member: 'Make member' } as Record<string, string>,
    invitations: 'Invitations',
    invitationsEmpty: 'No invitations are waiting for you.',
    acceptInvitationTo: (name: string) => `Accept the invitation to ${name}`,
    declineInvitationTo: (name: string) => `Decline the invitation to ${name}`,
    joinedOrganization: (name: string) => `You joined ${name}. You find its channels under Channels.`,
    settings: 'Settings',
    notifications: 'Notifications',
    notificationsChannel: 'Messages',
    newMessage: 'New message',
    newMessageFrom: (name: string) => `New message from ${name}`,
    sentFile: (name: string) => `${name} sent a file`,
    replyWaiting: 'Your reply has not been sent yet. It goes out when you open the app with a connection.',
    replyRefused: 'Your reply could not be sent. Open the chat to see why.',
    replySignedOut: 'Nothing was sent: you are signed out. Open the app to sign in.',
    notificationsOnPhone: 'Notifications on this phone',
    notificationsHelp: 'New messages, mentions and reminders arrive here, also while the app is closed.',
    pushState: {
      on: 'On.',
      off: 'Off on this phone.',
      denied: "Notifications are turned off for Ruentis in the phone's settings.",
      server: 'Only while the app is open: this server does not send notifications to phones yet. Ask your administrator.',
      unavailable: 'Only while the app is open: this version of the app cannot receive notifications.',
    } as Record<string, string>,
    openPhoneSettings: 'Open phone settings',
    previews: 'Show message text',
    previewsHelp: 'Off: notifications only say who wrote.',
    quietHours: 'Quiet hours',
    quietHoursHelp: "No notifications during these hours. Times are in this phone's time zone.",
    quietFrom: 'From',
    quietTo: 'To',
    quietInvalid: 'Use times such as 22:00.',
    save: 'Save',
    saved: 'Saved.',
    account: 'Account',
    signedInAs: (name: string, server: string) => `${name} on ${server}`,
    appVersion: (version: string) => `App version ${version}`,
    appTooOldTitle: 'Update the app',
    appTooOld: (server: string, needs: string, has: string) => `${server} needs version ${needs} of the app or newer. You have ${has}.`,
    updateApp: 'Update the app',
    updateInStore: 'Open the App Store and update Ruentis.',
    updateElsewhere: 'If you did not get the app from a store, ask the person who gave it to you.',
    serverTooOldTitle: 'The server is too old for this app',
    serverTooOld: (server: string, needs: string) => `This app needs Ruentis ${needs} or newer on ${server}. Ask the person who runs the server to update it. Until then, use Ruentis in a browser.`,
    unsentKept: 'Messages that were not sent yet stay on this phone until you sign out.',
    checkAgain: 'Check again',
    openInBrowser: 'Open Ruentis in the browser',
    appAging: (needs: string, from: string | null) => `Update the app soon: ${from ? `from ${from} on, ` : ''}this server needs version ${needs} or newer.`,
    serverAging: (needs: string, from: string | null) => `Update this server soon: ${from ? `from ${from} on, ` : ''}new versions of the app need Ruentis ${needs} or newer.`,
  },
  es: {
    appName: 'Ruentis',
    serverTitle: 'Su servidor de Ruentis',
    serverHelp: 'Escriba la dirección con la que abre Ruentis en el navegador.',
    serverLabel: 'Dirección del servidor',
    serverPlaceholder: 'chat.ejemplo.com',
    serverInvalid: 'Escriba una dirección como chat.ejemplo.com.',
    serverNotFound: 'Ningún servidor de Ruentis respondió en esta dirección.',
    serverScan: 'Para no tener que escribirla, abra Ruentis en su ordenador, elija «Obtener la aplicación para su teléfono» y apunte al código con la cámara del teléfono.',
    connect: {
      title: '¿Conectarse a este servidor?',
      text: 'Un enlace o un código QR abrió la aplicación con esta dirección. Conéctese solo si es la dirección de su organización: allí escribirá su contraseña.',
      unprotected: 'La conexión con esta dirección no está cifrada.',
      others: 'Seguirá con la sesión iniciada en sus otros servidores.',
      thenChat: 'Después de iniciar sesión, se abre el chat del enlace.',
      thenInvitations: 'Después de iniciar sesión, se abren sus invitaciones.',
      connect: 'Conectar',
      notNow: 'Ahora no',
      invalid: 'Este enlace no tiene ninguna dirección de servidor que la aplicación pueda usar. Escanee el código de nuevo o escriba la dirección.',
    },
    servers: {
      title: 'Servidores',
      help: 'Toque un servidor para ver sus chats. En los demás seguirá con la sesión iniciada y también recibirá sus notificaciones.',
      open: 'Abierto ahora',
      switch: 'Cambiar',
      show: (server: string) => `Ir a ${server}`,
      elsewhere: (n: number) => `${n} sin leer en otros`,
      signedOut: 'Sesión cerrada',
      ended: 'La sesión ha terminado',
      add: 'Añadir un servidor',
      addTitle: 'Añadir otro servidor de Ruentis',
      full: (max: number) => `La aplicación puede guardar ${max} servidores. Quite uno para añadir otro.`,
      sameName: (server: string) => `${server} ya está en su lista y tiene el mismo nombre. El teléfono guarda una sola sesión por nombre: quite primero ese servidor.`,
      remove: 'Quitar',
      removeLabel: (server: string) => `Quitar ${server}`,
      removeTitle: (server: string) => `¿Quitar ${server}?`,
      removeSignedIn: 'Se cerrará su sesión allí y sus chats se borrarán de este teléfono. En el servidor no se borra nada.',
      removeSignedOut: 'Desaparecerá de la lista de este teléfono. En el servidor no se borra nada.',
      removeUnsent: (n: number) => (n === 1 ? 'Se borrará un mensaje que aún no se envió.' : `Se borrarán ${n} mensajes que aún no se enviaron.`),
    },
    continue: 'Continuar',
    signInTitle: 'Iniciar sesión',
    email: 'Correo electrónico',
    password: 'Contraseña',
    signIn: 'Iniciar sesión',
    changeServer: 'Cambiar de servidor',
    or: 'o',
    organizationSignIn: 'Iniciar sesión con su organización',
    organizationSignInEmail: 'Escriba primero arriba su correo del trabajo.',
    providersOnWeb: 'Este servidor ofrece otras formas de iniciar sesión solo en la web. Para usar la aplicación, cree una contraseña con «¿Olvidó su contraseña?».',
    chats: 'Chats',
    supportWaiting: (count: number) => (count === 1 ? '1 en espera' : `${count} en espera`),
    supportTake: 'Tomar',
    supportSaved: 'Respuestas guardadas',
    supportNoSavedReplies: 'Aún no hay respuestas guardadas. Se escriben en la web, en la bandeja de soporte.',
    supportNobodyWaits: 'Nadie está esperando.',
    supportAwayHint: 'Las conversaciones nuevas se le asignan mientras la aplicación está abierta. Cuando está cerrada, recibe una notificación de que un cliente está esperando.',
    supportManage: 'Gestionar',
    supportManageTitle: 'Gestionar caso',
    supportOpenCase: 'Abrir en la bandeja de soporte',
    supportStatus: 'Estado',
    supportFrom: (name: string) => `Iniciada en ${name}`,
    blocked: 'Bloqueados',
    moreNamed: (name: string) => `Más sobre ${name}`,
    unblockNamed: (name: string) => `Desbloquear a ${name}`,
    noChats: 'Aún no hay conversaciones. Escriba a un contacto o a un compañero, o busque a alguien nuevo.',
    newChat: 'Nuevo chat',
    colleagues: 'Compañeros',
    otherPeople: 'Otras personas',
    requested: 'Solicitud enviada',
    peopleSearch: 'Nombre o correo exacto',
    peopleEmpty: 'Aún no tiene contactos. Escriba arriba una dirección de correo para buscar a alguien.',
    writeTo: (name: string) => `Escribir a ${name}`,
    addNamed: (name: string) => `Añadir a ${name} como contacto`,
    acceptNamed: (name: string) => `Aceptar la solicitud de ${name}`,
    declineNamed: (name: string) => `Rechazar la solicitud de ${name}`,
    cancelNamed: (name: string) => `Cancelar su solicitud a ${name}`,
    archiveTitle: 'Archivo',
    archiveLink: (n: number) => `Archivo (${n})`,
    archiveAdd: 'Archivar',
    archiveRestore: 'Desarchivar',
    archiveHint: 'Solo usted ve este archivo. Un mensaje nuevo devuelve la conversación a la lista, salvo que la haya silenciado.',
    archiveEmpty: 'Su archivo está vacío.',
    signOut: 'Cerrar sesión',
    loading: 'Cargando…',
    messagePlaceholder: 'Escriba un mensaje',
    send: 'Enviar',
    sending: 'Enviando…',
    notSent: 'No se envió. Toque para ver las opciones.',
    waitingToSend: 'Esperando la conexión. Se envía cuando la aplicación vuelva a estar en línea.',
    notSentTitle: 'Mensaje no enviado',
    tryAgain: 'Volver a intentarlo',
    deleteMessage: 'Eliminar',
    draft: 'Borrador',
    unsentCount: (count: number) => (count === 1 ? '1 mensaje sin enviar' : `${count} mensajes sin enviar`),
    deleted: 'Este mensaje se eliminó.',
    attach: 'Adjuntar',
    photos: 'Fotos y vídeos',
    camera: 'Hacer una foto',
    share: 'Compartir',
    playNamed: (name: string) => `Reproducir ${name}`,
    pauseNamed: (name: string) => `Pausar ${name}`,
    playPosition: 'Posición',
    playSpeed: (speed: number) => `Velocidad: ${speed}. La cambia`,
    pictureOf: (n: number, count: number) => `Imagen ${n} de ${count}`,
    cannotShow: 'Esta imagen no se puede mostrar aquí. Con Compartir se abre en otra aplicación.',
    cannotPlayAudio: 'Este teléfono no puede reproducir esta grabación. Toque su nombre para abrirla en otra aplicación.',
    cannotPlayVideo: 'Este teléfono no puede reproducir este video. Con Compartir se abre en otra aplicación.',
    permissionTitle: 'Falta el permiso',
    cameraDenied: 'Permita la cámara para Ruentis en los ajustes del teléfono para hacer fotos.',
    microphoneDenied: 'Permita el micrófono para Ruentis en los ajustes del teléfono para grabar notas de voz.',
    microphoneUnavailable: 'No se pudo grabar. Puede que otra aplicación esté usando el micrófono.',
    nothingRecorded: 'No se grabó nada. Vuelva a intentarlo.',
    voiceNotAllowed: 'Este servidor no acepta notas de voz desde teléfonos.',
    documents: 'Archivos',
    cancel: 'Cancelar',
    close: 'Cerrar',
    uploading: 'Subiendo…',
    scanning: 'Revisando el archivo…',
    uploadFailed: 'No se subió. Toque para quitarlo.',
    removeFile: (name: string) => `Quitar ${name}`,
    openFile: (name: string) => `Abrir ${name}`,
    openWith: 'Abrir con',
    tooLarge: (size: string) => `Los archivos pueden ocupar hasta ${size}.`,
    tooMany: (count: number) => `Puede enviar hasta ${count} archivos a la vez.`,
    messageActions: 'Acciones del mensaje',
    replyInThread: 'Responder en el hilo',
    pin: 'Fijar para todos',
    unpin: 'Dejar de fijar',
    pinFile: (name: string) => `Fijar ${name} para todos`,
    unpinFile: (name: string) => `Dejar de fijar ${name}`,
    pinned: 'Fijado',
    pins: 'Fijados',
    noPins: 'Todavía no hay nada fijado.',
    pinnedMessages: 'Mensajes',
    pinnedFiles: 'Archivos',
    pinnedBy: (name: string) => `Fijado por ${name}`,
    reaction: (emoji: string, count: number, mine: boolean) => `${emoji} ${count}${mine ? ', incluida la suya' : ''}`,
    thread: 'Hilo',
    replies: (count: number) => (count === 1 ? '1 respuesta' : `${count} respuestas`),
    newReplies: (count: number) => `${count} nuevas`,
    follow: 'Seguir',
    unfollow: 'Dejar de seguir',
    alsoInConversation: 'Enviar también a la conversación',
    noReplies: 'Todavía no hay respuestas.',
    lock: {
      section: 'Privacidad',
      setting: 'Bloquear la aplicación',
      help: 'Desbloquee Ruentis con su huella, su cara o el PIN del teléfono. Aun bloqueada, puede responder desde las notificaciones.',
      after: 'Bloquear al dejar la aplicación durante',
      delays: { 0: 'Enseguida', 60: '1 minuto', 300: '5 minutos', 900: '15 minutos' } as Record<number, string>,
      hide: 'Ocultar los chats en las aplicaciones recientes',
      hideHelp: 'La lista de aplicaciones recientes no muestra mensajes.',
      hideHelpOldAndroid: 'La lista de aplicaciones recientes no muestra mensajes. En esta versión de Android también impide las capturas de pantalla.',
      needsPhoneLock: 'Configure primero un bloqueo de pantalla en los ajustes del teléfono: huella, cara o PIN.',
      prompt: 'Desbloquear Ruentis',
      title: 'Ruentis está bloqueada',
      page: 'Use su huella, su cara o el PIN del teléfono.',
      phoneUnlocked: 'El teléfono ya no tiene bloqueo de pantalla. Configure uno en los ajustes del teléfono o cierre sesión.',
      unlock: 'Desbloquear',
      signOutWarning: '¿Cerrar sesión en Ruentis en este teléfono? Se borran sus borradores y mensajes sin enviar.',
      signOutEverywhere: '¿Cerrar la sesión en todos sus servidores en este teléfono? Se borran sus borradores y mensajes sin enviar.',
    },
    profile: { choosePhoto: 'Elegir una foto', name: 'Nombre visible' },
    devices: {
      thisApp: 'Aplicación Ruentis',
      endOne: (name: string) => `¿Cerrar la sesión de ${name}?`,
      endOthers: '¿Cerrar todas las demás sesiones?',
      endHint: 'Puede volver a iniciar sesión allí cuando quiera.',
    },
    privateChat: {
      thisPhone: 'Solo en este teléfono',
      howToStart: 'Abra «Detalles» en un chat con una persona, o el menú junto a un nombre en Contactos, y elija «Chat privado».',
    },
    crash: {
      title: 'La aplicación se cerró de forma inesperada',
      question: '¿Enviar un informe a su servidor de Ruentis? Sus administradores pueden hacerlo llegar para que se corrija el problema.',
      contents: 'Indica qué falló, en qué tipo de página, y qué teléfono y versión de la aplicación usa. Se quitan los textos citados y las direcciones; «Ver el informe» lo muestra completo. El servidor no guarda quién lo envió.',
      show: 'Ver el informe',
      hide: 'Ocultar el informe',
      remember: 'Recordar mi respuesta',
      send: 'Enviar informe',
      dontSend: 'No enviar',
      later: 'Preguntarme la próxima vez',
      setting: 'Informes de fallos',
      choices: { ask: 'Preguntarme', always: 'Enviar siempre', never: 'No enviar nunca' },
      settingHelp: 'Cuando la aplicación se cierra de forma inesperada, puede enviarse un informe a su servidor de Ruentis. Se quitan los textos citados y las direcciones, y el servidor no guarda quién lo envió.',
      pageTitle: 'Algo ha fallado',
      page: 'Ruentis no pudo mostrar esta página. Lo que escribió y no envió sigue en este teléfono.',
      reopen: 'Volver a abrir Ruentis',
    },
    unreadCount: (n: number) => `${n} sin leer`,
    chooseChat: 'Elija un chat',
    chooseChatHelp: 'Se abre aquí, junto a su lista.',
    savedTab: 'Guardados',
    savedEmpty: 'Todavía no ha guardado mensajes. Mantenga pulsado un mensaje y elija «Guardar».',
    scheduledEmpty: 'No hay nada programado. Escriba un mensaje y mantenga pulsado «Enviar», o toque «+» y elija «Enviar más tarde…».',
    remindersEmpty: 'No hay recordatorios. Mantenga pulsado un mensaje y elija «Recordármelo…».',
    writeFirst: 'Escriba algo primero.',
    fileOnly: 'Envió un archivo',
    shareTitle: 'Compartir en un chat',
    shareHint: 'Elija un chat. Allí todavía puede cambiar el mensaje antes de enviarlo.',
    shareFiles: (count: number) => `${count} archivos`,
    shareIncomplete: 'No se pudo leer una parte de lo que compartió.',
    shareUnreadable: 'No se pudo leer lo que compartió. Guárdelo en el teléfono y compártalo desde allí.',
    shareNoChats: 'Ningún chat tiene ese nombre.',
    openDocument: (name: string, drive: string) => `Abrir ${name} en ${drive}`,
    partnerRoom: 'Sala de socios',
    partnerRoomNotice: 'Sala de socios: compartida con personas ajenas a la organización.',
    edited: 'editado',
    imported: (source: string) => `importado de ${importSource(source)}`,
    automated: 'automático',
    olderMessages: 'Mensajes anteriores',
    reconnecting: 'Reconectando…',
    offline: 'Sin conexión. Los mensajes se actualizarán cuando vuelva la conexión.',
    notKeptMessage: 'Ese mensaje no está guardado en este teléfono. Inténtelo de nuevo cuando vuelva la conexión.',
    notKept: 'Este chat no está guardado en este teléfono. Aparecerá cuando vuelva la conexión.',
    sessionEnded: 'Su sesión ha terminado. Caducó o se cerró desde otro dispositivo. Vuelva a iniciar sesión.',
    sessionEndedUnsent: (n: number) => (n === 1 ? 'Hay un mensaje pendiente. Se enviará cuando vuelva a iniciar sesión.' : `Hay ${n} mensajes pendientes. Se enviarán cuando vuelva a iniciar sesión.`),
    someone: 'Alguien',
    event: 'Conversación actualizada',
    messageGone: 'Ese mensaje ya no está disponible.',
    copyText: 'Copiar texto',
    copied: 'Texto copiado.',
    openLink: (address: string) => `Abrir ${address}`,
    quoteOf: (name: string, excerpt: string) => `Respuesta a ${name}: ${excerpt}. Muestra el mensaje`,
    search: 'Buscar',
    searchPlaceholder: 'Busca mensajes y nombres de archivo',
    searchHint: 'Escriba al menos dos caracteres. Cuentan todas las palabras y pueden ser el principio de una palabra; no importan los acentos ni las mayúsculas.',
    searchAll: 'Todo',
    searchMessages: 'Mensajes',
    searchFiles: 'Archivos',
    noResults: (query: string) => `Ningún mensaje coincide con «${query}».`,
    loadMore: 'Cargar más',
    inThread: 'en un hilo',
    activity: 'Actividad',
    mentions: 'Menciones',
    unread: 'Sin leer',
    needsReply: 'Pendiente de respuesta',
    mentionsEmpty: 'Todavía nadie le ha mencionado.',
    unreadEmpty: 'No hay conversaciones sin leer.',
    needsReplyEmpty: 'Nada espera su respuesta.',
    needsReplyHint: 'Mensajes directos, menciones de su nombre y respuestas a usted de los últimos 30 días que aún no ha contestado. Escribir en la conversación los contesta.',
    reason: { direct: 'le escribió', mention: 'le mencionó en', reply: 'le respondió en' } as Record<string, string>,
    waiting: (count: number) => (count === 1 ? '1 mensaje' : `${count} mensajes`),
    unreadMessages: (count: number) => (count === 1 ? '1 mensaje sin leer' : `${count} mensajes sin leer`),
    markRead: 'Marcar como leído',
    markAllRead: 'Marcar todo como leído',
    reply: 'Responder',
    replyDone: 'Hecho, sin respuesta',
    directMessage: 'Mensaje directo',
    muted: 'silenciada',
    newGroup: 'Nuevo grupo',
    findByName: 'Buscar por nombre',
    selectedPeople: (n: number) => (n === 1 ? '1 persona elegida' : `${n} personas elegidas`),
    editGroup: 'Editar nombre y descripción',
    makeRole: { owner: 'Hacer propietario', administrator: 'Hacer administrador', manager: 'Hacer gestor', member: 'Hacer miembro' } as Record<string, string>,
    invitations: 'Invitaciones',
    invitationsEmpty: 'No tiene invitaciones pendientes.',
    acceptInvitationTo: (name: string) => `Aceptar la invitación a ${name}`,
    declineInvitationTo: (name: string) => `Rechazar la invitación a ${name}`,
    joinedOrganization: (name: string) => `Ahora forma parte de ${name}. Sus canales están en Canales.`,
    settings: 'Ajustes',
    notifications: 'Notificaciones',
    notificationsChannel: 'Mensajes',
    newMessage: 'Nuevo mensaje',
    newMessageFrom: (name: string) => `Nuevo mensaje de ${name}`,
    sentFile: (name: string) => `${name} envió un archivo`,
    replyWaiting: 'Su respuesta aún no se ha enviado. Saldrá cuando abra la aplicación con conexión.',
    replyRefused: 'No se pudo enviar su respuesta. Abra el chat para ver el motivo.',
    replySignedOut: 'No se envió nada: su sesión está cerrada. Abra la aplicación para iniciar sesión.',
    notificationsOnPhone: 'Notificaciones en este teléfono',
    notificationsHelp: 'Los mensajes nuevos, las menciones y los recordatorios llegan aquí, también con la aplicación cerrada.',
    pushState: {
      on: 'Activadas.',
      off: 'Desactivadas en este teléfono.',
      denied: 'Las notificaciones de Ruentis están desactivadas en los ajustes del teléfono.',
      server: 'Solo con la aplicación abierta: este servidor todavía no envía notificaciones a teléfonos. Consulte a su administrador.',
      unavailable: 'Solo con la aplicación abierta: esta versión de la aplicación no puede recibir notificaciones.',
    } as Record<string, string>,
    openPhoneSettings: 'Abrir ajustes del teléfono',
    previews: 'Mostrar el texto del mensaje',
    previewsHelp: 'Desactivado: las notificaciones solo dicen quién escribió.',
    quietHours: 'Horas de silencio',
    quietHoursHelp: 'Sin notificaciones durante estas horas. Las horas son las de la zona horaria de este teléfono.',
    quietFrom: 'Desde',
    quietTo: 'Hasta',
    quietInvalid: 'Use horas como 22:00.',
    save: 'Guardar',
    saved: 'Guardado.',
    account: 'Cuenta',
    signedInAs: (name: string, server: string) => `${name} en ${server}`,
    appVersion: (version: string) => `Versión de la aplicación: ${version}`,
    appTooOldTitle: 'Actualice la aplicación',
    appTooOld: (server: string, needs: string, has: string) => `${server} necesita la versión ${needs} de la aplicación o una más reciente. Usted tiene la ${has}.`,
    updateApp: 'Actualizar la aplicación',
    updateInStore: 'Abra el App Store y actualice Ruentis.',
    updateElsewhere: 'Si no obtuvo la aplicación en una tienda, pregunte a quien se la dio.',
    serverTooOldTitle: 'El servidor es demasiado antiguo para esta aplicación',
    serverTooOld: (server: string, needs: string) => `Esta aplicación necesita Ruentis ${needs} o una versión más reciente en ${server}. Pida a quien administra el servidor que lo actualice. Mientras tanto, use Ruentis en el navegador.`,
    unsentKept: 'Los mensajes que aún no se enviaron permanecen en este teléfono hasta que cierre la sesión.',
    checkAgain: 'Comprobar de nuevo',
    openInBrowser: 'Abrir Ruentis en el navegador',
    appAging: (needs: string, from: string | null) => `Actualice la aplicación pronto: ${from ? `a partir del ${from}, ` : ''}este servidor necesitará la versión ${needs} o una más reciente.`,
    serverAging: (needs: string, from: string | null) => `Actualice este servidor pronto: ${from ? `a partir del ${from}, ` : ''}las nuevas versiones de la aplicación necesitarán Ruentis ${needs} o una versión más reciente.`,
  },
} as const;

export type Language = keyof typeof texts;

export function deviceLanguage(locale: string = Intl.DateTimeFormat().resolvedOptions().locale): Language {
  return locale.toLowerCase().startsWith('es') ? 'es' : 'en';
}

export const language: Language = deviceLanguage();
export const t = texts[language];
const translations = texts;

const webErrors: Record<Language, Record<string, string>> = { en: webEn.errors, es: webEs.errors };

/** A day such as 2028-01-31, written out. */
export const shortDate = (day: string, lang: Language = language): string =>
  new Date(`${day}T12:00:00Z`).toLocaleDateString(lang, { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });

/** A message for a failed call: the server's error code when it has one, otherwise network or unexpected. */
export function errorText(error: unknown, lang: Language = language): string {
  const errors = webErrors[lang];
  if (error instanceof ApiError) {
    if (error.code && errors[error.code]) return errors[error.code]!;
    if (error.kind === 'network' || error.kind === 'timeout') return errors.network ?? errors.unexpected!;
  }
  return errors.unexpected!;
}

const fillIn = (text: string, values: Record<string, string>) => text.replace(/\{\{(\w+)\}\}/g, (_, name: string) => values[name] ?? '');

/** The web app's texts about translation (Phase 89). */
export function webText(key: Exclude<keyof typeof webEn.translation, 'reply'>, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).translation[key], values);
}

type ContactText = 'title' | 'searchHint' | 'noResults' | 'add' | 'requestSent' | 'nowContacts' | 'incoming' | 'outgoing' | 'accept' | 'decline' | 'cancel' | 'noRequests' | 'block' | 'blockNamed' | 'unblock' | 'noBlocked';

/** The web app's texts about contacts (Phase 130). */
export function contactText(key: ContactText, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).contacts[key], values);
}

export const requestsTab = (language === 'es' ? webEs : webEn).contacts.tabs.requests;

/** The web app's texts about signing in and deleting the account (Phase 134). */
export function signInText(key: 'forgot' | 'createAccount', lang: Language = language): string {
  return (lang === 'es' ? webEs : webEn).auth.signIn[key];
}
/** Signing in with a passkey in the phone's browser (Phase 158). */
export const passkeySignInText = (lang: Language = language): string => (lang === 'es' ? webEs : webEn).passkeys.signIn;
export function providerText(provider: keyof typeof webEn.auth.external, lang: Language = language): string {
  return (lang === 'es' ? webEs : webEn).auth.external[provider];
}
export function deletionText(key: keyof typeof webEn.account.deletion, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).account.deletion[key], values);
}
export function deletionError(password: boolean, lang: Language = language): string {
  return (lang === 'es' ? webEs : webEn).fieldErrors[password ? 'password_incorrect' : 'confirmation_mismatch'];
}

/** The web app's texts about the account (Phase 143). */
const web = language === 'es' ? webEs : webEn;
export const accountTexts = web.account;
export const twoStepTexts = web.auth.twoStep;
/** "Don't ask for a code on this device for 30 days" (Phase 157). */
export function rememberDeviceText(days: number, lang: Language = language): string {
  const texts = (lang === 'es' ? webEs : webEn).auth.twoStep;
  return fillIn(days === 1 ? texts.remember_one : texts.remember_other, { count: String(days) });
}
/** What the web app says when two-step sign-in is required (Phase 156). */
export function twoStepRuleText(key: Exclude<keyof typeof webEn.twoStepRule, 'use' | 'org'>, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).twoStepRule[key], values);
}
/** "Acme", "Acme and Globex". */
export function namesInWords(names: readonly string[], lang: Language = language): string {
  // Not Intl.ListFormat: the phone's JavaScript engine does not have it.
  if (names.length < 2) return names[0] ?? '';
  const last = names[names.length - 1]!;
  const and = lang === 'es' ? (/^h?i(?!e)/i.test(last) ? 'e' : 'y') : 'and';
  return `${names.slice(0, -1).join(', ')} ${and} ${last}`;
}
export const profileTexts = web.profile;
/** The web app's texts about scheduled messages, reminders and saved messages (Phase 145). */
export const planningTexts = web.planning;
export const savedTexts = { save: web.tools.save, unsave: web.tools.unsave, saved: web.tools.saved, unsaved: web.tools.unsaved, intro: web.tools.savedIntro, older: web.tools.savedOlder };
export const fileCount = (count: number) => fillIn(count === 1 ? web.attachments.count_one : web.attachments.count_other, { count: String(count) });
/** Why a scheduled message did not go out. */
export const failureText = (code: string | null) => fillIn(planningTexts.failedReason, { reason: (code && (web.errors as Record<string, string>)[code]) || planningTexts.failedUnknown });
/** The web app's texts about private chats (Phase 144). */
export const privateTexts = web.private;
export const currentPasswordLabel = web.auth.fields.currentPassword;
export const newPasswordLabel = web.auth.fields.newPassword;
export const passwordHint = (count: number) => fillIn(count === 1 ? web.auth.passwordHint_one : web.auth.passwordHint_other, { count: String(count) });
export function externalOnlyText(providers: readonly string[]): string {
  const names: Record<string, string> = web.auth.providerNames;
  return fillIn(web.account.password.externalOnly, { providers: providers.map((p) => names[p] ?? p).join(', ') });
}
/** What is wrong with one field. `prefix`: codes that some refusals carry on their own, without naming the field. */
export function fieldError(error: unknown, field: string, prefix?: string, lang: Language = language): string | null {
  if (!(error instanceof ApiError)) return null;
  const texts: Record<string, string> = { ...webErrors[lang], ...(lang === 'es' ? webEs : webEn).fieldErrors };
  const code = error.errors?.[field]?.[0] ?? (prefix && error.code?.startsWith(prefix) ? error.code : undefined);
  return code ? (texts[code] ?? texts.invalid!) : null;
}
export const sessionTime = (at: string, lang: Language = language) =>
  new Date(at).toLocaleString(lang, { day: 'numeric', month: 'short', year: 'numeric', hour: 'numeric', minute: '2-digit' });

type BannerText = 'someone' | 'reminderTitle' | 'reminderFrom' | 'supportAssigned' | 'supportRouted' | 'websiteChat' | 'privateInvite' | 'privateFrom' | 'privateHidden';
/** The web app's texts in notifications (Phase 138). */
export function bannerText(key: BannerText, values: Record<string, string> = {}, lang: Language = language): string {
  const web = lang === 'es' ? webEs : webEn;
  const { someone } = web.conversations;
  const { reminderTitle, reminderFrom } = web.planning;
  return fillIn({ ...web.notifications, someone, reminderTitle, reminderFrom }[key], values);
}

/** The web app's texts about the support desk (Phase 141); `fill` puts the names in. */
export const supportTexts = (lang: Language = language) => (lang === 'es' ? webEs : webEn).support;
export const support = supportTexts();
export const fill = fillIn;

const counted = (one: string, other: string, count: number) => fillIn(count === 1 ? one : other, { count: String(count) });

/** "now", "12 min", "3 hours", "2 days", then the date. */
export function agoText(iso: string, now: number = Date.now(), lang: Language = language): string {
  const { ago } = supportTexts(lang);
  const minutes = Math.max(0, Math.round((now - Date.parse(iso)) / 60000));
  if (minutes < 1) return ago.now;
  if (minutes < 60) return counted(ago.minutes_one, ago.minutes_other, minutes);
  const hours = Math.round(minutes / 60);
  if (hours < 24) return counted(ago.hours_one, ago.hours_other, hours);
  const days = Math.round(hours / 24);
  if (days < 7) return counted(ago.days_one, ago.days_other, days);
  return new Date(iso).toLocaleDateString(lang, { day: 'numeric', month: 'short' });
}

/** "Reply due in 12 min" or "Reply overdue by 5 min", while nobody has answered. */
export function dueText(due: string, now: number = Date.now(), lang: Language = language): { text: string; overdue: boolean } {
  const texts = supportTexts(lang);
  const seconds = Math.round((Date.parse(due) - now) / 1000);
  const overdue = seconds < 0;
  return { overdue, text: fillIn(overdue ? texts.due.overdue : texts.due.in, { time: durationText(Math.abs(seconds), texts.duration) }) };
}

function durationText(seconds: number, texts: typeof webEn.support.duration): string {
  if (seconds < 60) return counted(texts.seconds_one, texts.seconds_other, seconds);
  const minutes = Math.round(seconds / 60);
  if (minutes < 60) return counted(texts.minutes_one, texts.minutes_other, minutes);
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return minutes % 60 ? fillIn(texts.hoursMinutes, { hours: String(hours), minutes: String(minutes % 60) }) : counted(texts.hours_one, texts.hours_other, hours);
  const days = Math.floor(hours / 24);
  return hours % 24 ? fillIn(texts.daysHours, { days: String(days), hours: String(hours % 24) }) : counted(texts.days_one, texts.days_other, days);
}

type Counted = 'participants' | 'members' | 'invitations';
type GroupText =
  | 'details' | 'scope' | 'groupName' | 'description' | 'createGroup' | 'personal' | 'scopePersonalHint' | 'scopeOrganizationHint' | 'noCandidates' | 'choosePeople' | 'addPeople' | 'remove' | 'leave';
type ChannelText =
  | 'title' | 'noOrganization' | 'organization' | 'workspace' | 'partnerRoom' | 'hostedBy' | 'host' | 'join' | 'joinNamed' | 'openNamed' | 'leaveChannel' | 'findPlaceholder' | 'noMatches'
  | 'archivedNotice' | 'privacyNote' | 'guestInvitation' | 'guestHint' | 'guestNotice';

/** The web app's texts about groups, channels and invitations (Phase 136). */
export function groupText(key: GroupText, lang: Language = language): string {
  return (lang === 'es' ? webEs : webEn).conversations[key];
}
export function channelText(key: ChannelText, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).channels[key], values);
}
export const channelLists = (language === 'es' ? webEs : webEn).channels.tabs;
export const channelVisibility = (language === 'es' ? webEs : webEn).channels.visibility;
export const emptyChannels = (language === 'es' ? webEs : webEn).channels.empty.all;
export const levelTexts = (language === 'es' ? webEs : webEn).conversations.levels;
export const removedNotice = (language === 'es' ? webEs : webEn).conversations.removedNotice;
/** Not to be confused with archiving a channel for everyone. */
export const archiveChannelText = (language === 'es' ? webEs : webEn).conversations.archive.addChannel;
export const roleText = (role: string, lang: Language = language): string => {
  const web = lang === 'es' ? webEs : webEn;
  return ({ ...web.conversations.roles, ...web.channels.roles } as Record<string, string>)[role] ?? role;
};
export function countText(what: Counted, count: number, lang: Language = language): string {
  const web = lang === 'es' ? webEs : webEn;
  const [one, other] =
    what === 'participants'
      ? [web.conversations.participants_one, web.conversations.participants_other]
      : what === 'members'
        ? [web.channels.members_one, web.channels.members_other]
        : [web.notifications.invitations_one, web.notifications.invitations_other];
  return fillIn(count === 1 ? one : other, { count: String(count) });
}
export function confirmText(what: 'leaveConversation' | 'leaveChannel' | 'removeRoomGuest', name: string, lang: Language = language) {
  const web = (lang === 'es' ? webEs : webEn).confirm;
  const action = what === 'removeRoomGuest' ? web.removeGuest.action : web[what].action;
  return { title: fillIn(web[what].title, { name }), text: web[what].text, action };
}
export function organizationInvitationText(name: string | undefined, organization: string, lang: Language = language): string {
  const web = lang === 'es' ? webEs : webEn;
  return fillIn(web.notifications.invitationTo, { name: name ?? web.conversations.someone, organization });
}
export const invitedAs = (role: string, lang: Language = language): string => {
  const web = (lang === 'es' ? webEs : webEn).organizations;
  return fillIn(web.invitedAs, { role: (web.roles as Record<string, string>)[role] ?? role });
};

/** The web app's texts about formatted messages and mentions (Phase 137). */
export function formatText(key: 'plainText' | 'copyCode' | 'copiedCode' | 'copyFailed', lang: Language = language): string {
  return (lang === 'es' ? webEs : webEn).format[key];
}
export function mentionText(key: 'suggestions' | 'everyoneHint' | 'hereHint', lang: Language = language): string {
  return (lang === 'es' ? webEs : webEn).mentions[key];
}

/** The web app's texts about who is there and how far a message got (Phase 140). */
export const onlineText = (language === 'es' ? webEs : webEn).realtime.presence.online;
export function receiptText(receipt: Receipt, lang: Language = language): string {
  const web = (lang === 'es' ? webEs : webEn).messages;
  if (receipt.of === null || receipt.state === 'sent') return web[receipt.state];
  return fillIn(receipt.state === 'read' ? web.readBy : web.deliveredTo, { count: String(receipt.count), total: String(receipt.of) });
}
export function typingText(names: readonly string[], lang: Language = language): string {
  const web = (lang === 'es' ? webEs : webEn).messages;
  return names.length === 1 ? fillIn(web.typingOne, { name: names[0]! }) : fillIn(web.typingMany_other, { count: String(names.length) });
}

/** The web app's texts about blocking and reporting (Phase 131). */
export function blockText(key: keyof typeof webEn.confirm.block, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).confirm.block[key], values);
}
export function reportText(key: keyof typeof reportsEn.moderation.dialog, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? reportsEs : reportsEn).moderation.dialog[key], values);
}
export const reportReason = (reason: ReportReason, lang: Language = language) => (lang === 'es' ? reportsEs : reportsEn).moderation.reasons[reason];
/** The web app's texts about quoting, editing, deleting and forwarding messages (Phase 132). */
type MessageText = 'reply' | 'replyingTo' | 'edit' | 'editing' | 'delete' | 'save';
export function messageText(key: MessageText, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).messages[key], values);
}
type ToolText = 'forward' | 'forwardTitle' | 'forwardTo' | 'forwardFilter' | 'forwardComment' | 'forwarded' | 'forwardedFrom' | 'copyLink' | 'linkCopied' | 'linkNotCopied';
export function toolText(key: ToolText, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).tools[key], values);
}
/** Title, text and button for deleting a message; says how long it can be restored when it can. */
export function deleteText(windowDays: number, lang: Language = language) {
  const web = lang === 'es' ? webEs : webEn;
  const hint = windowDays > 0 ? ` ${fillIn(windowDays === 1 ? web.restore.confirmHint_one : web.restore.confirmHint_other, { count: String(windowDays) })}` : '';
  return { ...web.confirm.deleteMessage, text: web.confirm.deleteMessage.text + hint };
}
export const restoreText = (language === 'es' ? webEs : webEn).restore.action;
export const hiddenText = (language === 'es' ? webEs : webEn).reporting;

/** The web app's texts about recording voice notes (Phase 139). */
export function mediaText(key: Exclude<keyof typeof webEn.voice, 'unavailable' | 'empty'>, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).voice[key], values);
}

/** The web app's texts about voice notes as text (Phase 92). */
export function transcriptText(key: keyof typeof webEn.transcript, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).transcript[key], values);
}

/** The web app's texts about meeting notes (Phase 95). */
export function notesText(key: Exclude<keyof typeof webEn.notes, 'add'>, values: Record<string, string> = {}, lang: Language = language): string {
  return fillIn((lang === 'es' ? webEs : webEn).notes[key], values);
}
export const notesAddText = (list: keyof typeof webEn.notes.add, lang: Language = language) => (lang === 'es' ? webEs : webEn).notes.add[list];

/** What the text of a recording is: written by AI, corrected or approved (Phase 94). */
export const transcriptLabel = (status: string | null | undefined, lang: Language = language) =>
  transcriptText(status === 'approved' ? 'labelApproved' : status === 'corrected' ? 'labelCorrected' : 'label', {}, lang);
export const spokenText = (time: string | null, lang: Language = language) => {
  const { spoken, spokenAt } = (lang === 'es' ? webEs : webEn).search;
  return time === null ? spoken : fillIn(spokenAt, { time });
};

/** The languages messages can be translated into, in their own words. */
export const translationLanguages = Object.entries(languageNames);
export const languageName = (code: string) => (languageNames as Record<string, string>)[code] ?? code;

/** Who receives text for translation, as the web app names them. */
export function receiverText(receiver: AiReceiver | null, lang: Language = language): string {
  if (!receiver) return '';
  const names = (lang === 'es' ? webEs : webEn).ai.receiver;
  if (receiver.local) return names.local;
  return receiver.provider === 'Anthropic' ? fillIn(names.claude, { host: receiver.host ?? '' }) : (receiver.host ?? '');
}

export function formatTime(iso: string, lang: Language = language): string {
  const date = new Date(iso);
  const sameDay = new Date().toDateString() === date.toDateString();
  return sameDay
    ? date.toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit' })
    : date.toLocaleDateString(lang, { day: 'numeric', month: 'short' });
}

/** The product something was imported from, as in the web app. */
function importSource(source: string | null | undefined): string {
  return source === 'teams' ? 'Microsoft Teams' : 'Slack';
}

type EntryForText = Pick<ConversationEntryResponse, 'kind' | 'actor' | 'subject' | 'text' | 'replyTo'>;
const webEntries: Record<Language, Record<string, string>> = { en: webEn.conversations.entries, es: webEs.conversations.entries };
const webRoles: Record<Language, Record<string, string>> = { en: webEn.conversations.roles, es: webEs.conversations.roles };

/** Phase 170: a name, with a label when it belongs to a program and not to a person. */
export function namedWithBot(name: string, user: Pick<UserSummary, 'bot' | 'ai'> | null | undefined, lang: Language = language): string {
  return user?.bot ? `${name} · ${(lang === 'es' ? webEs : webEn).conversations[user.ai ? 'ai' : 'bot']}` : name;
}

/** One readable line for a timeline event, with the web app's texts ("Ana pinned a message: …"). */
export function describeEntry(entry: EntryForText, type: ConversationSummaryResponse['type'] | undefined, lang: Language = language): string {
  const texts = webEntries[lang];
  const fill = (key: string, values: Record<string, string>) =>
    (texts[key] ?? '').replace(/\{\{(\w+)\}\}/g, (_, name: string) => values[name] ?? '');
  const someone = (lang === 'es' ? webEs : webEn).conversations.someone;
  const actor = entry.actor?.displayName ?? someone;
  const subject = entry.subject?.displayName ?? someone;
  const title = entry.text ?? '';
  switch (entry.kind) {
    case 'created':
      if (type === 'website') return fill('createdWebsite', { actor });
      if (type === 'channel') return fill('createdChannel', { actor, title });
      return type === 'direct' ? fill('createdDirect', { actor }) : fill('created', { actor, title });
    case 'member_added':
      return entry.actor && entry.actor.id === entry.subject?.id ? fill('memberJoined', { actor }) : fill('memberAdded', { actor, subject });
    case 'assigned':
      if (entry.subject && entry.text === 'routed') return fill('assignedRouted', { subject });
      return entry.subject ? fill('assigned', { actor, subject }) : fill('unassigned', { actor });
    case 'status_changed':
      return fill(entry.text === 'closed' ? 'closed' : entry.text === 'pending' ? 'pending' : 'reopened', { actor });
    case 'visibility_changed':
      return fill(entry.text === 'private' ? 'madePrivate' : 'madePublic', { actor });
    case 'archived':
      return fill(entry.text === 'restored' ? 'restored' : 'archived', { actor });
    case 'pinned':
      return !entry.replyTo || entry.replyTo.deleted ? fill('pinnedDeleted', { actor }) : fill('pinned', { actor, excerpt: entry.replyTo.excerpt ?? '' });
    case 'member_removed':
      return fill('memberRemoved', { actor, subject });
    case 'member_left':
      return fill(entry.text === 'access_expired' ? 'accessExpired' : 'memberLeft', { actor });
    case 'host_changed':
      return fill('hostChanged', { actor, subject });
    case 'exported':
      return fill('exported', { actor });
    case 'imported':
      return fill('imported', { actor, source: importSource(entry.text) });
    case 'renamed':
      return fill('renamed', { actor, title });
    case 'description_changed':
      return fill(entry.text ? 'described' : 'descriptionCleared', { actor });
    case 'role_changed':
      return fill('roleChanged', { actor, subject, role: webRoles[lang][entry.text ?? 'member'] ?? entry.text ?? '' });
    default:
      return translations[lang].event;
  }
}
