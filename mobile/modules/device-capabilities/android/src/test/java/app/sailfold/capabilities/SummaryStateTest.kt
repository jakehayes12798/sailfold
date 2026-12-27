package app.sailfold.capabilities

import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.ZoneOffset
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

/** Storage that outlives the objects using it, like preferences across an app restart. */
private class FakeStore : TextStore {
  val saved = mutableMapOf<String, String>()

  /** When false, writes are refused and nothing changes, like a full disk. */
  var writable = true

  override fun read(key: String): String? = saved[key]

  override fun write(key: String, value: String?): Boolean {
    if (!writable) return false
    if (value == null) saved.remove(key) else saved[key] = value
    return true
  }
}

/** Synthetic offline retry and checkpoint recovery for the health collectors. */
class SummaryStateTest {
  private val utc = ZoneId.of("UTC")
  private val start = LocalDate.parse("2030-01-10")
  // The device keeps checkpoints and queued uploads in two preference files under the same member key.
  private val store = FakeStore()
  private val queueStore = FakeStore()
  private val member = "synthetic-member-a"
  private val other = "synthetic-member-b"

  /** A new instance over the same store stands for the app after a restart. */
  private fun checkpoints(now: LocalDate = start, zone: ZoneId = utc) =
    SummaryCheckpoints(store, { zone }, { now })

  /** A synthetic total that depends only on the day. */
  private fun total(from: Instant): Long = 1000 + from.epochSecond / 86400 % 100

  private fun collect(checkpoints: SummaryCheckpoints, checkpoint: String) =
    stepItems(checkpoints.window(checkpoint)) { from, _ -> total(from) }

  @Test
  fun `a restart on a later day in another zone replays the same window and batch identity`() {
    val first = checkpoints()
    val checkpoint = first.open(member)
    val items = collect(first, checkpoint)

    val restarted = checkpoints(start.plusDays(5), ZoneId.of("Asia/Tokyo"))
    assertTrue(restarted.isPending(member))
    assertEquals(checkpoint, restarted.open(member))
    assertEquals(SummaryWindow(utc, start), restarted.window(checkpoint))
    val replay = collect(restarted, checkpoint)
    assertEquals(items, replay)
    assertEquals(summaryBatchId(HealthKind.STEPS, items), summaryBatchId(HealthKind.STEPS, replay))
  }

  @Test
  fun `an offline failure while reading totals keeps the checkpoint for the retry`() {
    val first = checkpoints()
    val checkpoint = first.open(member)
    assertThrows(IllegalStateException::class.java) {
      stepItems(first.window(checkpoint)) { _, _ -> error("synthetic read failure") }
    }

    assertEquals(checkpoint, checkpoints(start.plusDays(1)).open(member))
  }

  @Test
  fun `the batch identity changes when a total changes`() {
    val window = SummaryWindow(utc, start)
    val items = stepItems(window) { _, _ -> 10L }

    assertEquals(summaryBatchId(HealthKind.STEPS, items), summaryBatchId(HealthKind.STEPS, stepItems(window) { _, _ -> 10L }))
    assertNotEquals(summaryBatchId(HealthKind.STEPS, items), summaryBatchId(HealthKind.STEPS, stepItems(window) { _, _ -> 11L }))
  }

  @Test
  fun `items cover the seven days before the window end and skip days without a total`() {
    val items = stepItems(SummaryWindow(utc, start)) { from, _ ->
      if (from == Instant.parse("2030-01-05T00:00:00Z")) null else 5L
    }

    assertEquals(
      listOf("03", "04", "06", "07", "08", "09").map { "steps:2030-01-$it" },
      items.map { it["sourceKey"] },
    )
    assertEquals("2030-01-03T00:00:00+00:00", items.first()["start"])
    assertEquals("2030-01-04T00:00:00+00:00", items.first()["end"])
  }

