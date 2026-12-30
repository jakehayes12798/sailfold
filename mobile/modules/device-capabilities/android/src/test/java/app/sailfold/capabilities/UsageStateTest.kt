package app.sailfold.capabilities

import java.io.File
import kotlin.io.path.createTempDirectory
import java.time.Instant
import java.time.ZoneId
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

class UsageStateTest {
  private val utc = ZoneId.of("UTC")

  private fun at(time: String) = Instant.parse(time).toEpochMilli()
  private fun on(time: String, app: String, activity: String = "Main") =
    UsageEvent(at(time), app, activity, UsageEventType.RESUMED)
  private fun off(time: String, app: String, activity: String = "Main") =
    UsageEvent(at(time), app, activity, UsageEventType.PAUSED)
  private fun device(time: String, type: Int) = UsageEvent(at(time), "", "", type)

  /** An old event that shows the days after it are still fully held. */
  private val held = off("2030-01-01T12:00:00Z", "example.old")

  @Test
  fun splitsAtMidnightAndCountsOverlappingAppsOnce() {
    val days = usageByDay(
      listOf(
        held,
        on("2030-01-02T23:59:00Z", "example.a"),
        on("2030-01-03T00:01:00Z", "example.b"),
        on("2030-01-03T00:01:00Z", "example.a", "Second"),
        off("2030-01-03T00:02:00Z", "example.a"),
        off("2030-01-03T00:03:00Z", "example.a", "Second"),
        off("2030-01-03T00:04:00Z", "example.b"),
      ),
      utc,
      Instant.parse("2030-01-03T10:00:00Z"),
    )
    assertEquals(listOf("2030-01-02", "2030-01-03"), days.map { it.start.toLocalDate().toString() })
    assertEquals(60, days[0].totalSeconds)
    assertEquals(true, days[0].complete)
    assertEquals(240, days[1].totalSeconds)
    assertEquals(listOf(AppSeconds("example.a", 180), AppSeconds("example.b", 180)), days[1].apps)
    assertEquals(false, days[1].complete)
  }

  @Test
  fun screenOffAndRestartsStopTheClock() {
    val days = usageByDay(
      listOf(
        held,
        on("2030-01-02T01:00:00Z", "example.a"),
        device("2030-01-02T01:00:10Z", UsageEventType.SCREEN_OFF),
        on("2030-01-02T02:00:00Z", "example.a"),
        device("2030-01-02T05:00:00Z", UsageEventType.STARTUP),
      ),
      utc,
      Instant.parse("2030-01-02T06:00:00Z"),
    )
    assertEquals(10, days.single().totalSeconds)
  }

  @Test
  fun leavesOutDaysOlderThanTheEventsHeldAndDaysWithoutUse() {
    val days = usageByDay(
      listOf(on("2030-01-05T08:00:00Z", "example.a"), off("2030-01-05T08:00:05Z", "example.a"),
        on("2030-01-07T08:00:00Z", "example.a"), off("2030-01-07T08:00:05Z", "example.a")),
      utc,
      Instant.parse("2030-01-08T09:00:00Z"),
    )
    assertEquals(listOf("2030-01-07"), days.map { it.start.toLocalDate().toString() })
    assertEquals(emptyList<UsageDayTotal>(), usageByDay(emptyList(), utc, Instant.parse("2030-01-08T09:00:00Z")))
  }

  @Test
  fun daylightSavingChangesTheLengthOfADay() {
    val zone = ZoneId.of("America/New_York")
    val days = usageByDay(
      listOf(held.copy(time = at("2030-03-08T12:00:00Z")), on("2030-03-09T12:00:00Z", "example.a")),
      zone,
      Instant.parse("2030-03-11T12:00:00Z"),
    )
    val spring = days.single { it.start.toLocalDate().toString() == "2030-03-10" }
    assertEquals(23 * 3600L, spring.totalSeconds)
  }

  @Test
  fun aPhoneBelongsToTheFirstMemberWhoCollects() {
    val saved = HashMap<String, String>()
    val store = object : TextStore {
      override fun read(key: String): String? = saved[key]
      override fun write(key: String, value: String?): Boolean {
        if (value == null) saved.remove(key) else saved[key] = value
        return true
      }
    }
    var next = 0
    val device = UsageDevice(store) { "id-${next++}" }
    assertEquals("id-0", device.claim("first"))
    assertEquals("id-0", device.claim("first"))
    assertThrows(PhoneOtherAccount::class.java) { device.claim("second") }
    assertThrows(PhoneOtherAccount::class.java) { device.reset("second") }
    device.reset("first")
    assertEquals("id-1", device.claim("first"))
  }

