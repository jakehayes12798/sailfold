package app.sailfold.capabilities

/** Reports each provider outage once and keeps retrying until registration succeeds. */
internal class LocationProviderRecovery(
  private val reportUnavailable: () -> Unit,
  private val scheduleRetry: () -> Unit,
) {
  private var unavailable = false

  fun registrationFailed() {
    if (!unavailable) {
      unavailable = true
      reportUnavailable()
    }
    scheduleRetry()
  }

  fun registered() {
    unavailable = false
  }
}
