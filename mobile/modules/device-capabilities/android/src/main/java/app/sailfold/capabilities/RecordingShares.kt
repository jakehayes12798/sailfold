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

/** Holds only temporary Android Sharesheet references. No audio is copied, sent, or persisted. */
internal class RecordingShares {
  private val drafts = ShareDrafts<Uri>()
  private var latestIntent = WeakReference<Intent>(null)

  @Synchronized
  fun receive(intent: Intent?): Boolean {
    if (intent?.action != Intent.ACTION_SEND || latestIntent.get() === intent) return false
    latestIntent = WeakReference(intent)

    val uri = try {
      IntentCompat.getParcelableExtra(intent, Intent.EXTRA_STREAM, Uri::class.java)
    } catch (_: RuntimeException) {
      null
    }
    return drafts.add(uri?.takeIf { ShareDrafts.accepts(intent.type, it.scheme, it.authority) })
  }

  fun discard(id: String) = drafts.discard(id)

  fun snapshot(context: Context): Map<String, Any> {
    val (pending, capacityReached) = drafts.snapshot()
    return mapOf(
      "drafts" to pending.map { draft ->
        mapOf("id" to draft.id, "state" to ShareDrafts.state(draft.uri) { canRead(context, it) })
      },
      "full" to capacityReached
    )
  }

  fun uploadSource(context: Context, id: String): Map<String, String> {
    val uri = drafts.uri(id)
    check(uri != null && canRead(context, uri)) {
      "Android could not open this audio share. Share the recording again from Phone."
    }
    val resolver = context.contentResolver
    val name = resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)
      ?.use { cursor -> if (cursor.moveToFirst()) cursor.getString(0) else null }
    val type = resolver.getType(uri)
    check(name != null && ShareDrafts.isUsableName(name)) {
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
