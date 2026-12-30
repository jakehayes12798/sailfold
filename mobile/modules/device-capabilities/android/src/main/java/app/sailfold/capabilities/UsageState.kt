package app.sailfold.capabilities

import expo.modules.kotlin.exception.CodedException
import java.io.File
import java.time.Instant
import java.time.ZoneId
import java.util.UUID

/*
 * The app usage rules, kept free of Android classes so that JVM unit tests can run them: turning
 * usage events into whole local days, and which member a phone's usage belongs to.
 */

/** Complete days collected before today. Android keeps usage events for only a few days. */
internal const val usageDays = 7

private const val maxApps = 500

/** The usage events that change which apps are on screen. Values match `UsageEvents.Event`. */
internal object UsageEventType {
  const val RESUMED = 1
  const val PAUSED = 2
  const val SCREEN_OFF = 16
  const val STOPPED = 23
  const val SHUTDOWN = 26
  const val STARTUP = 27
}

/** One usage event: [packageName] and [className] name the activity, and are empty for device events. */
internal data class UsageEvent(val time: Long, val packageName: String, val className: String, val type: Int)

/** One app's whole seconds on screen in a day. */
internal data class AppSeconds(val packageName: String, val seconds: Long)

/**
 * One local day. [totalSeconds] is the time with any app on screen, so two apps side by side count once.
 * [end] is the collection time when the day is not [complete].
 */
internal data class UsageDayTotal(
  val start: java.time.ZonedDateTime,
  val end: java.time.ZonedDateTime,
  val complete: Boolean,
  val totalSeconds: Long,
  val apps: List<AppSeconds>,
)

/**
 * Turns usage events into the days they cover, oldest first.
 *
 * Only a day that began after the oldest event still held is returned, because Android drops old events
 * and a partly remembered day would replace a fuller one already stored. A day with no use is left out
 * instead of reported as zero.
 *
 * @param events the events in time order, reaching back before the first day wanted.
 * @param zone the phone's time zone, which sets where days begin.
 * @param now the collection time.
 */
internal fun usageByDay(events: List<UsageEvent>, zone: ZoneId, now: Instant): List<UsageDayTotal> {
  val oldest = events.firstOrNull()?.time ?: return emptyList()
  val today = now.atZone(zone).toLocalDate()
  return (usageDays downTo 0).mapNotNull { back ->
    val date = today.minusDays(back.toLong())
    val start = date.atStartOfDay(zone)
    val next = date.plusDays(1).atStartOfDay(zone)
    val complete = !next.toInstant().isAfter(now)
    val end = if (complete) next else now.atZone(zone)
    val from = start.toInstant().toEpochMilli()
    val through = end.toInstant().toEpochMilli()
    if (from < oldest || through <= from) null
    else dayTotal(events, from, through)?.let { (total, apps) -> UsageDayTotal(start, end, complete, total, apps) }
  }
}

/** Sums the time between [from] and [through] that each package had an activity resumed. */
private fun dayTotal(events: List<UsageEvent>, from: Long, through: Long): Pair<Long, List<AppSeconds>>? {
  val resumed = HashMap<String, MutableSet<String>>()
  val millis = HashMap<String, Long>()
  var any = 0L
  var previous = from

  fun countUntil(time: Long) {
    val until = time.coerceIn(from, through)
    if (until > previous) {
      if (resumed.isNotEmpty()) any += until - previous
      for (name in resumed.keys) millis[name] = (millis[name] ?: 0L) + (until - previous)
      previous = until
    }
  }

  for (event in events) {
    if (event.time >= through) break
    // A start after a shutdown that was never recorded must not count the time the phone was off.
    if (event.type == UsageEventType.STARTUP) {
      resumed.clear()
      previous = maxOf(previous, event.time.coerceIn(from, through))
      continue
    }
    countUntil(event.time)
    when (event.type) {
      UsageEventType.RESUMED -> resumed.getOrPut(event.packageName) { mutableSetOf() }.add(event.className)
      UsageEventType.PAUSED, UsageEventType.STOPPED -> resumed[event.packageName]?.let {
        it.remove(event.className)
        if (it.isEmpty()) resumed.remove(event.packageName)
      }
      UsageEventType.SCREEN_OFF, UsageEventType.SHUTDOWN -> resumed.clear()
    }
  }
  countUntil(through)

  val apps = millis.map { AppSeconds(it.key, it.value / 1000) }
    .filter { it.seconds > 0 }
    .sortedWith(compareByDescending<AppSeconds> { it.seconds }.thenBy { it.packageName })
    .take(maxApps)
  return if (apps.isEmpty()) null else any / 1000 to apps
}

/** The phone's health and app usage data belongs to another member. */
internal class PhoneOtherAccount : CodedException(
  "ERR_PHONE_OTHER_ACCOUNT",
  "This phone's health and app usage data belongs to another Sailfold member. Sync only from your own phone, " +
    "or ask that member to release this phone in Household, Devices.",
  null,
)

/** The phone synced before Sailfold recorded owners, and nothing saved says for whom. */
internal class PhoneOwnerUnknown : CodedException(
  "ERR_PHONE_OWNER_UNKNOWN",
  "This phone synced health or app usage data before Sailfold recorded who it belongs to, so nothing was " +
    "collected. If the history on this phone is yours, choose Release this phone in Household, Devices, " +
    "then sync again. If it may be someone else's, ask them first.",
  null,
)

