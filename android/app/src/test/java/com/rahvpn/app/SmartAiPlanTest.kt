package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** «کانفیگ رایگان هوشمند»: اولویت meta > google > secure > verified، حکم پروب AI و امتیاز/چرخش. */
class SmartAiPlanTest {

    @Test fun sourcePriorityMetaGoogleSecureVerified() {
        assertEquals(listOf("meta", "google", "secure", "verified"), SmartAiPlan.SOURCES)
        assertTrue(SmartAiPlan.weightOf("meta") > SmartAiPlan.weightOf("google"))
        assertTrue(SmartAiPlan.weightOf("google") > SmartAiPlan.weightOf("secure"))
        assertTrue(SmartAiPlan.weightOf("secure") > SmartAiPlan.weightOf("verified"))
        assertTrue(SmartAiPlan.bonusOf("meta") > SmartAiPlan.bonusOf("google"))
        assertTrue(SmartAiPlan.bonusOf("google") > SmartAiPlan.bonusOf("secure"))
        assertTrue(SmartAiPlan.bonusOf("secure") > SmartAiPlan.bonusOf("verified"))
        assertEquals(0, SmartAiPlan.sourceRank("meta"))
        assertTrue(SmartAiPlan.sourceRank("all") > SmartAiPlan.sourceRank("verified"))  // non-AI last
        assertEquals("muse", SmartAiPlan.PROBES[0].first)   // Muse probed first
    }

    @Test fun manualPriorityDefaultAiOptionalNoneRemovesAdvantage() {
        assertEquals("ai", SmartAiPlan.normalizePriority(null))
        assertEquals("ai", SmartAiPlan.normalizePriority("banana"))
        assertEquals("free", SmartAiPlan.normalizePriority(" FREE "))
        assertEquals("none", SmartAiPlan.normalizePriority("none"))
        assertTrue(SmartAiPlan.aiAdvantage("ai"))
        assertFalse(SmartAiPlan.aiAdvantage("free")); assertFalse(SmartAiPlan.aiAdvantage("none"))
        assertEquals(listOf("ai", "free", "none"), SmartAiPlan.PRIORITIES.map { it.id })
        // none: equal sampling + no source bonus in the final score
        for (src in SmartAiPlan.SOURCES) {
            assertEquals(1, SmartAiPlan.weightOf(src, "none"))
            assertEquals(0.0, SmartAiPlan.bonusOf(src, "none"), 0.0)
        }
        assertEquals(
            SmartAiPlan.score(1000.0, "meta", SmartAiPlan.Verdict.Unknown, "DE", "none"),
            SmartAiPlan.score(1000.0, "verified", SmartAiPlan.Verdict.Unknown, "DE", "none"), 0.0)
        assertTrue(SmartAiPlan.score(1000.0, "meta", SmartAiPlan.Verdict.Unknown, "DE") <
            SmartAiPlan.score(1000.0, "verified", SmartAiPlan.Verdict.Unknown, "DE"))
    }

    @Test fun classifyProbeMarkers() {
        assertEquals(SmartAiPlan.Verdict.Ok,
            SmartAiPlan.classify("muse", 200, "<title>Meta AI</title> Ask Meta AI"))
        assertEquals(SmartAiPlan.Verdict.Ok,
            SmartAiPlan.classify("claude", 200, "Claude by Anthropic"))
        assertEquals(SmartAiPlan.Verdict.Ok,
            SmartAiPlan.classify("chatgpt", 200, "ChatGPT"))
        assertEquals(SmartAiPlan.Verdict.Ok,
            SmartAiPlan.classify("gemini", 200, "Gemini - Google AI"))
        assertEquals(SmartAiPlan.Verdict.Captcha,
            SmartAiPlan.classify("chatgpt", 403, "Verify you are human - captcha"))
        assertEquals(SmartAiPlan.Verdict.Captcha,
            SmartAiPlan.classify("claude", 200, "cf-chl challenge-platform"))
        assertEquals(SmartAiPlan.Verdict.Geo,
            SmartAiPlan.classify("gemini", 200, "Gemini is not available in your country"))
        assertEquals(SmartAiPlan.Verdict.Geo, SmartAiPlan.classify("muse", 451, ""))
        assertEquals(SmartAiPlan.Verdict.Waitlist,
            SmartAiPlan.classify("muse", 200, "Join the waitlist for Meta AI"))
        assertEquals(SmartAiPlan.Verdict.Blocked,
            SmartAiPlan.classify("claude", 403, "Access denied"))
        assertEquals(SmartAiPlan.Verdict.Unknown, SmartAiPlan.classify("claude", 200, "hello"))
        assertEquals(SmartAiPlan.Verdict.Unknown, SmartAiPlan.classify("claude", 0, null))
        // captcha beats an ok marker on the same page
        assertEquals(SmartAiPlan.Verdict.Captcha,
            SmartAiPlan.classify("muse", 200, "Meta AI captcha"))
    }

