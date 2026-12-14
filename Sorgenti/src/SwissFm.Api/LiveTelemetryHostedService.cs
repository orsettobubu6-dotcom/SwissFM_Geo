using System.Buffers;
using MQTTnet;
using SwissFm.Application;

// v0.4.30 · The network side of live telemetry (ADR 0006). The program connects OUT to an MQTT broker; it never opens a port for
// sensors, so «solo localhost» (ADR 0001) still holds. Off unless SWISSFM_MQTT_HOST is set. Read-only towards the plant: the program
// subscribes and never publishes. Address and password come from the environment and are never written in the database.
public sealed class LiveTelemetryHostedService(LiveTelemetryService live,LiveTelemetryStatus status,IConfiguration config,
    ILogger<LiveTelemetryHostedService> log):BackgroundService
{
    private static readonly TimeSpan SyncEvery=TimeSpan.FromSeconds(15);
    private static readonly TimeSpan MaxBackoff=TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RetryEvery=TimeSpan.FromSeconds(3);
    private const int MaxPending=10000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string host=(config["SWISSFM_MQTT_HOST"]??"").Trim();
        if(host.Length==0)return;
        bool tls=config["SWISSFM_MQTT_TLS"]=="1";
        int port=int.TryParse(config["SWISSFM_MQTT_PORT"],out int p)&&p is > 0 and < 65536?p:tls?8883:1883;
        string user=config["SWISSFM_MQTT_USER"]??"",password=config["SWISSFM_MQTT_PASSWORD"]??"";
        // A stable name: with it the broker keeps the messages that arrive while the program is closed (persistent session, QoS 1).
        string clientId=(config["SWISSFM_MQTT_CLIENT_ID"]??"").Trim();
        if(clientId.Length==0)clientId="swissfm-geo-"+new string(Environment.MachineName.Where(char.IsLetterOrDigit).Take(40).ToArray());
        status.Configure(host+":"+port.ToString(System.Globalization.CultureInfo.InvariantCulture)+(tls?" (TLS)":""));
        log.LogInformation("Live telemetry enabled: broker {Host}:{Port}, TLS {Tls}, client {Client}; subscribe only, nothing is published",host,port,tls,clientId);
        if(!tls&&user.Length>0&&host is not ("localhost" or "127.0.0.1" or "::1"))
            log.LogWarning("The MQTT password travels in clear text to {Host}: set SWISSFM_MQTT_TLS=1 if the broker supports it",host);
        await Task.Yield();   // never hold up the start of the host

        // MQTT 3.1.1 on purpose: every broker speaks it, and «clean session = false» is what makes the broker keep the messages
        // for this client while the program is closed (the library would otherwise start with MQTT 5).
        var builder=new MqttClientOptionsBuilder().WithTcpServer(host,port).WithClientId(clientId).WithCleanSession(false)
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V311)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30)).WithTimeout(TimeSpan.FromSeconds(10));
        if(user.Length>0)builder=builder.WithCredentials(user,password);
        if(tls)builder=builder.WithTlsOptions(o=>o.UseTls());
        var options=builder.Build();

        using var client=new MqttClientFactory().CreateMqttClient();
        var subscribed=new HashSet<string>(StringComparer.Ordinal);
        // A reading that cannot be written (the database is busy or locked by another program) waits here, in memory, and is written
        // as soon as the database answers again. Tried with a real broker: one that does not send an unconfirmed message again exists,
        // so the program does not count on that. Limit of this choice: readings still waiting are lost if the program is closed
        // while the database cannot be written.
        var pending=new System.Collections.Concurrent.ConcurrentQueue<(string Topic,byte[] Payload,DateTime ReceivedUtc,bool Repeat)>();
        client.ApplicationMessageReceivedAsync+=e=>
        {
            var received=DateTime.UtcNow;
            var payload=e.ApplicationMessage.Payload;
            byte[] bytes=payload.Length>LiveTelemetryService.MaxPayloadBytes?Array.Empty<byte>():payload.ToArray();
            bool repeat=e.ApplicationMessage.Retain||e.ApplicationMessage.Dup;
            void Wait(string reason)
            {
                if(pending.Count<MaxPending)
                {
                    pending.Enqueue((e.ApplicationMessage.Topic,bytes,received,repeat));status.Pending(pending.Count);
                    if(reason.Length>0)log.LogError("A live reading could not be stored ({Reason}): it waits in memory and is written again shortly; waiting now: {Count}",reason,pending.Count);
                }
                else{status.Lost();log.LogError("A live reading is LOST: {Max} readings are already waiting for the database",MaxPending);}
            }
            // While older readings wait, a new one waits behind them: the order of arrival is kept.
            if(!pending.IsEmpty){Wait("");return Task.CompletedTask;}
            try{live.Ingest(e.ApplicationMessage.Topic,bytes,received,repeat);}
            catch(Exception ex){Wait(ex.Message);}
            return Task.CompletedTask;
        };
        client.DisconnectedAsync+=e=>
        {
            status.Disconnected(e.Exception?.Message??(e.ClientWasConnected?"connessione chiusa":""),DateTime.UtcNow);
            return Task.CompletedTask;
        };

        void Drain()
        {
            while(pending.TryPeek(out var item))
            {
                try{live.Ingest(item.Topic,item.Payload,item.ReceivedUtc,item.Repeat);}
                catch(Exception){break;}   // still not writable: counted by the service, tried again at the next turn
                pending.TryDequeue(out _);
            }
            status.Pending(pending.Count);
        }
        TimeSpan backoff=TimeSpan.FromSeconds(1);
        bool forget=true;
        while(!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait;
            Drain();
            try
            {
                if(!client.IsConnected)
                {
                    subscribed.Clear();
                    await client.ConnectAsync(options,stoppingToken);
                    log.LogInformation("Connected to the MQTT broker");
                    forget=true;
                }
                status.Connected(DateTime.UtcNow);   // the state follows the connection itself, not the last error of this loop
                // The links may have changed in the pages: subscribe to the new topics, leave the ones no longer linked. An error of the
                // database here is not an error of the broker: it is logged and tried again, and the state stays «connected».
                List<string> wanted,retired;
                try{wanted=live.ActiveTopics();retired=forget?live.RetiredTopics():new();}
                catch(Exception ex) when(ex is not OperationCanceledException)
                {
                    log.LogError("The links to the sensors could not be read ({Reason}); tried again in {Seconds} s",ex.Message,(int)RetryEvery.TotalSeconds);
                    try{await Task.Delay(RetryEvery,stoppingToken);}catch(OperationCanceledException){break;}
                    continue;
                }
                // With a persistent session the broker remembers the subscriptions: the topics unlinked while the program was closed are left here.
                foreach(string topic in retired)
                    await client.UnsubscribeAsync(new MqttClientUnsubscribeOptionsBuilder().WithTopicFilter(topic).Build(),stoppingToken);
                forget=false;
                var refused=new List<string>();
                foreach(string topic in wanted.Where(t=>!subscribed.Contains(t)).ToList())
                {
                    var answer=await client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
                        .WithTopicFilter(f=>f.WithTopic(topic).WithAtLeastOnceQoS()).Build(),stoppingToken);
                    if(answer.Items.Any(i=>(int)i.ResultCode>=0x80)){refused.Add(topic);continue;}   // tried again at the next turn
                    subscribed.Add(topic);
                }
                if(refused.Count>0)log.LogWarning("The broker refuses {Count} subscription(s), first: {Topic}",refused.Count,refused[0]);
                status.Problem(refused.Count==0?"":"Collegato, ma il punto di raccolta rifiuta "+(refused.Count==1?"un indirizzo":refused.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)+" indirizzi")+" dei sensori: controllare i permessi dell'utente del collegamento.");
                foreach(string topic in subscribed.Where(t=>!wanted.Contains(t,StringComparer.Ordinal)).ToList())
                {
                    await client.UnsubscribeAsync(new MqttClientUnsubscribeOptionsBuilder().WithTopicFilter(topic).Build(),stoppingToken);
                    subscribed.Remove(topic);
                }
                backoff=TimeSpan.FromSeconds(1);
                wait=pending.IsEmpty?SyncEvery:RetryEvery;
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception ex)
            {
                status.Disconnected(ex.Message,DateTime.UtcNow);
                log.LogWarning("MQTT broker not reachable ({Reason}); next attempt in {Seconds} s",ex.Message,(int)backoff.TotalSeconds);
                wait=pending.IsEmpty||backoff<RetryEvery?backoff:RetryEvery;
                backoff=backoff+backoff>MaxBackoff?MaxBackoff:backoff+backoff;
            }
            try{await Task.Delay(wait,stoppingToken);}
            catch(OperationCanceledException){break;}
        }
        Drain();   // last attempt for what is still waiting
        if(!pending.IsEmpty)log.LogError("Live readings lost at shutdown because the database could not be written: {Count}",pending.Count);
        try{if(client.IsConnected)await client.DisconnectAsync();}
        catch(Exception){/* shutting down */}
    }
}

// v0.4.30 · The estimates of the people present are computed here every minute from the CO2 readings not used yet, whatever their
// source (live, typed by hand, imported). No network: always on; with no model it does one small read and nothing else.
public sealed class OccupancyHostedService(OccupancyService occupancy,ILogger<OccupancyHostedService> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(60));
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var run=occupancy.ComputePending();
                if(run.Failed>0)log.LogError("Occupancy estimates that could not be computed: {Failed} of {Models}; {Errors}",run.Failed,run.Models,string.Join(" | ",run.Errors));
            }
            catch(Exception ex){log.LogError(ex,"Occupancy estimation failed; it is tried again in a minute");}
            try{if(!await timer.WaitForNextTickAsync(stoppingToken))break;}
            catch(OperationCanceledException){break;}
        }
    }
}
