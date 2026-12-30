package app.sailfold.capabilities

import androidx.health.connect.client.HealthConnectClient
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class ModuleRulesTest {
  @Test
  fun onlyTheOfferedAppearancesAreSaved() {
    for (value in listOf("system", "light", "dark")) requireAppearance(value)
    for (value in listOf("", "Dark", "blue")) {
      val error = assertThrows(IllegalArgumentException::class.java) { requireAppearance(value) }
      assertTrue(error.message!!.contains("Open Settings"))
    }
  }

  @Test
  fun aHomeCardIsAShortLowercaseNameOrEmpty() {
    for (tool in listOf("", "list_bills", "a".repeat(80))) requireHomeCard(tool)
    for (tool in listOf("a".repeat(81), "List", "a-b", "a1", "a\n", "a b")) {
      val error = assertThrows(IllegalArgumentException::class.java) { requireHomeCard(tool) }
      assertTrue(error.message!!.contains("Reopen Home"))
    }
  }

  @Test
  fun preferenceKeysSeparateMembersWithoutNamingThem() {
    assertNotEquals(pinKey("member-a", true), pinKey("member-a", false))
    assertNotEquals(pinKey("member-a", true), pinKey("member-b", true))
    assertEquals(memberPreferenceKey("member-a") + ":false", pinKey("member-a", false))
    assertEquals("capture:" + memberPreferenceKey("member-a"), captureKey("member-a"))
    assertTrue("member-a" !in captureKey("member-a"))
  }

  @Test
  fun healthStatusNamesTheSdkState() {
    assertEquals("available", healthStatus(HealthConnectClient.SDK_AVAILABLE))
    assertEquals("update", healthStatus(HealthConnectClient.SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED))
    assertEquals("unavailable", healthStatus(HealthConnectClient.SDK_UNAVAILABLE))
  }
}
