import { createContext, useContext } from 'react';
import { StyleSheet, useColorScheme } from 'react-native';

/** Colours of a part of the app that always looks the same, such as private chats (Phase 144). */
export const PaletteContext = createContext<Palette | null>(null);

/** Ruentis colours (brand/tokens.css), light and dark. Light teal and red are a little darker: here they also stand on message bubbles. */
export function usePalette() {
  const dark = useColorScheme() === 'dark';
  return useContext(PaletteContext) ?? (dark ? darkPalette : lightPalette);
}
export interface Palette {
  bg: string; surface: string; text: string; muted: string; border: string; primary: string; onPrimary: string;
  mine: string; danger: string; onDanger: string; online: string; note: string; noteBorder: string;
}

export const darkPalette: Palette = { bg: '#101a28', surface: '#1c2a3b', text: '#f3f7fa', muted: '#9aadc0', border: '#29394b', primary: '#36c8b3', onPrimary: '#0c1523', mine: '#0e403f', danger: '#f58289', onDanger: '#2a0a0a', online: '#4ade80', note: '#3b2f0b', noteBorder: '#a16207' };
export const lightPalette: Palette = { bg: '#ffffff', surface: '#f3f6f8', text: '#122438', muted: '#5a6a80', border: '#dbe3ea', primary: '#07716a', onPrimary: '#ffffff', mine: '#d6f0ec', danger: '#b0343e', onDanger: '#ffffff', online: '#16a34a', note: '#fef3c7', noteBorder: '#d97706' };
/** The web app's private chat colours; its own messages are darker, so that small text on them can be read. */
export const privatePalette: Palette = { bg: '#16132b', surface: '#201c3b', text: '#ecebff', muted: '#b4b0dc', border: '#3d3670', primary: '#a594ff', onPrimary: '#16132b', mine: '#352c78', danger: '#ff8a8a', onDanger: '#2a0a0a', online: '#4ade80', note: '#3b2f0b', noteBorder: '#a16207' };

export const layout = StyleSheet.create({
  screen: { flex: 1 },
  form: { padding: 24, gap: 12 },
  /** Phase 146: text and forms stay readable on a tablet. */
  page: { width: '100%', maxWidth: 680, alignSelf: 'center' },
  sheet: { width: '100%', maxWidth: 560, alignSelf: 'center' },
  title: { fontSize: 24, fontWeight: '700' },
  input: { borderWidth: 1, borderRadius: 8, paddingHorizontal: 12, paddingVertical: 10, fontSize: 16 },
  button: { borderRadius: 8, paddingVertical: 12, alignItems: 'center' },
  buttonText: { fontSize: 16, fontWeight: '600' },
  link: { minHeight: 44, paddingVertical: 8, alignItems: 'center', justifyContent: 'center' },
});
