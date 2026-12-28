const { withAndroidManifest } = require('expo/config-plugins');

/**
 * Google Play hides an app that may use the camera or microphone from devices without one, unless
 * it says that it also works there (Phase 139).
 */
const features = ['android.hardware.camera', 'android.hardware.camera.autofocus', 'android.hardware.microphone'];

module.exports = (config) =>
  withAndroidManifest(config, (mod) => {
    const { manifest } = mod.modResults;
    const others = (manifest['uses-feature'] ?? []).filter((feature) => !features.includes(feature.$['android:name']));
    manifest['uses-feature'] = [...others, ...features.map((name) => ({ $: { 'android:name': name, 'android:required': 'false' } }))];
    return mod;
  });
