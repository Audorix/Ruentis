import { Directory, File, Paths } from 'expo-file-system';
import { manipulateAsync, SaveFormat } from 'expo-image-manipulator';
import * as Sharing from 'expo-sharing';
import { Platform } from 'react-native';
import type { LocalFile } from './api/knockTwice';
import { safeFileName } from './files';

/**
 * What other apps share to Knock Twice (Phase 142): text, links, photos and files. It waits here
 * until the person has signed in and picked a chat, whose message field then takes it over. Nothing
 * is sent before they press Send there.
 */
export interface IncomingShare {
  id: number;
  status: 'reading' | 'ready';
  text: string;
  files: LocalFile[];
  /** Something was shared that the phone would not let the app read. */
  incomplete: boolean;
}

/** The address expo-sharing opens the app with. */
export const shareAddress = 'knocktwice://expo-sharing';

type Raw = Pick<Sharing.SharePayload, 'value' | 'shareType' | 'mimeType'>;
const isText = (payload: Raw) => payload.shareType === 'text' || payload.shareType === 'url';

/** Texts and links, each once: some apps share a page's title together with its address. */
export function sharedText(payloads: readonly Raw[]): string {
  const parts: string[] = [];
  for (const part of payloads.filter(isText).map((p) => p.value.trim())) {
    if (part && !parts.some((p) => p.includes(part))) parts.push(part);
  }
  return parts.join('\n');
}

const extensions: Readonly<Record<string, string>> = {
  'image/jpeg': 'jpg',
  'image/png': 'png',
  'image/webp': 'webp',
  'image/gif': 'gif',
  'image/heic': 'heic',
  'video/mp4': 'mp4',
  'video/quicktime': 'mov',
  'audio/mpeg': 'mp3',
  'audio/mp4': 'm4a',
  'audio/ogg': 'ogg',
  'application/pdf': 'pdf',
  'text/plain': 'txt',
};

/** Some apps give a number instead of a file name; the server needs the ending. */
export function sharedName(name: string | null | undefined, type: string | null | undefined): string {
  const safe = safeFileName(name ?? '');
  const ending = type ? extensions[type.toLowerCase()] : undefined;
  return /\.[a-z0-9]{1,8}$/i.test(safe) || !ending ? safe : `${safe}.${ending}`;
}

/** Android writes file:/data, which expo-file-system does not take. */
const fileAddress = (address: string) => address.replace(/^file:\/(?!\/)/, 'file:///');
const lastPart = (address: string) => {
  const part = address.split('/').pop() ?? '';
  try {
    return decodeURIComponent(part);
  } catch {
    return part;
  }
};

/**
 * iPhones and many Android phones take photos as HEIC, which servers and most browsers do not take.
 * The photo picker turns them into JPEG by itself; a share brings them as they are.
 */
async function asJpeg(photo: File, type: string | null | undefined, place: Directory): Promise<File> {
  if (!/^image\/(heic|heif)/i.test(type ?? '') && !/\.(heic|heif)$/i.test(photo.name)) return photo;
  try {
    const made = new File((await manipulateAsync(photo.uri, [], { format: SaveFormat.JPEG, compress: 0.9 })).uri);
    const target = new File(place, `${photo.name.replace(/\.[^.]+$/, '')}.jpg`);
    await made.move(target);
    return new File(target.uri);
  } catch {
    return photo; // the server says that it does not take this kind of file
  }
}

/** Where shared files wait, apart from expo-sharing's folder: that one is emptied with every share. */
const folder = () => new Directory(Paths.cache, 'shared');

type Listener = () => void;

export class ShareInbox {
  private share: IncomingShare | null = null;
  private readonly handed = new Map<string, IncomingShare>();
  private readonly listeners = new Set<Listener>();
  private count = 0;
  private reading: Promise<void> = Promise.resolve();

  readonly current = (): IncomingShare | null => this.share;

  readonly subscribe = (listener: Listener): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  /** Files of an earlier run of the app, or of the person who signed out. */
  clean(): void {
    this.handed.clear();
    if (this.share) this.discard(this.share.id);
    try {
      if (folder().exists) folder().delete();
    } catch {
      // The system clears the cache later.
    }
  }

