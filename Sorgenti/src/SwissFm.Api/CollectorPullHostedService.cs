using System.Globalization;
using System.Net;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Infrastructure;
using SwissFm.Domain;
using System.Security.Cryptography;
using System.Text;

// v0.4.31 · SwissFM Geo is a desktop program, on only when needed. The «sensor collector» is a separate program that stays on day
// and night, receives the readings and keeps them. This service FETCHES from it what arrived while SwissFM was closed. The connection
// is OUTBOUND (SwissFM asks, nobody connects to SwissFM): ADR 0001 («solo localhost») still holds, as in ADR 0006 for MQTT.
// Off unless SWISSFM_COLLECTOR_URL is set (http or https). SWISSFM_COLLECTOR_KEY is sent in the header X-Chiave and never logged.
// Every reading goes through LiveTelemetryService.IngestReading: SwissFM recomputes the reproducible quality. Only the collector's
// strictly validated ORA_INCERTA fact (an arrival event that cannot be reconstructed here) is carried over with the reading.
public sealed class CollectorPullHostedService(LiveTelemetryService live,LiveTelemetryStatus status,IConfiguration config,
    ILogger<CollectorPullHostedService> log,SqliteStore db):BackgroundService
{
    internal const int PageLimit=1000;
    private const int MaxPagesPerRound=200;
    private const int MaxResponseBytes=2*1024*1024;
    private static readonly TimeSpan Every=TimeSpan.FromSeconds(60);
    private static readonly TimeSpan FirstBackoff=TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxBackoff=TimeSpan.FromSeconds(300);
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private const string Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";

    /// <summary>The collector did not answer correctly: it is shown as «non risponde».</summary>
    private sealed class CollectorException(string message):Exception(message);
    /// <summary>One row of a page; null Reading when the row is not usable.</summary>
    private readonly record struct Row(long Id,string Topic,string Key,decimal Value,DateTime Utc,bool OraIncerta);

    private sealed record DurableConfig(string EndpointHash,string ArchiveId,string FromUtc,int BatchSize);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string raw=(config["SWISSFM_COLLECTOR_URL"]??"").Trim();
        if(raw.Length==0)return;
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var baseUri)||baseUri.Scheme is not ("http" or "https")||baseUri.Host.Length==0)
        {
            log.LogError("SWISSFM_COLLECTOR_URL must be an http or https address (for example http://192.168.1.20:8770); the collector is NOT used");
            return;
        }
        string key=config["SWISSFM_COLLECTOR_KEY"]??"";
        string label=baseUri.Scheme+"://"+baseUri.Authority;   // never the path, the query or any credentials
        string root=baseUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        status.CollectorConfigured(label);
        DurableConfig? durable=null;
        string mode=config["SWISSFM_COLLECTOR_DURABLE"]??"0";
        if(mode is not ("0" or "1"))
        {
            status.CollectorUnreachable("modalità Collector non valida",DateTime.UtcNow);return;
        }
        if(mode=="1")
        {
            string pin=config["SWISSFM_COLLECTOR_ARCHIVE_ID"]??"",from=config["SWISSFM_COLLECTOR_FROM_UTC"]??"";
            if(baseUri.UserInfo.Length!=0||baseUri.Query.Length!=0||baseUri.Fragment.Length!=0||
                (!baseUri.IsLoopback&&(baseUri.Scheme!="https"||key.Length==0))||
                !Guid.TryParseExact(pin,"D",out var guid)||guid==Guid.Empty||guid.ToString("D")!=pin||
                !CollectorCheckpointStore.TryUtc(from,out _))
            {
                status.CollectorUnreachable("configurazione persistente Collector non valida",DateTime.UtcNow);
                log.LogError("Durable collector requires a pinned archive, UTC start, and HTTPS with key outside loopback; disabled");return;
            }
            string batchText=config["SWISSFM_COLLECTOR_BATCH_SIZE"]??"1";
            if(!int.TryParse(batchText,NumberStyles.None,Inv,out int batchSize)||batchSize is <1 or >LiveTelemetryService.MaxCollectorBatch)
            {
                status.CollectorUnreachable("dimensione batch Collector non valida",DateTime.UtcNow);return;
            }
            durable=new(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(root))),pin,from,batchSize);
        }

        log.LogInformation("Sensor collector enabled: {Address}, key {Key}; the program only reads from it",label,key.Length>0?"set":"not set");
        if(baseUri.Scheme=="http"&&key.Length>0&&!baseUri.IsLoopback)
            log.LogWarning("The collector key travels in clear text to {Address}: use https if the collector supports it",label);
        await Task.Yield();   // never hold up the start of the host

        // No redirect is followed (the key must not go to another address), no proxy (the collector is on the local network).
        using var handler=new SocketsHttpHandler{AllowAutoRedirect=false,UseProxy=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(10)};
        using var http=new HttpClient(handler,false){Timeout=TimeSpan.FromSeconds(15)};

        TimeSpan backoff=FirstBackoff;
        while(!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                await PullRound(http,root,key,durable,stoppingToken);
                backoff=FirstBackoff;
                wait=Every;
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(CollectorException ex)
            {
                status.CollectorUnreachable(ex.Message,DateTime.UtcNow);
                log.LogWarning("Sensor collector does not answer correctly ({Reason}); next attempt in {Seconds} s",ex.Message,(int)backoff.TotalSeconds);
                wait=backoff;backoff=Next(backoff);
            }
            catch(Exception ex) when(ex is HttpRequestException or OperationCanceledException or IOException or System.Net.Sockets.SocketException)
            {
                // a network error or the 15 s timeout (never the text of the request: it carries no key, but the reason is enough)
                status.CollectorUnreachable(ex is OperationCanceledException?"nessuna risposta entro 15 secondi":ex.Message,DateTime.UtcNow);
                log.LogWarning("Sensor collector not reachable ({Reason}); next attempt in {Seconds} s",ex is OperationCanceledException?"timeout":ex.Message,(int)backoff.TotalSeconds);
                wait=backoff;backoff=Next(backoff);
            }
            catch(Exception ex)
            {
                // anything else (typically the database that cannot be written): the collector answered, so it is not marked as down;
                // the cursor stays at the last reading written (PullRound stores it before throwing) and the round is tried again
                if(durable is not null)status.CollectorUnreachable("sincronizzazione persistente sospesa; consultare il registro",DateTime.UtcNow);
                log.LogError("The readings of the collector could not be stored ({Reason}); next attempt in {Seconds} s",ex.Message,(int)backoff.TotalSeconds);
                wait=backoff;backoff=Next(backoff);
            }
            try{await Task.Delay(wait,stoppingToken);}
            catch(OperationCanceledException){break;}
        }
    }
    private static TimeSpan Next(TimeSpan b)=>b+b>MaxBackoff?MaxBackoff:b+b;

    // The cursor lives in memory (it is not curated data): after a restart the last week is asked again and what is already in the
    // channels is not written twice (same instant = duplicate). It is a field, not a return value, so that a failure in the middle of
    // a round keeps the progress already made and never goes beyond the last reading written.
    private long cursor;
    private string? collectorArchiveId;

    /// <summary>One round: asks pages until the collector has no more (or 200 pages).</summary>
    private async Task PullRound(HttpClient http,string root,string key,DurableConfig? durable,CancellationToken ct)
    {
        int skippedTotal=0,storedTotal=0,conflictsTotal=0,excludedRows=0;
        try
        {
            // Reopen the persisted state on every round (including after uncertain commit results).
            var checkpoints=new CollectorCheckpointStore(db);
            if(durable is null&&checkpoints.HasCheckpoint())throw new CollectorException("checkpoint persistente presente; ripristinare la configurazione esplicita");
            var checkpoint=durable is null?null:checkpoints.Open(durable.EndpointHash,durable.ArchiveId,durable.FromUtc,DateTime.UtcNow,initialize:false);
            for(int page=0;page<MaxPagesPerRound;page++)
            {
                ct.ThrowIfCancellationRequested();
                long requested=checkpoint?.LastId??cursor;
                string url=root+"/api/letture?dopo="+requested.ToString(Inv)+"&limite="+PageLimit.ToString(Inv);
                if(checkpoint is not null)url+="&checkpoint=1&da="+Uri.EscapeDataString(checkpoint.FromUtc);
                else if(cursor==0)url+="&da="+Uri.EscapeDataString(DateTime.UtcNow.Subtract(LiveTelemetryService.MaxBacklog).ToString(Iso,Inv));
                using var request=new HttpRequestMessage(HttpMethod.Get,url);
                if(key.Length>0)request.Headers.TryAddWithoutValidation("X-Chiave",key);
                byte[] body;
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,deadline.Token))
                {
                    if(response.StatusCode==HttpStatusCode.Unauthorized)throw new CollectorException("chiave non accettata (401)");
                    if(response.StatusCode!=HttpStatusCode.OK)throw new CollectorException("risposta inattesa: "+((int)response.StatusCode).ToString(Inv));
                    if(response.Content.Headers.ContentLength>MaxResponseBytes)throw new CollectorException("risposta troppo grande");
                    body=await ReadLimited(response,deadline.Token);
                }
                if(checkpoint is not null)
                {
                    var (strictRows,strictMore,highWater)=ParseDurablePage(body,checkpoint);
                    // The first page proves the configured identity before the persistent pin is created.
                    if(checkpoint.LastId==0&&checkpoints.Open(checkpoint.EndpointHash,checkpoint.ArchiveId,checkpoint.FromUtc,DateTime.UtcNow)!=checkpoint)
                        throw new CollectorException("checkpoint modificato durante la prima pagina");
                    foreach(var chunk in strictRows.Chunk(durable!.BatchSize))
                    {
                        ct.ThrowIfCancellationRequested();
                        var batch=chunk.Select(entry=>new CollectorBatchReading(entry.Reading.Id,entry.Anchor,entry.Reading.Topic,
                            entry.Reading.Key,entry.Reading.Value,entry.Reading.Utc,entry.Reading.OraIncerta)).ToArray();
                        var committed=live.IngestCheckpointedBatch(checkpoint,highWater,batch,DateTime.UtcNow,ct);
                        checkpoint=committed.Checkpoint;
                        foreach(var result in committed.Outcomes)
                        {
                            storedTotal+=result.Stored;conflictsTotal+=result.ConflictingDuplicate;
                            if(result.Matched==0||result.TooClose>0||result.Unreadable>0||result.OutOfScope>0)excludedRows++;
                        }
                    }
                    status.CollectorReachable(DateTime.UtcNow);
                    if(!strictMore)break;
                    continue;
                }
                var (rows,skipped,lastId,more,archiveId)=ParsePage(body,cursor);
                if(collectorArchiveId is not null&&archiveId is null)throw new CollectorException("identità archivio assente dopo identificazione");
                status.CollectorReachable(DateTime.UtcNow);
                // A new archive may legitimately contain only IDs below the old cursor. Its stable identity, not an empty page,
                // tells us to restart. On the first answer from a newly upgraded collector, reread the window once as well.
                if(archiveId is not null&&(collectorArchiveId!=archiveId&&(collectorArchiveId is not null||cursor>0)))
                {
                    log.LogWarning("The sensor collector has a different archive; reading again from the start of the last week");
                    collectorArchiveId=archiveId;cursor=0;continue;
                }
                if(archiveId is not null)collectorArchiveId=archiveId;
                if(lastId<cursor)
                {
                    // Compatibility with collectors without an archive identity.
                    log.LogWarning("The collector's last number ({Last}) is lower than the cursor ({Cursor}): it was probably reinstalled; reading again from the start of the last week",lastId,cursor);
                    cursor=0;continue;
                }
                skippedTotal+=skipped;
                long written=cursor;
                foreach(var row in rows)
                {
                    var received=DateTime.UtcNow;
                    received=new DateTime(received.Ticks-received.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
                    // A reading outside the accepted window would be placed at the instant of arrival by the rules of arrival: for
                    // a collector that would be a false instant, so it is left out (counted as unreadable).
                    if(!LiveTelemetryService.IstanteArchivioAmmesso(row.Utc,received)){skippedTotal++;written=Math.Max(written,row.Id);continue;}
                    try{var result=live.IngestReading(row.Topic,row.Key,row.Value,row.Utc,received,row.OraIncerta);storedTotal+=result.Stored;conflictsTotal+=result.ConflictingDuplicate;}
                    catch{cursor=written;throw;}   // the database cannot be written: stop here, the cursor stays on the last reading written
                    written=Math.Max(written,row.Id);
                }
                long before=cursor;
                cursor=Math.Max(written,lastId);   // the whole page is done
                if(!more||cursor==before)break;     // no more pages, or no progress (never ask the same page again at once)
            }
        }
        finally
        {
            if(excludedRows>0)log.LogWarning("Durable collector: {Count} rows had exclusions; see persisted checkpoint counters and reconcile the archives",excludedRows);
            if(skippedTotal>0){status.CollectorSkipped(skippedTotal);log.LogWarning("Sensor collector: {Count} row(s) skipped because they are not readings (missing field, number or date not valid, address too long, outside accepted time window)",skippedTotal);}
            if(conflictsTotal>0)log.LogWarning("Sensor collector: {Count} conflicting duplicate reading(s), existing readings kept; reconcile the archive",conflictsTotal);
            if(storedTotal>0)log.LogInformation("Sensor collector: {Count} reading(s) stored",storedTotal);
        }
    }

    private static async Task<byte[]> ReadLimited(HttpResponseMessage response,CancellationToken ct)
    {
        await using var stream=await response.Content.ReadAsStreamAsync(ct);
        using var ms=new MemoryStream();
        byte[] buf=new byte[16384];
        int n;
        while((n=await stream.ReadAsync(buf,ct))>0)
        {
            ms.Write(buf,0,n);
            if(ms.Length>MaxResponseBytes)throw new CollectorException("risposta troppo grande");
        }
        return ms.ToArray();
    }

    /// <summary>The readings of a page. Throws <see cref="CollectorException"/> when the answer is not the agreed shape at all.</summary>
    private static (List<Row> Rows,int Skipped,long LastId,bool More,string? ArchiveId) ParsePage(byte[] body,long requested)
    {
        JsonDocument doc;
        try{doc=JsonDocument.Parse(body,new JsonDocumentOptions{MaxDepth=8});}
        catch(JsonException){throw new CollectorException("risposta non leggibile");}
        using(doc)
        {
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object||!root.TryGetProperty("letture",out var list)||list.ValueKind!=JsonValueKind.Array)
                throw new CollectorException("risposta non leggibile");
            if(!root.TryGetProperty("ultimo_id",out var last)||last.ValueKind!=JsonValueKind.Number||!last.TryGetInt64(out long lastId)||lastId<0)
                throw new CollectorException("risposta non leggibile");
            if(!root.TryGetProperty("altre",out var m)||m.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new CollectorException("indicatore di paginazione non valido");
            bool more=m.GetBoolean();
            string? archiveId=null;
            if(root.TryGetProperty("archivio_id",out var aid))
            {
                if(aid.ValueKind!=JsonValueKind.String||!Guid.TryParseExact(aid.GetString(),"D",out _))throw new CollectorException("risposta non leggibile");
                archiveId=aid.GetString();
            }
            if(!CollectorPageContract.Valid(list,requested,lastId,more,PageLimit,archiveId is null))
                throw new CollectorException("pagina incoerente: cursore non avanzato");
            var rows=new List<Row>();int skipped=0;
            foreach(var item in list.EnumerateArray())
            {
                if(TryRow(item,out var row))rows.Add(row);else skipped++;
            }
            return (rows,skipped,lastId,more,archiveId);
        }
    }

    // Reject the whole page before committing any row if its identity, anchor or exported data are inconsistent.
    private static (List<(Row Reading,string Anchor)> Rows,bool More,long HighWater) ParseDurablePage(byte[] body,CollectorCheckpoint checkpoint)
    {
        var (rows,skipped,lastId,more,archiveId)=ParsePage(body,checkpoint.LastId);
        using var doc=JsonDocument.Parse(body,new JsonDocumentOptions{MaxDepth=8});
        var root=doc.RootElement;
        if(skipped!=0||!UniqueProperties(root)||!Str(root,"ancora_sha256",out var anchor)||
           !root.TryGetProperty("massimo_id",out var high)||high.ValueKind!=JsonValueKind.Number||!high.TryGetInt64(out long highWater)||
           !CollectorCheckpointStore.ValidPage(checkpoint,archiveId,anchor,highWater)||highWater<lastId||(more&&highWater==lastId)||
           !CollectorCheckpointStore.TryUtc(checkpoint.FromUtc,out var from))
            throw new CollectorException("checkpoint, archivio o pagina incoerente; sincronizzazione sospesa");
        var result=new List<(Row,string)>();int i=0;var now=DateTime.UtcNow;
        foreach(var item in root.GetProperty("letture").EnumerateArray())
        {
            var row=rows[i++];
            if(!UniqueProperties(item)||!Str(item,"osservata_utc",out var stamp)||!CollectorCheckpointStore.TryUtc(stamp,out var utc)||utc!=row.Utc||
               !LiveTelemetryService.IstanteStoricoAmmesso(utc,now,from)||!RegistroMetrologico.TryMilli(row.Value,false,out long milli)||
               !Str(item,"qualita",out var quality)||quality is not ("VALID" or "SUSPECT" or "REJECTED")||
               !Str(item,"motivo",out var reason)||reason.Length>240||!Str(item,"ora_fonte",out var timeSource)||timeSource is not ("" or "SENSORE" or "ARRIVO"))
                throw new CollectorException("lettura non valida per il recupero storico");
            try
            {
                if(LiveTelemetryService.Topic(row.Topic)!=row.Topic||LiveTelemetryService.ValueKey(row.Key)!=row.Key)
                    throw new ArgumentException("non canonical topic or key");
            }
            catch(ArgumentException){throw new CollectorException("indirizzo o chiave non validi per il recupero storico");}
            result.Add((row,CollectorPageContract.Fingerprint(row.Id,row.Topic,row.Key,stamp,milli,quality,reason,timeSource)));
        }
        return (result,more,highWater);
    }
    private static bool UniqueProperties(JsonElement item)
    {
        var names=new HashSet<string>(StringComparer.Ordinal);
        return item.EnumerateObject().All(p=>names.Add(p.Name));
    }

    private static bool TryRow(JsonElement e,out Row row)
    {
        row=default;
        if(e.ValueKind!=JsonValueKind.Object)return false;
        if(!e.TryGetProperty("id",out var id)||id.ValueKind!=JsonValueKind.Number||!id.TryGetInt64(out long idv)||idv<=0)return false;
        if(!Str(e,"indirizzo",out string topic)||topic.Length is 0 or > 200)return false;
        if(!Str(e,"valore_chiave",out string key)||key.Length>200)return false;
        if(!e.TryGetProperty("osservata_utc",out var when)||when.ValueKind!=JsonValueKind.String)return false;
        if(!DateTimeOffset.TryParse(when.GetString(),Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var at))return false;
        if(!e.TryGetProperty("valore",out var v))return false;
        decimal value;
        if(v.ValueKind==JsonValueKind.String)
        {
            string t=(v.GetString()??"").Trim();
            if(t.Length is 0 or > 40||!decimal.TryParse(t,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,Inv,out value))return false;
        }
        else if(v.ValueKind!=JsonValueKind.Number||!v.TryGetDecimal(out value))return false;
        bool oraIncerta=Is(e,"qualita","SUSPECT")&&Is(e,"motivo","ORA_INCERTA")&&Is(e,"ora_fonte","ARRIVO");
        row=new Row(idv,topic,key,value,at.UtcDateTime,oraIncerta);
        return true;
    }
    private static bool Is(JsonElement e,string name,string expected)
        =>e.TryGetProperty(name,out var p)&&p.ValueKind==JsonValueKind.String&&p.GetString()==expected;
    private static bool Str(JsonElement e,string name,out string value)
    {
        value="";
        if(!e.TryGetProperty(name,out var p)||p.ValueKind!=JsonValueKind.String)return false;
        value=p.GetString()??"";return true;
    }
}
