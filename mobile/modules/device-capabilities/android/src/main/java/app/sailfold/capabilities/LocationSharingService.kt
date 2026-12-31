package app.sailfold.capabilities

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.location.Location
import android.location.LocationListener
import android.location.LocationManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.SystemClock
import org.json.JSONObject
import java.net.URI
import java.time.Instant
import java.util.UUID
import java.util.concurrent.Executors
import javax.net.ssl.HttpsURLConnection

/** Holds one in-memory report for one explicitly started collection session. */
internal object LocationCollection {
  private const val leaseMs = 45 * 60_000L
  private const val retryMs = 60_000L
  private val main = Handler(Looper.getMainLooper())
  private val network = Executors.newSingleThreadExecutor()
  private var active: Collector? = null

  internal fun start(
    context: Context, mode: String, revision: String, url: String, authorization: String,
    intervalSeconds: Int, minimumDistanceMeters: Int
  ) {
    check(mode == "while-using" || mode == "background") {
      "The location mode is invalid. Refresh Household Location and choose a collection mode."
    }
    val uri = URI(url)
    check(uri.scheme == "https" && uri.userInfo == null && uri.host != null &&
      uri.rawPath == "/api/v1/mobile/location" && uri.rawQuery == null && uri.rawFragment == null &&
      authorization.startsWith("Bearer ") && runCatching { UUID.fromString(revision) }.isSuccess) {
      "The home server's location upload address or sign-in is invalid. Reconnect and try again."
    }
    if (active?.mode == "background" && mode == "background") active?.close()
    else stop(context)
    val collector = Collector(context.applicationContext, mode, revision, uri, authorization,
      intervalSeconds.coerceIn(120, 1800) * 1000L, minimumDistanceMeters.coerceIn(0, 1000).toFloat())
    active = collector
    // Checked outside the try below, which would replace this cause with its general message.
    if (mode == "background" && collector.hasPermission() &&
      !context.getSystemService(NotificationManager::class.java).areNotificationsEnabled()) {
      stop(context)
      error("Background location needs visible notifications. Enable Sailfold notifications in Android settings and try again.")
    }
    try {
      if (mode == "background" && collector.hasPermission()) {
        val intent = Intent(context, LocationSharingService::class.java)
        if (Build.VERSION.SDK_INT >= 26) context.startForegroundService(intent)
        else context.startService(intent)
      } else {
        collector.register()
      }
    } catch (_: RuntimeException) {
      stop(context)
      error("Android could not start location sharing. Open Sailfold and check location and notification settings before retrying.")
    }
  }

  internal fun startBackground(): (() -> Unit)? {
    val collector = active
    if (collector == null || collector.mode != "background") return null
    collector.register()
    return { if (active === collector) stop(collector.context) }
  }

  internal fun mode(): String? = active?.mode

  internal fun stop(context: Context, foregroundOnly: Boolean = false) {
    val collector = active ?: return
    if (foregroundOnly && collector.mode != "while-using") return
    active = null
    collector.close()
    if (collector.mode == "background")
      context.stopService(Intent(context, LocationSharingService::class.java))
  }

