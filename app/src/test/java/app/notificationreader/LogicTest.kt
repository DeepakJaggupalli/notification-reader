package app.notificationreader

import org.junit.Assert.*
import org.junit.Test

class LogicTest {
    @Test fun otpIsBlocked() {
        assertTrue(Logic.looksLikeOtp("Your OTP is 482910. Do not share it"))
        assertTrue(Logic.looksLikeOtp("G-482910 is your verification code"))
        assertTrue(Logic.looksLikeOtp("WhatsApp code 123-456"))
        assertTrue(Logic.looksLikeOtp("4821"))
    }
    @Test fun normalTextIsNotOtp() {
        assertFalse(Logic.looksLikeOtp("Dinner at 8, come fast"))
        assertFalse(Logic.looksLikeOtp("I paid 2500 for the shoes"))
        assertFalse(Logic.looksLikeOtp("what is the wifi password"))
    }
    @Test fun quietHoursCrossMidnight() {
        assertTrue(Logic.inQuietHours(23 * 60, 22 * 60, 7 * 60))
        assertTrue(Logic.inQuietHours(6 * 60, 22 * 60, 7 * 60))
        assertFalse(Logic.inQuietHours(7 * 60, 22 * 60, 7 * 60))
        assertFalse(Logic.inQuietHours(12 * 60, 22 * 60, 7 * 60))
        assertTrue(Logic.inQuietHours(14 * 60, 13 * 60, 15 * 60))
    }
    @Test fun chatCounterRemoved() {
        assertEquals("Family", Logic.chatName("Family (3 messages)"))
        assertEquals("Cousins (Hyd)", Logic.chatName("Cousins (Hyd)"))
    }
    @Test fun sentences() {
        assertEquals("WhatsApp, Ravi: hi", Logic.sentence("WhatsApp", "Ravi", "Ravi", "hi", false))
        assertEquals("WhatsApp, Ravi in Family: see link", Logic.sentence("WhatsApp", "Family", "~ Ravi", "see https://a.b/c", false))
        assertEquals("WhatsApp, Ravi", Logic.sentence("WhatsApp", "Ravi", "Ravi", "hi", true))
    }
    @Test fun languages() {
        assertEquals("te-IN", Logic.language("నమస్తే"))
        assertEquals("hi-IN", Logic.language("ok नमस्ते"))
        assertNull(Logic.language("hello"))
    }
}
