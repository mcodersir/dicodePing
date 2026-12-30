import com.android.build.api.variant.FilterConfiguration
import java.nio.file.Files
import java.security.MessageDigest

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
    id("com.jaredsburrows.license")
}

val android9Proof = providers.gradleProperty("dicodeAndroid9Proof").orNull == "true"
val android9Disposable = providers.gradleProperty("dicodeAndroid9DisposableProof").orNull == "true"
if (android9Disposable) {
    require(providers.gradleProperty("dicodeVersion").orNull in setOf("5.1.4", "5.1.5") &&
        providers.gradleProperty("ABI_FILTERS").orNull == "arm64-v8a") {
        "Android 9 disposable proof requires 5.1.4 or 5.1.5 and arm64-v8a."
    }
    require(!providers.gradleProperty("dicodeOwnedWarpStage").isPresent &&
        System.getenv().keys.none { it.startsWith("DICODE_KEY") }) {
        "Android 9 disposable proof cannot use a provider stage or release signing inputs."
    }
}
val android9Release = providers.gradleProperty("dicodeAndroid9Release").orNull == "true"
val approvedFoxWarpStage = providers.gradleProperty("dicodeOwnedWarpStage").orNull?.let {
    val path = file(it).canonicalFile
    require(providers.gradleProperty("dicodeVersion").orNull == "5.1.3") {
        "The dedicated Fox provider is only qualified for the 5.1.3 candidate."
    }
    val requestedAbis = providers.gradleProperty("ABI_FILTERS").orNull?.split(';')
    require((requestedAbis == null || "arm64-v8a" in requestedAbis) &&
        path.resolve("jniLibs/arm64-v8a/libdicode_fox_owned_entry.so").isFile &&
        path.resolve("assets/dicode/fox-owned-entry/allowlist-v1.json").isFile) {
        "The approved Fox provider stage must include the ARM64 executable and signed allowlist asset."
    }
    path
}
// Detached 5.1.4 QA shape only. Never widens the official provider stage guard above.
val qaWarp514Path = providers.gradleProperty("dicodeOwnedWarpQa514Stage").orNull
val qaWarp514Pin = providers.gradleProperty("dicodeOwnedWarpQa514Sha256").orNull
require((qaWarp514Path == null) == (qaWarp514Pin == null)) {
    "5.1.4 WARP QA requires both the isolated provider stage and its independently verified digest."
}
// A second, strictly unsigned disposable release-shape build. It never uses the
// production stage property and raw non-ARM64 APKs must not be consumed.
val qaWarpShape514Path = providers.gradleProperty("dicodeOwnedWarpShape514Stage").orNull
val qaWarpShape514Pin = providers.gradleProperty("dicodeOwnedWarpShape514Sha256").orNull
require((qaWarpShape514Path == null) == (qaWarpShape514Pin == null) &&
    (qaWarp514Path == null || qaWarpShape514Path == null)) {
    "5.1.4 WARP shape QA requires a matching digest and exactly one QA mode."
}
if (qaWarp514Path != null) {
    require(providers.gradleProperty("dicodeVersion").orNull == "5.1.4" &&
        providers.gradleProperty("ABI_FILTERS").orNull == "arm64-v8a" &&
        !android9Proof && !android9Release && !android9Disposable && approvedFoxWarpStage == null) {
        "5.1.4 WARP QA supports only the ARM64 fdroid debug build (no legacy/official stage)."
    }
}
if (qaWarpShape514Path != null) {
    require(providers.gradleProperty("dicodeVersion").orNull == "5.1.4" &&
        !providers.gradleProperty("ABI_FILTERS").isPresent &&
        !android9Proof && !android9Release && !android9Disposable && approvedFoxWarpStage == null &&
        !providers.gradleProperty("dicodeDebugVersionCode").isPresent) {
        "5.1.4 WARP shape QA requires the default ABI matrix and unsigned fdroid release mode."
    }
}
val validatedQaWarp514Stage = (qaWarp514Path ?: qaWarpShape514Path)?.let {
    require(System.getenv().keys.none { it.startsWith("DICODE_KEY") }) {
        "5.1.4 WARP QA cannot use release signing inputs."
    }
    val root = file(it).absoluteFile
    require(root == root.canonicalFile && root.isDirectory &&
        !root.toPath().startsWith(rootProject.projectDir.parentFile.parentFile.canonicalFile.toPath())) {
        "5.1.4 WARP QA requires a canonical provider stage outside the project."
    }
    val expectedFiles = setOf(
        "jniLibs/arm64-v8a/libdicode_fox_owned_entry.so",
        "assets/dicode/fox-owned-entry/allowlist-v1.json",
        "assets/dicode/fox-owned-entry/LICENSE-Aether-AGPL.txt",
        "owned-warp.sha256",
    )
    val stageRoot = root.toPath()
    Files.walk(stageRoot).use { paths ->
        val files = paths.filter { !Files.isDirectory(it) || Files.isSymbolicLink(it) }.toList()
        require(files.none(Files::isSymbolicLink) &&
            files.map { stageRoot.relativize(it).joinToString("/") }.toSet() == expectedFiles) {
            "5.1.4 WARP QA stage has unexpected files."
        }
    }
    val pin = checkNotNull(qaWarp514Pin ?: qaWarpShape514Pin)
    require(Regex("[a-f0-9]{64}").matches(pin)) { "5.1.4 WARP QA digest is not canonical." }
    fun stageFile(relativePath: String, maxBytes: Long): File {
        val candidate = root.resolve(relativePath)
        require(candidate == candidate.canonicalFile && candidate.isFile && candidate.length() in 1..maxBytes) {
            "5.1.4 WARP QA stage contains an invalid ${candidate.name}."
        }
        return candidate
    }
    val provider = stageFile("jniLibs/arm64-v8a/libdicode_fox_owned_entry.so", 64 * 1024 * 1024L)
    val digest = MessageDigest.getInstance("SHA-256")
    provider.inputStream().use { input ->
        val buffer = ByteArray(64 * 1024)
        while (true) {
            val size = input.read(buffer)
            if (size < 0) break
            check(size > 0) { "5.1.4 WARP QA provider read stalled." }
            digest.update(buffer, 0, size)
        }
    }
    val expectedManifest =
        """{"providers":{"arm64-v8a":{"api":28,"file":"libdicode_fox_owned_entry.so","sha256":"$pin"}},"schema":1}""" + "\n"
    require(digest.digest().joinToString("") { "%02x".format(it) } == pin &&
        stageFile("assets/dicode/fox-owned-entry/allowlist-v1.json", 1024).readText(Charsets.US_ASCII) == expectedManifest &&
        stageFile("owned-warp.sha256", 65).readText(Charsets.US_ASCII) == "$pin\n") {
        "5.1.4 WARP QA provider bytes or allowlist differ from the verified stage."
    }
    stageFile("assets/dicode/fox-owned-entry/LICENSE-Aether-AGPL.txt", 1024 * 1024L)
    root
}
val qaWarp514Stage = validatedQaWarp514Stage?.takeIf { qaWarp514Path != null }
val qaWarpShape514Stage = validatedQaWarp514Stage?.takeIf { qaWarpShape514Path != null }

