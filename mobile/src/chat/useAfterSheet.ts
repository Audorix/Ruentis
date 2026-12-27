import { useEffect, useState } from 'react';
import { Platform } from 'react-native';

/** iOS refuses to open a sheet, a question or the keyboard while the message actions are still closing. */
export const afterSheetMs = Platform.OS === 'ios' ? 450 : 0;

/** True once a sheet about the target may open. */
export function useAfterSheet(target: unknown): boolean {
  const [visible, setVisible] = useState(false);
  useEffect(() => {
    if (!target) {
      setVisible(false);
      return;
    }
    const timer = setTimeout(() => setVisible(true), afterSheetMs);
    return () => clearTimeout(timer);
  }, [target]);
  return visible;
}
