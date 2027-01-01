package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** proactive B: Android ping SOCKS/HTTP parse — pure helpers only, no socket. */
class DiagTest {
    @Test fun socksReplyLenByAtyp() {
        assertEquals(10, Latency.socksReplyLen(byteArrayOf(5, 0, 0, 1), 0))          // IPv4 bound
        assertEquals(22, Latency.socksReplyLen(byteArrayOf(5, 0, 0, 4), 0))          // IPv6 bound
        assertEquals(7 + 15, Latency.socksReplyLen(byteArrayOf(5, 0, 0, 3), 15))     // domain bound
        assertEquals(7, Latency.socksReplyLen(byteArrayOf(5, 0, 0, 3), 0))
        assertEquals(-1, Latency.socksReplyLen(byteArrayOf(5, 0, 0, 2), 0))          // unknown ATYP
        assertEquals(-1, Latency.socksReplyLen(byteArrayOf(4, 0, 0, 1), 0))          // not SOCKS5
        assertEquals(-1, Latency.socksReplyLen(byteArrayOf(5, 0, 0), 0))             // short head
        assertEquals(-1, Latency.socksReplyLen(byteArrayOf(5, 0, 0, 3), 256))        // bad domain len
    }

    @Test fun httpStatusExact() {
        assertEquals(204, Latency.httpStatus("HTTP/1.1 204 No Content\r\n\r\n"))
        assertEquals(200, Latency.httpStatus("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n"))
        assertEquals(-1, Latency.httpStatus("HTTP/1.1 2040 Nope\r\n\r\n"))         // not 204
        assertEquals(-1, Latency.httpStatus("garbage\r\n\r\n"))
        assertEquals(-1, Latency.httpStatus(""))
    }

    @Test fun contentLengthAndChunked() {
        assertEquals(123L, Latency.contentLength("HTTP/1.1 200 OK\r\nContent-Length: 123\r\n\r\n"))
        assertEquals(-1L, Latency.contentLength("HTTP/1.1 204 No Content\r\n\r\n"))
        assertEquals(-1L, Latency.contentLength("HTTP/1.1 200 OK\r\nContent-Length: x\r\n\r\n"))
        assertTrue(Latency.isChunked("HTTP/1.1 200 OK\r\nTransfer-Encoding: gzip, chunked\r\n\r\n"))
        assertFalse(Latency.isChunked("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n"))
    }
}
