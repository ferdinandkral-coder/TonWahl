package at.kral.tonwahl;

import android.app.job.JobInfo;
import android.app.job.JobParameters;
import android.app.job.JobScheduler;
import android.app.job.JobService;
import android.content.ComponentName;
import android.content.Context;

/** ntfy hebt Nachrichten nur 12 h auf. Alle 6 h neu senden, damit ein lange ausgeschalteter Laptop den aktuellen Stand bekommt. */
public class ResendJob extends JobService {
    static void schedule(Context c) {
        JobScheduler s = c.getSystemService(JobScheduler.class);
        if (s.getPendingJob(1) == null)
            s.schedule(new JobInfo.Builder(1, new ComponentName(c, ResendJob.class)).setPeriodic(6 * 3600_000L)
                    .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY).setPersisted(true).build());
    }

    @Override public boolean onStartJob(JobParameters p) {
        new Thread(() -> {
            boolean retry = false;
            try { new Store(this).send(null); } catch (Exception e) { retry = true; }
            jobFinished(p, retry);
        }).start();
        return true;
    }

    @Override public boolean onStopJob(JobParameters p) { return true; }
}