  @Test
  fun `a day with a clock change keeps local midnight boundaries`() {
    val window = SummaryWindow(ZoneId.of("America/New_York"), LocalDate.parse("2030-03-11"))
    val items = stepItems(window) { _, _ -> 1L }
    val changed = items.single { it["sourceKey"] == "steps:2030-03-10" }

    assertEquals("2030-03-10T00:00:00-05:00", changed["start"])
    assertEquals("2030-03-11T00:00:00-04:00", changed["end"])
  }

  @Test
  fun `a window is replayable for 23 days and refused after that or in the future`() {
    val checkpoint = checkpoints().open(member)

    assertEquals(start, checkpoints(start.plusDays(23)).window(checkpoint).end)
    assertThrows(InvalidCheckpoint::class.java) { checkpoints(start.plusDays(24)).window(checkpoint) }
    assertThrows(InvalidCheckpoint::class.java) { checkpoints(start.minusDays(1)).window(checkpoint) }
  }

  @Test
  fun `a damaged checkpoint is refused with the next step and can be discarded`() {
    val damaged = listOf(
      "not json",
      "{}",
      """{"zone":"Nowhere/Synthetic","end":"2030-01-10"}""",
      """{"zone":"UTC","end":"soon"}""",
    )
    for (text in damaged) {
      store.saved[memberPreferenceKey(member)] = text
      val failure = assertThrows(InvalidCheckpoint::class.java) {
        checkpoints().window(checkpoints().open(member))
      }
      assertTrue(failure.message.orEmpty().contains("Discard it and start a new sync."))
    }

    checkpoints().finish(member, null)
    assertEquals(start, checkpoints().window(checkpoints().open(member)).end)
  }

  @Test
  fun `finish clears only the checkpoint it was given`() {
    val old = checkpoints().open(member)
    checkpoints().finish(member, old)
    val newer = checkpoints(start.plusDays(1)).open(member)

    checkpoints().finish(member, old)
    assertEquals(newer, store.saved[memberPreferenceKey(member)])
    checkpoints().finish(member, newer)
    assertTrue(store.saved.isEmpty())
  }

  @Test
  fun `checkpoints and queues are separate for each member and do not store the identifier`() {
    val checkpoint = checkpoints().open(member)
    SummaryUploadQueue(queueStore).save(member, "synthetic batch")

    assertTrue(!checkpoints().isPending(other))
    assertNull(SummaryUploadQueue(queueStore).load(other))
    checkpoints().finish(other, null)
    SummaryUploadQueue(queueStore).save(other, null)
    assertEquals(checkpoint, checkpoints().open(member))
    assertEquals("synthetic batch", SummaryUploadQueue(queueStore).load(member))
    assertTrue((store.saved.keys + queueStore.saved.keys).none { it.contains(member) })
  }

  @Test
  fun `a checkpoint that cannot be saved or cleared is reported and left as it was`() {
    store.writable = false
    val unsaved = assertThrows(IllegalStateException::class.java) { checkpoints().open(member) }
    assertTrue(unsaved.message.orEmpty().contains("Check device storage"))
    assertTrue(store.saved.isEmpty())

    store.writable = true
    val checkpoint = checkpoints().open(member)
    store.writable = false
    assertThrows(IllegalStateException::class.java) { checkpoints().finish(member, checkpoint) }
    assertEquals(checkpoint, checkpoints().open(member))
  }

  @Test
  fun `a queued upload survives a restart until it is removed`() {
    SummaryUploadQueue(queueStore).save(member, "synthetic batch")

    assertEquals("synthetic batch", SummaryUploadQueue(queueStore).load(member))
    SummaryUploadQueue(queueStore).save(member, null)
    assertNull(SummaryUploadQueue(queueStore).load(member))
  }

  @Test
  fun `a queue write that is not committed is reported and keeps the saved batch`() {
    val queue = SummaryUploadQueue(queueStore)
    queue.save(member, "first")
    queueStore.writable = false

    for (value in listOf("second", null)) {
      val failure = assertThrows(IllegalStateException::class.java) { queue.save(member, value) }
      assertTrue(failure.message.orEmpty().contains("upload queue could not be saved"))
    }
    assertEquals("first", queue.load(member))
  }

