package at.kral.tonwahl;

import android.content.Context;
import android.content.SharedPreferences;
import java.io.IOException;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/** Gespeicherter Wunschzustand und Versand an PC/Laptop. */
final class Store {
    /** Zwei Server: ntfy.sh zählt pro Internetanschluss und lehnt im Mobilfunk manchmal ab. */
    static final String[] SERVERS = {"https://ntfy.sh/", "https://ntfy.adminforge.de/"};
    static final String PHONE = "phone";
    private static Crypto cached;
    private static String cachedCode;
    final SharedPreferences p;

    Store(Context c) {
        p = c.getApplicationContext().getSharedPreferences("tonwahl", Context.MODE_PRIVATE);
        if (!p.contains("code")) p.edit().putString("code", Crypto.newCode()).apply();
    }

    String code() { return p.getString("code", ""); }

    String prettyCode() { return code().replaceAll("(.{4})(?!$)", "$1-"); }

    Crypto crypto() throws Exception {
        synchronized (Store.class) {
            if (cached == null || !code().equals(cachedCode)) { cached = new Crypto(code()); cachedCode = code(); }
            return cached;
        }
    }

    boolean allowed(String id) { return p.getBoolean("allow_" + id, true); }
    void allow(String id, boolean b) { p.edit().putBoolean("allow_" + id, b).apply(); }
    boolean mute() { return p.getBoolean("mute", true); }
    void mute(boolean b) { p.edit().putBoolean("mute", b).apply(); }

    /** Bekannte Computer: [{id,name}] */
    JSONArray devices() {
        try { return new JSONArray(p.getString("devices", "[]")); } catch (JSONException e) { return new JSONArray(); }
    }

    /** true, wenn sich die Liste geändert hat. */
    boolean remember(String id, String name) throws JSONException {
        JSONArray a = devices();
        for (int i = 0; i < a.length(); i++) {
            JSONObject o = a.getJSONObject(i);
            if (o.getString("id").equals(id)) {
                if (o.getString("name").equals(name)) return false;
                o.put("name", name);
                p.edit().putString("devices", a.toString()).apply();
                return true;
            }
        }
        a.put(new JSONObject().put("id", id).put("name", name));
        p.edit().putString("devices", a.toString()).apply();
        return true;
    }

    void forget(String id) {
        JSONArray a = devices(), b = new JSONArray();
        for (int i = 0; i < a.length(); i++) if (!id.equals(a.optJSONObject(i).optString("id"))) b.put(a.opt(i));
        p.edit().putString("devices", b.toString()).remove("allow_" + id).apply();
    }

    /** Sendet den kompletten Zustand. connect = Gerät, das den Kopfhörer jetzt verbinden soll (oder null). Gibt den Zeitstempel zurück. */
    long send(String connect) throws Exception {
        String body;
        long ts;
        synchronized (Store.class) {
            ts = Math.max(System.currentTimeMillis(), p.getLong("ts", 0) + 1);
            p.edit().putLong("ts", ts).apply();
            JSONObject allow = new JSONObject();
            JSONArray d = devices();
            for (int i = 0; i < d.length(); i++) {
                String id = d.getJSONObject(i).getString("id");
                allow.put(id, allowed(id));
            }
            JSONObject m = new JSONObject().put("ts", ts).put("allow", allow).put("mute", mute());
            if (connect != null) m.put("connect", connect);
            body = crypto().encrypt(m.toString());
        }
        Exception err = null;
        boolean ok = false;
        for (String s : SERVERS) {
            try { post(s, body); ok = true; } catch (IOException e) { err = e; }
        }
        if (!ok) throw err;
        return ts;
    }

    private void post(String server, String body) throws Exception {
        HttpURLConnection c = (HttpURLConnection) new URL(server + crypto().topic + "-c").openConnection();
        try {
            c.setConnectTimeout(4000);
            c.setReadTimeout(4000);
            c.setRequestMethod("POST");
            c.setDoOutput(true);
            c.getOutputStream().write(body.getBytes(StandardCharsets.UTF_8));
            int r = c.getResponseCode();
            if (r == 429) throw new IOException("Zu viele Nachrichten heute, bitte später erneut");
            if (r != 200) throw new IOException("Server antwortet mit " + r);
        } finally {
            c.disconnect();
        }
    }
}
