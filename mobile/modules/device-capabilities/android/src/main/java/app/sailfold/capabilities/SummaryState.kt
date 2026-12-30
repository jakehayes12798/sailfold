package app.sailfold.capabilities

import expo.modules.kotlin.exception.CodedException
import java.nio.ByteBuffer
import java.security.MessageDigest
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.ZoneOffset
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter
import java.time.temporal.ChronoUnit
import java.util.UUID
import org.json.JSONObject

/**
 * The health summary sync rules, kept free of Android classes so that JVM unit tests can run them:
 * the retry checkpoint, the day window, the items, the batch identity and the durable upload queue.
 */

private const val days = 7
private const val maxSessions = 500
internal val timestamp = DateTimeFormatter.ofPattern("uuuu-MM-dd'T'HH:mm:ssxxx")

/**
 * A kind of health summary the app collects. Each has its own permission, checkpoint and queue, so
 * that a refusal or failure for one kind never holds back another.
 *
 * @property id the name shared with the JavaScript layer and the gateway's item kind.
 * @property version the collector version sent with each batch.
 */
internal enum class HealthKind(val id: String, val version: String) {
  STEPS("steps", "mobile-steps-1"),
  SLEEP("sleep", "mobile-sleep-1"),
  HEART_RATE("heart_rate", "mobile-heart-rate-1"),
  WORKOUT("workout", "mobile-workout-1");

  /** The preference file holding this kind's retry checkpoints. */
  val checkpointStore: String get() = "sailfold_health_$id"

  /** The preference file holding this kind's queued uploads. Steps keeps its original name. */
  val queueStore: String
    get() = "sailfold_health_upload_queue" + if (this == STEPS) "" else "_$id"

  companion object {
    /**
     * Finds the kind named by the JavaScript layer.
     *
     * @throws IllegalArgumentException when the name is not a supported kind.
     */
    fun of(id: String): HealthKind = requireNotNull(entries.firstOrNull { it.id == id }) {
      "This build cannot collect '$id' summaries. Install the current Sailfold Android build and try again."
    }
  }
}

private fun sha256(value: String): ByteArray =
  MessageDigest.getInstance("SHA-256").digest(value.toByteArray(Charsets.UTF_8))

/**
 * Returns the storage key for a member, so that the member identifier itself is never stored.
 *
 * @param member the signed-in member identifier.
 */
internal fun memberPreferenceKey(member: String): String =
  sha256(member).joinToString("") { "%02x".format(it) }

/** Durable text storage keyed by member. Android SharedPreferences backs it on a device. */
internal interface TextStore {
  /** Returns the saved text, or null when nothing is saved. */
  fun read(key: String): String?

  /** Saves the text, or removes it when [value] is null. Returns true only once the write is committed. */
  fun write(key: String, value: String?): Boolean
}

/** The saved sync window is damaged, in the future or too old to replay. */
internal class InvalidCheckpoint :
  CodedException("The saved health sync window is no longer valid. Discard it and start a new sync.")

/** A window holds more sessions than one batch can carry. */
internal class TooManyRecords :
  CodedException("Health Connect holds more than $maxSessions sessions for the last $days days. Remove duplicate sources in Health Connect, then sync again.")

/** The time zone and the first day after the window that a checkpoint pins. */
internal data class SummaryWindow(val zone: ZoneId, val end: LocalDate) {
  /** The first instant inside the window. */
  val from: Instant get() = end.minusDays(days.toLong()).atStartOfDay(zone).toInstant()

  /** The first instant after the window. */
  val through: Instant get() = end.atStartOfDay(zone).toInstant()

  /** True when a session that ended at [instant] belongs to this window. */
  fun holds(instant: Instant): Boolean = !instant.isBefore(from) && instant.isBefore(through)
}

