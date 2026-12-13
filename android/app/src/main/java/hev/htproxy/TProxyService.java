package hev.htproxy;

/** JNI binding for hev-socks5-tunnel 2.20.0 (natives registered to hev/htproxy/TProxyService; 2.18+ return booleans). */
public final class TProxyService {
    public static native boolean TProxyStartService(String configPath, int fd);
    public static native boolean TProxyStopService();
    public static native boolean TProxyIsRunning();
    public static native long[] TProxyGetStats();

    static { System.loadLibrary("hev-socks5-tunnel"); }
}