    @Test fun aggregateAndRotation() {
        assertEquals(SmartAiPlan.Verdict.Ok, SmartAiPlan.aggregate(mapOf(
            "muse" to SmartAiPlan.Verdict.Ok, "chatgpt" to SmartAiPlan.Verdict.Captcha)))
        assertEquals(SmartAiPlan.Verdict.Ok, SmartAiPlan.aggregate(mapOf(
            "claude" to SmartAiPlan.Verdict.Ok, "gemini" to SmartAiPlan.Verdict.Ok,
            "chatgpt" to SmartAiPlan.Verdict.Blocked)))
        assertEquals(SmartAiPlan.Verdict.Captcha, SmartAiPlan.aggregate(mapOf(
            "muse" to SmartAiPlan.Verdict.Captcha, "claude" to SmartAiPlan.Verdict.Unknown)))
        assertEquals(SmartAiPlan.Verdict.Geo, SmartAiPlan.aggregate(mapOf(
            "gemini" to SmartAiPlan.Verdict.Geo, "claude" to SmartAiPlan.Verdict.Unknown)))
        assertEquals(SmartAiPlan.Verdict.Unknown, SmartAiPlan.aggregate(emptyMap()))
        assertTrue(SmartAiPlan.shouldRotate(SmartAiPlan.Verdict.Captcha))
        assertTrue(SmartAiPlan.shouldRotate(SmartAiPlan.Verdict.Blocked))
        assertTrue(SmartAiPlan.shouldRotate(SmartAiPlan.Verdict.Geo))
        assertFalse(SmartAiPlan.shouldRotate(SmartAiPlan.Verdict.Ok))
        assertFalse(SmartAiPlan.shouldRotate(SmartAiPlan.Verdict.Unknown))
        assertFalse(SmartAiPlan.shouldRotate(SmartAiPlan.Verdict.Waitlist))
    }

    @Test fun scoreBonusAndVerdictOrder() {
        val base = 2000.0
        // same base: meta < google < secure < verified < non-AI source
        val scores = listOf("meta", "google", "secure", "verified", "all")
            .map { SmartAiPlan.score(base, it, SmartAiPlan.Verdict.Unknown, "NL") }
        assertEquals(scores.sorted(), scores)
        // meta ok beats a faster secure unknown; meta captcha falls behind verified ok
        assertTrue(SmartAiPlan.score(3000.0, "meta", SmartAiPlan.Verdict.Ok, "DE") <
            SmartAiPlan.score(1000.0, "secure", SmartAiPlan.Verdict.Unknown, "DE"))
        assertTrue(SmartAiPlan.score(1000.0, "meta", SmartAiPlan.Verdict.Captcha, "DE") >
            SmartAiPlan.score(3000.0, "verified", SmartAiPlan.Verdict.Ok, "DE"))
        // preferred exit country is a small bonus, never decisive alone
        assertTrue(SmartAiPlan.score(base, "meta", SmartAiPlan.Verdict.Ok, "US") <
            SmartAiPlan.score(base, "meta", SmartAiPlan.Verdict.Ok, "BR"))
        assertTrue(SmartAiPlan.verdictDelta(SmartAiPlan.Verdict.Ok) <
            SmartAiPlan.verdictDelta(SmartAiPlan.Verdict.Unknown))
        assertTrue(SmartAiPlan.verdictDelta(SmartAiPlan.Verdict.Captcha) <
            SmartAiPlan.verdictDelta(SmartAiPlan.Verdict.Blocked))
    }
}
