import type { ApiClient } from '../api/client';
import { placeOf } from '../banners';
import { Playback, type NativePlayer, type NativeStatus } from '../chat/playback';
import { showFile } from '../chat/showFile';
import { clearDownloads, clearPrivateFiles, downloadFile } from '../files';
import { doubleTapped, fitted, formatDuration, nextSpeed, pinched, stampedName, unzoomed, within } from '../mediaRules';

const mockPush = jest.fn();
const mockShare = jest.fn(async (..._args: unknown[]) => undefined);
const mockDisk = new Map<string, number>();
jest.mock('expo-router', () => ({ router: { push: (...args: unknown[]) => mockPush(...args) } }));
jest.mock('expo-document-picker', () => ({}));
jest.mock('expo-image-picker', () => ({}));
jest.mock('expo-sharing', () => ({ shareAsync: (...args: unknown[]) => mockShare(...args) }));
jest.mock('expo-file-system', () => {
  const join = (parts: unknown[]) => parts.map((p) => (typeof p === 'string' ? p : (p as { uri: string }).uri)).join('/');
  class Directory {
    uri: string;
    exists = true;
    constructor(...parts: unknown[]) {
      this.uri = join(parts);
    }
    delete() {
      for (const uri of [...mockDisk.keys()]) if (uri.startsWith(`${this.uri}/`)) mockDisk.delete(uri);
    }
  }
  class File {
    uri: string;
    constructor(...parts: unknown[]) {
      this.uri = join(parts);
    }
    get exists() {
      return mockDisk.has(this.uri);
    }
    get size() {
      return mockDisk.get(this.uri) ?? 0;
    }
    create() {
      mockDisk.set(this.uri, 0);
    }
    delete() {
      mockDisk.delete(this.uri);
    }
    async write(bytes: Uint8Array) {
      mockDisk.set(this.uri, bytes.length);
    }
  }
  return { Directory, File, Paths: { cache: 'cache' } };
});

const screen = { width: 400, height: 800 };

describe('media rules', () => {
  it('writes lengths and names', () => {
    expect([0, 7.9, 299, 3665].map(formatDuration)).toEqual(['0:00', '0:07', '4:59', '1:01:05']);
    expect(stampedName('voice-note', 'm4a', new Date(2028, 0, 5, 9, 3, 7))).toBe('voice-note-20280105-090307.m4a');
    expect([1, 1.5, 2].map(nextSpeed)).toEqual([1.5, 2, 1]);
  });

  it('fits a picture to the screen', () => {
    expect(fitted({ width: 4000, height: 3000 }, screen)).toEqual({ width: 400, height: 300 });
    expect(fitted({ width: 100, height: 800 }, screen)).toEqual({ width: 100, height: 800 });
    expect(fitted({ width: 0, height: 0 }, screen)).toEqual(screen);
  });

  it('keeps what is between two fingers in its place', () => {
    const zoom = pinched(unzoomed, [{ x: 50, y: 0 }, { x: 150, y: 0 }], [{ x: 0, y: 0 }, { x: 200, y: 0 }]);
    expect(zoom).toEqual({ scale: 2, x: -100, y: 0 });
    // The point at 100 is still at 100.
    expect(100 * zoom.scale + zoom.x).toBe(100);
    expect(pinched(unzoomed, [{ x: 0, y: 0 }, { x: 1, y: 0 }], [{ x: 0, y: 0 }, { x: 300, y: 0 }]).scale).toBe(5);
  });

  it('enlarges with a double tap, and back', () => {
    const closer = doubleTapped(unzoomed, { x: 40, y: -20 });
    expect(closer).toEqual({ scale: 2.5, x: -60, y: 30 });
    expect(doubleTapped(closer, { x: 0, y: 0 })).toEqual(unzoomed);
  });

  it('does not let the picture leave the screen', () => {
    const wide = { width: 400, height: 300 };
    expect(within({ scale: 2, x: 999, y: 999 }, wide, screen)).toEqual({ scale: 2, x: 200, y: 0 });
    expect(within({ scale: 0.4, x: 30, y: 30 }, wide, screen)).toEqual({ scale: 1, x: 0, y: 0 });
  });
});

