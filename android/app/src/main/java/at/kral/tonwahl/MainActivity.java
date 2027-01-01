package at.kral.tonwahl;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.content.res.ColorStateList;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.view.Gravity;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;
import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.HashMap;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import org.json.JSONArray;
import org.json.JSONObject;

public class MainActivity extends Activity {
    private static final int GREEN = 0xFF2EC484, RED = 0xFFF0806F, TEXT = 0xFFF1F5F8, DIM = 0xFF9DB0BF, CARD = 0xFF1B242D;
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final ExecutorService net = Executors.newSingleThreadExecutor();
    private final Map<String, JSONObject> status = new HashMap<>();
    private Store store;
    private LinearLayout root;
    private volatile int session; // erhöht sich beim Verlassen, beendet den alten Empfangs-Thread
    private final Map<String, HttpURLConnection> streams = new java.util.concurrent.ConcurrentHashMap<>();
    private int greeted;
    private long sentTs, waitingSince;

    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        store = new Store(this);
        ScrollView s = new ScrollView(this);
        s.setFillViewport(true);
        s.setFitsSystemWindows(true);
        root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(dp(20), dp(24), dp(20), dp(24));
        s.addView(root);
        setContentView(s);
        ResendJob.schedule(this);
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, 1);
    }

    @Override protected void onResume() {
        super.onResume();
        BlockService.sync(this);
        status.clear();
        int my = ++session;
        render();
        for (String s : Store.SERVERS) new Thread(() -> listen(my, s)).start();
        // Falls kein Empfang zustande kommt, trotzdem den Stand senden.
        ui.postDelayed(() -> greet(my), 3000);
    }

    @Override protected void onPause() {
        super.onPause();
        session++;
        for (HttpURLConnection c : streams.values()) new Thread(c::disconnect).start();
        streams.clear();
    }

    @Override protected void onDestroy() { super.onDestroy(); ui.removeCallbacksAndMessages(null); net.shutdown(); }

    // ---- Netz ----
    /** Einmal pro Öffnen den Stand senden, die Computer antworten mit ihrem Status. */
    private void greet(int my) { if (my == session && greeted != my) { greeted = my; send(null); } }

    private void listen(int my, String server) {
        while (my == session) {
            try {
                HttpURLConnection c = (HttpURLConnection) new URL(server + store.crypto().topic + "-s/json").openConnection();
                streams.put(server, c);
                c.setConnectTimeout(8000);
                c.setReadTimeout(100000);
                try (BufferedReader r = new BufferedReader(new InputStreamReader(c.getInputStream(), "UTF-8"))) {
                    String l;
                    while (my == session && (l = r.readLine()) != null) {
                        JSONObject e = new JSONObject(l);
                        if ("open".equals(e.optString("event"))) ui.post(() -> greet(my));
                        if (!"message".equals(e.optString("event"))) continue;
                        String t = store.crypto().decrypt(e.optString("message"));
                        if (t == null) continue;
                        JSONObject o = new JSONObject(t);
                        ui.post(() -> received(o));
                    }
                }
            } catch (Exception ignored) { }
            if (my == session) try { Thread.sleep(3000); } catch (InterruptedException e) { return; }
        }
    }

    private void received(JSONObject o) {
        try {
            String id = o.getString("id");
            status.put(id, o);
            store.remember(id, o.getString("name"));
            render();
        } catch (Exception ignored) { }
    }

    private void send(String connect) {
        waitingSince = System.currentTimeMillis();
        net.execute(() -> {
            try {
                long ts = store.send(connect);
                ui.post(() -> { sentTs = ts; render(); });
            } catch (Exception e) {
                String m = e instanceof java.net.UnknownHostException ? "Kein Internet" : e.getMessage();
                ui.post(() -> Toast.makeText(this, "Nicht gesendet: " + m, Toast.LENGTH_LONG).show());
            }
        });
        ui.postDelayed(this::render, 9000);
    }

    private void only(String id) {
        store.allow(Store.PHONE, id.equals(Store.PHONE));
        JSONArray d = store.devices();
        for (int i = 0; i < d.length(); i++) {
            String x = d.optJSONObject(i).optString("id");
            store.allow(x, x.equals(id));
        }
        changed(id);
    }

    private void toggle(String id, boolean on) { store.allow(id, on); changed(on ? id : null); }

    private void changed(String connect) {
        BlockService.sync(this);
        render();
        send(Store.PHONE.equals(connect) ? null : connect);
    }

    // ---- Oberfläche ----
    private void render() {
        root.removeAllViews();
        root.addView(text("Wer darf Ton abspielen?", 26, TEXT, true));
        root.addView(space(text("Gerät antippen: nur dieses. Schalter: einzeln erlauben oder sperren.", 15, DIM, false), 6, 16));
        card(Store.PHONE, "Dieses Handy", store.allowed(Store.PHONE) ? "Ton erlaubt" : "Gesperrt, Medien werden pausiert", store.allowed(Store.PHONE));
        JSONArray d = store.devices();
        for (int i = 0; i < d.length(); i++) {
            JSONObject o = d.optJSONObject(i);
            String id = o.optString("id");
            card(id, o.optString("name"), describe(id), store.allowed(id));
        }
        if (d.length() == 0)
            root.addView(space(text("Noch kein Computer verbunden. Starte TonWahl.exe am PC und am Laptop und gib dort diesen Code ein:", 15, DIM, false), 12, 0));

        root.addView(space(text("Code für PC und Laptop", 15, DIM, false), 24, 4));
        TextView code = text(store.prettyCode(), 21, TEXT, true);
        code.setTypeface(Typeface.MONOSPACE, Typeface.BOLD);
        code.setTextIsSelectable(true);
        root.addView(code);
        TextView share = text("Code teilen", 16, GREEN, true);
        share.setMinHeight(dp(48));
        share.setGravity(Gravity.CENTER_VERTICAL);
        share.setOnClickListener(v -> startActivity(Intent.createChooser(new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, store.prettyCode()), null)));
        root.addView(share);

        Switch m = new Switch(this);
        m.setText("Gesperrte Computer ganz stumm (auch Lautsprecher)");
        m.setTextColor(TEXT);
        m.setTextSize(16);
        m.setMinHeight(dp(56));
        m.setChecked(store.mute());
        m.setOnCheckedChangeListener((v, on) -> { store.mute(on); send(null); });
        root.addView(space(m, 12, 0));
    }

    private String describe(String id) {
        JSONObject s = status.get(id);
        boolean want = store.allowed(id);
        if (s == null) return System.currentTimeMillis() - waitingSince < 8500 ? "Suche …" : (want ? "Ton erlaubt" : "Gesperrt") + ", gerade nicht erreichbar";
        if (s.optLong("ts") < sentTs) return System.currentTimeMillis() - waitingSince < 8500 ? "Wird umgestellt …" : "Keine Antwort, wird beim nächsten Kontakt umgestellt";
        return (s.optBoolean("allowed") ? "Ton erlaubt" : "Gesperrt") + (s.optBoolean("headset") ? ", Kopfhörer verbunden" : ", Kopfhörer getrennt");
    }

    private void card(String id, String name, String info, boolean on) {
        LinearLayout c = new LinearLayout(this);
        c.setGravity(Gravity.CENTER_VERTICAL);
        c.setPadding(dp(18), dp(16), dp(14), dp(16));
        GradientDrawable g = new GradientDrawable();
        g.setColor(CARD);
        g.setCornerRadius(dp(18));
        if (on) g.setStroke(dp(2), GREEN);
        c.setBackground(new RippleDrawable(ColorStateList.valueOf(0x33FFFFFF), g, null));
        LinearLayout t = new LinearLayout(this);
        t.setOrientation(LinearLayout.VERTICAL);
        t.addView(text(name, 19, TEXT, true));
        t.addView(text(info, 14, on ? GREEN : RED, false));
        c.addView(t, new LinearLayout.LayoutParams(0, -2, 1));
        Switch s = new Switch(this);
        s.setChecked(on);
        s.setMinHeight(dp(48));
        s.setMinWidth(dp(56));
        s.setContentDescription(name + ": Ton erlauben");
        s.setOnCheckedChangeListener((v, x) -> toggle(id, x));
        c.addView(s);
        c.setOnClickListener(v -> only(id));
        if (!id.equals(Store.PHONE)) c.setOnLongClickListener(v -> {
            new AlertDialog.Builder(this).setTitle(name + " entfernen?")
                    .setMessage("Der Computer wird dabei freigegeben. Läuft TonWahl dort noch, taucht er wieder auf.")
                    .setPositiveButton("Entfernen", (a, b) -> { store.forget(id); status.remove(id); render(); send(null); })
                    .setNegativeButton("Abbrechen", null).show();
            return true;
        });
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(-1, -2);
        p.bottomMargin = dp(12);
        root.addView(c, p);
    }

    private TextView text(String s, int sp, int color, boolean bold) {
        TextView t = new TextView(this);
        t.setText(s);
        t.setTextSize(sp);
        t.setTextColor(color);
        if (bold) t.setTypeface(Typeface.DEFAULT_BOLD);
        return t;
    }

    private View space(View v, int top, int bottom) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(-1, -2);
        p.topMargin = dp(top);
        p.bottomMargin = dp(bottom);
        v.setLayoutParams(p);
        return v;
    }

    private int dp(int x) { return Math.round(x * getResources().getDisplayMetrics().density); }
}
