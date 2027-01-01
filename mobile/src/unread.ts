import { useSyncExternalStore } from 'react';

/** Unread messages on each server, for the number on the app's icon and the list of servers (Phase 128). */
export class UnreadCounts {
  private counts: Readonly<Record<string, number>> = {};
  private readonly listeners = new Set<() => void>();

  readonly current = (): Readonly<Record<string, number>> => this.counts;
  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  set(server: string, count: number): void {
    if ((this.counts[server] ?? 0) === count) return;
    this.counts = { ...this.counts, [server]: count };
    this.listeners.forEach((listener) => listener());
  }

  total(except: string | null = null): number {
    return Object.entries(this.counts).reduce((sum, [server, count]) => (server === except ? sum : sum + count), 0);
  }
}

export const unreadCounts = new UnreadCounts();

export const useUnreadCounts = (): Readonly<Record<string, number>> => useSyncExternalStore(unreadCounts.subscribe, unreadCounts.current);
