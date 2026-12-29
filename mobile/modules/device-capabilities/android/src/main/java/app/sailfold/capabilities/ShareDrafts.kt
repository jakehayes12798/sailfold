package app.sailfold.capabilities

import java.util.UUID

/**
 * The rules for the audio shares waiting for the member, kept apart from Android so they are tested on the JVM.
 * [T] is the address of a shared file. A share that was refused is held without one, so the member is told about it.
 */
internal class ShareDrafts<T : Any>(private val newId: () -> String = { UUID.randomUUID().toString() }) {
  data class Draft<T>(val id: String, val uri: T?)

  private val drafts = mutableListOf<Draft<T>>()
  private var full = false

  /**
   * Keeps a share. Returns false when that address is already held. At the limit nothing more is kept, and [snapshot]
   * reports the list full until a draft is discarded.
   */
  @Synchronized
  fun add(uri: T?): Boolean {
    if (uri != null && drafts.any { it.uri == uri }) return false
    if (drafts.size >= LIMIT) full = true else drafts.add(Draft(newId(), uri))
    return true
  }

  @Synchronized
  fun discard(id: String) {
    if (drafts.removeAll { it.id == id }) full = false
  }

  /** The drafts in the order shared, and whether a share was turned away for lack of room. */
  @Synchronized
  fun snapshot(): Pair<List<Draft<T>>, Boolean> = drafts.toList() to full

  @Synchronized
  fun uri(id: String): T? = drafts.firstOrNull { it.id == id }?.uri

  companion object {
    const val LIMIT = 5

    /** Only audio that another app serves through a content provider is accepted. */
    fun accepts(type: String?, scheme: String?, authority: String?): Boolean =
      type?.startsWith("audio/", ignoreCase = true) == true && scheme == "content" && !authority.isNullOrBlank()

    /** A draft is `invalid` when the share was refused and `unavailable` once Android no longer lets it be read. */
    fun <T> state(uri: T?, canRead: (T) -> Boolean): String = when {
      uri == null -> "invalid"
      canRead(uri) -> "ready"
      else -> "unavailable"
    }

    /** A name that can be stored: present, not overlong, with no control character or path separator. */
    fun isUsableName(name: String?): Boolean =
      !name.isNullOrBlank() && name.length <= 200 && name.none { it.isISOControl() || it == '/' || it == '\\' }
  }
}
