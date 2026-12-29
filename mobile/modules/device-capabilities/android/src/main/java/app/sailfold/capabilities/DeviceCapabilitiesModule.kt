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

  override fun definition() = ModuleDefinition {
    Name("SailfoldCapabilities")

    Property("usesAuth0AppLinks") {
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      @Suppress("DEPRECATION")
      val info = context.packageManager.getApplicationInfo(context.packageName, PackageManager.GET_META_DATA)
      info.metaData?.getBoolean("app.sailfold.AUTH0_ANDROID_APP_LINKS") == true
    }
    Events("recordingSharesChanged")

    OnNewIntent { intent ->
      if (captureRecordingShare(intent)) sendEvent("recordingSharesChanged")
    }

    AsyncFunction("getRecordingShares") {
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      captureRecordingShare(appContext.currentActivity?.intent)
      recordingShares.snapshot(context)
    }

    AsyncFunction("getRecordingUploadSource") { id: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      recordingShares.uploadSource(context, id)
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
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      context.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE).contains("unlock")
    }

    AsyncFunction("matchesSessionUnlock") { member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      context.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE)
        .getString("unlock", null) == memberKey(member)
    }

    AsyncFunction("setSessionUnlock") { member: String? ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      val editor = context.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE).edit()
      if (member == null) editor.remove("unlock") else editor.putString("unlock", memberKey(member))
      check(editor.commit()) { "The unlock preference could not be saved. Check device storage and try again." }
    }

    AsyncFunction("getCaptureAllowed") { member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      context.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE)
        .getBoolean("capture:" + memberKey(member), false)
    }

    AsyncFunction("setCaptureAllowed") { member: String, allowed: Boolean ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      val saved = context.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE)
        .edit().putBoolean("capture:" + memberKey(member), allowed).commit()
      check(saved) { "The screenshot preference could not be saved. Check device storage and try again." }
    }

    AsyncFunction("getAppearance") {
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      context.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE).getString("appearance", null)
    }

    AsyncFunction("setAppearance") { value: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      require(value == "system" || value == "light" || value == "dark") {
        "The appearance value is invalid. Open Settings and select System, Light, or Dark."
      }
      val saved = context.getSharedPreferences("sailfold_ui", Context.MODE_PRIVATE)
        .edit().putString("appearance", value).commit()
      check(saved) { "The appearance preference could not be saved. Check device storage and try again." }
    }

    RegisterActivityContracts {
      healthPermission = registerForActivityResult(HealthPermissionRequest()) { _, _ -> }
      photoPicker = registerForActivityResult(PhotoPickerRequest()) { _, _ -> }
    }

    AsyncFunction("pickPhotos") Coroutine { photosOnly: Boolean ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      photos.describe(context, photoPicker.launch(photosOnly))
    }

    AsyncFunction("readPickedPhoto") { uri: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      photos.read(context, uri)
    }

    // Off the module's own queue, so a long upload does not hold up other calls.
    AsyncFunction("uploadPickedVideo") Coroutine { uri: String, url: String, headers: Map<String, String>, metadata: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      withContext(Dispatchers.IO) { photos.upload(context, uri, url, headers, metadata) }
    }

    AsyncFunction("requestHealthRead") Coroutine { kind: String ->
      healthPermission.launch(HealthKind.of(kind).id)
    }

    AsyncFunction("inspectHealthSync") Coroutine { kind: String, member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      HealthConnect.inspect(context, HealthKind.of(kind), member)
    }

    AsyncFunction("prepareHealthSync") Coroutine { kind: String, member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      HealthConnect.prepare(context, HealthKind.of(kind), member)
    }

    AsyncFunction("confirmHealthRead") Coroutine { kind: String, details: List<String> ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      HealthConnect.requirePermission(context, HealthKind.of(kind), details)
    }

    AsyncFunction("loadUploadQueue") { kind: String, member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      HealthConnect.loadQueue(context, HealthKind.of(kind), member)
    }

    AsyncFunction("saveUploadQueue") { kind: String, member: String, value: String? ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      HealthConnect.saveQueue(context, HealthKind.of(kind), member, value)
    }

    AsyncFunction("finishHealthSync") { kind: String, member: String, checkpoint: String? ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      HealthConnect.finish(context, HealthKind.of(kind), member, checkpoint)
    }

    AsyncFunction("inspectUsage") { member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      AppUsage.inspect(context, member)
    }

    AsyncFunction("openUsageAccess") {
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      AppUsage.openSettings(context)
    }

    AsyncFunction("collectUsage") { member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      AppUsage.collect(context, member)
    }

    AsyncFunction("resetUsageDevice") { member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      AppUsage.reset(context, member)
    }

    AsyncFunction("releasePhone") { member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      AppUsage.device(context).release(member)
    }

    AsyncFunction("loadUsageQueue") { member: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      AppUsage.loadQueue(context, member)
    }

    AsyncFunction("saveUsageQueue") { member: String, value: String? ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      AppUsage.saveQueue(context, member, value)
    }

    AsyncFunction("getHomePin") { member: String, household: Boolean ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      context.getSharedPreferences("sailfold_dashboard", Context.MODE_PRIVATE)
        .getString(pinKey(member, household), null)
    }

    AsyncFunction("setHomePin") { member: String, household: Boolean, tool: String ->
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      require(tool.length <= 80 && tool.matches(Regex("[a-z_]*"))) {
        "The Home card identifier is invalid. Reopen Home and choose an available card."
      }
      val preferences = context.getSharedPreferences("sailfold_dashboard", Context.MODE_PRIVATE)
      val key = pinKey(member, household)
      val editor = preferences.edit()
      if (tool.isEmpty()) editor.remove(key) else editor.putString(key, tool)
      check(editor.commit()) { "The Home pin preference could not be saved. Check device storage and try again." }
    }

    AsyncFunction("inspect") {
      val context = appContext.reactContext ?: throw Exceptions.ReactContextLost()
      val health = when (HealthConnectClient.getSdkStatus(context)) {
        HealthConnectClient.SDK_AVAILABLE -> "available"
        HealthConnectClient.SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED -> "update"
        else -> "unavailable"
      }
      val notifications = context.getSystemService(NotificationManager::class.java)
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

  private fun pinKey(member: String, household: Boolean): String = memberKey(member) + ":$household"

  private fun memberKey(member: String): String = memberPreferenceKey(member)
}
