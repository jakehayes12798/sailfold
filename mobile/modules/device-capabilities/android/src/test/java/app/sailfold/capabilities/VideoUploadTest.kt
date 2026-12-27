package app.sailfold.capabilities

import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.HttpURLConnection
import java.net.URL
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

private class FakeConnection(
  private val status: Int,
  private val reply: String,
  private val sink: OutputStream = ByteArrayOutputStream(),
) : HttpURLConnection(URL("https://home.example.invalid/attachments/videos")) {
  val sent = mutableMapOf<String, String>()
  val body get() = (sink as ByteArrayOutputStream).toString("UTF-8")
  override fun setRequestProperty(key: String, value: String) { sent[key] = value }
  override fun getOutputStream(): OutputStream = sink
  override fun getResponseCode() = status
  override fun getInputStream(): InputStream = ByteArrayInputStream(reply.toByteArray())
  override fun getErrorStream(): InputStream = ByteArrayInputStream(reply.toByteArray())
  override fun connect() {}
  override fun disconnect() {}
  override fun usingProxy() = false
}

class VideoUploadTest {
  @Test
  fun theFormCarriesTheFileAndItsMetadata() {
    val connection = FakeConnection(200, "{}")
    val result = postVideo(
      connection, mapOf("Authorization" to "Bearer synthetic"), "a \"clip\".mp4", "video/mp4",
      "{\"kind\":\"pet\"}", "synthetic".byteInputStream(),
    )
    assertEquals(200, result["status"])
    assertEquals("Bearer synthetic", connection.sent["Authorization"])
    assertTrue(connection.sent["Content-Type"]!!.startsWith("multipart/form-data; boundary="))
    assertTrue(connection.body.contains("filename=\"a%20%22clip%22.mp4\""))
    assertTrue(connection.body.contains("\r\n\r\nsynthetic\r\n--"))
    assertTrue(connection.body.contains("name=\"metadata\"\r\n\r\n{\"kind\":\"pet\"}\r\n"))
    assertEquals(false, connection.instanceFollowRedirects)
  }

  @Test
  fun aVideoOverTheLimitOrEmptyIsRefused() {
    val large = assertThrows(IllegalStateException::class.java) {
      writeVideoForm(ByteArrayOutputStream(), "b", "a.mp4", "video/mp4", "{}", "abc".byteInputStream(), 2)
    }
    assertTrue(large.message!!.contains("500 MB"))
    val empty = assertThrows(IllegalStateException::class.java) {
      writeVideoForm(ByteArrayOutputStream(), "b", "a.mp4", "video/mp4", "{}", "".byteInputStream())
    }
    assertTrue(empty.message!!.contains("empty"))
  }

  @Test
  fun anEarlyRefusalReportsTheServersReply() {
    val closed = object : OutputStream() {
      override fun write(value: Int) = throw IOException("Synthetic broken pipe")
    }
    val result = postVideo(
      FakeConnection(403, "{\"error\":\"read-only\"}", closed), emptyMap(), "a.mp4", "video/mp4", "{}",
      "abc".byteInputStream(),
    )
    assertEquals(403, result["status"])
    assertTrue((result["body"] as String).contains("read-only"))
    val cut = assertThrows(IllegalStateException::class.java) {
      postVideo(FakeConnection(200, "{}", closed), emptyMap(), "a.mp4", "video/mp4", "{}", "abc".byteInputStream())
    }
    assertTrue(cut.message!!.contains("retry"))
  }
}
