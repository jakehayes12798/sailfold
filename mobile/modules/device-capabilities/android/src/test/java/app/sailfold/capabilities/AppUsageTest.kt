package app.sailfold.capabilities

import android.content.pm.ApplicationInfo
import java.time.Instant
import java.time.ZoneId
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class AppUsageTest {
  private val zone = ZoneId.of("UTC")
  private val now = Instant.parse("2030-01-08T09:00:00Z")

  @Test
  fun everyFileASyncWritesIsSearchedForMembers() {
    val opened = mutableListOf<String>()
    val accounts = savedAccounts { name ->
      opened += name
      FakePreferences().apply {
        if (name == "sailfold_health_sleep") saved["first"] = "{}"
        if (name == "sailfold_usage_upload_queue") saved["second"] = "[]"
      }
    }
    assertEquals(setOf("first", "second"), accounts)
    assertEquals(HealthKind.entries.size * 2 + 1, opened.toSet().size)
    assertEquals(syncStores, opened)
  }

  @Test
  fun eventsAreReadFromTheStartOfADayBeforeTheFirstReportedOne() {
    assertEquals(Instant.parse("2029-12-29T00:00:00Z"), usageEventsFrom(zone, now))
  }

  @Test
  fun anAppNameIsCleanedAndCut() {
    assertEquals("Example App", usageLabel("  Example\u0000 App\n "))
    assertEquals("a".repeat(100), usageLabel("a".repeat(120)))
    // The pair would be split at the hundredth character.
    assertEquals("a".repeat(99), usageLabel("a".repeat(99) + "\uD83D\uDE00"))
  }

  @Test
  fun unknownNamesAndCategoriesAreLeftOut() {
    assertEquals("game", usageCategory(ApplicationInfo.CATEGORY_GAME))
    assertEquals("accessibility", usageCategory(ApplicationInfo.CATEGORY_ACCESSIBILITY))
    assertNull(usageCategory(ApplicationInfo.CATEGORY_UNDEFINED))
    assertEquals(
      mapOf("label" to "Example", "category" to "maps"),
      describedApp("Example", ApplicationInfo.CATEGORY_MAPS),
    )
    assertEquals(emptyMap<String, Any>(), describedApp("\n", ApplicationInfo.CATEGORY_UNDEFINED))
  }

  @Test
  fun aReportWithoutAccessCarriesNoDaysAndSaysSo() {
    val report = usageReport("id", zone, now, false, emptyList()) { error("Nothing to describe.") }
    assertEquals("revoked", report["usageAccess"])
    assertEquals(emptyList<Any>(), report["days"])
    assertEquals("2030-01-08T09:00:00+00:00", report["collectedAt"])
    assertEquals("UTC", report["timeZone"])
  }

  @Test
  fun aReportDescribesEachAppOnce() {
    val start = Instant.parse("2030-01-07T00:00:00Z").atZone(zone)
    val day = UsageDayTotal(start, start.plusDays(1), true, 60, listOf(AppSeconds("example.a", 60)))
    val asked = mutableListOf<String>()
    val report = usageReport("id", zone, now, true, listOf(day, day)) {
      asked += it
      mapOf("label" to "Example")
    }
    assertEquals(listOf("example.a"), asked)
    assertEquals("granted", report["usageAccess"])
    assertEquals("android_usage_stats", report["sourceSystem"])
    assertEquals(
      mapOf(
        "date" to "2030-01-07",
        "start" to "2030-01-07T00:00:00+00:00",
        "end" to "2030-01-08T00:00:00+00:00",
        "complete" to true,
        "totalSeconds" to 60L,
        "apps" to listOf(mapOf("package" to "example.a", "seconds" to 60L, "label" to "Example")),
      ),
      (report["days"] as List<*>).first(),
    )
  }
}
