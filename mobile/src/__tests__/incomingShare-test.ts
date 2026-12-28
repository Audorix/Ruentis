import * as Sharing from 'expo-sharing';
import { Platform } from 'react-native';
import { redirectSystemPath } from '../app/+native-intent';
import { onShareArrived, ShareInbox, sharedName, sharedText } from '../incomingShare';

/** The phone's files: address -> size. */
const mockFiles = new Map<string, number>();
jest.mock('expo-file-system', () => {
  const join = (parts: (string | { uri: string })[]) => parts.map((p) => (typeof p === 'string' ? p : p.uri)).join('/');
  class File {
    uri: string;
    constructor(...parts: (string | { uri: string })[]) {
      this.uri = join(parts);
    }
    get exists() {
      return mockFiles.has(this.uri);
    }
    get name() {
      return this.uri.split('/').pop();
    }
    get size() {
      return mockFiles.get(this.uri);
    }
    async move(target: File) {
      mockFiles.set(target.uri, mockFiles.get(this.uri)!);
      mockFiles.delete(this.uri);
    }
  }
  class Directory extends File {
    create() {}
    get exists() {
      return [...mockFiles.keys()].some((f) => f.startsWith(this.uri));
    }
    delete() {
      for (const f of [...mockFiles.keys()]) if (f.startsWith(this.uri)) mockFiles.delete(f);
    }
  }
  return { File, Directory, Paths: { cache: 'file:///cache' } };
});
jest.mock('expo-sharing', () => ({ getSharedPayloads: jest.fn(() => []), getResolvedSharedPayloadsAsync: jest.fn(async () => []), clearSharedPayloads: jest.fn() }));
jest.mock('expo-image-manipulator', () => ({
  SaveFormat: { JPEG: 'jpeg' },
  manipulateAsync: jest.fn(async (uri: string) => {
    mockFiles.set('file:///made.jpg', mockFiles.get(uri)! * 2);
    return { uri: 'file:///made.jpg' };
  }),
}));
jest.mock('expo-image-picker', () => ({}));
jest.mock('expo-document-picker', () => ({}));
jest.mock('expo-secure-store', () => ({}));
jest.mock('expo-web-browser', () => ({}));
jest.mock('expo-crypto', () => ({}));

const sharing = jest.mocked(Sharing);
const text = (value: string, shareType: 'text' | 'url' = 'text') => ({ value, shareType, mimeType: 'text/plain' });
const photo = (n: number) => ({ value: `content://gallery/${n}`, shareType: 'image' as const, mimeType: 'image/jpeg' });
const copied = (n: number, originalName: string) =>
  ({ ...photo(n), contentUri: `file:/sharing/${n}`, contentMimeType: 'image/jpeg', contentType: 'image', originalName, contentSize: 5 }) as Sharing.ResolvedSharePayload;
const share = (payloads: Sharing.SharePayload[]) => {
  sharing.getSharedPayloads.mockReturnValueOnce(payloads);
};

beforeEach(() => {
  jest.clearAllMocks();
  mockFiles.clear();
  Platform.OS = 'android';
});

