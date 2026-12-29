package app.sailfold.capabilities

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.content.Intent
import android.os.Bundle
import androidx.health.connect.client.HealthConnectClient
import androidx.health.connect.client.PermissionController
import androidx.health.connect.client.permission.HealthPermission
import androidx.health.connect.client.records.ActiveCaloriesBurnedRecord
import androidx.health.connect.client.records.DistanceRecord
import androidx.health.connect.client.records.ExerciseSessionRecord
import androidx.health.connect.client.records.HeartRateRecord
import androidx.health.connect.client.records.metadata.DataOrigin
import androidx.health.connect.client.records.Record
import androidx.health.connect.client.records.RestingHeartRateRecord
import androidx.health.connect.client.records.SleepSessionRecord
import androidx.health.connect.client.records.StepsRecord
import androidx.health.connect.client.request.AggregateRequest
import androidx.health.connect.client.request.ReadRecordsRequest
import androidx.health.connect.client.time.TimeRangeFilter
import expo.modules.kotlin.activityresult.AppContextActivityResultContract
import expo.modules.kotlin.exception.CodedException
import java.time.temporal.ChronoUnit

/** Asks Health Connect for one kind's read access. The result is true when the required access was granted. */
internal class HealthPermissionRequest : AppContextActivityResultContract<String, Boolean> {
  private val contract = PermissionController.createRequestPermissionResultContract()

  override fun createIntent(context: Context, input: String): Intent =
    HealthKind.of(input).let { kind ->
      contract.createIntent(context, setOf(HealthConnect.permission(kind)) + HealthConnect.optionalPermissions(kind).values)
    }

  override fun parseResult(input: String, resultCode: Int, intent: Intent?): Boolean =
    HealthConnect.permission(HealthKind.of(input)) in contract.parseResult(resultCode, intent)
}

class HealthConnectPrivacyActivity : Activity() {
  override fun onCreate(savedInstanceState: Bundle?) {
    super.onCreate(savedInstanceState)
    AlertDialog.Builder(this)
      .setTitle("Sailfold and Health Connect")
      .setMessage("Sailfold reads daily step totals, sleep session times, daily heart rate statistics and workout summaries without routes, only for the kinds you allow, when you choose to sync. It sends those summaries to your configured home server. Manage access in Health Connect at any time.")
      .setPositiveButton(android.R.string.ok) { _, _ -> finish() }
      .setOnCancelListener { finish() }
      .show()
  }
}

/** Reads health summaries from Health Connect and keeps their checkpoints and upload queues. */
internal object HealthConnect {
  private class MissingHealthPermission :
    CodedException("Health Connect access for this data is disabled. Grant access and try again.")

  fun permission(kind: HealthKind): String = HealthPermission.getReadPermission(
    when (kind) {
      HealthKind.STEPS -> StepsRecord::class
      HealthKind.SLEEP -> SleepSessionRecord::class
      HealthKind.HEART_RATE -> HeartRateRecord::class
      HealthKind.WORKOUT -> ExerciseSessionRecord::class
    }
  )

  /** Extra access that adds a detail to a kind's summaries, keyed by the item field it fills. */
  fun optionalPermissions(kind: HealthKind): Map<String, String> = when (kind) {
    HealthKind.HEART_RATE -> mapOf("resting" to HealthPermission.getReadPermission(RestingHeartRateRecord::class))
    HealthKind.WORKOUT -> mapOf(
      "distance" to HealthPermission.getReadPermission(DistanceRecord::class),
      "energy" to HealthPermission.getReadPermission(ActiveCaloriesBurnedRecord::class),
    )
    else -> emptyMap()
  }

  internal fun preferences(context: Context, name: String): TextStore {
    val preferences = context.getSharedPreferences(name, Context.MODE_PRIVATE)
    return object : TextStore {
      override fun read(key: String): String? = preferences.getString(key, null)

      override fun write(key: String, value: String?): Boolean {
        val editor = preferences.edit()
        if (value == null) editor.remove(key) else editor.putString(key, value)
        return editor.commit()
      }
    }
  }

  private fun checkpoints(context: Context, kind: HealthKind) =
    SummaryCheckpoints(preferences(context, kind.checkpointStore))

  private fun queue(context: Context, kind: HealthKind) =
    SummaryUploadQueue(preferences(context, kind.queueStore))

  suspend fun inspect(context: Context, kind: HealthKind, member: String): Map<String, Any> {
    val available = HealthConnectClient.getSdkStatus(context) == HealthConnectClient.SDK_AVAILABLE
    val granted = available && permission(kind) in HealthConnectClient.getOrCreate(context)
      .permissionController.getGrantedPermissions()
    AppUsage.device(context).migrate(member)
    return mapOf(
      "available" to available,
      "granted" to granted,
      "pending" to checkpoints(context, kind).isPending(member),
    )
  }

