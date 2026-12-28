import { File } from 'expo-file-system';
import { manipulateAsync, SaveFormat, type Action } from 'expo-image-manipulator';
import * as ImagePicker from 'expo-image-picker';
import type { LocalFile } from './api/knockTwice';

/** As large as the web app makes them; the server takes up to 1 MB. */
const side = 512;

/** The middle square of a picture whose crop the person's phone did not keep to, then the final size. */
export function squareActions(width: number, height: number): Action[] {
  const edge = Math.min(width, height);
  const crop: Action[] = width === height ? [] : [{ crop: { originX: Math.floor((width - edge) / 2), originY: Math.floor((height - edge) / 2), width: edge, height: edge } }];
  return [...crop, { resize: { width: side, height: side } }];
}

/** A photo the person picks or takes and crops with the phone's own editor; null when they changed their mind. */
export async function profilePicture(from: 'library' | 'camera'): Promise<LocalFile | null> {
  const options: ImagePicker.ImagePickerOptions = { mediaTypes: ['images'], allowsEditing: true, aspect: [1, 1], quality: 1 };
  const result = await (from === 'camera' ? ImagePicker.launchCameraAsync(options) : ImagePicker.launchImageLibraryAsync(options));
  const picked = result.canceled ? null : result.assets[0];
  if (!picked) return null;
  try {
    const { uri } = await manipulateAsync(picked.uri, squareActions(picked.width, picked.height), { format: SaveFormat.JPEG, compress: 0.9 });
    return { uri, blob: new File(uri), name: 'profile.jpg', type: 'image/jpeg' };
  } finally {
    erase(picked.uri); // the picker's copy; the original stays in the phone's photos
  }
}

export const discardPicture = (picture: LocalFile): void => erase(picture.uri);

function erase(uri: string): void {
  try {
    const file = new File(uri);
    if (file.exists) file.delete();
  } catch {
    // The system clears the cache later.
  }
}
