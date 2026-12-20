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
val youTubeRules = rootProject.layout.projectDirectory.file("../filters/youtube.json")
val copyScriptlets = tasks.register<CopyScriptlets>("copyScriptlets") {
    from(rootProject.layout.projectDirectory.file("../src/Dungaw.Core/Shield/scriptlets.js"))
    into(outputDir)
    // YouTube's ad handling is the desktop's own script, taken out of ShieldService.cs as
    // youtube.js, so the two apps never drift apart. What it looks for is filters/youtube.json,
    // put in as ShieldService.YouTubeScript does.
    inputs.file(shieldService)
    inputs.file(youTubeRules)
    val out = outputDir
    val source = shieldService
    val rulesFile = youTubeRules
    doLast {
        val lines = source.asFile.readLines()
        val method = lines.indexOfFirst { it.contains("static string YouTubeScript(YouTubeRules rules)") }
        val start = lines.withIndex().indexOfFirst { (i, l) -> method in 0 until i && l.trim() == "return \$\$\"\"\"" }
        val end = lines.withIndex().indexOfFirst { (i, l) -> start in 0 until i && l.trim() == "\"\"\";" }
        check(start >= 0 && end > start) { "YouTubeScript not found in ShieldService.cs" }
        val rules = groovy.json.JsonSlurper().parse(rulesFile.asFile) as Map<*, *>
        val data = groovy.json.JsonOutput.toJson(
            mapOf(
                "hosts" to rules["hosts"], "adKeys" to rules["adKeys"], "markers" to rules["playerMarkers"],
                "player" to rules["player"], "adShowing" to rules["adShowing"], "skip" to rules["skipButtons"],
                "hide" to (rules["hide"] as List<*>).joinToString("") { "$it { display: none !important; }\n" },
            )
        )
        val script = lines.subList(start + 1, end).joinToString("\n").replace("{{data}}", data)
        check(script.contains(data)) { "YouTubeScript no longer takes its rules as {{data}}" }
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
