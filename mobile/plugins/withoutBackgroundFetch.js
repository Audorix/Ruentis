const { withInfoPlist } = require('expo/config-plugins');

/**
 * expo-task-manager declares background fetch for iPhones. The app uses the task manager only on
 * Android (Phase 138), and Apple refuses apps that declare a background mode they do not use.
 */
module.exports = (config) =>
  withInfoPlist(config, (mod) => {
    const modes = (mod.modResults.UIBackgroundModes ?? []).filter((mode) => mode !== 'fetch');
    if (modes.length > 0) mod.modResults.UIBackgroundModes = modes;
    else delete mod.modResults.UIBackgroundModes;
    return mod;
  });