require(listOf(android9Proof, android9Release, android9Disposable).count { it } <= 1) { "Select only one Android 9 build mode." }
if (android9Proof) {
    val allowedAbis = setOf("arm64-v8a", "x86_64")
    require(providers.gradleProperty("ABI_FILTERS").orNull in allowedAbis) {
        "Android 9 build requires exactly one supported ABI: " + allowedAbis.joinToString()
    }
}
if (android9Release) {
    val allowedAbis = setOf("arm64-v8a", "armeabi-v7a")
    val requestedAbis = providers.gradleProperty("ABI_FILTERS").orNull?.split(';')?.filter { it.isNotBlank() }
    require(!requestedAbis.isNullOrEmpty() && requestedAbis.all { it in allowedAbis }) {
        "Android 9 release mode requires supported ABI(s): " + allowedAbis.joinToString()
    }
}
if (android9Release) {
    require(providers.gradleProperty("dicodeVersion").orNull in setOf("5.1.3", "5.1.4", "5.1.5", "5.1.9", "5.1.91", "5.1.92", "5.1.93", "5.1.94", "5.1.95", "5.1.96", "5.1.97")) {
        "Android 9 release mode requires an explicitly qualified release version: 5.1.3, 5.1.4, 5.1.5, 5.1.9, 5.1.91, 5.1.92, 5.1.93, 5.1.94, 5.1.95, 5.1.96, or 5.1.97."
    }
    require(listOf("DICODE_KEYSTORE_PATH", "DICODE_KEYSTORE_PASSWORD", "DICODE_KEY_ALIAS",
        "DICODE_KEY_PASSWORD").all { !System.getenv(it).isNullOrBlank() }) {
        "An official release signer must be supplied by the release environment."
    }
}

