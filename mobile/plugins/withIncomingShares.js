/**
 * What expo-sharing leaves open when other apps share something to Knock Twice (Phase 142).
 *
 * Android: MainActivity looks at a share before expo-sharing does. Reopening the app from the recent
 * apps does not bring an old share back, a text file arrives as a file, and another app cannot name
 * one of this app's own files.
 *
 * iOS: the share sheet shows the app's name instead of "expo-sharing-extension". List this plugin
 * before expo-sharing: plugins listed first change files last.
 */
const { existsSync, readFileSync, writeFileSync } = require('node:fs');
const { join } = require('node:path');
const { withDangerousMod, withMainActivity } = require('expo/config-plugins');

const MARKER = '// knocktwice-incoming-shares';
const EXTENSION = 'expo-sharing-extension';

const KOTLIN = `
  ${MARKER}
  override fun onNewIntent(intent: android.content.Intent) {
    checkShare(intent, false)
    super.onNewIntent(intent)
  }

  private fun checkShare(intent: android.content.Intent?, reopened: Boolean) {
    if (intent == null) return
    val single = intent.action == android.content.Intent.ACTION_SEND
    if (!single && intent.action != android.content.Intent.ACTION_SEND_MULTIPLE) return
    if (reopened) {
      intent.action = android.content.Intent.ACTION_MAIN
      return
    }
    val stream = android.content.Intent.EXTRA_STREAM
    val files = try {
      if (single) listOfNotNull(androidx.core.content.IntentCompat.getParcelableExtra(intent, stream, android.net.Uri::class.java))
      else androidx.core.content.IntentCompat.getParcelableArrayListExtra(intent, stream, android.net.Uri::class.java).orEmpty()
    } catch (e: RuntimeException) {
      emptyList()
    }
    val foreign = files.all { file ->
      val owner = file.authority.orEmpty().substringAfterLast('@')
      file.scheme == "content" && owner != packageName && !owner.startsWith("$packageName.")
    }
    if (!foreign) intent.removeExtra(stream)
    else if (single && files.isNotEmpty() && intent.type == "text/plain" && !intent.hasExtra(android.content.Intent.EXTRA_TEXT)) {
      intent.type = "application/octet-stream"
    }
  }
`;

/** Throws when the template changed, instead of building an app without the checks. */
function addShareChecks(contents) {
  if (contents.includes(MARKER)) return contents;
  const start = /^( *)super\.onCreate\((null|savedInstanceState)\)\r?\n {2}\}\r?\n/m;
  if (!start.test(contents) || contents.includes('fun onNewIntent')) {
    throw new Error('withIncomingShares: the generated MainActivity.kt no longer looks as expected. Update mobile/plugins/withIncomingShares.js.');
  }
  const check = 'checkShare(intent, savedInstanceState != null || (intent.flags and android.content.Intent.FLAG_ACTIVITY_LAUNCHED_FROM_HISTORY) != 0)';
  return contents.replace(start, (match, indent) => `${indent}${check}\n${match}${KOTLIN}`);
}

function nameShareExtension(plist, name) {
  const shown = /(<key>CFBundleDisplayName<\/key>\s*<string>)[^<]*(<\/string>)/;
  if (!shown.test(plist)) throw new Error('withIncomingShares: the share extension has no display name. Update mobile/plugins/withIncomingShares.js.');
  return plist.replace(shown, (_, before, after) => `${before}${name}${after}`);
}

function withIncomingShares(config) {
  config = withMainActivity(config, (mod) => {
    if (mod.modResults.language !== 'kt') throw new Error('withIncomingShares: MainActivity is not written in Kotlin.');
    mod.modResults.contents = addShareChecks(mod.modResults.contents);
    return mod;
  });
  return withDangerousMod(config, [
    'ios',
    (mod) => {
      const file = join(mod.modRequest.platformProjectRoot, EXTENSION, 'Info.plist');
      if (!existsSync(file)) throw new Error('withIncomingShares: list it before expo-sharing in app.config.ts.');
      writeFileSync(file, nameShareExtension(readFileSync(file, 'utf8'), mod.name));
      return mod;
    },
  ]);
}

module.exports = withIncomingShares;
module.exports.addShareChecks = addShareChecks;
module.exports.nameShareExtension = nameShareExtension;
module.exports.EXTENSION = EXTENSION;