  private fun session(id: String, from: String, through: String, offset: String? = "-05:00") = SessionRecord(
    id, "com.example.tracker", Instant.parse(from), Instant.parse(through),
    offset?.let { ZoneOffset.of(it) }, offset?.let { ZoneOffset.of(it) },
  )

  @Test
  fun `a nap and a night that crosses midnight each produce one summary with source offsets and no stages`() {
    val items = sleepItems(
      SummaryWindow(utc, start),
      listOf(
        session("nap", "2030-01-08T18:00:00Z", "2030-01-08T18:25:30.900Z"),
        session("night", "2030-01-08T03:30:00Z", "2030-01-08T11:00:00Z"),
      ),
    )

    assertEquals(listOf("night", "nap"), items.map { it["sourceKey"] })
    assertEquals("2030-01-07T22:30:00-05:00", items[0]["start"])
    assertEquals("2030-01-08T06:00:00-05:00", items[0]["end"])
    assertEquals(mapOf("value" to 27000L, "unit" to "s"), items[0]["total"])
    assertEquals(mapOf("value" to 1530L, "unit" to "s"), items[1]["total"])
    for (item in items) {
      assertEquals(setOf("kind", "sourceKey", "dataOrigin", "start", "end", "total"), item.keys)
      assertEquals("sleep", item["kind"])
      assertEquals("com.example.tracker", item["dataOrigin"])
    }
  }

  @Test
  fun `a session belongs to the window it ended in and takes the window zone when it has no offset`() {
    val items = sleepItems(
      SummaryWindow(utc, start),
      listOf(
        session("before", "2030-01-02T20:00:00Z", "2030-01-02T23:59:59Z"),
        session("crosses-in", "2030-01-02T22:00:00Z", "2030-01-03T06:00:00Z", null),
        session("today", "2030-01-09T22:00:00Z", "2030-01-10T06:00:00Z"),
        session("empty", "2030-01-05T06:00:00Z", "2030-01-05T06:00:00.500Z"),
      ),
    )

    assertEquals(listOf("crosses-in"), items.map { it["sourceKey"] })
    assertEquals("2030-01-02T22:00:00+00:00", items[0]["start"])
  }

  @Test
  fun `more sessions than a batch holds are refused with the next step`() {
    val records = (0..500).map { session("s$it", "2030-01-05T00:00:00Z", "2030-01-05T01:00:00Z") }
    val failure = assertThrows(TooManyRecords::class.java) { sleepItems(SummaryWindow(utc, start), records) }

    assertTrue(failure.message.orEmpty().contains("sync again"))
  }

  @Test
  fun `replayed sleep summaries keep their batch identity in any read order`() {
    val window = SummaryWindow(utc, start)
    val records = listOf(
      session("a", "2030-01-04T00:00:00Z", "2030-01-04T08:00:00Z"),
      session("b", "2030-01-05T00:00:00Z", "2030-01-05T08:00:00Z"),
    )

    assertEquals(
      summaryBatchId(HealthKind.SLEEP, sleepItems(window, records)),
      summaryBatchId(HealthKind.SLEEP, sleepItems(window, records.reversed())),
    )
  }

  @Test
  fun `each kind keeps separate storage and steps keeps the files already on phones`() {
    assertEquals("guardianeye_health_steps", HealthKind.STEPS.checkpointStore)
    assertEquals("guardianeye_health_upload_queue", HealthKind.STEPS.queueStore)
    assertEquals(HealthKind.entries.size, HealthKind.entries.map { it.queueStore }.toSet().size)
    assertEquals(HealthKind.entries.size, HealthKind.entries.map { it.checkpointStore }.toSet().size)
    assertThrows(IllegalArgumentException::class.java) { HealthKind.of("synthetic") }
  }