android {
    namespace = "com.v2ray.ang"
    compileSdk = 37
    // Match the native core CI toolchain so AGP finds the same llvm-strip.
    ndkVersion = "29.0.14206865"

    defaultConfig {
        manifestPlaceholders["dicodeLeanbackRequired"] = "false"
        applicationId = "ir.dicode.ping"
        minSdk = if (android9Proof || android9Release || android9Disposable) 24 else 29
        // Target the latest STABLE Android (16, API 36). Targeting a preview
        // SDK made installers on stable devices report compatibility problems.
        targetSdk = 36
        // Monotonic shared version code permits switching architecture without a downgrade.
        val declaredVersion = (project.findProperty("dicodeVersion") as? String)?.takeIf { it.isNotBlank() } ?: "5.1.97"
        versionCode = when (declaredVersion) {
            "5.1.97", "5.1.97-dev" -> 501097
            "5.1.96", "5.1.96-dev" -> 501096
            "5.1.95", "5.1.95-dev" -> 501095
            "5.1.94", "5.1.94-dev" -> 501094
            "5.1.93", "5.1.93-dev" -> 501093
            "5.1.92", "5.1.92-dev" -> 501092
            "5.1.91", "5.1.91-dev" -> 501091
            "5.1.9", "5.1.9-dev" -> 501009
            "5.1.5", "5.1.5-dev" -> 501005
            "5.1.4", "5.1.4-dev" -> 501004
            "5.1.3" -> 501003
            else -> 501002
        }
        versionName = declaredVersion
        buildConfigField("boolean", "TV_BUILD", "false")

        val abiFilterList = providers.gradleProperty("ABI_FILTERS").orNull?.split(';')
        splits {
            abi {
                isEnable = true
                reset()
                if (!abiFilterList.isNullOrEmpty()) {
                    include(*abiFilterList.toTypedArray())
                } else {
                    include(
                        "arm64-v8a",
                        "armeabi-v7a",
                        "x86_64",
                        "x86"
                    )
                }
                isUniversalApk = !android9Release && !android9Disposable && qaWarp514Stage == null
            }
        }

        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }

    buildTypes {
        getByName("debug") {
            // Same application id as the previous prerelease, so Android treats it as an upgrade.
            signingConfig = signingConfigs.getByName("debug")
            if (qaWarp514Stage != null) applicationIdSuffix = ".warpqa514"
        }
        release {
            isMinifyEnabled = false
            signingConfig = if (android9Disposable || qaWarpShape514Stage != null) null else signingConfigs.maybeCreate("dicodeRelease").apply {
                storeFile = System.getenv("DICODE_KEYSTORE_PATH")?.let(::file)
                storePassword = System.getenv("DICODE_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("DICODE_KEY_ALIAS")
                keyPassword = System.getenv("DICODE_KEY_PASSWORD")
                enableV1Signing = true
                enableV2Signing = true
                enableV3Signing = true
            }
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
        }
    }

    flavorDimensions.add("distribution")
    productFlavors {
        create("fdroid") {
            dimension = "distribution"
            applicationIdSuffix = ".fdroid"
            // Keep the install flavor for repository compatibility, but never
            // expose the upstream distribution name in DicodePing UI or assets.
            buildConfigField("String", "DISTRIBUTION", "\"DicodePing\"")
        }
        create("playstore") {
            dimension = "distribution"
            buildConfigField("String", "DISTRIBUTION", "\"Play Store\"")
        }
        create("tv") {
            manifestPlaceholders["dicodeLeanbackRequired"] = "true"
            dimension = "distribution"
            applicationIdSuffix = ".tv"
            buildConfigField("String", "DISTRIBUTION", "\"Android TV\"")
            buildConfigField("boolean", "TV_BUILD", "true")
        }
    }

    sourceSets {
        getByName("main") {
            jniLibs.directories.add("libs")
        }
        qaWarp514Stage?.let { stage ->
            maybeCreate("fdroidDebug").apply {
                jniLibs.directories.add(stage.resolve("jniLibs").path)
                assets.directories.add(stage.resolve("assets").path)
            }
        }
        qaWarpShape514Stage?.let { stage ->
            maybeCreate("fdroidRelease").apply {
                jniLibs.directories.add(stage.resolve("jniLibs").path)
                assets.directories.add(stage.resolve("assets").path)
            }
        }
        approvedFoxWarpStage?.let { stage ->
            // No provider is present in Play, Android TV, or ordinary builds.
            getByName("fdroid") {
                jniLibs.directories.add(stage.resolve("jniLibs").path)
                assets.directories.add(stage.resolve("assets").path)
            }
        }
    }

    compileOptions {
        isCoreLibraryDesugaringEnabled = true
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        resValues = true
        buildConfig = true
        compose = true
    }

    androidResources {
        generateLocaleConfig = true
        localeFilters += listOf(
            "en",
            "vi",
            "ru",
            "fa",
            "ar",
            "bn",
            "bqi-rIR"
        )
    }

    packaging {
        jniLibs {
            useLegacyPackaging = true
            // The final package verifier compares the exact staged provider digest.
            if (approvedFoxWarpStage != null || validatedQaWarp514Stage != null) keepDebugSymbols.add("**/libdicode_fox_owned_entry.so")
        }
    }

    testOptions {
        unitTests.all {
            it.useJUnitPlatform()
            // Treat Jupiter discovery warnings as failures: JUnit 4 failed on an invalid @Test
            // method, such as one that returns a value, while Jupiter only warns and skips it.
            // The key is @API(status = EXPERIMENTAL) in JUnit 6; after a JUnit upgrade, check
            // that a temporary `@Test fun probe() = 1` still fails the unit test task.
            it.systemProperty("junit.platform.discovery.issue.severity.critical", "WARNING")
        }
    }

}

kotlin {
    compilerOptions {
        jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17)
    }
}

