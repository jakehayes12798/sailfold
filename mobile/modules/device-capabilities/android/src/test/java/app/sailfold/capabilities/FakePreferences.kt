package app.sailfold.capabilities

import android.content.SharedPreferences

/** An in-memory preference file. [commits] sets what a commit reports, and a failed commit saves nothing. */
internal class FakePreferences(private val commits: Boolean = true) : SharedPreferences {
  val saved = HashMap<String, Any?>()

  override fun getAll(): Map<String, *> = saved
  override fun getString(key: String, defValue: String?): String? = saved[key] as String? ?: defValue
  override fun contains(key: String): Boolean = key in saved
  override fun edit(): SharedPreferences.Editor = object : SharedPreferences.Editor {
    private val changes = ArrayList<() -> Unit>()

    override fun putString(key: String, value: String?) = apply { changes += { saved[key] = value } }
    override fun remove(key: String) = apply { changes += { saved.remove(key) } }
    override fun commit(): Boolean {
      if (commits) changes.forEach { it() }
      return commits
    }

    override fun apply() = error("Preferences must be committed, so that a failed write is reported.")
    override fun clear() = error("Not used.")
    override fun putStringSet(key: String, values: MutableSet<String>?) = error("Not used.")
    override fun putInt(key: String, value: Int) = error("Not used.")
    override fun putLong(key: String, value: Long) = error("Not used.")
    override fun putFloat(key: String, value: Float) = error("Not used.")
    override fun putBoolean(key: String, value: Boolean) = error("Not used.")
  }

  override fun getStringSet(key: String, defValues: MutableSet<String>?) = error("Not used.")
  override fun getInt(key: String, defValue: Int) = error("Not used.")
  override fun getLong(key: String, defValue: Long) = error("Not used.")
  override fun getFloat(key: String, defValue: Float) = error("Not used.")
  override fun getBoolean(key: String, defValue: Boolean) = error("Not used.")
  override fun registerOnSharedPreferenceChangeListener(
    listener: SharedPreferences.OnSharedPreferenceChangeListener?,
  ) = error("Not used.")
  override fun unregisterOnSharedPreferenceChangeListener(
    listener: SharedPreferences.OnSharedPreferenceChangeListener?,
  ) = error("Not used.")
}
