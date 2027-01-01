/**
 * Opens the mobile app, or without it the page that says where to get it. The server's address stands
 * after the #, which browsers keep to themselves: ruentis.app never learns it. The app reads the same
 * link in mobile/src/serverLink.ts, and the website in its MobileApp page.
 */
export function appLink(origin: string, language: string): string {
  return `https://ruentis.app/open/${language}#server=${encodeURIComponent(origin)}`;
}