/** True when any of the preference files [names] exists in [directory]. Android keeps a file after its last key is removed. */
internal fun hasSavedPreferences(directory: File, names: List<String>): Boolean =
  names.any { File(directory, "$it.xml").exists() }

/**
 * The member part of an [account] key, which is the JSON array `[server address, member]`. The phone's owner
 * is the member alone, so that moving the home server does not lock the owner out. Any other text is
 * returned unchanged.
 */
internal fun ownerIdentity(account: String): String =
  if (account.startsWith("[\"") && account.endsWith("\"]") && "\",\"" in account)
    account.substringAfter("\",\"").removeSuffix("\"]")
  else account

/**
 * The member the phone's data belongs to, and the install's random app usage device identifier. A phone's
 * health and usage history is one person's, so once a member has collected either no other sign-in on the
 * phone may, until that member releases it.
 *
 * @param earlierAccounts the member storage keys that syncs have left on this phone. Versions before the
 * owner claim saved none, so while no claim or release is recorded these say whose data the phone holds.
 * @param earlierSync says whether a sync ever saved anything here. When it did and no member's key is left,
 * the owner is unknown, so nobody claims the phone until someone releases it on purpose.
 */
internal class UsageDevice(
  private val store: TextStore,
  private val earlierAccounts: () -> Set<String> = { emptySet() },
  private val earlierSync: () -> Boolean = { false },
  private val newId: () -> String = { UUID.randomUUID().toString() },
) {
  /** True when [member] owns the phone and has collected app usage on this install. */
  fun isRegistered(member: String): Boolean = isOwner(store.read(OWNER), member) && store.read(ID) != null

  /**
   * Rewrites a claim that an earlier version saved for [member] at this server address, so that it
   * still holds after the address changes. A failed write is retried by the next claim.
   */
  fun migrate(member: String) {
    if (store.read(OWNER) == memberPreferenceKey(member)) store.write(OWNER, ownerKey(member))
  }

  /**
   * Claims the phone's data for [member] on first use.
   *
   * @throws PhoneOtherAccount when another member owns it.
   * @throws PhoneOwnerUnknown when an earlier sync left nothing that says whose it is.
   * @throws IllegalStateException when the claim cannot be saved.
   */
  fun claimOwner(member: String) {
    requireOwnerOrNone(member)
    requireSaved(store.write(OWNER, ownerKey(member)))
  }

  /**
   * Gives up [member]'s claim and the device identifier, so the next member to sync owns the phone.
   *
   * @throws PhoneOtherAccount when another member owns it.
   * @throws IllegalStateException when the removal cannot be saved.
   */
  fun release(member: String) {
    // Any member with saved data may release an unclaimed phone, so that it cannot be stuck.
    val allowed = when (val owner = store.read(OWNER)) {
      null -> unclaimedAccounts().let { it.isEmpty() || memberPreferenceKey(member) in it }
      else -> isOwner(owner, member)
    }
    if (!allowed) throw PhoneOtherAccount()
    requireSaved(store.write(RELEASED, "true"))
    requireSaved(store.write(ID, null))
    requireSaved(store.write(OWNER, null))
  }

  /**
   * Returns the device identifier, claiming the phone for [member] on first use.
   *
   * @throws PhoneOtherAccount when another member owns it.
   * @throws IllegalStateException when the claim cannot be saved.
   */
  fun claim(member: String): String {
    claimOwner(member)
    return store.read(ID) ?: newId().also { requireSaved(store.write(ID, it)) }
  }

  /**
   * Forgets the identifier, so the next sync registers a new device.
   *
   * @throws PhoneOtherAccount when another member owns it.
   * @throws IllegalStateException when the removal cannot be saved.
   */
  fun reset(member: String) {
    requireOwnerOrNone(member)
    requireSaved(store.write(ID, null))
  }

  private fun requireOwnerOrNone(member: String) {
    val owner = store.read(OWNER)
    if (owner != null) {
      if (!isOwner(owner, member)) throw PhoneOtherAccount()
      return
    }
    val accounts = unclaimedAccounts()
    if (accounts.any { it != memberPreferenceKey(member) }) throw PhoneOtherAccount()
    if (accounts.isEmpty() && store.read(RELEASED) == null && earlierSync()) throw PhoneOwnerUnknown()
  }

  // A release hands the phone on, so data saved before it no longer says who owns the phone.
  private fun unclaimedAccounts(): Set<String> =
    if (store.read(RELEASED) == null) earlierAccounts() else emptySet()

  private fun ownerKey(member: String): String = memberPreferenceKey(ownerIdentity(member))

  // Earlier versions saved the claim for the server address and member together.
  private fun isOwner(owner: String?, member: String): Boolean =
    owner == ownerKey(member) || owner == memberPreferenceKey(member)

  private fun requireSaved(saved: Boolean) {
    check(saved) { "The phone owner setting could not be saved. Check device storage and try again." }
  }

  private companion object {
    const val ID = "device"
    const val OWNER = "owner"
    const val RELEASED = "released"
  }
}
