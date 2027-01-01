/**
 * Adds the small iOS extension that completes notifications from the push gateway (Phase 126): ios-notice/NoticeService.swift.
 * Android needs none, there the app's own background task does it (src/notificationTask.ts).
 *
 * List this plugin after withStoreSigning: plugins listed first change the project last.
 */
const { cpSync, mkdirSync, writeFileSync } = require('node:fs');
const { join } = require('node:path');
const { withDangerousMod, withXcodeProject } = require('expo/config-plugins');

const NOTICE_EXTENSION = 'RuentisNotice';
const SOURCE = 'NoticeService.swift';

const plist = (body) => `<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
${body}
</dict>
</plist>
`;

const infoPlist = ({ name, version, buildNumber }) =>
  plist(`  <key>CFBundleDevelopmentRegion</key>
  <string>$(DEVELOPMENT_LANGUAGE)</string>
  <key>CFBundleDisplayName</key>
  <string>${name}</string>
  <key>CFBundleExecutable</key>
  <string>$(EXECUTABLE_NAME)</string>
  <key>CFBundleIdentifier</key>
  <string>$(PRODUCT_BUNDLE_IDENTIFIER)</string>
  <key>CFBundleInfoDictionaryVersion</key>
  <string>6.0</string>
  <key>CFBundleName</key>
  <string>$(PRODUCT_NAME)</string>
  <key>CFBundlePackageType</key>
  <string>$(PRODUCT_BUNDLE_PACKAGE_TYPE)</string>
  <key>CFBundleShortVersionString</key>
  <string>${version}</string>
  <key>CFBundleVersion</key>
  <string>${buildNumber}</string>
  <key>NSExtension</key>
  <dict>
    <key>NSExtensionPointIdentifier</key>
    <string>com.apple.usernotifications.service</string>
    <key>NSExtensionPrincipalClass</key>
    <string>$(PRODUCT_MODULE_NAME).NoticeService</string>
  </dict>`);

const entitlements = (group) =>
  plist(`  <key>com.apple.security.application-groups</key>
  <array>
    <string>${group}</string>
  </array>`);

const unquote = (value) => String(value ?? '').replace(/^"(.*)"$/, '$1');

/** Adds the extension's target to the Xcode project, once. */
function addNoticeTarget(project, { bundleIdentifier, deploymentTarget }) {
  if (Object.values(project.pbxNativeTargetSection()).some((target) => unquote(target.name) === NOTICE_EXTENSION)) return project;
  // Without these sections the library leaves out, without a word, that the app is built after its extension.
  const { objects } = project.hash.project;
  objects.PBXTargetDependency ??= {};
  objects.PBXContainerItemProxy ??= {};

  const target = project.addTarget(NOTICE_EXTENSION, 'app_extension', NOTICE_EXTENSION, bundleIdentifier);
  const group = project.addPbxGroup([], NOTICE_EXTENSION, NOTICE_EXTENSION);
  project.addToPbxGroup(group.uuid, project.getFirstProject().firstProject.mainGroup);
  project.addBuildPhase([], 'PBXSourcesBuildPhase', 'Sources', target.uuid);
  project.addBuildPhase([], 'PBXFrameworksBuildPhase', 'Frameworks', target.uuid);
  project.addSourceFile(SOURCE, { target: target.uuid }, group.uuid);

  const configurations = project.pbxXCBuildConfigurationSection();
  const list = project.pbxXCConfigurationList()[target.pbxNativeTarget.buildConfigurationList];
  for (const { value } of list.buildConfigurations) {
    Object.assign(configurations[value].buildSettings, {
      APPLICATION_EXTENSION_API_ONLY: 'YES',
      CODE_SIGN_ENTITLEMENTS: `"${NOTICE_EXTENSION}/${NOTICE_EXTENSION}.entitlements"`,
      CODE_SIGN_STYLE: 'Automatic',
      INFOPLIST_FILE: `"${NOTICE_EXTENSION}/Info.plist"`,
      IPHONEOS_DEPLOYMENT_TARGET: `"${deploymentTarget}"`,
      PRODUCT_NAME: '"$(TARGET_NAME)"',
      SWIFT_VERSION: '5.0',
      TARGETED_DEVICE_FAMILY: '"1,2"',
    });
  }
  return project;
}

/** The oldest iOS version the app itself supports. */
function deploymentTargetOf(project) {
  const versions = Object.values(project.pbxXCBuildConfigurationSection()).map((c) => unquote(c.buildSettings?.IPHONEOS_DEPLOYMENT_TARGET)).filter(Boolean);
  if (versions.length === 0) throw new Error('withNotices: the generated Xcode project names no iOS version. Update mobile/plugins/withNotices.js.');
  return versions[0];
}

function withNotices(config, { bundleIdentifier, appGroupId }) {
  config = withDangerousMod(config, [
    'ios',
    (mod) => {
      const folder = join(mod.modRequest.platformProjectRoot, NOTICE_EXTENSION);
      mkdirSync(folder, { recursive: true });
      cpSync(join(__dirname, '..', 'ios-notice', SOURCE), join(folder, SOURCE));
      writeFileSync(join(folder, 'Info.plist'), infoPlist({ name: mod.name, version: mod.version, buildNumber: mod.ios?.buildNumber ?? '1' }));
      writeFileSync(join(folder, `${NOTICE_EXTENSION}.entitlements`), entitlements(appGroupId));
      return mod;
    },
  ]);
  return withXcodeProject(config, (mod) => {
    mod.modResults = addNoticeTarget(mod.modResults, { bundleIdentifier, deploymentTarget: deploymentTargetOf(mod.modResults) });
    return mod;
  });
}

module.exports = withNotices;
module.exports.NOTICE_EXTENSION = NOTICE_EXTENSION;