  private class Collector(
    val context: Context,
    val mode: String,
    private val revision: String,
    private val target: URI,
    private val authorization: String,
    private val interval: Long,
    private val distance: Float,
  ) {
    private val manager = context.getSystemService(LocationManager::class.java)
    private val deadline = SystemClock.elapsedRealtime() + leaseMs
    private val expire = Runnable { if (active === this) stop(context) }
    private val retry = Runnable { send() }
    private val retryProvider = Runnable { registerProvider() }
    private val providerRecovery = LocationProviderRecovery(
      reportUnavailable = { submit(report("unavailable")) },
      scheduleRetry = {
        main.removeCallbacks(retryProvider)
        main.postDelayed(retryProvider, retryMs)
      },
    )
    private var pending: JSONObject? = null
    private var sending = false
    @Volatile private var stopped = false
    private var terminalReport = false

    private val listener = object : LocationListener {
      override fun onLocationChanged(fix: Location) {
        if (ended()) return
        if (!hasPermission()) {
          permissionDenied()
        } else if (fix.hasAccuracy() && fix.accuracy > 0 && fix.accuracy <= 100_000) {
          val point = report("observed", fix.time)
            .put("latitude", fix.latitude)
            .put("longitude", fix.longitude)
            .put("accuracyMeters", fix.accuracy.toDouble())
          submit(point)
        }
      }
      override fun onProviderDisabled(provider: String) {
        if (ended()) return
        manager.removeUpdates(this)
        providerRecovery.registrationFailed()
      }
      // Has a default only from API 30; Android 8 to 10 calls it and throws AbstractMethodError without this.
      override fun onProviderEnabled(provider: String) = Unit
      @Deprecated("Deprecated by Android")
      override fun onStatusChanged(provider: String?, status: Int, extras: android.os.Bundle?) = Unit
    }

    fun hasPermission() = context.checkSelfPermission(Manifest.permission.ACCESS_COARSE_LOCATION) ==
      PackageManager.PERMISSION_GRANTED ||
      context.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED

    fun register() {
      main.removeCallbacks(expire)
      main.postDelayed(expire, leaseMs)
      registerProvider()
    }

    private fun registerProvider() {
      if (ended()) return
      if (!hasPermission()) {
        permissionDenied()
        return
      }
      val enabled = manager.getProviders(true)
      val providers = listOf("fused", LocationManager.NETWORK_PROVIDER, LocationManager.GPS_PROVIDER)
      val provider = providers.firstOrNull {
        it in enabled && (it != LocationManager.GPS_PROVIDER ||
          context.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED)
      }
      if (provider == null) {
        providerRecovery.registrationFailed()
        return
      }
      try {
        manager.requestLocationUpdates(provider, interval, distance, listener, Looper.getMainLooper())
        main.removeCallbacks(retryProvider)
        providerRecovery.registered()
      } catch (_: SecurityException) {
        permissionDenied()
      } catch (_: IllegalArgumentException) {
        providerRecovery.registrationFailed()
      }
    }

    fun close() {
      stopped = true
      pending = null
      main.removeCallbacks(expire)
      main.removeCallbacks(retry)
      main.removeCallbacks(retryProvider)
      manager.removeUpdates(listener)
    }

    private fun permissionDenied() {
      main.removeCallbacks(retryProvider)
      manager.removeUpdates(listener)
      terminalReport = true
      submit(report("permission-denied"))
    }

    private fun report(state: String, time: Long = System.currentTimeMillis()) = JSONObject()
      .put("revision", revision)
      .put("mode", mode)
      .put("state", state)
      .put("observedAt", Instant.ofEpochMilli(time).toString())

    private fun submit(report: JSONObject) {
      if (stopped) return
      pending = report
      send()
    }

    private fun send() {
      if (ended() || sending) return
      if (!terminalReport && !hasPermission()) {
        permissionDenied()
        return
      }
      val report = pending ?: return
      sending = true
      network.execute {
        if (stopped) return@execute
        val status = try {
          val connection = target.toURL().openConnection() as HttpsURLConnection
          try {
            connection.instanceFollowRedirects = false
            connection.useCaches = false
            connection.requestMethod = "POST"
            connection.connectTimeout = 10_000
            connection.readTimeout = 10_000
            connection.setRequestProperty("Authorization", authorization)
            connection.setRequestProperty("Content-Type", "application/json")
            connection.setRequestProperty("Cache-Control", "no-store")
            connection.setRequestProperty("Sailfold-Platform", "android")
            connection.doOutput = true
            connection.outputStream.use { it.write(report.toString().toByteArray(Charsets.UTF_8)) }
            connection.responseCode
          } finally {
            connection.disconnect()
          }
        } catch (_: Exception) { 0 }
        main.post {
          sending = false
          if (stopped) return@post
          when {
            status in 200..299 -> {
              if (pending === report) pending = null
              if (terminalReport && pending == null) stop(context) else send()
            }
            status == 0 || status == 429 || status >= 500 -> {
              main.removeCallbacks(retry)
              main.postDelayed(retry, retryMs)
            }
            else -> stop(context)
          }
        }
      }
    }

    private fun ended(): Boolean {
      if (stopped) return true
      if (SystemClock.elapsedRealtime() < deadline) return false
      if (active === this) stop(context)
      return true
    }
  }
}

/** Keeps explicitly started background sharing visible while Android permits location collection. */
class LocationSharingService : Service() {
  private var release: (() -> Unit)? = null

  override fun onBind(intent: Intent?): IBinder? = null

  override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
    if (intent == null || intent.action == "app.sailfold.STOP_LOCATION" || LocationCollection.mode() != "background") {
      LocationCollection.stop(this)
      stopSelf()
      return START_NOT_STICKY
    }
    try {
      val channel = "sailfold_location"
      getSystemService(NotificationManager::class.java).createNotificationChannel(
        NotificationChannel(channel, "Household Location", NotificationManager.IMPORTANCE_LOW))
      val stop = PendingIntent.getService(this, 0,
        Intent(this, LocationSharingService::class.java).setAction("app.sailfold.STOP_LOCATION"),
        PendingIntent.FLAG_IMMUTABLE)
      val notification = Notification.Builder(this, channel)
        .setSmallIcon(android.R.drawable.ic_menu_mylocation)
        .setContentTitle("Household Location is on")
        .setContentText("Background updates are best effort.")
        .setOnlyAlertOnce(true)
        .setOngoing(true)
        .addAction(Notification.Action.Builder(null, "Stop this phone", stop).build())
        .build()
      startForeground(12045, notification)
      release = LocationCollection.startBackground()
      if (release == null) stopSelf()
    } catch (_: RuntimeException) {
      LocationCollection.stop(this)
      stopSelf()
    }
    return START_NOT_STICKY
  }

  override fun onDestroy() {
    release?.invoke()
    super.onDestroy()
  }
}
