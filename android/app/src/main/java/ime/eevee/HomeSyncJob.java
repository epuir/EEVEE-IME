package ime.eevee;

import android.app.job.JobInfo;
import android.app.job.JobParameters;
import android.app.job.JobScheduler;
import android.app.job.JobService;
import android.content.ComponentName;
import android.content.Context;

/** No resident service. The system can batch or defer background checks. */
public final class HomeSyncJob extends JobService {
    static final int ID = 4844;
    private JobParameters running;

    static boolean schedule(Context app) {
        JobScheduler scheduler = app.getSystemService(JobScheduler.class);
        if (scheduler == null) return false;
        try {
            if (!HomeSync.enabled(app)) {
                scheduler.cancel(ID);
                return false;
            }
            if (scheduler.getPendingJob(ID) != null) return true;
            JobInfo periodic = new JobInfo.Builder(ID, new ComponentName(app, HomeSyncJob.class))
                    .setPeriodic(30 * 60_000L).setPersisted(true).build();
            return scheduler.schedule(periodic) == JobScheduler.RESULT_SUCCESS;
        } catch (RuntimeException unavailable) { return false; }
    }

    @Override public boolean onStartJob(JobParameters params) {
        if (!HomeSync.enabled(this)) return false;
        running = params;
        boolean started = HomeSync.request(this, false, true, () -> {
            if (running != params) return;
            running = null;
            jobFinished(params, false);
        });
        if (!started) running = null;
        return started;
    }

    @Override public boolean onStopJob(JobParameters params) {
        if (running == params) {
            running = null;
            HomeSync.cancelBackground();
        }
        return false;
    }
}
