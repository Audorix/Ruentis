import * as SecureStore from 'expo-secure-store';

/** The app's own lock and the picture in the app switcher (Phase 143). Both belong to this phone, not to the account. */
export interface LockSettings {
  lock: boolean;
  /** Seconds away from the app before it locks. */
  after: number;
  hide: boolean;
}

export const lockDelays = [0, 60, 300, 900] as const;
const off: LockSettings = { lock: false, after: 60, hide: false };
const settingsKey = 'knocktwice.lock';

export interface LockState {
  settings: LockSettings;
  /** Only the phone's owner gets further. */
  locked: boolean;
  /** Away from the app: nothing shows until it is known whether it locks. */
  covered: boolean;
  /** Open screens that the app switcher must not show, whatever the setting (Phase 144). */
  concealed: number;
}

export interface LockBacking {
  read(): string | null;
  write(value: string | null): void;
}

const secure: LockBacking = {
  read: () => SecureStore.getItem(settingsKey),
  write: (value) => {
    if (value === null) void SecureStore.deleteItemAsync(settingsKey).catch(() => undefined);
    else SecureStore.setItem(settingsKey, value);
  },
};

function parse(text: string | null): LockSettings {
  if (!text) return off;
  try {
    const saved = JSON.parse(text) as Partial<LockSettings>;
    const after = lockDelays.find((delay) => delay === saved.after) ?? off.after;
    return { lock: saved.lock === true, after, hide: saved.hide === true };
  } catch {
    return off;
  }
}

export class AppLock {
  private state: LockState;
  private readonly listeners = new Set<() => void>();
  private leftAt: number | null = null;
  private asking = false;

  constructor(
    private readonly backing: LockBacking,
    private readonly now: () => number = Date.now,
  ) {
    let settings = off;
    try {
      settings = parse(backing.read());
    } catch {
      // Not readable: as on a new phone.
    }
    // A start of the app always asks.
    this.state = { settings, locked: settings.lock, covered: false, concealed: 0 };
  }

  readonly current = (): LockState => this.state;
  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };
  /** Somebody can see the chats: what arrives there counts as read. */
  readonly visible = (): boolean => !this.state.locked && !this.state.covered;

  /** Hides the app in the app switcher until the returned function is called. */
  conceal(): () => void {
    this.set({ concealed: this.state.concealed + 1 });
    let done = false;
    return () => {
      if (done) return;
      done = true;
      this.set({ concealed: this.state.concealed - 1 });
    };
  }

  /** The phone's own question is open. */
  readonly isAsking = (): boolean => this.asking;

  /** Nobody is signed in: there is nothing to lock. */
  skip(): void {
    this.leftAt = null;
    if (!this.visible()) this.set({ locked: false, covered: false });
  }

  /** Throws when the phone could not keep it: a lock that is gone at the next start would be worse than none. */
  change(change: Partial<LockSettings>): void {
    const settings = { ...this.state.settings, ...change };
    this.backing.write(JSON.stringify(settings));
    this.set({ settings, ...(settings.lock ? {} : { locked: false, covered: false }) });
  }

  /** Signed out: the next person decides for themselves. */
  reset(): void {
    this.leftAt = null;
    try {
      this.backing.write(null);
    } catch {
      // Gone with the next change.
    }
    this.set({ settings: off, locked: false, covered: false });
  }

  background(): void {
    // Android may ask for the PIN in a screen of its own, which looks like leaving the app.
    if (!this.state.settings.lock || this.asking) return;
    this.leftAt ??= this.now();
    this.set({ covered: true, locked: this.state.locked || this.state.settings.after === 0 });
  }

  foreground(): void {
    const away = this.leftAt === null ? null : this.now() - this.leftAt;
    this.leftAt = null;
    // A clock that was turned back does not keep the app open.
    const tooLong = away !== null && (away < 0 || away >= this.state.settings.after * 1000);
    this.set({ covered: false, locked: this.state.locked || (this.state.settings.lock && tooLong) });
  }

  /** Asks the phone for its owner; true when it was them. */
  async ask(authenticate: () => Promise<boolean>): Promise<boolean> {
    if (this.asking) return false;
    this.asking = true;
    try {
      return await authenticate();
    } catch {
      return false;
    } finally {
      this.asking = false;
    }
  }

  async unlock(authenticate: () => Promise<boolean>): Promise<boolean> {
    if (!(await this.ask(authenticate))) return false;
    this.leftAt = null;
    this.set({ locked: false, covered: false });
    return true;
  }

  private set(change: Partial<LockState>): void {
    this.state = { ...this.state, ...change };
    this.listeners.forEach((listener) => listener());
  }
}

export const appLock = new AppLock(secure);
