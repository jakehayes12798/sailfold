package app.sailfold.capabilities

import android.app.NotificationManager
import android.content.Context
import android.os.Build
import expo.modules.kotlin.functions.Queues
import expo.modules.kotlin.activityresult.AppContextActivityResultLauncher
import expo.modules.kotlin.functions.Coroutine
import android.content.Intent
import android.content.pm.PackageManager
import androidx.health.connect.client.HealthConnectClient
import expo.modules.kotlin.exception.Exceptions
import expo.modules.kotlin.modules.Module
import expo.modules.kotlin.modules.ModuleDefinition
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/** Exposes Android capabilities, explicit audio shares, and explicitly requested health summaries and app usage. */
class DeviceCapabilitiesModule : Module() {
  private lateinit var healthPermission: AppContextActivityResultLauncher<String, Boolean>
  private val recordingShares = RecordingShares()
  private lateinit var photoPicker: AppContextActivityResultLauncher<Boolean, ArrayList<String>>
  private val photos = PickedPhotos()

  private val reactContext: Context
    get() = appContext.reactContext ?: throw Exceptions.ReactContextLost()

  override fun definition() = ModuleDefinition {
    Name("SailfoldCapabilities")

    Property("usesAuth0AppLinks") {
      @Suppress("DEPRECATION")
      val info = reactContext.packageManager.getApplicationInfo(reactContext.packageName, PackageManager.GET_META_DATA)
      info.metaData?.getBoolean("app.sailfold.AUTH0_ANDROID_APP_LINKS") == true
    }
    Events("recordingSharesChanged")

    OnNewIntent { intent ->
      if (captureRecordingShare(intent)) sendEvent("recordingSharesChanged")
    }

    AsyncFunction("getRecordingShares") {
      captureRecordingShare(appContext.currentActivity?.intent)
      recordingShares.snapshot(reactContext)
    }

    AsyncFunction("getRecordingUploadSource") { id: String ->
      recordingShares.uploadSource(reactContext, id)
    }

    AsyncFunction("discardRecordingShare") { id: String ->
      recordingShares.discard(id)
      sendEvent("recordingSharesChanged")
    }

    AsyncFunction("protectRecents") {
      check(Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
        "Screenshots require Android 13 or newer to protect app-switcher previews."
      }
      val activity = checkNotNull(appContext.currentActivity) {
        "Sailfold's screen is unavailable. Reopen the app and try again."
      }
      activity.setRecentsScreenshotEnabled(false)
    }.runOnQueue(Queues.MAIN)

    // One member per device can restore a session, matching the single credential store.
    AsyncFunction("hasSessionUnlock") {
      reactContext.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE).contains("unlock")
    }

