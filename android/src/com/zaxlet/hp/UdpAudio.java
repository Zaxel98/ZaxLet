package com.zaxlet.hp;

import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.SecureRandom;
import javax.crypto.Cipher;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/** Encrypted UDP Opus sender (port 47892) avoiding TCP head-of-line blocking. */
public final class UdpAudio {
    public static final int PORT = 47892;
    private static final byte[] MAGIC = {'Z', 'X', 'A', '1'};
    private static final SecureRandom RNG = new SecureRandom();
    private DatagramSocket sock;
    private InetAddress target;
    private SecretKeySpec keySpec;
    private long seq = 1;

    public synchronized boolean open(String host, String token) {
        close();
        if (host == null || host.isEmpty() || token == null || token.isEmpty()) return false;
        try {
            target = InetAddress.getByName(host);
            byte[] key = MessageDigest.getInstance("SHA-256")
                    .digest(("zaxlet-udp-audio:" + token).getBytes(StandardCharsets.UTF_8));
            keySpec = new SecretKeySpec(key, "AES");
            sock = new DatagramSocket();
            seq = 1;
            return true;
        } catch (Throwable ignored) {
            close();
            return false;
        }
    }

    public synchronized boolean send(byte[] opus) {
        if (sock == null || target == null || keySpec == null || opus == null || opus.length == 0) return false;
        try {
            byte[] nonce = new byte[12];
            RNG.nextBytes(nonce);
            byte[] aad = new byte[12];
            System.arraycopy(MAGIC, 0, aad, 0, 4);
            ByteBuffer.wrap(aad, 4, 8).order(ByteOrder.LITTLE_ENDIAN).putLong(seq++);
            Cipher c = Cipher.getInstance("AES/GCM/NoPadding");
            c.init(Cipher.ENCRYPT_MODE, keySpec, new GCMParameterSpec(128, nonce));
            c.updateAAD(aad);
            byte[] ct = c.doFinal(opus);
            byte[] pkt = new byte[24 + ct.length];
            System.arraycopy(aad, 0, pkt, 0, 12);
            System.arraycopy(nonce, 0, pkt, 12, 12);
            System.arraycopy(ct, 0, pkt, 24, ct.length);
            sock.send(new DatagramPacket(pkt, pkt.length, target, PORT));
            return true;
        } catch (Throwable ignored) {
            return false;
        }
    }

    public synchronized void close() {
        if (sock != null) { try { sock.close(); } catch (Exception ignored) {} sock = null; }
        target = null;
        keySpec = null;
    }
}
