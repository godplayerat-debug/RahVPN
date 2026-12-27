package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Test

/** 0.13.0 Android: versionName/versionCode in build.gradle.kts (mutants: android/ci/vermutants.sh). */
class VersionTest {
    @Test fun version() {
        assertEquals("0.13.0", BuildConfig.VERSION_NAME)
        assertEquals(1300, BuildConfig.VERSION_CODE)
        assertEquals("0.13.0a", BuildId.forVersion(BuildConfig.VERSION_NAME, BuildId.ANDROID))
    }
}
