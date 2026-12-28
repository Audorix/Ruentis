import Constants from 'expo-constants';
import { Platform } from 'react-native';
import { CrashLog, type Phone } from './crashLog';
import { fileBacking } from './localStore';

function phone(): Phone {
  const { version, android, ios } = Constants.expoConfig ?? {};
  const same = { platform: Platform.OS, appVersion: version ?? '' };
  if (Platform.OS === 'android') {
    const { Model, Manufacturer, Release } = Platform.constants;
    return { ...same, build: String(android?.versionCode ?? ''), osVersion: Release, device: `${Manufacturer} ${Model}` };
  }
  return { ...same, build: ios?.buildNumber ?? '', osVersion: String(Platform.Version), device: Platform.OS === 'ios' && Platform.isPad ? 'iPad' : 'iPhone' };
}

/** This phone's crash report and what the person chose (Phase 146). */
export const crashLog = new CrashLog(fileBacking('crash.json'), phone());

// An error outside the pages, such as in a timer, closes the app: it is written down just before.
// Errors while drawing a page arrive at CrashPage instead.
const before = ErrorUtils.getGlobalHandler();
ErrorUtils.setGlobalHandler((error, fatal) => {
  if (fatal) {
    try {
      crashLog.record(error);
    } catch {
      // The report must never stand in the way of the phone's own handling.
    }
  }
  before(error, fatal);
});
