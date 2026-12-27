package app.sailfold.capabilities

import android.content.ContentResolver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Process
import android.provider.OpenableColumns
import androidx.core.content.IntentCompat
import java.lang.ref.WeakReference
import java.util.UUID

/** Holds only temporary Android Sharesheet references. No audio is copied, sent, or persisted. */
internal class RecordingShares {
  private data class Share(val id: String, val uri: Uri?)
  private val shares = mutableListOf<Share>()
  private var latestIntent = WeakReference<Intent>(null)
  private var full = false

  @Synchronized
  fun receive(intent: Intent?): Boolean {
    if (intent?.action != Intent.ACTION_SEND || latestIntent.get() === intent) return false
    latestIntent = WeakReference(intent)

    val uri = try {
      IntentCompat.getParcelableExtra(intent, Intent.EXTRA_STREAM, Uri::class.java)
    } catch (_: RuntimeException) {
      null
    }
    val accepted = uri?.takeIf {
      intent.type?.startsWith("audio/", ignoreCase = true) == true &&
        it.scheme == ContentResolver.SCHEME_CONTENT &&
        !it.authority.isNullOrBlank()
    }
    if (accepted != null && shares.any { it.uri == accepted }) return false
    if (shares.size >= 5) {
      full = true
      return true
    }
    shares.add(Share(UUID.randomUUID().toString(), accepted))
    return true
  }

  @Synchronized
  fun discard(id: String) {
    if (shares.removeAll { it.id == id }) full = false
  }

  fun snapshot(context: Context): Map<String, Any> {
    val (pending, capacityReached) = synchronized(this) { shares.toList() to full }
    return mapOf(
      "drafts" to pending.map { share ->
        val state = when {
          share.uri == null -> "invalid"
          canRead(context, share.uri) -> "ready"
          else -> "unavailable"
        }
        mapOf("id" to share.id, "state" to state)
      },
      "full" to capacityReached
    )
  }

  fun uploadSource(context: Context, id: String): Map<String, String> {
    val uri = synchronized(this) { shares.firstOrNull { it.id == id }?.uri }
    check(uri != null && canRead(context, uri)) {
      "Android could not open this audio share. Share the recording again from Phone."
    }
    val resolver = context.contentResolver
    val name = resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)
      ?.use { cursor -> if (cursor.moveToFirst()) cursor.getString(0) else null }
    val type = resolver.getType(uri)
    check(!name.isNullOrBlank() && name.length <= 200 && name.none { it.isISOControl() || it == '/' || it == '\\' }) {
      "The audio share has no usable file name. Share the original recording again from Phone."
    }
    return mapOf("uri" to uri.toString(), "name" to name, "type" to (type ?: "application/octet-stream"))
  }

  private fun canRead(context: Context, uri: Uri): Boolean = try {
    val permission = context.checkUriPermission(
      uri, Process.myPid(), Process.myUid(), Intent.FLAG_GRANT_READ_URI_PERMISSION
    )
    permission == PackageManager.PERMISSION_GRANTED &&
      context.contentResolver.openAssetFileDescriptor(uri, "r")?.use { true } == true
  } catch (_: Exception) {
    // External providers can stop serving a temporary share. Recover without logging the URI.
    false
  }
}
