import type { Backing } from './localStore';

/**
 * Crash reports (Phase 146, ADR-061). A crash is written down on the phone, without private details,
 * and goes to the person's own server only after they agreed. One is kept: the latest.
 */
export interface CrashReport {
  platform: string;
  appVersion: string;
  build: string;
  osVersion: string;
  device: string;
  /** The kind of page, such as "/conversations/[id]": never which chat or person. */
  screen: string;
  name: string;
  message: string;
  stack: string;
}

export type CrashChoice = 'ask' | 'always' | 'never';
export const crashChoices: readonly CrashChoice[] = ['ask', 'always', 'never'];

export type Phone = Pick<CrashReport, 'platform' | 'appVersion' | 'build' | 'osVersion' | 'device'>;

interface Data {
  choice: CrashChoice;
  /** `server` stays on the phone: the report is only offered to the server that was in use. */
  crash: { report: CrashReport; server: string | null } | null;
}

export class CrashLog {
  private data: Data;
  private place: { screen: string; server: string | null } = { screen: '', server: null };
  private readonly listeners = new Set<() => void>();

  constructor(
    private readonly backing: Backing,
    private readonly phone: Phone,
  ) {
    this.data = parse(backing.read());
  }

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };
  readonly choice = (): CrashChoice => this.data.choice;

  /** Where the person is, in case the app crashes there. */
  at(segments: readonly string[], server: string | null): void {
    this.place = { screen: `/${segments.join('/')}`, server };
  }

  /** The crash to ask about on this server; null when there is none. */
  waiting(server: string | null): CrashReport | null {
    const crash = this.data.crash;
    return crash && server && (crash.server === null || crash.server === server) ? crash.report : null;
  }

  record(error: unknown): void {
    if (this.data.choice === 'never') return;
    this.save({ ...this.data, crash: { report: { ...this.phone, screen: this.place.screen, ...describe(error) }, server: this.place.server } });
  }

  /** Sent, or not wanted. */
  forget(): void {
    if (this.data.crash) this.save({ ...this.data, crash: null });
  }

  choose(choice: CrashChoice): void {
    this.save({ choice, crash: choice === 'never' ? null : this.data.crash });
  }

  private save(data: Data): void {
    this.data = data;
    try {
      this.backing.write(data.choice === 'ask' && !data.crash ? null : JSON.stringify(data));
    } catch {
      // No room on the phone: there is no report then.
    }
    for (const listener of this.listeners) listener();
  }
}

function parse(text: string | null): Data {
  try {
    const data = text ? (JSON.parse(text) as Partial<Data>) : null;
    const report = data?.crash?.report;
    return {
      choice: crashChoices.find((c) => c === data?.choice) ?? 'ask',
      crash: report && typeof report.stack === 'string' ? { report, server: data.crash!.server ?? null } : null,
    };
  } catch {
    return { choice: 'ask', crash: null };
  }
}

/** The error in words that cannot hold what somebody wrote. */
export function describe(error: unknown): Pick<CrashReport, 'name' | 'message' | 'stack'> {
  const thrown = error instanceof Error ? error : null;
  const name = (thrown?.name || 'Error').slice(0, 80);
  const text = thrown ? thrown.message : typeof error === 'string' ? error : '';
  return {
    name,
    message: withoutPrivate(text, name === 'TypeError' || name === 'ReferenceError').slice(0, 500),
    // Only the places: the first lines repeat the message.
    stack: (thrown?.stack ?? '')
      .split('\n')
      .map((line) => line.trim())
      .filter((line) => line.startsWith('at '))
      .map((line) => line.replace(/(\()?(?:[a-z]+:\/\/)?[^\s()]*\/([^\s()/]+)/gi, '$1$2'))
      .join('\n')
      .slice(0, 8000),
  };
}

/** Quoted text, addresses, ids and long numbers go; names in the app's own code stay when the engine quotes them. */
export function withoutPrivate(text: string, codeNames = false): string {
  return text
    .replace(/\b[a-z][a-z0-9+.-]*:\/\/\S+/gi, '…')
    .replace(/[^\s@"'“”«»<>]+@[^\s@"'“”«»<>]+/g, '…')
    .replace(/(["'`“«])([\s\S]*?)(["'`”»])/g, (all, open: string, inside: string, close: string) =>
      inside === '…' || (codeNames && /^[\w$.]{1,60}$/.test(inside)) ? all : `${open}…${close}`)
    .replace(/\b[0-9a-f]{8}-?(?:[0-9a-f]{4}-?){3}[0-9a-f]{12}\b/gi, '…')
    .replace(/\d{5,}/g, '…');
}
