import java.io.File
import java.net.URI
import java.util.zip.ZipInputStream
import org.gradle.api.DefaultTask
import org.gradle.api.file.DirectoryProperty
import org.gradle.api.tasks.Internal
import org.gradle.api.tasks.OutputDirectory
import org.gradle.api.tasks.TaskAction

/**
 * Puts Satoshi (Indian Type Foundry, ITF Free Font License) into a generated resource folder.
 * The license allows embedding the font in an app but not handing the file out, a public
 * repository included, so it is never in git: it is copied from the desktop app's
 * Assets/Fonts when that is there, or fetched from Fontshare once.
 */
abstract class FetchSatoshi : DefaultTask() {
    @get:OutputDirectory abstract val outputDir: DirectoryProperty
    @get:Internal abstract val desktopFonts: DirectoryProperty

    @TaskAction
    fun run() {
        val font = outputDir.file("font/satoshi.ttf").get().asFile
        font.parentFile.mkdirs()
        val local = desktopFonts.file("Satoshi-Variable.ttf").get().asFile
        if (local.isFile) {
            local.copyTo(font, overwrite = true)
            return
        }
        logger.lifecycle("Fetching the Satoshi font from Fontshare…")
        val url = URI("https://api.fontshare.com/v2/fonts/download/satoshi").toURL()
        ZipInputStream(url.openStream()).use { zip ->
            while (true) {
                val entry = zip.nextEntry ?: break
                if (entry.name.endsWith("Satoshi-Variable.ttf")) {
                    font.outputStream().use { zip.copyTo(it) }
                    return
                }
            }
        }
        throw IllegalStateException(
            "Fontshare's Satoshi download didn't hold Satoshi-Variable.ttf. Put it in " +
                "${font.parentFile} as satoshi.ttf by hand, from https://www.fontshare.com/fonts/satoshi."
        )
    }
}