    AsyncFunction("matchesSessionUnlock") { member: String ->
      reactContext.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE)
        .getString("unlock", null) == memberPreferenceKey(member)
    }

    AsyncFunction("setSessionUnlock") { member: String? ->
      val editor = reactContext.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE).edit()
      if (member == null) editor.remove("unlock") else editor.putString("unlock", memberPreferenceKey(member))
      check(editor.commit()) { "The unlock preference could not be saved. Check device storage and try again." }
    }

    AsyncFunction("getCaptureAllowed") { member: String ->
      reactContext.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE)
        .getBoolean("capture:" + memberPreferenceKey(member), false)
    }

    AsyncFunction("setCaptureAllowed") { member: String, allowed: Boolean ->
      val saved = reactContext.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE)
        .edit().putBoolean("capture:" + memberPreferenceKey(member), allowed).commit()
      check(saved) { "The screenshot preference could not be saved. Check device storage and try again." }
    }

    AsyncFunction("getAppearance") {
      reactContext.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE).getString("appearance", null)
    }

    AsyncFunction("setAppearance") { value: String ->
      require(value == "system" || value == "light" || value == "dark") {
        "The appearance value is invalid. Open Settings and select System, Light, or Dark."
      }
      val saved = reactContext.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE)
        .edit().putString("appearance", value).commit()
      check(saved) { "The appearance preference could not be saved. Check device storage and try again." }
    }

    RegisterActivityContracts {
      healthPermission = registerForActivityResult(HealthPermissionRequest()) { _, _ -> }
      photoPicker = registerForActivityResult(PhotoPickerRequest()) { _, _ -> }
    }

    AsyncFunction("pickPhotos") Coroutine { photosOnly: Boolean ->
      photos.describe(reactContext, photoPicker.launch(photosOnly))
    }

    AsyncFunction("readPickedPhoto") { uri: String ->
      photos.read(reactContext, uri)
    }

    // Off the module's own queue, so a long upload does not hold up other calls.
    AsyncFunction("uploadPickedVideo") Coroutine { uri: String, url: String, headers: Map<String, String>, metadata: String ->
      withContext(Dispatchers.IO) { photos.upload(reactContext, uri, url, headers, metadata) }
    }

    AsyncFunction("requestHealthRead") Coroutine { kind: String ->
      healthPermission.launch(HealthKind.of(kind).id)
    }

    AsyncFunction("inspectHealthSync") Coroutine { kind: String, member: String ->
      HealthConnect.inspect(reactContext, HealthKind.of(kind), member)
    }

    AsyncFunction("prepareHealthSync") Coroutine { kind: String, member: String ->
      HealthConnect.prepare(reactContext, HealthKind.of(kind), member)
    }

    AsyncFunction("confirmHealthRead") Coroutine { kind: String, details: List<String> ->
      HealthConnect.requirePermission(reactContext, HealthKind.of(kind), details)
    }

    AsyncFunction("loadUploadQueue") { kind: String, member: String ->
      HealthConnect.loadQueue(reactContext, HealthKind.of(kind), member)
    }

    AsyncFunction("saveUploadQueue") { kind: String, member: String, value: String? ->
      HealthConnect.saveQueue(reactContext, HealthKind.of(kind), member, value)
    }

    AsyncFunction("finishHealthSync") { kind: String, member: String, checkpoint: String? ->
      HealthConnect.finish(reactContext, HealthKind.of(kind), member, checkpoint)
    }

    AsyncFunction("inspectUsage") { member: String ->
      AppUsage.inspect(reactContext, member)
    }

    AsyncFunction("openUsageAccess") {
      AppUsage.openSettings(reactContext)
    }

    AsyncFunction("collectUsage") { member: String ->
      AppUsage.collect(reactContext, member)
    }

    AsyncFunction("resetUsageDevice") { member: String ->
      AppUsage.reset(reactContext, member)
    }

    AsyncFunction("releasePhone") { member: String ->
      AppUsage.device(reactContext).release(member)
    }

    AsyncFunction("loadUsageQueue") { member: String ->
      AppUsage.loadQueue(reactContext, member)
    }

    AsyncFunction("saveUsageQueue") { member: String, value: String? ->
      AppUsage.saveQueue(reactContext, member, value)
    }

    AsyncFunction("getHomePin") { member: String, household: Boolean ->
      reactContext.getSharedPreferences("sailfold_dashboard", Context.MODE_PRIVATE)
        .getString(pinKey(member, household), null)
    }

    AsyncFunction("setHomePin") { member: String, household: Boolean, tool: String ->
      require(tool.length <= 80 && tool.matches(Regex("[a-z_]*"))) {
        "The Home card identifier is invalid. Reopen Home and choose an available card."
      }
      val preferences = reactContext.getSharedPreferences("sailfold_dashboard", Context.MODE_PRIVATE)
      val key = pinKey(member, household)
      val editor = preferences.edit()
      if (tool.isEmpty()) editor.remove(key) else editor.putString(key, tool)
      check(editor.commit()) { "The Home pin preference could not be saved. Check device storage and try again." }
    }

    AsyncFunction("inspect") {
      val health = when (HealthConnectClient.getSdkStatus(reactContext)) {
        HealthConnectClient.SDK_AVAILABLE -> "available"
        HealthConnectClient.SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED -> "update"
        else -> "unavailable"
      }
      val notifications = reactContext.getSystemService(NotificationManager::class.java)
      mapOf(
        "health" to health,
        "notifications" to (notifications?.areNotificationsEnabled() == true)
      )
    }
  }

  private fun captureRecordingShare(intent: Intent?): Boolean {
    val changed = recordingShares.receive(intent)
    // The native inbox owns the temporary reference once received. Remove the
    // consumed share from the activity so a later bridge read cannot replay it.
    if (intent?.action == Intent.ACTION_SEND) {
      val activity = appContext.currentActivity
      activity?.runOnUiThread {
        if (activity.intent === intent) activity.intent = Intent(Intent.ACTION_MAIN)
      }
    }
    return changed
  }

  private fun pinKey(member: String, household: Boolean): String = memberPreferenceKey(member) + ":$household"
}
