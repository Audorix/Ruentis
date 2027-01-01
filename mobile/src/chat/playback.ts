import { nextSpeed } from '../mediaRules';

/** What the player of the phone tells and can do. */
export interface NativePlayer {
  play: () => void;
  pause: () => void;
  seekTo: (seconds: number) => Promise<void>;
  setPlaybackRate: (rate: number) => void;
  remove: () => void;
  release: () => void;
  addListener: (event: 'playbackStatusUpdate', listener: (status: NativeStatus) => void) => unknown;
}
export interface NativeStatus {
  currentTime: number;
  duration: number;
  playing: boolean;
  didJustFinish: boolean;
  error: string | null;
}

/** `remove` alone only forgets the player: its sound would go on to the end. */
const close = (player: NativePlayer): void => {
  player.pause();
  player.remove();
  player.release();
};

export interface Playing {
  /** The file, or the recording not sent yet. */
  id: string;
  state: 'loading' | 'playing' | 'paused' | 'unplayable';
  position: number;
  /** 0 until the phone has read the file. */
  duration: number;
}

/**
 * Phase 139: plays one recording at a time for the whole app. The file is fetched when it is first
 * played, because the phone's player cannot use the app's sign-in.
 */
export class Playback {
  current: Playing | null = null;
  speed = 1;
  private player: NativePlayer | null = null;
  private readonly listeners = new Set<() => void>();
  /** Counts the starts: an earlier one that finishes loading late plays nothing. */
  private run = 0;
  /** Where to begin once the phone has read the file. */
  private startAt: number | null = null;

  constructor(private readonly open: (uri: string) => Promise<NativePlayer>) {}

  subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  find = (id: string): Playing | null => (this.current?.id === id ? this.current : null);

  /** Plays or pauses; `load` gives the file's place on the phone. Fails when the file cannot be fetched. */
  async toggle(id: string, load: () => Promise<string>): Promise<void> {
    const playing = this.find(id);
    if (playing?.state === 'loading' || playing?.state === 'unplayable') return;
    if (playing && this.player) {
      if (playing.state === 'playing') this.pause();
      else this.player.play();
      return;
    }
    this.stop();
    const run = this.run;
    this.set({ id, state: 'loading', position: 0, duration: 0 });
    try {
      const uri = await load();
      if (run !== this.run) return;
      const player = await this.open(uri);
      if (run !== this.run) {
        close(player);
        return;
      }
      this.player = player;
      player.addListener('playbackStatusUpdate', (status) => {
        if (run === this.run) this.heard(id, status);
      });
      player.setPlaybackRate(this.speed);
      player.play();
    } catch (error) {
      if (run === this.run) this.stop();
      throw error;
    }
  }

  /** Phase 93: plays from a place in the recording, also when it was not open yet. */
  async playFrom(id: string, seconds: number, load: () => Promise<string>): Promise<void> {
    const playing = this.find(id);
    if (playing?.state === 'unplayable') return;
    if (playing && this.player && playing.duration > 0) {
      this.seek(id, seconds);
      if (playing.state !== 'playing') this.player.play();
      return;
    }
    if (!playing) {
      const started = this.toggle(id, load);
      this.startAt = seconds;
      return started;
    }
    this.startAt = seconds;
  }

  pause(): void {
    this.player?.pause();
  }

  seek(id: string, seconds: number): void {
    const playing = this.find(id);
    if (!playing || !this.player || playing.duration <= 0) return;
    const position = Math.min(playing.duration, Math.max(0, seconds));
    this.set({ ...playing, position });
    void this.player.seekTo(position).catch(() => undefined);
  }

  changeSpeed(): void {
    this.speed = nextSpeed(this.speed);
    this.player?.setPlaybackRate(this.speed);
    this.changed();
  }

  /** Closes the player; with `id`, only when it is that one. */
  stop(id?: string): void {
    if (id !== undefined && this.current?.id !== id) return;
    this.run++;
    this.startAt = null;
    if (this.player) close(this.player);
    this.player = null;
    if (this.current) this.set(null);
  }

  private heard(id: string, status: NativeStatus): void {
    if (status.error) {
      this.run++; // the phone still tells an ordinary status after it
      if (this.player) close(this.player);
      this.player = null;
      this.set({ id, state: 'unplayable', position: 0, duration: 0 });
      return;
    }
    const duration = Number.isFinite(status.duration) ? Math.max(0, status.duration) : 0;
    if (status.didJustFinish) {
      // Ready to be played again from the start.
      this.player?.pause();
      void this.player?.seekTo(0).catch(() => undefined);
      this.set({ id, state: 'paused', position: 0, duration });
      return;
    }
    // Before it has started, it is still loading.
    const state = status.playing ? 'playing' : this.current?.state === 'loading' ? 'loading' : 'paused';
    this.set({ id, state, position: Math.max(0, status.currentTime), duration });
    if (this.startAt !== null && duration > 0) {
      const at = this.startAt;
      this.startAt = null;
      this.seek(id, at);
    }
  }

  private set(playing: Playing | null): void {
    this.current = playing;
    this.changed();
  }

  private changed(): void {
    for (const listener of this.listeners) listener();
  }
}
