plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "com.rahvpn.app"
    compileSdk = 36   // 0.11.10 (Play Protect / Google target-API rule since 2026-08-31): API 36; edge-to-edge handled in EdgeToEdge.kt
    defaultConfig {
        applicationId = "com.rahvpn.app"
        minSdk = 24
        targetSdk = 36
        versionCode = 1110
        versionName = "0.11.10"
        buildConfigField("String", "GIT_SHA", "\"${(System.getenv("GITHUB_SHA") ?: "local").take(7)}\"")
    }
    signingConfigs {
        // Release key comes ONLY from CI secrets (decoded to a temp file by the workflow). No committed keystore, no fallback.
        create("rel") {
            val ks = System.getenv("RAH_KEYSTORE")
            if (!ks.isNullOrBlank()) {
                storeFile = file(ks)
                storeType = "pkcs12"
                storePassword = System.getenv("RAH_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("RAH_KEY_ALIAS")
                keyPassword = System.getenv("RAH_KEY_PASSWORD")
            }
            // 0.11.10 (Play Protect): all three APK signature schemes with the SAME release key (no key rotation); v1 = old verifiers /
            // scanners, v2 = Android 7+, v3 = Android 9+ (key continuity). AGP 8.10 still leaves v1 (JAR) out for minSdk >= 24 (CI run
            // 50510774992), so the workflow re-signs the release APKs with apksigner --v1/--v2/--v3 (same key) and checks all three.
            enableV1Signing = true
            enableV2Signing = true
            enableV3Signing = true
        }
    }
    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName("rel")
        }
    }
    // libaether/libpsiphon/librahoutline/libciadpi.so are really executables: they must be extracted to nativeLibraryDir to be runnable
    packaging { jniLibs { useLegacyPackaging = true; keepDebugSymbols += listOf("**/libaether.so", "**/libpsiphon.so", "**/librahoutline.so", "**/libciadpi.so", "**/libxray.so", "**/libwarpscout.so") } }
    // universal APK + one APK per ABI (smaller downloads)
    splits { abi { isEnable = true; reset(); include("arm64-v8a", "armeabi-v7a", "x86_64"); isUniversalApk = true } }
    buildFeatures { buildConfig = true }
    testOptions { unitTests.isReturnDefaultValues = true }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    kotlinOptions { jvmTarget = "17" }
    lint { checkReleaseBuilds = false; abortOnError = false }
}

dependencies {
    testImplementation("junit:junit:4.13.2")
}
