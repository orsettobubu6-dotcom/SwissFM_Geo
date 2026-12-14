using SwissFm.Application;

// Explicitly opt-in: set SWISSFM_ALARM_WORKER_ENABLED=1 only on a secured deployment.
// Local preview has no device/network commands, no email and no outbound event deliveries.
public sealed class AlarmHostedService(AlarmService alarms,IConfiguration config,ILogger<AlarmHostedService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(config["SWISSFM_ALARM_WORKER_ENABLED"]!="1")return;
        log.LogInformation("Alarm evaluation worker enabled: interval 300 seconds; read-only to OT");
        // v0.4.25: the first (synchronous) evaluation must not hold up the start of the host
        await Task.Yield();
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(5));
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // v0.4.25: every rule is evaluated on its own; failures are reported here, not on the console
                var run=alarms.EvaluateScheduledDetailed(DateOnly.FromDateTime(DateTime.Now));
                if(run.Raised>0)log.LogWarning("New internal alarm cases: {Count}",run.Raised);
                if(run.Failed>0)log.LogError("Alarm rules that could not be evaluated: {Failed} of {Evaluated}; {Errors}",run.Failed,run.Evaluated,string.Join(" | ",run.Errors));
            }
            catch(Exception ex){log.LogError(ex,"Internal alarm evaluation failed; no OT action attempted");}
            try{if(!await timer.WaitForNextTickAsync(stoppingToken))break;}
            catch(OperationCanceledException){break;}
        }
    }
}
