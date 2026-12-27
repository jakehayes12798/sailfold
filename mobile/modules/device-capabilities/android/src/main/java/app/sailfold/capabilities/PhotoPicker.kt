package app.sailfold.capabilities

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.MediaStore
import android.provider.OpenableColumns
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts.PickMultipleVisualMedia
import androidx.activity.result.contract.ActivityResultContracts.PickVisualMedia
import expo.modules.kotlin.activityresult.AppContextActivityResultContract
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL

/** Opens the phone's photo picker for several photos and videos and asks it to leave their location in. */
internal class PhotoPickerRequest : AppContextActivityResultContract<Boolean, ArrayList<String>> {
  /** The input is true where only a photo will do, such as a profile. */
  override fun createIntent(context: Context, input: Boolean): Intent {
    val limit =
      if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) minOf(MAX_PHOTOS, MediaStore.getPickImagesMaxLimit())
      else MAX_PHOTOS
    val media = if (input) PickVisualMedia.ImageOnly else PickVisualMedia.ImageAndVideo
    return PickMultipleVisualMedia(limit)
      .createIntent(context, PickVisualMediaRequest(media))
      // MediaStore.EXTRA_REQUEST_LOCATION_METADATA_ACCESS, spelled out because older compile SDKs lack it.
      // Pickers that do not know it ignore it.
      .putExtra("android.provider.extra.REQUEST_LOCATION_METADATA_ACCESS", true)
  }

  override fun parseResult(input: Boolean, resultCode: Int, intent: Intent?): ArrayList<String> {
    if (resultCode != Activity.RESULT_OK || intent == null) return arrayListOf()
    val clip = intent.clipData
    val uris: List<Uri> =
      if (clip != null) (0 until clip.itemCount).mapNotNull { clip.getItemAt(it).uri }
      else listOfNotNull(intent.data)
    return ArrayList(uris.take(MAX_PHOTOS).map { it.toString() })
  }

  companion object {
    const val MAX_PHOTOS = 20
  }
}

/** Describes and reads only what the picker returned in this run of the app. Nothing is copied to storage. */
internal class PickedPhotos {
  private val picked = mutableSetOf<String>()

  @Synchronized
  fun describe(context: Context, uris: List<String>): List<Map<String, Any?>> =
    uris.map { value ->
      picked.add(value)
      val uri = Uri.parse(value)
      var name: String? = null
      var size: Long? = null
      context.contentResolver
        .query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)
        ?.use { cursor ->
          if (cursor.moveToFirst()) {
            if (!cursor.isNull(0)) name = cursor.getString(0)
            if (!cursor.isNull(1)) size = cursor.getLong(1)
          }
        }
      val type = context.contentResolver.getType(uri) ?: "image/jpeg"
      mapOf(
        "uri" to value,
        "name" to photoName(name, if (type.startsWith("video/")) "video.mp4" else "photo.jpg"),
        "type" to type,
        "size" to size?.toDouble(),
      )
    }

  fun read(context: Context, value: String): ByteArray = open(context, value).use { readPhoto(it) }

  /**
   * Sends a picked video to the home server as it is read, so it is never held whole in memory or copied on the phone.
   * Returns the server's status and reply body.
   */
  fun upload(
    context: Context,
    value: String,
    url: String,
    headers: Map<String, String>,
    metadata: String,
  ): Map<String, Any> {
    check(url.startsWith("https://")) { "Videos are uploaded only over HTTPS. Check the home server address and reconnect." }
    val uri = Uri.parse(value)
    var name: String? = null
    context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
      if (cursor.moveToFirst() && !cursor.isNull(0)) name = cursor.getString(0)
    }
    val type = context.contentResolver.getType(uri) ?: "video/mp4"
    return open(context, value).use {
      postVideo(URL(url).openConnection() as HttpURLConnection, headers, photoName(name, "video.mp4"), type, metadata, it)
    }
  }

  private fun open(context: Context, value: String): InputStream {
    check(synchronized(this) { value in picked }) {
      "That item is no longer selected. Choose it again in the photo picker."
    }
    return checkNotNull(context.contentResolver.openInputStream(Uri.parse(value))) {
      "Android could not open the selected item. Choose it again in the photo picker."
    }
  }
}

internal const val MAX_PHOTO_BYTES = 50 * 1024 * 1024

/** Reads a whole photo, refusing one over the gateway's limit. */
internal fun readPhoto(stream: InputStream, limit: Int = MAX_PHOTO_BYTES): ByteArray {
  val output = ByteArrayOutputStream()
  val buffer = ByteArray(64 * 1024)
  while (true) {
    val count = stream.read(buffer)
    if (count < 0) return output.toByteArray()
    check(output.size() + count <= limit) {
      "This photo exceeds the 50 MB upload limit. Choose a smaller copy."
    }
    output.write(buffer, 0, count)
  }
}

/** A file name the gateway accepts: no folder or control characters, at most 255 characters. */
internal fun photoName(displayName: String?, fallback: String = "photo.jpg"): String {
  val name = displayName.orEmpty().filterNot { it == '/' || it == '\\' || it.isISOControl() }.trim()
  return if (name.isEmpty() || name == "." || name == "..") fallback else name.takeLast(255)
}
