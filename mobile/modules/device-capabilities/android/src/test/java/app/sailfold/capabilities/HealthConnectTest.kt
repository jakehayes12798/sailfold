package app.sailfold.capabilities

import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class HealthConnectTest {
  private fun read(name: String) = "android.permission.health.READ_$name"

  @Test
  fun eachKindAsksOnlyForItsOwnReadAccess() {
    assertEquals(
      listOf(read("STEPS"), read("SLEEP"), read("HEART_RATE"), read("EXERCISE")),
      HealthKind.entries.map { HealthConnect.permission(it) },
    )
    assertEquals(
      mapOf("resting" to read("RESTING_HEART_RATE")),
      HealthConnect.optionalPermissions(HealthKind.HEART_RATE),
    )
    assertEquals(
      mapOf("distance" to read("DISTANCE"), "energy" to read("ACTIVE_CALORIES_BURNED")),
      HealthConnect.optionalPermissions(HealthKind.WORKOUT),
    )
    assertTrue(HealthConnect.optionalPermissions(HealthKind.STEPS).isEmpty())
    assertTrue(HealthConnect.optionalPermissions(HealthKind.SLEEP).isEmpty())
  }

  @Test
  fun aDetailAboutToBeSentStillNeedsItsAccess() {
    assertEquals(setOf(read("EXERCISE")), neededPermissions(HealthKind.WORKOUT, emptyList()))
    assertEquals(
      setOf(read("EXERCISE"), read("DISTANCE")),
      neededPermissions(HealthKind.WORKOUT, listOf("distance", "unknown")),
    )
    assertEquals(setOf(read("STEPS")), neededPermissions(HealthKind.STEPS, listOf("distance")))
  }

  @Test
  fun onlyTheGrantedDetailsAreCollected() {
    assertEquals(
      setOf("energy"),
      grantedDetails(HealthKind.WORKOUT, setOf(read("EXERCISE"), read("ACTIVE_CALORIES_BURNED"))),
    )
    assertTrue(grantedDetails(HealthKind.HEART_RATE, setOf(read("HEART_RATE"))).isEmpty())
  }

  @Test
  fun everyPageIsReadUntilTheTokenRunsOut() {
    for (last in listOf(null, "")) {
      val asked = mutableListOf<String?>()
      val records = readPages { token ->
        asked += token
        if (token == null) listOf(1, 2) to "next" else listOf(3) to last
      }
      assertEquals(listOf(1, 2, 3), records)
      assertEquals(listOf(null, "next"), asked)
    }
  }

  @Test
  fun aWindowHoldsItsStartButNotItsEnd() {
    val window = SummaryWindow(ZoneId.of("UTC"), LocalDate.parse("2030-01-08"))
    assertTrue(window.holds(Instant.parse("2030-01-01T00:00:00Z")))
    assertTrue(window.holds(Instant.parse("2030-01-07T23:59:59Z")))
    assertFalse(window.holds(Instant.parse("2029-12-31T23:59:59Z")))
    assertFalse(window.holds(Instant.parse("2030-01-08T00:00:00Z")))
  }

  @Test
  fun thePreferenceStoreCommitsAndRemoves() {
    val preferences = FakePreferences()
    val store = textStore(preferences)
    assertNull(store.read("key"))
    assertTrue(store.write("key", "value"))
    assertEquals("value", store.read("key"))
    assertTrue(store.write("key", null))
    assertFalse("key" in preferences.saved)
    assertFalse(textStore(FakePreferences(commits = false)).write("key", "value"))
  }
}
