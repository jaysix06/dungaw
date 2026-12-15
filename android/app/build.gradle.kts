import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

android {
    namespace = "app.dungaw"
    compileSdk = 36

    defaultConfig {
        applicationId = "app.dungaw"
        minSdk = 29
        targetSdk = 36
        versionCode = 7
        versionName = "0.0.7"
    }

    // The release key stays off git: keystore.properties (ignored) names it and its passwords.
    // Without it, a release build is signed with the debug key, fine for trying but not for
    // publishing, since every update must be signed with the same key.
    val keys = rootProject.file("keystore.properties").takeIf { it.exists() }?.let { f ->
        Properties().apply { f.inputStream().use { load(it) } }
    }
    signingConfigs {
        if (keys != null) {
            create("release") {
                storeFile = rootProject.file(keys.getProperty("storeFile"))
                storePassword = keys.getProperty("storePassword")
                keyAlias = keys.getProperty("keyAlias")
                keyPassword = keys.getProperty("keyPassword")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"))
            signingConfig = signingConfigs.findByName("release") ?: signingConfigs.getByName("debug")
        }
    }

    buildFeatures { compose = true }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    packaging { resources.excludes += "/META-INF/{AL2.0,LGPL2.1}" }
}

val fetchSatoshi = tasks.register<FetchSatoshi>("fetchSatoshi") {
    outputDir.set(layout.buildDirectory.dir("generated/satoshi"))
    desktopFonts.set(rootProject.layout.projectDirectory.dir("../src/Dungaw/Assets/Fonts"))
}

/**
 * The blocker's scriptlet library, copied from the desktop app's Shield folder into a
 * generated assets folder: that file stays the one source of truth for both apps.
 */
abstract class CopyScriptlets : Copy() {
    @get:OutputDirectory abstract val outputDir: DirectoryProperty
}

val shieldService = rootProject.layout.projectDirectory.file("../src/Dungaw/Shield/ShieldService.cs")
val copyScriptlets = tasks.register<CopyScriptlets>("copyScriptlets") {
    from(rootProject.layout.projectDirectory.file("../src/Dungaw.Core/Shield/scriptlets.js"))
    into(outputDir)
    // YouTube's ad handling is the desktop's own script, taken out of ShieldService.cs as
    // youtube.js, so the two apps never drift apart.
    inputs.file(shieldService)
    val out = outputDir
    val source = shieldService
    doLast {
        val lines = source.asFile.readLines()
        val start = lines.indexOfFirst { it.contains("static readonly string YouTubeScript = \$\$\"\"\"") }
        val end = lines.withIndex().indexOfFirst { (i, l) -> i > start && l.trim() == "\"\"\";" }
        check(start >= 0 && end > start) { "YouTubeScript not found in ShieldService.cs" }
        val hosts = Regex("YouTubeHosts =\\s*\\[([^\\]]*)\\]").find(lines.joinToString("\n"))!!.groupValues[1]
        val script = lines.subList(start + 1, end).joinToString("\n")
            .replace("{{JsText.Of(YouTubeHosts)}}", "[" + hosts.trim() + "]")
        check(!script.contains("{{")) { "YouTubeScript has a part the Android build can't fill in" }
        out.get().file("youtube.js").asFile.writeText(script)
    }
}

androidComponents {
    onVariants { variant ->
        variant.sources.res?.addGeneratedSourceDirectory(fetchSatoshi, FetchSatoshi::outputDir)
        variant.sources.assets?.addGeneratedSourceDirectory(copyScriptlets, CopyScriptlets::outputDir)
    }
}

dependencies {
    val bom = platform("androidx.compose:compose-bom:2026.06.01")
    implementation(bom)
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.activity:activity-compose:1.13.0")
    implementation("androidx.webkit:webkit:1.18.0")
    debugImplementation("androidx.compose.ui:ui-tooling")
    implementation("androidx.compose.ui:ui-tooling-preview")
    testImplementation("junit:junit:4.13.2")
}