/** The retry checkpoint that pins a sync window until its batch is saved for upload. */
internal class SummaryCheckpoints(
  private val store: TextStore,
  private val zone: () -> ZoneId = { ZoneId.systemDefault() },
  private val today: (ZoneId) -> LocalDate = { LocalDate.now(it) },
) {
  /** True when the member has a checkpoint from an unfinished sync. */
  fun isPending(member: String): Boolean = store.read(memberPreferenceKey(member)) != null

  /**
   * Returns the member's saved checkpoint, or saves and returns one for today's window.
   *
   * @throws IllegalStateException when a new checkpoint cannot be saved.
   */
  fun open(member: String): String {
    val key = memberPreferenceKey(member)
    store.read(key)?.let { return it }
    val current = zone()
    val created = JSONObject().apply {
      put("zone", current.id)
      put("end", today(current).toString())
    }.toString()
    requireSaved(store.write(key, created))
    return created
  }

  /**
   * Reads the window that a checkpoint pins.
   *
   * @throws InvalidCheckpoint when the text is damaged, ends in the future or ended over 23 days ago.
   */
  fun window(checkpoint: String): SummaryWindow {
    val window = try {
      val json = JSONObject(checkpoint)
      SummaryWindow(ZoneId.of(json.getString("zone")), LocalDate.parse(json.getString("end")))
    } catch (_: Exception) {
      throw InvalidCheckpoint()
    }
    val now = today(window.zone)
    if (window.end.isAfter(now) || window.end.isBefore(now.minusDays(23))) throw InvalidCheckpoint()
    return window
  }

  /**
   * Removes the member's checkpoint when it equals [expected], so that a late caller cannot clear a
   * newer one. A null [expected] discards whatever is saved.
   *
   * @throws IllegalStateException when the removal cannot be saved.
   */
  fun finish(member: String, expected: String?) {
    val key = memberPreferenceKey(member)
    if (expected == null || store.read(key) == expected) requireSaved(store.write(key, null))
  }

  private fun requireSaved(saved: Boolean) {
    check(saved) { "The health sync checkpoint could not be saved. Check device storage and try again." }
  }
}

/**
 * Claims the phone's data for [member], then pins the window to read. Health Connect access is per app,
 * not per member, so nothing may be read or saved for anyone but the phone's owner.
 *
 * @throws PhoneOtherAccount when another member owns the phone.
 */
internal fun openOwnedCheckpoint(device: UsageDevice, checkpoints: SummaryCheckpoints, member: String): String {
  device.claimOwner(member)
  return checkpoints.open(member)
}

/** The text of one kind's batches that are waiting to be uploaded. */
internal class SummaryUploadQueue(private val store: TextStore) {
  /** Returns the saved upload queue text for the member, or null when nothing is waiting. */
  fun load(member: String): String? = store.read(memberPreferenceKey(member))

  /**
   * Saves the queue text, or removes it when [value] is null. Returns only after the write is committed.
   *
   * @throws IllegalStateException when the write cannot be committed.
   */
  fun save(member: String, value: String?) {
    check(store.write(memberPreferenceKey(member), value)) {
      "The upload queue could not be saved. Check device storage and try again."
    }
  }
}

/**
 * Builds one item for each day of the window, oldest first, leaving out days without a total.
 *
 * @param window the days to read.
 * @param count returns the step total between two instants, or null when there is none.
 */
internal inline fun stepItems(
  window: SummaryWindow,
  count: (from: Instant, through: Instant) -> Long?,
): List<Map<String, Any>> = dailyItems(window) { date, from, through ->
  count(from.toInstant(), through.toInstant())?.let { stepItem(date, from, through, it) }
}

/**
 * Builds at most one item for each local day of the window, oldest first.
 *
 * @param window the days to read.
 * @param item returns the day's item, or null when the day has nothing to report.
 */
internal inline fun dailyItems(
  window: SummaryWindow,
  item: (date: LocalDate, from: ZonedDateTime, through: ZonedDateTime) -> Map<String, Any>?,
): List<Map<String, Any>> = (days downTo 1).mapNotNull { index ->
  val date = window.end.minusDays(index.toLong())
  val from = date.atStartOfDay(window.zone)
  val through = date.plusDays(1).atStartOfDay(window.zone)
  if (!from.isBefore(through)) null else item(date, from, through)
}

/** Builds the item the gateway receives for one day. */
internal fun stepItem(date: LocalDate, from: ZonedDateTime, through: ZonedDateTime, count: Long): Map<String, Any> =
  mapOf(
    "kind" to "steps",
    "sourceKey" to "steps:$date",
    "dataOrigin" to "app.sailfold.mobile",
    "start" to from.format(timestamp),
    "end" to through.format(timestamp),
    "total" to mapOf("value" to count, "unit" to "steps"),
  )

/** One day's heart rate statistics in beats per minute. A statistic the source lacks is null. */
internal data class HeartRates(val minimum: Long?, val mean: Long?, val maximum: Long?, val resting: Long?)

/**
 * Builds one summary for each day that has at least one heart rate statistic, without samples.
 *
 * @param window the days to read.
 * @param read returns the day's statistics between two instants.
 */
