package app.sailfold.capabilities

import androidx.health.connect.client.HealthConnectClient

/*
 * The rules behind DeviceCapabilitiesModule's preference and status calls. The module itself needs a
 * running React context, so these are kept apart for JVM unit tests to run.
 */

/**
 * Accepts the appearance choices the app offers.
 *
 * @throws IllegalArgumentException when [value] is not system, light or dark.
 */
internal fun requireAppearance(value: String) {
  require(value == "system" || value == "light" || value == "dark") {
    "The appearance value is invalid. Open Settings and select System, Light, or Dark."
  }
}

/**
 * Accepts a Home card identifier: up to 80 lowercase letters and underscores, or empty to remove the pin.
 *
 * @throws IllegalArgumentException when [tool] is longer or holds any other character.
 */
internal fun requireHomeCard(tool: String) {
  require(tool.length <= 80 && tool.matches(Regex("[a-z_]*"))) {
    "The Home card identifier is invalid. Reopen Home and choose an available card."
  }
}

/** The preference key of a member's Home pin, separate for their own and the household Home. */
internal fun pinKey(member: String, household: Boolean): String = memberPreferenceKey(member) + ":$household"

/** The preference key of a member's screenshot choice. */
internal fun captureKey(member: String): String = "capture:" + memberPreferenceKey(member)

/** The app's name for a Health Connect SDK status. */
internal fun healthStatus(status: Int): String = when (status) {
  HealthConnectClient.SDK_AVAILABLE -> "available"
  HealthConnectClient.SDK_UNAVAILABLE_PROVIDER_UPDATE_REQUIRED -> "update"
  else -> "unavailable"
}
