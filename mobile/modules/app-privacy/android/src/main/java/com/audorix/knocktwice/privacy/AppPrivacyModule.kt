package com.audorix.knocktwice.privacy

import android.app.Activity
import android.os.Build
import android.view.WindowManager
import expo.modules.kotlin.functions.Queues
import expo.modules.kotlin.modules.Module
import expo.modules.kotlin.modules.ModuleDefinition

/**
 * Hides the app's picture among the recent apps (Phase 143). expo-screen-capture does it on iPhones;
 * on Android it only blocks screenshots, and asks for access to the photos, which Google restricts.
 */
class AppPrivacyModule : Module() {
  private var hidden = false

  override fun definition() = ModuleDefinition {
    Name("AppPrivacy")

    AsyncFunction<Unit, Boolean>("setHidden") { hide: Boolean ->
      hidden = hide
      appContext.currentActivity?.let(::apply)
    }.runOnQueue(Queues.MAIN)

    // Android may have made the activity anew.
    OnActivityEntersForeground {
      appContext.currentActivity?.let { activity -> activity.runOnUiThread { apply(activity) } }
    }
  }

  private fun apply(activity: Activity) {
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
      activity.setRecentsScreenshotEnabled(!hidden)
    } else if (hidden) {
      // Older versions have only this, which blocks screenshots too.
      activity.window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
    } else {
      activity.window.clearFlags(WindowManager.LayoutParams.FLAG_SECURE)
    }
  }
}
