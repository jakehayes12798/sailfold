package app.sailfold.capabilities

import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.HttpURLConnection
import java.net.URLEncoder
import java.util.UUID

internal const val MAX_VIDEO_BYTES = 500L * 1024 * 1024

/** Posts one video and its metadata as multipart form data, streaming the file. Redirects are not followed. */
internal fun postVideo(
  connection: HttpURLConnection,
  headers: Map<String, String>,
  fileName: String,
  type: String,
  metadata: String,
  input: InputStream,
  limit: Long = MAX_VIDEO_BYTES,
): Map<String, Any> {
  val boundary = "GuardianEye-" + UUID.randomUUID()
  try {
    connection.requestMethod = "POST"
    connection.doOutput = true
    connection.instanceFollowRedirects = false
    connection.useCaches = false
    connection.connectTimeout = 15_000
    // The server answers after it has received, checked and stored the whole video.
    connection.readTimeout = 180_000
    connection.setChunkedStreamingMode(64 * 1024)
    headers.forEach { (name, value) -> connection.setRequestProperty(name, value) }
    connection.setRequestProperty("Content-Type", "multipart/form-data; boundary=$boundary")
    var refused: IOException? = null
    try {
      connection.outputStream.use { writeVideoForm(it, boundary, fileName, type, metadata, input, limit) }
    } catch (error: IOException) {
      // The server may refuse early and close; its reply says why.
      refused = error
    }
    val status = try { connection.responseCode } catch (error: IOException) { throw refused ?: error }
    val stream = if (status < 400) connection.inputStream else connection.errorStream
    val body = stream?.use { String(it.readNBytesCompat(64 * 1024), Charsets.UTF_8) }.orEmpty()
    // A success reply without the whole form having been sent cannot be trusted.
    if (status < 400 && refused != null) throw refused
    return mapOf("status" to status, "body" to body)
  } catch (error: IOException) {
    throw IllegalStateException(
      "The video did not finish uploading (${error.message ?: error.javaClass.simpleName}). " +
        "Check the connection and retry; the same video is not added twice.",
      error,
    )
  } finally {
    connection.disconnect()
  }
}

/** Writes the form the gateway reads: the file, then its metadata. */
internal fun writeVideoForm(
  output: OutputStream,
  boundary: String,
  fileName: String,
  type: String,
  metadata: String,
  input: InputStream,
  limit: Long = MAX_VIDEO_BYTES,
) {
  fun text(value: String) = output.write(value.toByteArray(Charsets.UTF_8))
  // The gateway percent-decodes this, which keeps quotes and non-ASCII names intact.
  val encoded = URLEncoder.encode(fileName, "UTF-8").replace("+", "%20")
  val safeType = type.takeIf { it.matches(Regex("video/[A-Za-z0-9.+-]+")) } ?: "video/mp4"
  text("--$boundary\r\nContent-Disposition: form-data; name=\"file\"; filename=\"$encoded\"\r\nContent-Type: $safeType\r\n\r\n")
  val buffer = ByteArray(64 * 1024)
  var sent = 0L
  while (true) {
    val count = input.read(buffer)
    if (count < 0) break
    sent += count
    check(sent <= limit) { "This video exceeds the 500 MB upload limit. Trim it or choose a smaller copy." }
    output.write(buffer, 0, count)
  }
  check(sent > 0) { "The selected video is empty. Choose it again in the photo picker." }
  text("\r\n--$boundary\r\nContent-Disposition: form-data; name=\"metadata\"\r\n\r\n$metadata\r\n--$boundary--\r\n")
}

// InputStream.readNBytes needs a newer Android than the app supports.
private fun InputStream.readNBytesCompat(limit: Int): ByteArray {
  val output = java.io.ByteArrayOutputStream()
  val buffer = ByteArray(4096)
  while (output.size() < limit) {
    val count = read(buffer, 0, minOf(buffer.size, limit - output.size()))
    if (count < 0) break
    output.write(buffer, 0, count)
  }
  return output.toByteArray()
}
