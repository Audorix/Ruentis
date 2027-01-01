/** Phase 139: the rules of the picture viewer, the player and the recorder, apart from any screen. */

/** 0:07, 4:59, 1:01:05. */
export function formatDuration(seconds: number): string {
  const two = (n: number) => String(n).padStart(2, '0');
  const [hours, minutes, rest] = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60, two(Math.floor(seconds % 60))];
  return hours ? `${hours}:${two(minutes)}:${rest}` : `${minutes}:${rest}`;
}

/** "voice-note-20261209-103012.m4a" in local time, as the web app names them. */
export function stampedName(prefix: string, extension: string, at = new Date()): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${prefix}-${at.getFullYear()}${p(at.getMonth() + 1)}${p(at.getDate())}-${p(at.getHours())}${p(at.getMinutes())}${p(at.getSeconds())}.${extension}`;
}

export const speeds = [1, 1.5, 2] as const;
export const nextSpeed = (speed: number) => speeds[(speeds.findIndex((s) => s === speed) + 1) % speeds.length]!;

export interface Size {
  width: number;
  height: number;
}
export interface Point {
  x: number;
  y: number;
}
/** How a picture is shown: enlarged around the middle of the screen, then moved. */
export interface Zoom extends Point {
  scale: number;
}

export const unzoomed: Zoom = { scale: 1, x: 0, y: 0 };
export const maxScale = 5;
const tapScale = 2.5;

/** The size of a picture that is made to fit the screen. */
export function fitted(picture: Size, screen: Size): Size {
  if (picture.width <= 0 || picture.height <= 0) return screen;
  const ratio = Math.min(screen.width / picture.width, screen.height / picture.height);
  return { width: picture.width * ratio, height: picture.height * ratio };
}

/** Keeps the picture's edges at the edges of the screen, and it in the middle where it is smaller. */
export function within(zoom: Zoom, shown: Size, screen: Size): Zoom {
  const scale = Math.min(maxScale, Math.max(1, zoom.scale));
  const limit = (value: number, size: number, room: number) => {
    const most = Math.max(0, (size * scale - room) / 2);
    return Math.min(most, Math.max(-most, value));
  };
  return { scale, x: limit(zoom.x, shown.width, screen.width), y: limit(zoom.y, shown.height, screen.height) };
}

/** Two fingers from one place to another, measured from the middle of the screen: what is between them stays there. */
export function pinched(before: Zoom, from: readonly [Point, Point], to: readonly [Point, Point]): Zoom {
  const distance = ([a, b]: readonly [Point, Point]) => Math.hypot(a.x - b.x, a.y - b.y);
  const middle = ([a, b]: readonly [Point, Point]) => ({ x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 });
  const scale = Math.min(maxScale, Math.max(1, (before.scale * distance(to)) / Math.max(1, distance(from))));
  return around(before, middle(from), middle(to), scale);
}

/** A double tap: closer at that point, or back to the whole picture. */
export const doubleTapped = (before: Zoom, at: Point): Zoom => (before.scale > 1 ? unzoomed : around(before, at, at, tapScale));

function around(before: Zoom, from: Point, to: Point, scale: number): Zoom {
  const grown = scale / before.scale;
  return { scale, x: to.x - (from.x - before.x) * grown, y: to.y - (from.y - before.y) * grown };
}