  @Test
  fun healthAndUsageShareOneOwnerUntilItIsReleased() {
    val saved = HashMap<String, String>()
    val store = object : TextStore {
      override fun read(key: String): String? = saved[key]
      override fun write(key: String, value: String?): Boolean {
        if (value == null) saved.remove(key) else saved[key] = value
        return true
      }
    }
    val device = UsageDevice(store) { "id" }
    device.claimOwner("first")
    assertEquals(false, device.isRegistered("first"))
    assertThrows(PhoneOtherAccount::class.java) { device.claimOwner("second") }
    assertThrows(PhoneOtherAccount::class.java) { device.claim("second") }
    assertThrows(PhoneOtherAccount::class.java) { device.release("second") }
    device.release("first")
    device.claimOwner("second")
    assertThrows(PhoneOtherAccount::class.java) { device.claimOwner("first") }
  }

  @Test
  fun theOwnerKeepsThePhoneWhenTheServerAddressChanges() {
    val saved = HashMap<String, String>()
    val store = object : TextStore {
      override fun read(key: String): String? = saved[key]

      override fun write(key: String, value: String?): Boolean {
        if (value == null) saved.remove(key) else saved[key] = value
        return true
      }
    }
    val old = "[\"https://old.example.invalid\",\"member-a\"]"
    val moved = "[\"https://new.example.invalid\",\"member-a\"]"
    val other = "[\"https://new.example.invalid\",\"member-b\"]"
    val device = UsageDevice(store) { "id" }
    device.claim(old)
    assertEquals(true, device.isRegistered(moved))
    assertThrows(PhoneOtherAccount::class.java) { device.claimOwner(other) }
    device.release(moved)

    // A claim saved by an earlier version covers the address too, and is rewritten on first use.
    saved["owner"] = memberPreferenceKey(old)
    assertThrows(PhoneOtherAccount::class.java) { device.claimOwner(other) }
    device.migrate(old)
    device.claimOwner(moved)
    assertThrows(PhoneOtherAccount::class.java) { device.claimOwner(other) }
  }


  private class MapStore : TextStore {
    val saved = HashMap<String, String>()

    override fun read(key: String): String? = saved[key]

    override fun write(key: String, value: String?): Boolean {
      if (value == null) saved.remove(key) else saved[key] = value
      return true
    }
  }

  @Test
  fun dataSavedBeforeTheOwnerClaimKeepsThePhoneForItsMember() {
    val device = UsageDevice(MapStore(), { setOf(memberPreferenceKey("first")) }) { "id" }
    assertThrows(PhoneOtherAccount::class.java) { device.claimOwner("second") }
    assertThrows(PhoneOtherAccount::class.java) { device.claim("second") }
    assertThrows(PhoneOtherAccount::class.java) { device.release("second") }
    device.claimOwner("first")
    device.release("first")
    device.claimOwner("second")
  }

  @Test
  fun anUnclaimedPhoneHoldingTwoMembersDataNeedsARelease() {
    val earlier = setOf(memberPreferenceKey("first"), memberPreferenceKey("second"))
    val device = UsageDevice(MapStore(), { earlier }) { "id" }
    for (member in listOf("first", "second", "third"))
      assertThrows(PhoneOtherAccount::class.java) { device.claimOwner(member) }
    assertThrows(PhoneOtherAccount::class.java) { device.release("third") }
    device.release("second")
    device.claimOwner("third")
  }

  @Test
  fun aPhoneThatSyncedWithNoMemberRecordedIsClaimedOnlyAfterARelease() {
    val device = UsageDevice(MapStore(), earlierSync = { true }) { "id" }
    assertThrows(PhoneOwnerUnknown::class.java) { device.claimOwner("second") }
    assertThrows(PhoneOwnerUnknown::class.java) { device.claim("second") }
    device.release("first")
    device.claimOwner("first")
    assertThrows(PhoneOtherAccount::class.java) { device.claimOwner("second") }
  }

  @Test
  fun aMemberWithSavedDataStillClaimsAPhoneThatSynced() {
    val device = UsageDevice(MapStore(), { setOf(memberPreferenceKey("first")) }, { true }) { "id" }
    assertThrows(PhoneOtherAccount::class.java) { device.claimOwner("second") }
    device.claimOwner("first")
  }

  @Test
  fun anEmptiedPreferenceFileStillShowsAnEarlierSync() {
    val directory = createTempDirectory().toFile()
    try {
      val names = listOf("sailfold_health_steps", "sailfold_health_sleep")
      assertEquals(false, hasSavedPreferences(directory, names))
      File(directory, "sailfold_health_sleep.xml").writeText("<map />")
      assertEquals(true, hasSavedPreferences(directory, names))
    } finally {
      directory.deleteRecursively()
    }
  }

  @Test
  fun preparingASyncClaimsThePhoneBeforeSavingAnything() {
    val device = UsageDevice(MapStore()) { "id" }
    val saved = MapStore()
    val checkpoints = SummaryCheckpoints(saved)
    openOwnedCheckpoint(device, checkpoints, "first")
    assertThrows(PhoneOtherAccount::class.java) { device.claimOwner("second") }
    assertThrows(PhoneOtherAccount::class.java) { openOwnedCheckpoint(device, checkpoints, "second") }
    assertEquals(setOf(memberPreferenceKey("first")), saved.saved.keys)
  }
}