  /** `announced`: the phone says something was shared, so finding nothing is worth telling. */
  receive(announced: boolean): Promise<void> {
    this.reading = this.reading.then(() => this.read(announced)).catch(() => undefined);
    return this.reading;
  }

  /**
   * The chat was picked: its message field takes the share over with `take`. Only a chat that is `open`
   * and stays so hears of it now; one that is about to close must leave it to the one opened next.
   */
  handOver(conversationId: string, open: boolean): void {
    if (this.share?.status !== 'ready') return;
    this.handed.set(conversationId, this.share);
    if (open) this.set(null);
    else this.share = null;
  }

  take(conversationId: string): IncomingShare | null {
    const share = this.handed.get(conversationId) ?? null;
    this.handed.delete(conversationId);
    return share;
  }

  /** The person does not want to share it after all. */
  discard(id: number): void {
    if (this.share?.id !== id) return;
    for (const file of this.share.files) file.discard?.();
    this.set(null);
  }

  private set(share: IncomingShare | null): void {
    this.share = share;
    this.listeners.forEach((listener) => listener());
  }

  private async read(announced: boolean): Promise<void> {
    let payloads: Raw[] = [];
    try {
      payloads = Sharing.getSharedPayloads();
    } catch {
      // Nothing readable.
    }
    if (payloads.length === 0 && !announced) return;
    if (this.share) this.discard(this.share.id);
    const id = ++this.count;
    this.set({ id, status: 'reading', text: '', files: [], incomplete: false });
    const wanted = payloads.filter((p) => !isText(p)).length;
    const files: LocalFile[] = [];
    try {
      if (wanted > 0) await this.collect(id, payloads, files);
    } catch {
      // What could be read is offered; the screen says that something is missing.
    }
    try {
      Sharing.clearSharedPayloads();
    } catch {
      // Read again next time.
    }
    const text = sharedText(payloads);
    if (this.current()?.id !== id) {
      files.forEach((file) => file.discard?.()); // cancelled meanwhile
      return;
    }
    this.set({ id, status: 'ready', text, files, incomplete: files.length < wanted || (!text && files.length === 0) });
  }

  private async collect(id: number, payloads: readonly Raw[], files: LocalFile[]): Promise<void> {
    // On an iPhone the files are there already. Android copies them now. Links are never asked for this way:
    // expo-sharing would open them, which tells their server that somebody shares them.
    const found =
      Platform.OS === 'android' && !payloads.some(isText)
        ? (await Sharing.getResolvedSharedPayloadsAsync()).map((p) => ({ address: p.contentUri, name: p.originalName, type: p.contentMimeType }))
        : payloads.filter((p) => !isText(p)).map((p) => ({ address: p.value, name: lastPart(p.value), type: p.mimeType }));
    for (const [index, { address, name, type }] of found.entries()) {
      if (!address) continue;
      try {
        const source = new File(fileAddress(address));
        if (!source.exists) continue;
        const place = new Directory(folder(), `${id}-${index}`);
        place.create({ intermediates: true, idempotent: true });
        const target = new File(place, sharedName(name, type));
        await source.move(target);
        const file = await asJpeg(new File(target.uri), type, place);
        files.push({
          uri: file.uri,
          blob: file,
          name: file.name,
          type: file.uri === target.uri ? (type ?? 'application/octet-stream') : 'image/jpeg',
          size: file.size,
          discard: () => {
            try {
              if (place.exists) place.delete();
            } catch {
              // Cleared the next time the app starts.
            }
          },
        });
      } catch {
        // The others may still work.
      }
    }
  }
}

export const shareInbox = new ShareInbox();

let announce: (() => void) | null = null;
let announced = false;

/** The app was opened with something shared; the listener may not be there yet. */
export function shareArrived(): void {
  if (announce) announce();
  else announced = true;
}

export function onShareArrived(listener: () => void): () => void {
  announce = listener;
  if (announced) listener();
  announced = false;
  return () => {
    if (announce === listener) announce = null;
  };
}
