package app.sailfold.capabilities

import android.app.AppOpsManager
import android.app.usage.UsageEvents
import android.app.usage.UsageStatsManager
import android.content.Context
import android.content.Intent
import android.content.pm.ApplicationInfo
import android.content.pm.PackageManager
import android.os.Build
import android.os.Process
import android.provider.Settings
import java.io.File
import java.time.Instant
import java.time.ZoneId
import java.time.temporal.ChronoUnit

/** Reads Android's usage events behind the Usage Access permission and keeps the upload queue. */
internal object AppUsage {
  private const val VERSION = "mobile-usage-1"

  /** The phone's owner claim, shared by app usage and Health Connect. */
  internal fun device(context: Context) =
    UsageDevice(
      HealthConnect.preferences(context, "sailfold_usage_device"),
      { savedAccounts(context) },
      { hasSavedPreferences(File(context.applicationInfo.dataDir, "shared_prefs"), syncStores) },
    )

  private const val QUEUE_STORE = "sailfold_usage_upload_queue"

  /** The preference files that only a sync writes. */
  private val syncStores: List<String>
    get() = HealthKind.entries.flatMap { listOf(it.checkpointStore, it.queueStore) } + QUEUE_STORE

  /** The member keys of every checkpoint and upload queue saved on this phone. */
  private fun savedAccounts(context: Context): Set<String> =
    syncStores
      .flatMapTo(HashSet()) { context.getSharedPreferences(it, Context.MODE_PRIVATE).all.keys }

  private fun queue(context: Context) =
    SummaryUploadQueue(HealthConnect.preferences(context, QUEUE_STORE))

  private fun granted(context: Context): Boolean {
    val operations = context.getSystemService(AppOpsManager::class.java)
    val mode = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
      operations.unsafeCheckOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS, Process.myUid(), context.packageName)
    } else {
      @Suppress("DEPRECATION")
      operations.checkOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS, Process.myUid(), context.packageName)
    }
    return mode == AppOpsManager.MODE_ALLOWED
  }

  fun inspect(context: Context, member: String): Map<String, Any> {
    val device = device(context)
    device.migrate(member)
    return mapOf("granted" to granted(context), "registered" to device.isRegistered(member))
  }

  fun openSettings(context: Context) {
    context.startActivity(Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
  }

  /** Builds the report to upload. Without Usage Access it carries no days and says access is off. */
  fun collect(context: Context, member: String): Map<String, Any> {
    val id = device(context).claim(member)
    val zone = ZoneId.systemDefault()
    val now = Instant.now().truncatedTo(ChronoUnit.SECONDS)
    val allowed = granted(context)
    val days = if (allowed) usageByDay(events(context, zone, now), zone, now) else emptyList()
    val described = HashMap<String, Map<String, Any>>()
    return mapOf(
      "sourceSystem" to "android_usage_stats",
      "collectorVersion" to VERSION,
      "deviceId" to id,
      "usageAccess" to if (allowed) "granted" else "revoked",
      "collectedAt" to now.atZone(zone).format(timestamp),
      "timeZone" to zone.id,
      "days" to days.map { day ->
        mapOf(
          "date" to day.start.toLocalDate().toString(),
          "start" to day.start.format(timestamp),
          "end" to day.end.format(timestamp),
          "complete" to day.complete,
          "totalSeconds" to day.totalSeconds,
          "apps" to day.apps.map { app ->
            mapOf("package" to app.packageName, "seconds" to app.seconds) +
              described.getOrPut(app.packageName) { describe(context, app.packageName) }
          },
        )
      },
    )
  }

  fun loadQueue(context: Context, member: String): String? = queue(context).load(member)

  fun saveQueue(context: Context, member: String, value: String?) = queue(context).save(member, value)

  fun reset(context: Context, member: String) = device(context).reset(member)

  private fun events(context: Context, zone: ZoneId, now: Instant): List<UsageEvent> {
    // Reach back past the first day so that a day is reported only when events before it are still held.
    val from = now.atZone(zone).toLocalDate().minusDays(usageDays + 3L).atStartOfDay(zone).toInstant()
    val source = context.getSystemService(UsageStatsManager::class.java)
      .queryEvents(from.toEpochMilli(), now.toEpochMilli())
    val events = mutableListOf<UsageEvent>()
    val event = UsageEvents.Event()
    while (source != null && source.hasNextEvent()) {
      source.getNextEvent(event)
      events += UsageEvent(event.timeStamp, event.packageName ?: "", event.className ?: "", event.eventType)
    }
    return events
  }

  /** The app's name and category, when the app is visible to this one. A removed app has only its package. */
  private fun describe(context: Context, packageName: String): Map<String, Any> {
    val manager = context.packageManager
    val info = try {
      @Suppress("DEPRECATION")
      manager.getApplicationInfo(packageName, 0)
    } catch (_: PackageManager.NameNotFoundException) {
      return emptyMap()
    }
    val label = manager.getApplicationLabel(info).toString()
      .filterNot { it.isISOControl() }.trim().take(100).dropLastWhile { it.isHighSurrogate() }
    val category = when (info.category) {
      ApplicationInfo.CATEGORY_GAME -> "game"
      ApplicationInfo.CATEGORY_AUDIO -> "audio"
      ApplicationInfo.CATEGORY_VIDEO -> "video"
      ApplicationInfo.CATEGORY_IMAGE -> "image"
      ApplicationInfo.CATEGORY_SOCIAL -> "social"
      ApplicationInfo.CATEGORY_NEWS -> "news"
      ApplicationInfo.CATEGORY_MAPS -> "maps"
      ApplicationInfo.CATEGORY_PRODUCTIVITY -> "productivity"
      ApplicationInfo.CATEGORY_ACCESSIBILITY -> "accessibility"
      else -> null
    }
    return buildMap {
      if (label.isNotEmpty()) put("label", label)
      if (category != null) put("category", category)
    }
  }
}