androidComponents {
    if (qaWarp514Stage != null) {
        beforeVariants { variant ->
            variant.enable = variant.buildType == "debug" &&
                variant.productFlavors.any { it.first == "distribution" && it.second == "fdroid" }
        }
    }
    if (qaWarpShape514Stage != null) {
        beforeVariants { variant ->
            variant.enable = variant.buildType == "release" &&
                variant.productFlavors.any { it.first == "distribution" && it.second == "fdroid" }
        }
    }
    if (android9Proof || android9Release || android9Disposable) {
        beforeVariants { variant ->
            variant.enable = variant.buildType == (if (android9Release || android9Disposable) "release" else "debug") &&
                variant.productFlavors.any { it.first == "distribution" && it.second == "fdroid" }
        }
    }
    onVariants { variant ->
        val distribution = variant.productFlavors.single { it.first == "distribution" }.second
        val tvPrefix = if (distribution == "tv") "tv-" else ""
        variant.outputs.forEach { output ->
            val abi = output.filters.singleOrNull { it.filterType == FilterConfiguration.FilterType.ABI }?.identifier ?: "universal"
            // The emulator upgrade lane needs a larger code without changing any release build.
            val developmentCode = if (distribution == "fdroid" && variant.buildType == "debug") {
                project.providers.gradleProperty("dicodeDebugVersionCode").orNull?.let {
                    it.toInt().also { value -> require(value in 1..21_000_000) }
                }
            } else null
            val code = developmentCode ?: output.versionCode.get()
            val name = output.versionName.get()
            val editionPrefix = if (android9Release) "android9-optimized-" else tvPrefix
            output.outputFileName.set(if (qaWarp514Stage != null) "qa-fox-warp-${name}-${abi}.apk"
                else if (qaWarpShape514Stage != null) {
                    if (abi in setOf("arm64-v8a", "universal")) "qa-warp-shape-unsigned-${name}-${abi}.apk"
                    else "qa-warp-shape-discard-${name}-${abi}.apk"
                }
                else if (android9Disposable) "qa-disposable-unsigned-${name}-api28-${abi}.apk"
                else "DicodePing-${name}-${editionPrefix}${abi}.apk")
            // Preserve all published version codes across build systems and architecture choices.
            output.versionCode.set(if (distribution == "playstore") 4_000_000 + code else 100 * code + 5_000_000)
        }
    }
}