  suspend fun prepare(context: Context, kind: HealthKind, member: String): Map<String, Any> {
    val client = HealthConnectClient.getOrCreate(context)
    requireAccess(client, kind)
    // Health Connect access is per app, not per member, so the data is bound to the phone's owner.
    AppUsage.device(context).claimOwner(member)
    val checkpoints = checkpoints(context, kind)
    val checkpoint = checkpoints.open(member)
    val window = checkpoints.window(checkpoint)
    val items = when (kind) {
      HealthKind.STEPS -> stepItems(window) { from, through ->
        client.aggregate(
          AggregateRequest(
            metrics = setOf(StepsRecord.COUNT_TOTAL),
            timeRangeFilter = TimeRangeFilter.between(from, through),
          )
        )[StepsRecord.COUNT_TOTAL]
      }
      HealthKind.SLEEP -> sleepItems(window, readAll<SleepSessionRecord>(client, window).map {
        SessionRecord(
          it.metadata.id, it.metadata.dataOrigin.packageName,
          it.startTime, it.endTime, it.startZoneOffset, it.endZoneOffset,
        )
      })
      HealthKind.HEART_RATE -> {
        val resting = optionalPermissions(kind).getValue("resting") in
          client.permissionController.getGrantedPermissions()
        val metrics = setOf(HeartRateRecord.BPM_MIN, HeartRateRecord.BPM_AVG, HeartRateRecord.BPM_MAX) +
          if (resting) setOf(RestingHeartRateRecord.BPM_AVG) else emptySet()
        heartRateItems(window) { from, through ->
          val day = client.aggregate(
            AggregateRequest(metrics = metrics, timeRangeFilter = TimeRangeFilter.between(from, through))
          )
          HeartRates(
            day[HeartRateRecord.BPM_MIN],
            day[HeartRateRecord.BPM_AVG],
            day[HeartRateRecord.BPM_MAX],
            if (resting) day[RestingHeartRateRecord.BPM_AVG] else null,
          )
        }
      }
      HealthKind.WORKOUT -> workoutItems(window, workouts(client, window))
    }
    requireAccess(client, kind)
    return mapOf("checkpoint" to checkpoint, "batchId" to summaryBatchId(kind, items), "items" to items)
  }

  /** Returns the saved upload queue text for the member, or null when nothing is waiting. */
  fun loadQueue(context: Context, kind: HealthKind, member: String): String? =
    queue(context, kind).load(member)

  /** Saves the queue text, or removes it when [value] is null. Returns only after the write is committed. */
  fun saveQueue(context: Context, kind: HealthKind, member: String, value: String?) =
    queue(context, kind).save(member, value)

  /** Checks the kind's access, including the optional access behind each of the [details] about to be sent. */
  suspend fun requirePermission(context: Context, kind: HealthKind, details: List<String>) =
    requireAccess(HealthConnectClient.getOrCreate(context), kind, details)

  fun finish(context: Context, kind: HealthKind, member: String, expected: String?) =
    checkpoints(context, kind).finish(member, expected)

  /** Reads the window's exercise sessions, adding the totals the member also allows. Routes are not read. */
  private suspend fun workouts(client: HealthConnectClient, window: SummaryWindow): List<WorkoutRecord> {
    val granted = client.permissionController.getGrantedPermissions()
    val optional = optionalPermissions(HealthKind.WORKOUT).filterValues { it in granted }.keys
    val metrics = listOfNotNull(
      DistanceRecord.DISTANCE_TOTAL.takeIf { "distance" in optional },
      ActiveCaloriesBurnedRecord.ACTIVE_CALORIES_TOTAL.takeIf { "energy" in optional },
    ).toSet()
    return readAll<ExerciseSessionRecord>(client, window)
      .filter { !it.endTime.isBefore(window.from) && it.endTime.isBefore(window.through) }
      .map {
        // Only the app that recorded the session supplies its totals.
        val totals = if (metrics.isEmpty()) null else client.aggregate(
          AggregateRequest(
            metrics = metrics,
            timeRangeFilter = TimeRangeFilter.between(it.startTime, it.endTime),
            dataOriginFilter = setOf(DataOrigin(it.metadata.dataOrigin.packageName)),
          )
        )
        WorkoutRecord(
          SessionRecord(
            it.metadata.id, it.metadata.dataOrigin.packageName,
            it.startTime, it.endTime, it.startZoneOffset, it.endZoneOffset,
          ),
          it.exerciseType,
          ExerciseSessionRecord.EXERCISE_TYPE_INT_TO_STRING_MAP[it.exerciseType],
          if ("distance" in optional) totals?.get(DistanceRecord.DISTANCE_TOTAL)?.inMeters else null,
          if ("energy" in optional) totals?.get(ActiveCaloriesBurnedRecord.ACTIVE_CALORIES_TOTAL)?.inKilocalories else null,
        )
      }
  }

  /** Reads every record that may have ended inside the window, starting two days early. */
  private suspend inline fun <reified T : Record> readAll(
    client: HealthConnectClient,
    window: SummaryWindow,
  ): List<T> {
    val records = mutableListOf<T>()
    var page: String? = null
    do {
      val response = client.readRecords(
        ReadRecordsRequest(
          recordType = T::class,
          timeRangeFilter = TimeRangeFilter.between(window.from.minus(2, ChronoUnit.DAYS), window.through),
          pageToken = page,
        )
      )
      records += response.records
      page = response.pageToken
    } while (!page.isNullOrEmpty())
    return records
  }

  private suspend fun requireAccess(
    client: HealthConnectClient,
    kind: HealthKind,
    details: List<String> = emptyList(),
  ) {
    val needed = setOf(permission(kind)) + optionalPermissions(kind).filterKeys { it in details }.values
    if (!client.permissionController.getGrantedPermissions().containsAll(needed))
      throw MissingHealthPermission()
  }
}
