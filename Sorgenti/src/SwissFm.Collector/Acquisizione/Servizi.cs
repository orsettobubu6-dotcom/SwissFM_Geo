using System.Buffers;
using System.Collections.Concurrent;
using MQTTnet;
using SwissFm.Collector.ArchivioDati;
using SwissFm.Collector.Impostazioni;

namespace SwissFm.Collector.Acquisizione;

// v0.4.31 · The network side: an MQTT client that connects OUT to the broker and only subscribes (ADR 0006). It never publishes and the
// collector never plays the broker. Written after SwissFm.Api/LiveTelemetryHostedService.cs; the rules of arrival are in Archivio.
// v0.4.35 (design 16.7, 17) · It follows the configuration that is in force NOW (ConfigurazioneViva): a new address of the collection point means a new connection, new sensor addresses
// are subscribed and removed ones are unsubscribed, all without a restart and without losing the readings waiting in memory. With no collection point set it makes no attempt at all.
public sealed class ServizioMqtt(ConfigurazioneViva viva,Archivio archive,StatoCollegamento status,IHostApplicationLifetime lifetime,ILogger<ServizioMqtt> log,TimeProvider time):BackgroundService
{
    private static readonly TimeSpan CheckEvery=TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxBackoff=TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RetryEvery=TimeSpan.FromSeconds(3);
    public const int MaxPending=10000;
    private readonly ConcurrentQueue<(string Topic,byte[] Payload,DateTime ReceivedUtc,bool Repeat,string? Note,DateTime? ConnectedUtc)> pending=new();
    private readonly bool durevole=Environment.GetEnvironmentVariable("SWISSFM_EXPERIMENTAL_DURABLE_MQTT")=="1";
    private int riconnetti;
    private int sessione;
    // MQTTnet may dispatch a backlog before ConnectAsync returns.
    private TaskCompletionSource<bool> pronto=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int scrittureSospese;
    private bool spoolInAttesa;
    private readonly object order=new();   // arrival order: one message at a time, waiting ones first

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // v0.4.34 (design 15.5, aspnet 2) · the page is listening BEFORE the connection to the broker is made: a second copy that cannot take the port never connects
            // (it would drop the session of the copy that is already running, same client name).
            var started=new TaskCompletionSource();
            using(lifetime.ApplicationStarted.Register(()=>started.TrySetResult()))
            using(stoppingToken.Register(()=>started.TrySetCanceled()))
                await started.Task;
            await RunAsync(stoppingToken);
        }
        catch(OperationCanceledException){/* stopping */}
        catch(Exception ex)
        {
            log.LogCritical(ex,"The MQTT service stopped by an unexpected error");
            status.Fermato();   // v0.4.34 (aspnet 12) · the page says it, instead of keeping the last state
        }
    }

    /// <summary>v0.4.35 · What makes a new connection necessary: any change of the collection point (never logged, never shown).</summary>
    private static string Chiave(PuntoDiRaccolta p)=>string.Join("\u0001",p.Indirizzo,p.Porta,p.Utente,p.Password,p.Tls,p.NomeCliente);

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        using var client=new MqttClientFactory().CreateMqttClient();
        var subscribed=new HashSet<string>(StringComparer.Ordinal);
        if(!durevole&&archive.HaUsatoSpoolDurevole())throw new InvalidOperationException("Archivio durevole sperimentale: non è consentita la modalità legacy.");
        if(durevole)archive.AbilitaSpoolDurevole();
        if(durevole)log.LogWarning("Experimental durable MQTT enabled; QoS 0 remains best effort");
        AggiornaAvvisoRicevute();   // R0 REV11 · once at start too: the page says what the ledger holds before the first connection

        client.ApplicationMessageReceivedAsync+=async e=>
        {
            // An MQTT PUBACK must follow the SQLite commit, including in ordinary mode.
            // A failed write is left to the broker's persistent session, never acknowledged in RAM.
            e.AutoAcknowledge=false;
            int generazione=Volatile.Read(ref sessione);
            bool richiedeConferma=(int)e.ApplicationMessage.QualityOfServiceLevel>0;
            try
            {
                if(Volatile.Read(ref riconnetti)!=0)
                {
                    if(!richiedeConferma)status.Persa();
                    return;
                }
                stoppingToken.ThrowIfCancellationRequested();
                var received=time.Utc();   // v0.4.43.1: the clock is the TimeProvider of the program
                var payload=e.ApplicationMessage.Payload;
                bool tooLong=payload.Length>SwissFm.Application.LiveTelemetryService.MaxPayloadBytes;
                byte[] bytes=tooLong?Array.Empty<byte>():payload.ToArray();
                // v0.4.33 · a message that is too long is not read (empty content, so «illeggibile»); the register says only how long it was
                string? note=tooLong?"(messaggio troppo lungo: "+payload.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)+" byte, non conservato)":null;
                string topic=e.ApplicationMessage.Topic;
                bool ripetuto=e.ApplicationMessage.Retain||e.ApplicationMessage.Dup;
                bool nota=await Volatile.Read(ref pronto).Task.WaitAsync(stoppingToken);
                if(Volatile.Read(ref sessione)!=generazione||Volatile.Read(ref riconnetti)!=0)return;
                var consegna=new ConsegnaMqtt(e.PacketIdentifier,e.ApplicationMessage.Dup,e.ApplicationMessage.Retain,nota);
                if(!durevole)
                {
                    if(richiedeConferma)
                    {
                        await RegistraPrimaDiConfermareAsync(topic,bytes,received,consegna,note,status.CollegatoDalUtc,
                            generazione,stoppingToken);
                    }
                    else ReceiveBestEffort(topic,bytes,received,ripetuto,note,status.CollegatoDalUtc);
                }
                else
                {
                    var connected=status.CollegatoDalUtc;
                    var admission=archive.AccodaTrasporto(topic,bytes,received,ripetuto,note,connected,e.ApplicationMessage.Dup&&!e.ApplicationMessage.Retain,richiedeConferma?consegna:null);
                    if(admission==EsitoAccodamento.ConflittoIdentita){log.LogWarning("Producer event ID conflict quarantined; inspect durable archive");status.ProblemaSpool("Conflitto di identità produttore conservato in quarantena.");}
                    if(admission==EsitoAccodamento.IdentitaNonValida){log.LogWarning("Malformed producer identity quarantined");status.ProblemaSpool("Identità produttore non valida in quarantena.");}
                }
                if(richiedeConferma)
                {
                    if(Volatile.Read(ref sessione)!=generazione)return;
                    await e.AcknowledgeAsync(stoppingToken);
                    if(!durevole)status.ProblemaSpool("");
                }
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested)
            {
                // Shutdown does not authorize an acknowledgement.
            }
            catch(Exception ex)
            {
                if(!richiedeConferma)status.Persa();
                Interlocked.Exchange(ref riconnetti,1);
                status.ProblemaSpool("Scrittura o conferma MQTT interrotta. Verificare archivio, spazio e sessione del broker. QoS 0 non garantito.");
                log.LogError(ex,"MQTT write or acknowledgement failed. Reconnecting with the persistent session.");
            }
        };
        client.DisconnectedAsync+=e=>
        {
            Interlocked.Increment(ref sessione);
            Volatile.Read(ref pronto).TrySetResult(false);
            status.Scollegato();
            log.LogWarning("Disconnected from the MQTT broker{Reason}",e.Exception is null?"":" ("+e.Exception.Message+")");
            return Task.CompletedTask;
        };

        TimeSpan backoff=TimeSpan.FromSeconds(1);
        bool forget=true,saidUnset=false;
        string? connectedKey=null;
        while(!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait;
            var changed=viva.ProssimoCambio;   // taken BEFORE the configuration is read: a change in between wakes the pause below
            var config=viva.Corrente;
            var p=config.Punto;
            Drain();
            try
            {
                if(Volatile.Read(ref riconnetti)!=0)
                {
                    if(client.IsConnected)await client.DisconnectAsync();
                    Interlocked.Exchange(ref riconnetti,0);
                }
                if(!p.Impostato)
                {
                    // v0.4.35 (design 17) · no collection point set: «da configurare», no attempt, nothing to log again and again
                    if(client.IsConnected){try{await client.DisconnectAsync();}catch(Exception){/* closing */}}
                    subscribed.Clear();connectedKey=null;
                    status.DaConfigurare(true);
                    if(!saidUnset){saidUnset=true;log.LogInformation("No collection point is set: waiting for it to be set from the page (no connection is tried)");}
                    wait=CheckEvery;
                }
                else
                {
                    saidUnset=false;
                    status.DaConfigurare(false);
                    string key=Chiave(p);
                    if(client.IsConnected&&key!=connectedKey)
                    {
                        // v0.4.35 (design 16.7) · another collection point (address, port, user, password, TLS or name): a new connection
                        log.LogInformation("The collection point changed in the configuration: connecting again");
                        try{await client.DisconnectAsync();}catch(Exception){/* closing */}
                    }
                    if(!client.IsConnected)
                    {
                        status.Scollegato();
                        subscribed.Clear();
                        string label=p.Indirizzo+":"+p.Porta.ToString(System.Globalization.CultureInfo.InvariantCulture)+(p.Tls?" (TLS)":"");
                        log.LogInformation("Collecting from MQTT broker {Broker}, client {Client}; subscribe only, nothing is published",label,p.NomeCliente);
                        if(p.PasswordInChiaro)log.LogWarning("The MQTT password travels in clear text to {Host}: set \"tls\": true if the broker supports it",p.Indirizzo);
                        // MQTT 3.1.1 on purpose, with a persistent session and a stable name: the broker keeps the messages for this client while the program is closed (QoS 1).
                        var builder=new MqttClientOptionsBuilder().WithTcpServer(p.Indirizzo,p.Porta).WithClientId(p.NomeCliente).WithCleanSession(false)
                            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V311)
                            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30)).WithTimeout(TimeSpan.FromSeconds(10));
                        if(p.Utente.Length>0)builder=builder.WithCredentials(p.Utente,p.Password);
                        if(p.Tls)builder=builder.WithTlsOptions(o=>o.UseTls());
                        // v0.4.34 (design 15.1) · the instant of the (re)connection is known here: set before the attempt (a backlog may arrive the moment the broker accepts)
                        // and again when it succeeded. A reading without the clock of the sensor that arrives within the window after it is «ora incerta».
                        status.Collegamento(time.Utc());
                        connectedKey=key;
                        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        Volatile.Write(ref pronto,ready);
                        try
                        {
                            var answer=await client.ConnectAsync(builder.Build(),stoppingToken);
                        // v0.4.35 · only «Success» is a connection (a refusal with a code must never be shown as «collegato»)
                            if(answer.ResultCode!=MQTTnet.MqttClientConnectResultCode.Success)throw new MQTTnet.Adapter.MqttConnectingFailedException("Connecting failed ("+answer.ResultCode+")",null);
                            var known=archive.ApriSessioneMqtt(p.Indirizzo,p.Porta,p.Tls,p.NomeCliente,answer.IsSessionPresent);
                            ready.TrySetResult(known);
                            log.LogInformation("MQTT session present {Resumed}, delivery history known {Known}",answer.IsSessionPresent,known);
                        }
                        catch
                        {
                            Interlocked.Exchange(ref riconnetti,1);
                            ready.TrySetResult(false);
                            throw;
                        }
                        status.Collegamento(time.Utc());
                        log.LogInformation("Connected to the MQTT broker");
                        forget=true;
                    }
                    status.Collegato();
                    var wanted=config.Sensori.Select(s=>s.Indirizzo).Distinct(StringComparer.Ordinal).OrderBy(t=>t,StringComparer.Ordinal).ToList();
                    if(forget)
                    {
                        // The broker remembers subscriptions of a persistent session: a topic removed from the file while the program was closed is left here.
                        try
                        {
                            foreach(string old in archive.AbbonamentiRicordati().Where(t=>!wanted.Contains(t,StringComparer.Ordinal)))
                            {
                                await client.UnsubscribeAsync(new MqttClientUnsubscribeOptionsBuilder().WithTopicFilter(old).Build(),stoppingToken);
                                archive.DimenticaAbbonamento(old);
                                log.LogInformation("Unsubscribed from a topic no longer in the configuration: {Topic}",old);
                            }
                            forget=false;
                        }
                        catch(Exception ex) when(ex is not OperationCanceledException&&client.IsConnected)
                        {
                            log.LogError("The remembered subscriptions could not be read ({Reason}); tried again",ex.Message);
                        }
                    }
                    // v0.4.35 (design 16.7) · a sensor taken away while the program runs: its address is left, as at the next start
                    foreach(string gone in subscribed.Where(t=>!wanted.Contains(t,StringComparer.Ordinal)).ToList())
                    {
                        await client.UnsubscribeAsync(new MqttClientUnsubscribeOptionsBuilder().WithTopicFilter(gone).Build(),stoppingToken);
                        subscribed.Remove(gone);
                        try{archive.DimenticaAbbonamento(gone);}catch(Exception ex){log.LogError("A subscription could not be forgotten ({Reason})",ex.Message);}
                        log.LogInformation("Unsubscribed from a topic taken out of the configuration: {Topic}",gone);
                    }
                    var refused=new List<string>();
                    foreach(string topic in wanted.Where(t=>!subscribed.Contains(t)).ToList())
                    {
                        var answer=await client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter(f=>f.WithTopic(topic).WithAtLeastOnceQoS()).Build(),stoppingToken);
                        if(answer.Items.Any(i=>(int)i.ResultCode>=0x80)){refused.Add(topic);continue;}   // tried again at the next turn
                        subscribed.Add(topic);
                        try{archive.RicordaAbbonamento(topic);}catch(Exception ex){log.LogError("A subscription could not be remembered ({Reason})",ex.Message);}
                    }
                    if(refused.Count>0)log.LogWarning("The broker refuses {Count} subscription(s), first: {Topic}",refused.Count,refused[0]);
                    status.Problema(refused.Count==0?"":"Collegato, ma il punto di raccolta rifiuta "+(refused.Count==1?"un indirizzo":refused.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)+" indirizzi")+" dei sensori: controllare i permessi dell'utente del collegamento.");
                    AggiornaAvvisoRicevute();
                    backoff=TimeSpan.FromSeconds(1);
                    wait=refused.Count>0||!pending.IsEmpty?RetryEvery:CheckEvery;
                    if(durevole&&spoolInAttesa)wait=RetryEvery;
                }
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception ex)
            {
                status.Scollegato();
                status.Fallimento(Prove.Categoria(ex));
                connectedKey=null;
                log.LogWarning("MQTT broker not reachable ({Reason}); next attempt in {Seconds} s",ex.Message,(int)backoff.TotalSeconds);
                wait=pending.IsEmpty||backoff<RetryEvery?backoff:RetryEvery;
                backoff=backoff+backoff>MaxBackoff?MaxBackoff:backoff+backoff;
            }
            // the pause ends early when the configuration changes (a new address, a new sensor)
            using var pause=CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            try{await Task.WhenAny(Task.Delay(wait,pause.Token),changed);}
            catch(OperationCanceledException){break;}
            pause.Cancel();
            if(changed.IsCompleted)backoff=TimeSpan.FromSeconds(1);   // a new configuration is tried at once
        }
        Drain();   // last attempt for what is still waiting
        if(!durevole&&!pending.IsEmpty)log.LogError("Readings lost at shutdown because the file could not be written: {Count}",pending.Count);
        try{if(client.IsConnected)await client.DisconnectAsync();}
        catch(Exception){/* shutting down */}
    }

    // The receive callback stays open while SQLite is temporarily unavailable.
    // The broker retains ownership of the unacknowledged QoS 1 packet. Nothing here
    // enqueues it in the volatile QoS 0 buffer or acknowledges it on a new connection.
    private async Task RegistraPrimaDiConfermareAsync(string topic,byte[] bytes,DateTime received,ConsegnaMqtt delivery,
        string? note,DateTime? connectedUtc,int generazione,CancellationToken stop)
    {
        bool sospesa=false;
        try
        {
            while(Volatile.Read(ref sessione)==generazione)
            {
                stop.ThrowIfCancellationRequested();
                lock(order)
                {
                    if(pending.IsEmpty)
                    {
                        try
                        {
                            // Registra commits the readings or their disposition before returning.
                            var outcome=archive.RegistraQos1(topic,bytes,received,delivery,note,connectedUtc);
                            status.Conta(outcome);
                            return;
                        }
                        catch(Microsoft.Data.Sqlite.SqliteException ex) when(ex.SqliteErrorCode is 5 or 6 or 10 or 13)
                        {
                            // SQLITE_BUSY, LOCKED, IOERR or FULL: keep the same arrival time on retry.
                            // REV7 · the words of the register since v0.4.31 («could not be stored») are kept; the reading now waits at the broker, not in memory.
                            if(!sospesa)log.LogError("A reading could not be stored (SQLite {Code}): the MQTT acknowledgement is withheld, it stays at the broker and is written again shortly; waiting now: {Count}",ex.SqliteErrorCode,pending.Count+scrittureSospese+1);
                        }
                        catch(SpoolSaturoException)
                        {
                            // REV6 · The ordinary receipt ledger (or its quarantine) is full. Backpressure in place, as for a full disk:
                            // no PUBACK, no reconnection storm, an explicit sentence.
                            // R0 REV11 · Receipts now expire by age: each refused attempt lets the expiry go on, and the message passes when there is room.
                            if(!sospesa)log.LogError("MQTT receipt ledger full; PUBACK withheld for new identified events");
                            if(!sospesa)status.ProblemaSpool(FraseRegistroPieno);
                        }
                    }
                    if(!sospesa)
                    {
                        sospesa=true;
                        scrittureSospese++;
                        status.InAttesa(pending.Count+scrittureSospese);
                        // REV7 · no sentence of its own for a busy archive: with «in attesa» above zero the page says, as since v0.4.31, that the archive
                        // cannot be written and the readings wait. Only the full ledger has its own sentence (set above).
                    }
                }
                await Task.Delay(RetryEvery,stop);
            }
        }
        finally
        {
            if(sospesa)
            {
                lock(order)
                {
                    scrittureSospese--;
                    status.InAttesa(pending.Count+scrittureSospese);
                }
            }
        }
    }
    /// <summary>REV6 · The sentence when the ordinary receipt ledger is full (CODING_STANDARDS 12: plain Italian, no internal names).</summary>
    public const string FraseRegistroPieno="Il registro delle consegne MQTT è pieno: i nuovi eventi con identità non vengono confermati e restano presso il punto di raccolta. "+
        "Le letture già salvate non sono toccate. Le ricevute scadute vengono tolte da sole e la conferma riprende appena c'è posto; "+
        "se non basta, accorciare «conservazione_ricevute_giorni» nel file di configurazione oppure preparare un archivio nuovo.";
    /// <summary>REV6 · The early warning (pure), before the ledger is full.</summary>
    public static string FraseRegistroQuasiPieno(long used,long limit)=>
        "Il registro delle consegne MQTT è quasi pieno ("+Swiss(used)+" su "+Swiss(limit)+"). Al limite i nuovi eventi con identità non saranno più confermati: le ricevute scadute vengono tolte da sole; se il numero continua a salire, accorciare «conservazione_ricevute_giorni» nel file di configurazione o preparare un archivio nuovo.";
    /// <summary>R0 REV11 · How many receipts are kept and when they expire (pure; plain Italian, no internal names).</summary>
    public static string FraseRicevute(long used,long limit,int days)=>
        "Registro delle consegne MQTT: "+(used==1?"1 ricevuta conservata":Swiss(used)+" ricevute conservate")+" (al massimo "+Swiss(limit)+"). "+
        "Una ricevuta viene tolta da sola dopo "+(days==1?"1 giorno":Swiss(days)+" giorni")+" di ricezione; il tempo in cui il programma è fermo o non riceve messaggi per più di un'ora non conta.";
    /// <summary>R0 REV11 · The known limit of messages without identity and without time, said to the person (pure). Empty when there are none.</summary>
    public static string FraseSenzaIdentitaNeOra(long count)=>count<=0?"":
        (count==1?"È arrivato 1 messaggio":"Sono arrivati "+Swiss(count)+" messaggi")+" con conferma di consegna ma senza identificativo dell'evento e senza l'ora della misura. "+
        "Per questi messaggi, se il programma si ferma prima di salvarne uno, una ripetizione identica non si può distinguere da una riconsegna dello stesso messaggio e la misura può andare persa. "+
        "Le letture vengono salvate come prima; per togliere questo limite basta che chi invia aggiunga un identificativo dell'evento oppure l'ora della misura.";
    private static string Swiss(long n)=>n.ToString("#,0",System.Globalization.CultureInfo.InvariantCulture).Replace(",","’");
    private void AggiornaAvvisoRicevute()
    {
        if(durevole)return;
        try
        {
            var r=archive.StatoRicevuteMqtt();
            status.RegistroConsegne(r);   // R0 REV11 · what the page shows (receipts kept, messages without identity and without time)
            status.AvvisoRicevute(r.Allerta?FraseRegistroQuasiPieno(r.Usate,r.Limite):"");
        }
        catch(Exception ex){log.LogWarning("The use of the MQTT receipt ledger could not be read ({Reason})",ex.Message);}
    }
    /// <summary>QoS 0 only. Older messages in this bounded, non-durable queue go first.</summary>
    private void ReceiveBestEffort(string topic,byte[] bytes,DateTime received,bool repeat,string? note,DateTime? connectedUtc)
    {
        lock(order)
        {
            void Wait(string reason)
            {
                if(pending.Count<MaxPending)
                {
                    pending.Enqueue((topic,bytes,received,repeat,note,connectedUtc));status.InAttesa(pending.Count+scrittureSospese);
                    if(reason.Length>0)log.LogError("A reading could not be stored ({Reason}): it waits in memory and is written again shortly; waiting now: {Count}",reason,pending.Count);
                }
                else{status.Persa();log.LogError("A reading is LOST: {Max} readings are already waiting for the file",MaxPending);}
            }
            if(!pending.IsEmpty){Wait("");return;}
            try{status.Conta(archive.Registra(topic,bytes,received,repeat,note,connectedUtc));}
            catch(Exception ex){Wait(ex.Message);}
        }
    }
    private void Drain()
    {
        if(durevole)
        {
            try
            {
                for(int i=0;i<100;i++)
                {
                    var result=archive.ElaboraPrimoSpool();
                    if(result is null)break;
                    status.Conta(result);
                }
                int count=archive.NumeroSpool();
                spoolInAttesa=count>0;
                status.InAttesa(count);
                status.ProblemaSpool(archive.NumeroIdentitaNonValide()>0?"Identità produttore non valide in quarantena: verificare l’archivio.":archive.NumeroConflittiIdentita()>0?"Conflitti di identità produttore in quarantena: verificare l’archivio.":"");
            }
            catch(Exception ex){spoolInAttesa=true;log.LogError(ex,"Durable spool processing paused; entries remain for retry");status.ProblemaSpool("Spool durevole in attesa: verificare archivio e spazio disco.");}
            return;
        }
        lock(order)
        {
            while(pending.TryPeek(out var item))
            {
                try{status.Conta(archive.Registra(item.Topic,item.Payload,item.ReceivedUtc,item.Repeat,item.Note,item.ConnectedUtc));}
                catch(Exception){break;}   // still not writable: tried again at the next turn
                pending.TryDequeue(out _);
            }
            status.InAttesa(pending.Count+scrittureSospese);
        }
    }
}