  @Test
  fun `each day gives at most one heart rate summary and a missing statistic stays absent`() {
    val items = heartRateItems(SummaryWindow(utc, start)) { from, _ ->
      when (from) {
        Instant.parse("2030-01-04T00:00:00Z") -> HeartRates(50, 70, 120, 55)
        Instant.parse("2030-01-05T00:00:00Z") -> HeartRates(null, null, null, 56)
        else -> HeartRates(null, null, null, null)
      }
    }

    assertEquals(listOf("heart_rate:2030-01-04", "heart_rate:2030-01-05"), items.map { it["sourceKey"] })
    assertEquals(mapOf("value" to 70L, "unit" to "bpm"), items[0]["mean"])
    assertEquals(setOf("kind", "sourceKey", "dataOrigin", "start", "end", "resting"), items[1].keys)
  }

  @Test
  fun `each exercise session gives one summary with its source activity and only the totals it has`() {
    val items = workoutItems(
      SummaryWindow(utc, start),
      listOf(
        WorkoutRecord(session("run", "2030-01-05T10:00:00Z", "2030-01-05T10:30:00Z"), 56, "running", 4012.345, null),
        WorkoutRecord(session("other", "2030-01-06T10:00:00Z", "2030-01-06T11:00:00Z"), 9999, null, null, 250.0),
      ),
    )

    assertEquals(
      mapOf("system" to "urn:android:health-connect:exercise-type", "code" to "56", "display" to "running"),
      items[0]["activity"],
    )
    assertEquals(mapOf("value" to 4012.35, "unit" to "m"), items[0]["distance"])
    assertEquals(mapOf("value" to 1800L, "unit" to "s"), items[0]["total"])
    assertTrue("energy" !in items[0] && "distance" !in items[1])
    assertEquals(mapOf("value" to 250.0, "unit" to "kcal"), items[1]["energy"])
    assertEquals(
      setOf("kind", "sourceKey", "dataOrigin", "start", "end", "total", "activity", "energy"),
      items[1].keys,
    )
  }

  /** Synthetic summaries for a kind. The exhaustive `when` makes a new kind add its own. */
  private fun summaries(kind: HealthKind, window: SummaryWindow): List<Map<String, Any>> {
    val record = session("a", "2030-01-05T00:00:00Z", "2030-01-05T01:00:00Z")
    return when (kind) {
      HealthKind.STEPS -> stepItems(window) { from, _ -> total(from) }
      HealthKind.SLEEP -> sleepItems(window, listOf(record))
      HealthKind.HEART_RATE -> heartRateItems(window) { from, _ -> HeartRates(50, 70, total(from), 55) }
      HealthKind.WORKOUT -> workoutItems(window, listOf(WorkoutRecord(record, 56, "running", 10.0, 5.0)))
    }
  }

  @Test
  fun `every kind replays its window and batch after a restart and refuses an expired or damaged checkpoint`() {
    for (kind in HealthKind.entries) {
      val saved = FakeStore()
      fun reopened(now: LocalDate, zone: ZoneId = utc) = SummaryCheckpoints(saved, { zone }, { now })
      val checkpoint = reopened(start).open(member)
      val items = summaries(kind, reopened(start).window(checkpoint))
      assertTrue(kind.id, items.isNotEmpty())

      val restarted = reopened(start.plusDays(5), ZoneId.of("Asia/Tokyo"))
      assertEquals(kind.id, checkpoint, restarted.open(member))
      val replay = summaries(kind, restarted.window(checkpoint))
      assertEquals(kind.id, summaryBatchId(kind, items), summaryBatchId(kind, replay))

      assertThrows(InvalidCheckpoint::class.java) { reopened(start.plusDays(24)).window(checkpoint) }
      saved.saved[memberPreferenceKey(member)] = "not json"
      assertThrows(InvalidCheckpoint::class.java) { restarted.window(restarted.open(member)) }
      restarted.finish(member, null)
      assertTrue(kind.id, !restarted.isPending(member))
    }
  }
}
