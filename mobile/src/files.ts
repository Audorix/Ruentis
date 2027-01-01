import type { AttachmentResponse, MessageAttachmentResponse } from '@contracts';
import * as DocumentPicker from 'expo-document-picker';
import { Directory, File, Paths } from 'expo-file-system';
import * as ImagePicker from 'expo-image-picker';
import * as Sharing from 'expo-sharing';
import type { ApiClient } from '@/api/client';
import { ruentis, type LocalFile } from '@/api/ruentis';
import { shortHash } from '@/localStore';
import { stampedName } from '@/mediaRules';

/** "2.4 MB" style sizes, in the device language's number format. */
export function formatSize(bytes: number): string {
  const units = ['B', 'KB', 'MB', 'GB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  const digits = unit === 0 || value >= 10 ? 0 : 1;
  return `${value.toLocaleString(undefined, { maximumFractionDigits: digits, minimumFractionDigits: digits })} ${units[unit]}`;
}

/** A name that is safe as one path segment in the app's cache. */
export function safeFileName(name: string): string {
  const cleaned = name.replace(/[\\/:*?"<>|\u0000-\u001f]/g, '_').replace(/^\.+/, '').trim();
  return (cleaned || 'file').slice(-120);
}

export const isImage = (file: Pick<OpenableFile, 'kind' | 'contentType'>) => file.kind === 'image' && file.contentType !== 'image/svg+xml';

export type UploadState = 'ready' | 'waiting' | 'failed';

/** Where an uploaded file stands: a scanned upload waits until the scan finishes. */
export function uploadState(status: AttachmentResponse['status']): UploadState {
  if (status === 'ready') return 'ready';
  if (status === 'pending_upload' || status === 'quarantined') return 'waiting';
  return 'failed';
}

/** Asks again until a scanned upload is ready or rejected (about a minute at most). */
export async function waitUntilReady(
  api: ApiClient,
  attachmentId: string,
  sleep: (ms: number) => Promise<void> = (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
  attempts = 30,
): Promise<UploadState> {
  for (let i = 0; i < attempts; i++) {
    await sleep(2000);
    const state = uploadState((await ruentis.attachment(api, attachmentId)).status);
    if (state !== 'waiting') return state;
  }
  return 'failed';
}

/** Photos from the device's picker (no permission prompt on Android 13 and later). */
export async function pickPhotos(): Promise<LocalFile[]> {
  const result = await ImagePicker.launchImageLibraryAsync({ mediaTypes: ['images', 'videos'], allowsMultipleSelection: true, quality: 1 });
  if (result.canceled) return [];
  return result.assets.map((asset, index) => ({
    uri: asset.uri,
    blob: new File(asset.uri),
    name: asset.fileName ?? `photo-${Date.now()}-${index}.${asset.type === 'video' ? 'mp4' : 'jpg'}`,
    type: asset.mimeType ?? (asset.type === 'video' ? 'video/mp4' : 'image/jpeg'),
    ...(asset.fileSize !== undefined ? { size: asset.fileSize } : {}),
  }));
}

/** Phase 139: a new photo from the phone's camera. It stays in the app: the phone's photos do not get a copy. */
export async function takePhoto(): Promise<LocalFile[]> {
  const result = await ImagePicker.launchCameraAsync({ mediaTypes: ['images'], quality: 0.8 });
  if (result.canceled) return [];
  return result.assets.map((asset) => ({
    uri: asset.uri,
    blob: new File(asset.uri),
    name: stampedName('photo', 'jpg'),
    type: 'image/jpeg',
    ...(asset.fileSize !== undefined ? { size: asset.fileSize } : {}),
  }));
}

/** Any file from the system's document picker. */
export async function pickDocuments(): Promise<LocalFile[]> {
  const result = await DocumentPicker.getDocumentAsync({ multiple: true, copyToCacheDirectory: true });
  if (result.canceled) return [];
  return result.assets.map((asset) => ({
    uri: asset.uri,
    blob: new File(asset.uri),
    name: asset.name,
    type: asset.mimeType ?? 'application/octet-stream',
    ...(asset.size !== undefined ? { size: asset.size } : {}),
  }));
}

/** Erases every file opened from this server (after signing out, or when the session ended). */
export function clearDownloads(server: string): void {
  eraseFolder('attachments', shortHash(server));
}

/** Erases what was taken, picked or recorded for a message: where the camera, the photo picker and the recorder keep their files. */
export function clearTaken(): void {
  for (const name of ['ImagePicker', 'Audio']) eraseFolder(name);
}

/** Phase 144: the files opened from one private chat, or from all of them. */
export function clearPrivateFiles(chatId?: string): void {
  erasures++;
  eraseFolder(...privateFolder, ...(chatId ? [chatId] : []));
}

const privateFolder = ['attachments', 'private'];
/** Counts the erasing of private files, for downloads that finish afterwards. */
let erasures = 0;

function eraseFolder(...path: string[]): void {
  try {
    const folder = new Directory(Paths.cache, ...path);
    if (folder.exists) folder.delete();
  } catch {
    // A file is still open in another app: the system clears the cache later.
  }
}

export type OpenableFile = Pick<MessageAttachmentResponse, 'id' | 'fileName' | 'contentType' | 'size'> & {
  kind: string;
  /** Set for a file of a private chat (Phase 144): it has another address, and its copy here is erased with the chat. */
  privateChat?: string;
};

const contentPath = (file: OpenableFile) => (file.privateChat ? ruentis.privateContentPath(file.privateChat, file.id) : ruentis.contentPath(file.id));

const downloads = new Map<string, Promise<string>>();

/** Phase 139: brings a file into the app's cache with the signed-in session, once, and gives its place there. */
export function downloadFile(api: ApiClient, file: OpenableFile): Promise<string> {
  const running = downloads.get(file.id);
  if (running) return running;
  const download = fetchFile(api, file).finally(() => downloads.delete(file.id));
  downloads.set(file.id, download);
  return download;
}

async function fetchFile(api: ApiClient, file: OpenableFile): Promise<string> {
  const folder = new Directory(Paths.cache, ...(file.privateChat ? [...privateFolder, file.privateChat] : ['attachments', shortHash(api.baseUrl)]), file.id);
  if (!folder.exists) folder.create({ intermediates: true });
  const local = new File(folder, safeFileName(file.fileName));
  if (local.exists) {
    if (local.size === file.size) return local.uri;
    local.delete(); // cut off when the app was closed
  }
  const before = erasures;
  const bytes = await api.bytes(contentPath(file));
  if (file.privateChat && erasures !== before) throw new Error('The private chat was closed');
  local.create();
  try {
    await local.write(new Uint8Array(bytes));
  } catch (error) {
    local.delete();
    throw error;
  }
  return local.uri;
}

/**
 * Downloads a file into the app's cache with the signed-in session, then hands it to the system
 * so the person can open it in another app or save it.
 */
export async function openAttachment(api: ApiClient, file: OpenableFile, dialogTitle: string): Promise<void> {
  await Sharing.shareAsync(await downloadFile(api, file), { mimeType: file.contentType, dialogTitle });
}