// v0.4.31 · The estimates of the people present, every 60 seconds, from the CO2 readings not examined yet.
public sealed class ServizioStime(ConfigurazioneViva viva,Archivio archive,ILogger<ServizioStime> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();   // v0.4.35: no early return when there is no estimate now: one may be added from the page
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(60));
        while(!stoppingToken.IsCancellationRequested)
        {
            foreach(var model in viva.Corrente.Stime)
            {
                try{archive.CalcolaStime(model,stoppingToken);}
                catch(OperationCanceledException){return;}   // v0.4.34 · stopping: the estimates resume from the cursor at the next start
                catch(Exception ex){log.LogError("Occupancy estimate for {Code} failed ({Reason}); tried again in a minute",model.CodiceCo2,ex.Message);}
            }
            try{if(!await timer.WaitForNextTickAsync(stoppingToken))break;}
            catch(OperationCanceledException){break;}
        }
    }
}

// v0.4.33 · The register of discards keeps at most 200'000 rows: pruned at start (Archivio.Apri) and then once a day.
public sealed class ServizioPotatura(Archivio archive,ILogger<ServizioPotatura> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        using var timer=new PeriodicTimer(TimeSpan.FromHours(24));
        try
        {
            while(await timer.WaitForNextTickAsync(stoppingToken))
            {
                try{long n=archive.Pota();if(n>0)log.LogInformation("Register of discards pruned: {Count} old row(s) removed",n);}
                catch(Exception ex){log.LogError("The register of discards could not be pruned ({Reason}); tried again tomorrow",ex.Message);}
            }
        }
        catch(OperationCanceledException){/* stopping */}
    }
}
