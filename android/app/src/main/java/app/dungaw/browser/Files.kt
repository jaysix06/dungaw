package app.dungaw.browser

import java.io.File
import java.util.concurrent.Executors

/**
 * Small files in the app's own folder, written on one background thread in the order asked,
 * each through a temporary copy so a crash mid-write never leaves half a file.
 */
class Files(val dir: File) {
    private val io = Executors.newSingleThreadExecutor { Thread(it, "dungaw-files").apply { isDaemon = true } }

    fun file(name: String) = File(dir, name)

    fun read(name: String): String? = file(name).takeIf { it.exists() }?.let { runCatching { it.readText() }.getOrNull() }

    fun readBytes(name: String): ByteArray? = file(name).takeIf { it.exists() }?.let { runCatching { it.readBytes() }.getOrNull() }

    fun write(name: String, text: String) = writeBytes(name, text.toByteArray())

    fun writeBytes(name: String, bytes: ByteArray) {
        io.execute {
            val target = file(name)
            target.parentFile?.mkdirs()
            val tmp = File(target.parentFile, target.name + ".tmp")
            runCatching {
                tmp.writeBytes(bytes)
                if (!tmp.renameTo(target)) {
                    target.delete()
                    tmp.renameTo(target)
                }
            }
        }
    }

    fun delete(name: String) {
        io.execute { file(name).delete() }
    }

    /** Runs [block] after every write asked for so far. */
    fun after(block: () -> Unit) {
        io.execute(block)
    }
}
