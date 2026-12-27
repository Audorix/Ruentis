// The app reuses the web app's translated texts and language list, so
// Metro also watches those folders. The shared folder has
// the contracts (mostly types; also the report reasons), and the message format and mention rules.
const path = require('path');
const { getDefaultConfig } = require('expo/metro-config');

const config = getDefaultConfig(__dirname);
config.watchFolders = [
  ...(config.watchFolders ?? []),
  path.resolve(__dirname, '../web/apps/chat-web/src/i18n/locales'),
  path.resolve(__dirname, '../web/apps/chat-web/src/shared'),
];

module.exports = config;
