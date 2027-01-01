package at.kral.tonwahl;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.media.AudioAttributes;
import android.media.AudioFocusRequest;
import android.media.AudioManager;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;

/** Solange das Handy gesperrt ist, hält dieser Dienst den Audiofokus: Andere Apps pausieren dann. */
public class BlockService extends Service {
    private final Handler h = new Handler(Looper.getMainLooper());
    private AudioManager am;
    private AudioFocusRequest req;

    static void sync(Context c) {
        Intent i = new Intent(c, BlockService.class);
        try {
            if (new Store(c).allowed(Store.PHONE)) c.stopService(i); else c.startForegroundService(i);
        } catch (RuntimeException ignored) { } // im Hintergrund nicht erlaubt: beim nächsten Öffnen der App
    }

    @Override public void onCreate() {
        NotificationManager nm = getSystemService(NotificationManager.class);
        nm.createNotificationChannel(new NotificationChannel("block", "Handy gesperrt", NotificationManager.IMPORTANCE_LOW));
        Notification n = new Notification.Builder(this, "block").setSmallIcon(R.drawable.ic_note)
                .setContentTitle("Handy-Ton ist gesperrt").setContentText("Tippen, um ein anderes Gerät zu wählen")
                .setContentIntent(PendingIntent.getActivity(this, 0, new Intent(this, MainActivity.class), PendingIntent.FLAG_IMMUTABLE))
                .setOngoing(true).build();
        startForeground(1, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK);
        am = getSystemService(AudioManager.class);
        req = new AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
                .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
                // Nur bei dauerhaftem Verlust zurückholen; Anrufe, Wecker und Navi bleiben ungestört.
                .setOnAudioFocusChangeListener(f -> { if (f == AudioManager.AUDIOFOCUS_LOSS) { h.removeCallbacks(grab); h.postDelayed(grab, 400); } }, h)
                .build();
        grab.run();
    }

    private final Runnable grab = new Runnable() {
        @Override public void run() {
            if (am.requestAudioFocus(req) != AudioManager.AUDIOFOCUS_REQUEST_GRANTED) h.postDelayed(this, 3000);
        }
    };

    @Override public int onStartCommand(Intent i, int f, int id) { return START_STICKY; }
    @Override public void onDestroy() { h.removeCallbacksAndMessages(null); am.abandonAudioFocusRequest(req); }
    @Override public IBinder onBind(Intent i) { return null; }
}