function phone() {
  const players: (NativePlayer & { calls: string[]; tell: (status: Partial<NativeStatus>) => void; uri: string })[] = [];
  const playback = new Playback(async (uri) => {
    let listener: (status: NativeStatus) => void = () => undefined;
    const calls: string[] = [];
    const player = {
      uri,
      calls,
      play: () => void calls.push('play'),
      pause: () => void calls.push('pause'),
      seekTo: async (seconds: number) => void calls.push(`seek ${seconds}`),
      setPlaybackRate: (rate: number) => void calls.push(`rate ${rate}`),
      remove: () => void calls.push('remove'),
      release: () => void calls.push('release'),
      addListener: (_: string, heard: (status: NativeStatus) => void) => (listener = heard),
      tell: (status: Partial<NativeStatus>) => listener({ currentTime: 0, duration: 0, playing: false, didJustFinish: false, error: null, ...status }),
    };
    players.push(player);
    return player;
  });
  return { playback, players };
}

describe('playback', () => {
  it('loads once, plays, pauses, goes to a place and starts over at the end', async () => {
    const { playback, players } = phone();
    const load = jest.fn(async () => 'file:a');
    const toggled = playback.toggle('a', load);
    expect(playback.find('a')?.state).toBe('loading');
    await toggled;
    const [player] = players;
    player!.tell({ duration: 10 });
    expect(playback.find('a')?.state).toBe('loading');
    player!.tell({ currentTime: 2, duration: 10, playing: true });
    expect(playback.find('a')).toEqual({ id: 'a', state: 'playing', position: 2, duration: 10 });

    await playback.toggle('a', load);
    player!.tell({ currentTime: 3, duration: 10 });
    expect(playback.find('a')?.state).toBe('paused');
    playback.seek('a', 99);
    expect(playback.find('a')?.position).toBe(10);
    player!.tell({ currentTime: 10, duration: 10, didJustFinish: true });
    expect(playback.find('a')).toEqual({ id: 'a', state: 'paused', position: 0, duration: 10 });
    await playback.toggle('a', load);
    expect(load).toHaveBeenCalledTimes(1);
    expect(player!.calls).toEqual(['rate 1', 'play', 'pause', 'seek 10', 'pause', 'seek 0', 'play']);
  });

  it('plays from a line of the transcript, also before it is open (Phase 93)', async () => {
    const { playback, players } = phone();
    const load = jest.fn(async () => 'file:a');
    await playback.playFrom('a', 7, load);
    const [player] = players;
    player!.tell({ duration: 0 });
    player!.tell({ duration: 10 });
    player!.tell({ currentTime: 7, duration: 10, playing: true });
    expect(player!.calls).toEqual(['rate 1', 'play', 'seek 7']);
    await playback.playFrom('a', 3, load);
    playback.pause();
    player!.tell({ currentTime: 3, duration: 10 });
    await playback.playFrom('a', 5, load);
    expect(player!.calls.slice(3)).toEqual(['seek 3', 'pause', 'seek 5', 'play']);
    expect(load).toHaveBeenCalledTimes(1);
    // What is opened next begins at its own beginning.
    await playback.toggle('b', async () => 'file:b');
    players[1]!.tell({ currentTime: 0, duration: 10, playing: true });
    expect(players[1]!.calls).toEqual(['rate 1', 'play']);
  });

  it('plays one at a time and ignores what the one before still says', async () => {
    const { playback, players } = phone();
    await playback.toggle('a', async () => 'file:a');
    playback.changeSpeed();
    await playback.toggle('b', async () => 'file:b');
    expect(players[0]!.calls.slice(-3)).toEqual(['pause', 'remove', 'release']);
    expect(players[1]!.calls).toEqual(['rate 1.5', 'play']);
    players[0]!.tell({ playing: true, currentTime: 5, duration: 9 });
    expect(playback.find('a')).toBeNull();
    expect(playback.find('b')?.state).toBe('loading');
    playback.stop('a');
    expect(playback.current?.id).toBe('b');
  });

  it('plays nothing when another was started, or the chat was left, while it was loading', async () => {
    const { playback, players } = phone();
    let arrive: (uri: string) => void = () => undefined;
    const slow = playback.toggle('a', () => new Promise((resolve) => (arrive = resolve)));
    await playback.toggle('b', async () => 'file:b');
    arrive('file:a');
    await slow;
    expect(players.map((p) => p.uri)).toEqual(['file:b']);
  });

  it('can be tried again after a failed download, and says when the phone cannot play it', async () => {
    const { playback, players } = phone();
    await expect(playback.toggle('a', async () => Promise.reject(new Error('offline')))).rejects.toThrow('offline');
    expect(playback.current).toBeNull();
    await playback.toggle('a', async () => 'file:a');
    players[0]!.tell({ error: 'format' });
    players[0]!.tell({});
    expect(playback.find('a')?.state).toBe('unplayable');
    expect(players[0]!.calls.slice(-3)).toEqual(['pause', 'remove', 'release']);
  });
});

