import { File } from 'expo-file-system';

/** Deletes one of the app's own temporary files, such as the copy a picker makes; the original stays where it was. */
export function eraseLocal(uri: string): void {
  try {
    const file = new File(uri);
    if (file.exists) file.delete();
  } catch {
    // The system clears the cache later.
  }
}
