package app.sailfold.capabilities

import org.junit.Assert.assertEquals
import org.junit.Test

class LocationProviderRecoveryTest {
  @Test fun reportsAnOutageOnceAndRetriesUntilRecovery() {
    val actions = mutableListOf<String>()
    val recovery = LocationProviderRecovery(
      reportUnavailable = { actions += "unavailable" },
      scheduleRetry = { actions += "retry" },
    )

    recovery.registrationFailed()
    recovery.registrationFailed()
    assertEquals(listOf("unavailable", "retry", "retry"), actions)

    recovery.registered()
    assertEquals(3, actions.size)

    recovery.registrationFailed()
    assertEquals(listOf("unavailable", "retry", "retry", "unavailable", "retry"), actions)
  }
}
