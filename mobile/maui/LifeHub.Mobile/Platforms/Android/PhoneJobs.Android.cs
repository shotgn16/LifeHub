using Android.App;
using Android.App.Job;
using Android.Content;

namespace LifeHub.Mobile.Mobile;

public sealed partial class PhoneJobs
{
    private const int JobId = 7001;

    static partial void PlatformScheduleImpl(int minutes, bool saveBattery, bool wifiOnly)
    {
        var ctx = Platform.AppContext;
        var scheduler = (JobScheduler)ctx.GetSystemService(Context.JobSchedulerService)!;
        if (minutes <= 0) { scheduler.Cancel(JobId); return; }
        var existing = scheduler.GetPendingJob(JobId);
        var interval = (long)TimeSpan.FromMinutes(Math.Max(15, minutes)).TotalMilliseconds;
        // Saving battery: let Android run the check any time in the second half of each interval, so it can batch it
        // with other apps' work instead of waking the phone just for LifeHub.
        var flex = saveBattery ? interval / 2 : (long)TimeSpan.FromMinutes(5).TotalMilliseconds;
        var network = wifiOnly ? NetworkType.Unmetered : NetworkType.Any;
        if (existing is not null && existing.IntervalMillis == interval && existing.FlexMillis == flex &&
            existing.IsRequireBatteryNotLow == saveBattery && existing.NetworkType == network) return;
        var job = new JobInfo.Builder(JobId, new ComponentName(ctx, Java.Lang.Class.FromType(typeof(LifeHubJobService))))
            .SetPeriodic(interval, flex)
            .SetRequiredNetworkType(network)
            .SetRequiresBatteryNotLow(saveBattery)
            .SetPersisted(true)
            .Build();
        scheduler.Schedule(job);
    }
}

/// <summary>Android's background check (every 15 minutes or more, when Android allows; survives restarts).</summary>
[Service(Name = "io.github.shotgn16.lifehub.LifeHubJobService", Permission = "android.permission.BIND_JOB_SERVICE", Exported = true)]
public sealed class LifeHubJobService : JobService
{
    private CancellationTokenSource? _cts;

    public override bool OnStartJob(JobParameters? args)
    {
        // A short, firm limit: a check that hangs (a slow mail server) mustn't keep the phone awake.
        _cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var cts = _cts;
        _ = Task.Run(async () =>
        {
            try
            {
                var jobs = IPlatformApplication.Current?.Services.GetService<PhoneJobs>();
                if (jobs is not null) await jobs.RunBackgroundAsync(cts.Token);
            }
            finally { JobFinished(args, false); }
        });
        return true;   // still working
    }

    public override bool OnStopJob(JobParameters? args)
    {
        _cts?.Cancel();
        return true;   // try again later
    }
}
