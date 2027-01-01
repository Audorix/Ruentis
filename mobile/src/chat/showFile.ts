import { router } from 'expo-router';
import type { ApiClient } from '@/api/client';
import { isImage, openAttachment, type OpenableFile } from '@/files';
import { t } from '@/i18n';

/** Phase 139: pictures (with the others beside them) and videos on the whole screen; other files in another app. A video starts `at` a second. */
export async function showFile(api: ApiClient, file: OpenableFile, beside: readonly OpenableFile[] = [file], at = 0): Promise<void> {
  const shown = isImage(file) ? beside.filter(isImage) : file.kind === 'video' ? [file] : null;
  if (!shown) return openAttachment(api, file, t.openWith);
  const files = shown.map(({ id, fileName, contentType, kind, size, privateChat }) => ({ id, fileName, contentType, kind, size, privateChat }));
  router.push({ pathname: '/media', params: { files: JSON.stringify(files), index: String(shown.findIndex((f) => f.id === file.id)), at: String(at) } });
}
