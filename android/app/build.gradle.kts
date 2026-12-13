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
        versionCode = 1005
        versionName = "0.10.5"
    }
    signingConfigs {
        create("rel") {
            storeFile = file(System.getenv("RAH_KEYSTORE") ?: "../keystore/rahvpn-test.jks")
            storePassword = "rahvpn-test"
            keyAlias = "rahvpn"
            keyPassword = "rahvpn-test"
        }
    }
    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName("rel")
        }
    }
    // libaether.so / libpsiphon.so are really executables: it must be extracted to nativeLibraryDir to be runnable
    packaging { jniLibs { useLegacyPackaging = true; keepDebugSymbols += listOf("**/libaether.so", "**/libpsiphon.so") } }
    // universal APK + one APK per ABI (smaller downloads)
    splits { abi { isEnable = true; reset(); include("arm64-v8a", "armeabi-v7a", "x86_64"); isUniversalApk = true } }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    kotlinOptions { jvmTarget = "17" }
    lint { checkReleaseBuilds = false; abortOnError = false }
}
