package app.sailfold.capabilities

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

class PhotoPickerTest {
  @Test
  fun namesAreSafeForTheGateway() {
    assertEquals("photo.jpg", photoName(null))
    assertEquals("photo.jpg", photoName(".."))
    assertEquals("ab.jpg", photoName("a/b\n.jpg"))
    assertEquals(255, photoName("x".repeat(300) + ".jpg").length)
  }

  @Test
  fun aPhotoOverTheLimitIsRefused() {
    val bytes = byteArrayOf(1, 2, 3)
    assertArrayEquals(bytes, readPhoto(bytes.inputStream(), 3))
    val error = assertThrows(IllegalStateException::class.java) { readPhoto(bytes.inputStream(), 2) }
    assertEquals("This photo exceeds the 50 MB upload limit. Choose a smaller copy.", error.message)
  }
}
