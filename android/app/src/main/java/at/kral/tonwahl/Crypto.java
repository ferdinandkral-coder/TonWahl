package at.kral.tonwahl;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.util.Arrays;
import java.util.Base64;
import javax.crypto.Cipher;
import javax.crypto.Mac;
import javax.crypto.SecretKeyFactory;
import javax.crypto.spec.IvParameterSpec;
import javax.crypto.spec.PBEKeySpec;
import javax.crypto.spec.SecretKeySpec;

/** Muss exakt zu Crypto.cs passen. ntfy sieht nur verschlüsselte Daten. */
final class Crypto {
    static final String ALPHABET = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    final String topic;
    private final SecretKeySpec enc, mac;

    Crypto(String code) throws Exception {
        byte[] b = SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(
                new PBEKeySpec(code.toCharArray(), "tonwahl-v1".getBytes(StandardCharsets.UTF_8), 100000, 640)).getEncoded();
        enc = new SecretKeySpec(b, 0, 32, "AES");
        mac = new SecretKeySpec(b, 32, 32, "HmacSHA256");
        StringBuilder s = new StringBuilder("tw-");
        for (int i = 64; i < 80; i++) s.append(String.format("%02x", b[i] & 255));
        topic = s.toString();
    }

    static String newCode() {
        SecureRandom r = new SecureRandom();
        StringBuilder s = new StringBuilder();
        for (int i = 0; i < 16; i++) s.append(ALPHABET.charAt(r.nextInt(ALPHABET.length())));
        return s.toString();
    }

    private byte[] hmac(byte[] d, int n) throws Exception {
        Mac m = Mac.getInstance("HmacSHA256");
        m.init(mac);
        m.update(d, 0, n);
        return m.doFinal();
    }

    String encrypt(String text) throws Exception {
        byte[] iv = new byte[16];
        new SecureRandom().nextBytes(iv);
        Cipher c = Cipher.getInstance("AES/CBC/PKCS5Padding");
        c.init(Cipher.ENCRYPT_MODE, enc, new IvParameterSpec(iv));
        byte[] ct = c.doFinal(text.getBytes(StandardCharsets.UTF_8));
        int n = 16 + ct.length;
        byte[] out = Arrays.copyOf(iv, n + 32);
        System.arraycopy(ct, 0, out, 16, ct.length);
        System.arraycopy(hmac(out, n), 0, out, n, 32);
        return Base64.getEncoder().encodeToString(out);
    }

    /** null, wenn die Nachricht nicht mit unserem Code erstellt wurde. */
    String decrypt(String msg) {
        try {
            byte[] a = Base64.getDecoder().decode(msg);
            int n = a.length - 32;
            if (n < 32 || !MessageDigest.isEqual(hmac(a, n), Arrays.copyOfRange(a, n, n + 32))) return null;
            Cipher c = Cipher.getInstance("AES/CBC/PKCS5Padding");
            c.init(Cipher.DECRYPT_MODE, enc, new IvParameterSpec(a, 0, 16));
            return new String(c.doFinal(a, 16, n - 16), StandardCharsets.UTF_8);
        } catch (Exception e) {
            return null;
        }
    }
}