describe('files', () => {
  const file = (id: string, kind: string, contentType: string) => ({ id, kind, contentType, fileName: `${id}.x`, size: 3 });
  const api = (bytes = jest.fn(async () => new ArrayBuffer(3)), baseUrl = 'https://a.example.org') => ({ bytes, baseUrl }) as unknown as ApiClient & { bytes: jest.Mock };
  beforeEach(() => {
    mockDisk.clear();
    mockPush.mockClear();
    mockShare.mockClear();
  });

  it('downloads a file once, and again when it was cut off', async () => {
    const server = api();
    const song = file('s1', 'audio', 'audio/mp4');
    const [first, second] = await Promise.all([downloadFile(server, song), downloadFile(server, song)]);
    expect(first).toBe(second);
    await downloadFile(server, song);
    expect(server.bytes).toHaveBeenCalledTimes(1);
    mockDisk.set(first, 1);
    await downloadFile(server, song);
    expect(server.bytes).toHaveBeenCalledTimes(2);
  });

  it('erases the files of one server only (Phase 128)', async () => {
    const song = file('s1', 'audio', 'audio/mp4');
    await downloadFile(api(), song);
    const other = await downloadFile(api(undefined, 'https://b.example.org'), { ...song, id: 's2' });
    clearDownloads('https://a.example.org');
    expect([...mockDisk.keys()]).toEqual([other]);
  });

  it('keeps files of a private chat apart, and erases them with it (Phase 144)', async () => {
    const server = api();
    const kept = await downloadFile(server, file('k', 'image', 'image/png'));
    const secret = { ...file('s', 'image', 'image/png'), privateChat: 'p1' };
    const other = await downloadFile(server, { ...secret, id: 'o', privateChat: 'p2' });
    await downloadFile(server, secret);
    expect(server.bytes).toHaveBeenLastCalledWith('/api/v1/private-chats/p1/attachments/s/content');
    clearPrivateFiles('p1');
    expect([...mockDisk.keys()]).toEqual([kept, other]);
    // One still on its way when the chat ends is not kept either.
    const late = downloadFile(server, secret);
    clearPrivateFiles('p1');
    await expect(late).rejects.toThrow();
    clearPrivateFiles();
    expect([...mockDisk.keys()]).toEqual([kept]);
  });

  it('shows the pictures of a message together, a video alone, and gives the rest to another app', async () => {
    const files = [file('p1', 'image', 'image/png'), file('d', 'file', 'application/pdf'), file('v', 'video', 'video/mp4'), file('p2', 'image', 'image/jpeg'), file('svg', 'image', 'image/svg+xml')];
    const shown = () => {
      const { pathname, params } = mockPush.mock.calls.at(-1)![0] as { pathname: string; params: { files: string; index: string } };
      return [pathname, (JSON.parse(params.files) as { id: string }[]).map((f) => f.id), params.index];
    };
    await showFile(api(), files[3]!, files);
    expect(shown()).toEqual(['/media', ['p1', 'p2'], '1']);
    await showFile(api(), files[2]!, files);
    expect(shown()).toEqual(['/media', ['v'], '0']);
    await showFile(api(), files[1]!, files);
    await showFile(api(), files[4]!, files);
    expect(mockPush).toHaveBeenCalledTimes(2);
    expect(mockShare).toHaveBeenCalledTimes(2);
  });

  it('does not take the picture viewer for a chat', () => {
    expect(placeOf('/media')).toBeNull();
  });
});
