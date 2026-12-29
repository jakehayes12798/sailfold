package app.sailfold.capabilities

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ShareDraftsTest {
  private fun drafts(): ShareDrafts<String> {
    var next = 0
    return ShareDrafts { (++next).toString() }
  }

  @Test
  fun keepsFiveAndSaysWhenOneWasTurnedAwayUntilRoomIsMade() {
    val shares = drafts()
    repeat(ShareDrafts.LIMIT) { assertTrue(shares.add("content://synthetic/$it")) }
    assertFalse(shares.snapshot().second)

    // Returns true so the member is told the list is full.
    assertTrue(shares.add("content://synthetic/extra"))
    assertEquals(5, shares.snapshot().first.size)
    assertTrue(shares.snapshot().second)

    shares.discard("unknown")
    assertTrue(shares.snapshot().second)
    shares.discard("1")
    assertFalse(shares.snapshot().second)
    assertNull(shares.uri("1"))
    assertEquals("content://synthetic/1", shares.uri("2"))
  }

  @Test
  fun theSameShareIsKeptOnceButEveryRefusedShareIsShown() {
    val shares = drafts()
    assertTrue(shares.add("content://synthetic/one"))
    assertFalse(shares.add("content://synthetic/one"))
    assertTrue(shares.add(null))
    assertTrue(shares.add(null))
    assertEquals(3, shares.snapshot().first.size)
  }

  @Test
  fun acceptsOnlyAudioFromAContentProvider() {
    assertTrue(ShareDrafts.accepts("Audio/mp4", "content", "synthetic.provider"))
    assertFalse(ShareDrafts.accepts("video/mp4", "content", "synthetic.provider"))
    assertFalse(ShareDrafts.accepts(null, "content", "synthetic.provider"))
    assertFalse(ShareDrafts.accepts("audio/mp4", "file", "synthetic.provider"))
    assertFalse(ShareDrafts.accepts("audio/mp4", "content", " "))
    assertFalse(ShareDrafts.accepts("audio/mp4", "content", null))
  }

  @Test
  fun aDraftStopsBeingReadyWhenItCanNoLongerBeRead() {
    assertEquals("invalid", ShareDrafts.state<String>(null) { true })
    assertEquals("ready", ShareDrafts.state("content://synthetic/one") { true })
    assertEquals("unavailable", ShareDrafts.state("content://synthetic/one") { false })
  }

  @Test
  fun refusesNamesThatCannotBeStored() {
    assertTrue(ShareDrafts.isUsableName("synthetic call.m4a"))
    assertTrue(ShareDrafts.isUsableName("a".repeat(200)))
    for (name in listOf(null, "", "  ", "a".repeat(201), "a/b", "a\\b", "a\u0000b")) {
      assertFalse(ShareDrafts.isUsableName(name))
    }
  }
}