describe('sharing into the app (Phase 142)', () => {
  it('puts texts and links together, each once', () => {
    expect(sharedText([text(' Look at this '), text('https://example.org/a', 'url'), photo(1)])).toBe('Look at this\nhttps://example.org/a');
    expect(sharedText([text('News: https://example.org/a'), text('https://example.org/a', 'url')])).toBe('News: https://example.org/a');
  });

  it('gives files a name the server accepts', () => {
    expect(sharedName('holiday.JPG', 'image/jpeg')).toBe('holiday.JPG');
    expect(sharedName('1000012', 'image/jpeg')).toBe('1000012.jpg');
    expect(sharedName('../../secret', null)).not.toContain('/');
    expect(sharedName(null, 'application/pdf')).toBe('file.pdf');
  });

  it('never opens a shared link to look at it', async () => {
    const inbox = new ShareInbox();
    share([text('https://example.org/private', 'url')]);
    await inbox.receive(true);
    expect(inbox.current()).toMatchObject({ status: 'ready', text: 'https://example.org/private', incomplete: false });
    expect(sharing.getResolvedSharedPayloadsAsync).not.toHaveBeenCalled();
    expect(sharing.clearSharedPayloads).toHaveBeenCalled();
  });

  it('keeps the files, says when one is missing, and hands them to the chosen chat once', async () => {
    const inbox = new ShareInbox();
    mockFiles.set('file:///sharing/1', 5);
    share([photo(1), photo(2)]);
    sharing.getResolvedSharedPayloadsAsync.mockResolvedValueOnce([copied(1, 'a.jpg'), copied(2, 'b.jpg')]);
    await inbox.receive(true);
    expect(inbox.current()?.files.map((f) => [f.name, f.size])).toEqual([['a.jpg', 5]]);
    expect(inbox.current()?.incomplete).toBe(true);

    const heard = jest.fn();
    inbox.subscribe(heard);
    inbox.handOver('c1', false);
    expect(heard).not.toHaveBeenCalled(); // a chat that is closing does not take it
    expect(inbox.current()).toBeNull();
    expect(inbox.take('c2')).toBeNull();
    const taken = inbox.take('c1')!;
    expect(inbox.take('c1')).toBeNull();
    expect(mockFiles.size).toBe(1);
    taken.files[0]!.discard!();
    expect(mockFiles.size).toBe(0);
  });

  it('reads the files of an iPhone where they are', async () => {
    Platform.OS = 'ios';
    const inbox = new ShareInbox();
    mockFiles.set('file:///group/x/My%20plan.pdf', 9);
    share([{ value: 'file:///group/x/My%20plan.pdf', shareType: 'file', mimeType: 'application/pdf' }, text('https://example.org', 'url')]);
    await inbox.receive(false);
    expect(inbox.current()).toMatchObject({ text: 'https://example.org', incomplete: false });
    expect(inbox.current()?.files[0]).toMatchObject({ name: 'My plan.pdf', type: 'application/pdf' });
    expect(sharing.getResolvedSharedPayloadsAsync).not.toHaveBeenCalled();
  });

  it('turns the photos of an iPhone into JPEG, which every server takes', async () => {
    Platform.OS = 'ios';
    const inbox = new ShareInbox();
    mockFiles.set('file:///group/x/IMG_1.HEIC', 4);
    share([{ value: 'file:///group/x/IMG_1.HEIC', shareType: 'image', mimeType: 'image/heic' }]);
    await inbox.receive(false);
    const file = inbox.current()!.files[0]!;
    expect(file).toMatchObject({ name: 'IMG_1.jpg', type: 'image/jpeg', size: 8 });
    file.discard!();
    expect(mockFiles.size).toBe(0);
  });

  it('forgets a share that is cancelled, also while it is read', async () => {
    const inbox = new ShareInbox();
    mockFiles.set('file:///sharing/1', 5);
    share([photo(1)]);
    sharing.getResolvedSharedPayloadsAsync.mockImplementationOnce(async () => {
      inbox.discard(inbox.current()!.id);
      return [copied(1, 'a.jpg')];
    });
    await inbox.receive(true);
    expect(inbox.current()).toBeNull();
    expect(mockFiles.size).toBe(0);
  });

  it('leaves nothing for whoever signs in next', async () => {
    const inbox = new ShareInbox();
    share([text('for c1')]);
    await inbox.receive(true);
    inbox.handOver('c1', true);
    share([text('not picked yet')]);
    await inbox.receive(true);
    inbox.clean();
    expect(inbox.current()).toBeNull();
    expect(inbox.take('c1')).toBeNull();
  });

  it('tells when nothing could be read, but not when nothing was shared', async () => {
    const inbox = new ShareInbox();
    await inbox.receive(false);
    expect(inbox.current()).toBeNull();
    await inbox.receive(true);
    expect(inbox.current()).toMatchObject({ status: 'ready', text: '', files: [], incomplete: true });
  });

  it('opens no screen of its own, and remembers a share that started the app', () => {
    expect(redirectSystemPath({ path: 'knocktwice://expo-sharing', initial: true })).toBe('/');
    const heard = jest.fn();
    const off = onShareArrived(heard);
    expect(heard).toHaveBeenCalledTimes(1);
    expect(redirectSystemPath({ path: 'knocktwice://expo-sharing', initial: false })).toBeNull();
    expect(heard).toHaveBeenCalledTimes(2);
    off();
    expect(redirectSystemPath({ path: 'knocktwice://support', initial: false })).toBe('knocktwice://support');
  });
});