internal inline fun heartRateItems(
  window: SummaryWindow,
  read: (from: Instant, through: Instant) -> HeartRates,
): List<Map<String, Any>> = dailyItems(window) { date, from, through ->
  val rates = read(from.toInstant(), through.toInstant())
  val present = listOf(
    "minimum" to rates.minimum,
    "mean" to rates.mean,
    "maximum" to rates.maximum,
    "resting" to rates.resting,
  ).mapNotNull { (name, value) -> value?.let { name to mapOf("value" to it, "unit" to "bpm") } }
  if (present.isEmpty()) null else linkedMapOf<String, Any>(
    "kind" to HealthKind.HEART_RATE.id,
    "sourceKey" to "heart_rate:$date",
    "dataOrigin" to "app.sailfold.mobile",
    "start" to from.format(timestamp),
    "end" to through.format(timestamp),
  ) + present
}

/** The parts of a Health Connect session record that a summary is built from. */
internal data class SessionRecord(
  val id: String,
  val origin: String,
  val start: Instant,
  val end: Instant,
  val startOffset: ZoneOffset?,
  val endOffset: ZoneOffset?,
)

/**
 * Builds one item for each session that ended inside the window, oldest first. Only the fields named
 * here and in [details] are sent.
 *
 * @param kind the item kind.
 * @param window the days to read. A session belongs to the window in which it ended.
 * @param records the session records read around the window.
 * @param details returns the kind's own fields for a session, given its length in seconds.
 * @throws TooManyRecords when the window holds more sessions than one batch can carry.
 */
internal fun <T> sessionItems(
  kind: HealthKind,
  window: SummaryWindow,
  records: List<T>,
  session: (T) -> SessionRecord,
  details: (record: T, seconds: Long) -> Map<String, Any>,
): List<Map<String, Any>> {
  val included = records.filter {
    val value = session(it)
    window.holds(value.end) &&
      value.start.truncatedTo(ChronoUnit.SECONDS).isBefore(value.end.truncatedTo(ChronoUnit.SECONDS))
  }.sortedWith(compareBy({ session(it).end }, { session(it).origin }, { session(it).id }))
  if (included.size > maxSessions) throw TooManyRecords()
  return included.map {
    val value = session(it)
    val start = value.start.truncatedTo(ChronoUnit.SECONDS)
    val end = value.end.truncatedTo(ChronoUnit.SECONDS)
    linkedMapOf<String, Any>(
      "kind" to kind.id,
      "sourceKey" to value.id,
      "dataOrigin" to value.origin,
      "start" to sourceTime(start, value.startOffset, window.zone),
      "end" to sourceTime(end, value.endOffset, window.zone),
    ) + details(it, end.epochSecond - start.epochSecond)
  }
}

/** Formats an instant in the offset its source recorded, or the window zone's when it recorded none. */
internal fun sourceTime(instant: Instant, offset: ZoneOffset?, zone: ZoneId): String =
  instant.atOffset(offset ?: zone.rules.getOffset(instant)).format(timestamp)

/** Builds sleep items: one total duration per session, naps included, without stages. */
internal fun sleepItems(window: SummaryWindow, records: List<SessionRecord>): List<Map<String, Any>> =
  sessionItems(HealthKind.SLEEP, window, records, { it }) { _, seconds ->
    mapOf("total" to mapOf("value" to seconds, "unit" to "s"))
  }

/** An exercise session with its source activity type and whatever totals the source can supply. */
internal data class WorkoutRecord(
  val session: SessionRecord,
  val type: Int,
  val typeName: String?,
  val meters: Double?,
  val kilocalories: Double?,
)

private const val exerciseTypes = "urn:android:health-connect:exercise-type"

private fun amount(value: Double, unit: String): Map<String, Any> =
  mapOf("value" to Math.round(value * 100) / 100.0, "unit" to unit)

/** Builds workout items: one summary per exercise session, without route points. */
internal fun workoutItems(window: SummaryWindow, records: List<WorkoutRecord>): List<Map<String, Any>> =
  sessionItems(HealthKind.WORKOUT, window, records, { it.session }) { record, seconds ->
    val activity = linkedMapOf<String, Any>("system" to exerciseTypes, "code" to record.type.toString())
    record.typeName?.let { activity["display"] = it }
    val details = linkedMapOf<String, Any>(
      "total" to mapOf("value" to seconds, "unit" to "s"),
      "activity" to activity,
    )
    record.meters?.let { details["distance"] = amount(it, "m") }
    record.kilocalories?.let { details["energy"] = amount(it, "kcal") }
    details
  }

/** Derives the batch identity from the content, so a replay of the same summaries is a duplicate. */
internal fun summaryBatchId(kind: HealthKind, items: List<Map<String, Any>>): String {
  val bytes = ByteBuffer.wrap(sha256(kind.version + items.joinToString("\n") { JSONObject(it).toString() }))
  return UUID(bytes.long, bytes.long).toString()
}
