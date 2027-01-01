plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "com.rahvpn.app"
    compileSdk = 34
    defaultConfig {
        applicationId = "com.rahvpn.app"
        minSdk = 24
        targetSdk = 34
        versionCode = 1300
        versionName = "0.13.0"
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
        }
    }
    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName("rel")
        }
    }
    // libaether/libpsiphon/librahoutline/libciadpi.so are really executables: they must be extracted to nativeLibraryDir to be runnable
    packaging { jniLibs { useLegacyPackaging = true; keepDebugSymbols += listOf("**/libaether.so", "**/libpsiphon.so", "**/librahoutline.so", "**/libciadpi.so", "**/libxray.so", "**/libtor.so", "**/liblyrebird.so") } }
    // universal APK + one APK per ABI (smaller downloads)
    splits { abi { isEnable = true; reset(); include("arm64-v8a", "armeabi-v7a", "x86_64"); isUniversalApk = true } }
    buildFeatures { buildConfig = true }
    testOptions { unitTests.isReturnDefaultValues = true }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    kotlinOptions { jvmTarget = "17" }
    lint { checkReleaseBuilds = false; abortOnError = false }
}

dependencies {
    // «مرورگرها»: ProxyController (per-process WebView proxy) + document-start scripts; feature-checked at
    // runtime, the browser refuses to open when the device WebView lacks them (fail-closed).
    implementation("androidx.webkit:webkit:1.12.1")
    // Proton in-app SRP login: bcrypt password hash
    implementation("org.mindrot:jbcrypt:0.4")
    testImplementation("junit:junit:4.13.2")
}