dependencies {
    implementation("androidx.webkit:webkit:1.18.0")
    // Core Libraries
    implementation(fileTree(mapOf("dir" to "libs", "include" to listOf("*.aar", "*.jar"))))

    // AndroidX Core Libraries
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.appcompat)

    // Compose Libraries
    implementation(platform(libs.androidx.compose.bom))
    androidTestImplementation(platform(libs.androidx.compose.bom))
    androidTestImplementation("androidx.compose.ui:ui-test-junit4")
    debugImplementation("androidx.compose.ui:ui-test-manifest")

    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.foundation)
    implementation("dev.chrisbanes.haze:haze:1.7.3")
    implementation(libs.androidx.compose.material3)
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation(libs.lifecycle.runtime.compose)
    implementation(libs.coil.compose)

    debugImplementation(libs.androidx.compose.ui.tooling)

    // Data and Storage Libraries
    implementation(libs.mmkv.static)
    implementation(libs.gson)
    implementation(libs.okhttp)

    // Reactive and Utility Libraries
    implementation(libs.kotlinx.coroutines.android)
    implementation(libs.kotlinx.coroutines.core)

    // QR Code: CameraX + ZXing
    // CameraX and WorkManager expose ListenableFuture in their public API.
    implementation("com.google.guava:guava:33.5.0-android")
    implementation(libs.camerax.core)
    implementation(libs.camerax.camera2)
    implementation(libs.camerax.lifecycle)
    implementation(libs.camerax.compose)
    implementation(libs.core) // zxing core

    // AndroidX Lifecycle and Architecture Components
    implementation(libs.lifecycle.viewmodel.ktx)
    implementation(libs.lifecycle.runtime.ktx)

    // Background Task Libraries
    implementation(libs.work.runtime.ktx)
    implementation(libs.work.multiprocess)

    // Reorderable list
    implementation(libs.reorderable)

    // Testing Libraries
    testImplementation(platform(libs.junit.bom))
    testImplementation(libs.junit.jupiter)
    testRuntimeOnly(libs.junit.platform.launcher)
    androidTestImplementation(libs.androidx.junit)
    androidTestImplementation(libs.androidx.espresso.core)
    testImplementation(libs.mockito.core)
    testImplementation(libs.mockito.kotlin)
    testImplementation(libs.kotlinx.coroutines.test)
    coreLibraryDesugaring(libs.desugar.jdk.libs)
}
