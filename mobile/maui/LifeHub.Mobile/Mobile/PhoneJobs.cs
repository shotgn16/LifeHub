using LifeHub.Integrations.HomeAssistant;

namespace LifeHub.Mobile.Mobile;

/// <summary>
/// What the phone does by itself.
/// <list type="bullet">
/// <item>While the app is open (on its own): LifeHub's usual background jobs — email every few minutes, reminders,
/// Home Assistant lists — exactly as on a server (Settings → Background tasks). They stop as soon as the app goes
/// into the background, so nothing keeps waking the phone; the scheduled check below takes over.</item>
/// <item>When the app is opened: check email straight away (and, connected to a server, fetch its notifications).</item>
/// <item>When the app is closed: a background check every 15/30/60 minutes on Android (JobScheduler), and whenever
/// iOS allows on iPhone and iPad (Background App Refresh). Settings → This phone.</item>
/// </list>
/// </summary>
public sealed partial class PhoneJobs
{
    private readonly IServiceProvider _sp;
    private readonly MobileState _state;
    private bool _started;

    public PhoneJobs(IServiceProvider sp, MobileState state)
    {
        _sp = sp; _state = state;
    }

    public string LastBackgroundRun
    {
        get => Preferences.Default.Get("lastBackground", "");
        private set => Preferences.Default.Set("lastBackground", value);
    }

    public void AppOpened()
    {
        Schedule(_state);
        if (_state.Mode == MobileMode.Device)
        {
            StartInAppJobs();
            if (_state.CheckOnOpen) _sp.GetRequiredService<EmailSyncService>().SyncSoon("opened");
        }
        else if (_state.Mode == MobileMode.Server && _state.CheckOnOpen)
            _ = Task.Run(() => _sp.GetRequiredService<ServerClient>().CheckAsync(openedApp: true));
    }

    private IEnumerable<IHostedService> InAppJobs()
    {
        yield return _sp.GetRequiredService<EmailSyncService>();
        yield return _sp.GetRequiredService<AutomationService>();
        // Home Assistant lists only when Home Assistant is set up (otherwise it would just wake up to do nothing).
        if (_sp.GetRequiredService<HomeAssistantClient>().IsConfigured) yield return _sp.GetRequiredService<HaListSyncService>();
    }

    private void StartInAppJobs()
    {
        if (_started) return;
        _started = true;
        _running = InAppJobs().ToList();
        foreach (var job in _running) _ = job.StartAsync(CancellationToken.None);
    }

    private List<IHostedService> _running = new();

    /// <summary>The app went into the background: stop the in-app jobs (Android's scheduled check takes over).</summary>
    public void AppSleeping()
    {
        if (!_started) return;
        _started = false;
        var jobs = _running;
        _running = new();
        _ = Task.Run(async () =>
        {
            foreach (var job in jobs)
                try { await job.StopAsync(CancellationToken.None); } catch { /* stopping is best effort */ }
        });
    }

    /// <summary>Why a background check should wait to save battery, or null to go ahead.</summary>
    public string? BatteryReasonToWait()
    {
        if (!_state.SaveBattery) return null;
        try
        {
            var battery = Battery.Default;
            var charging = battery.State is BatteryState.Charging or BatteryState.Full;
            if (battery.EnergySaverStatus == EnergySaverStatus.On && !charging) return "Battery Saver is on";
            if (battery.ChargeLevel is >= 0 and < 0.15 && !charging) return "the battery is low";
        }
        catch { /* not available: go ahead */ }
        return null;
    }

    /// <summary>The background check (Android job / iOS refresh): runs once, quickly, then finishes.</summary>
    public async Task RunBackgroundAsync(CancellationToken ct)
    {
        try
        {
            MauiProgram.UseThePhonesPerson(_sp);
            if (BatteryReasonToWait() is { } reason)
            {
                LastBackgroundRun = $"{DateTime.Now:ddd HH:mm} — skipped: {reason}";
                return;
            }
            if (_state.Mode == MobileMode.Device)
            {
                using var system = UserScope.AsSystem();
                var summary = _sp.GetRequiredService<SettingsService>().Current.Background.IsOn(BackgroundJobs.Email)
                    ? await _sp.GetRequiredService<EmailSyncService>().SyncAllAsync(ct) : "email check off";
                await _sp.GetRequiredService<AutomationService>().RunOnceAsync(ct);
                LastBackgroundRun = $"{DateTime.Now:ddd HH:mm} — {summary}";
            }
            else if (_state.Mode == MobileMode.Server)
            {
                var r = await _sp.GetRequiredService<ServerClient>().CheckAsync(openedApp: false, ct);
                LastBackgroundRun = $"{DateTime.Now:ddd HH:mm} — {r}";
            }
        }
        catch (Exception ex) { LastBackgroundRun = $"{DateTime.Now:ddd HH:mm} — failed: {ex.Message}"; }
    }

    /// <summary>(Re)schedules the background check to match Settings → This phone.</summary>
    public static void Schedule(MobileState state) =>
        PlatformScheduleImpl(state.Mode == MobileMode.None ? 0 : state.BackgroundMinutes, state.SaveBattery, state.WifiOnly);

    static partial void PlatformScheduleImpl(int minutes, bool saveBattery, bool wifiOnly);
}
