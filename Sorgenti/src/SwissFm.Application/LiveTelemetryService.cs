using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SwissFm.Application;

// v0.4.30 · Live telemetry: readings that arrive by themselves from a sensor, through an MQTT broker the program connects OUT to
// (ADR 0006). This file knows nothing about MQTT: it receives a topic and the bytes of a message, decides what they are worth and
// writes them in the channels that already exist. The network client is in SwissFm.Api/LiveTelemetryHostedService.cs.
public sealed record LiveBindingCreate(long PortfolioId,long PointId,string Topic,string? ValueKey,int? MinIntervalSeconds,string EvidenceRef);
public sealed record LiveRetire(long PortfolioId,string EvidenceRef);

/// <summary>What happened to one message. <see cref="Stored"/> counts the readings written; the other numbers say why the rest was left out.</summary>
public sealed record LiveIngestResult(int Matched,int Stored,int Duplicate,int TooClose,int Unreadable,int OutOfScope,int Repeated=0)
{
    // Subset of Duplicate: the existing measured milli-value differs. Never overwrites it.
    public int ConflictingDuplicate {get;init;}
}

// DEV: immutable, bounded input from one already validated Collector page.
public sealed record CollectorBatchReading(long Id,string Anchor,string Topic,string ValueKey,decimal Value,DateTime SensorUtc,bool OraIncerta);
public sealed record CollectorBatchResult(CollectorCheckpoint Checkpoint,IReadOnlyList<LiveIngestResult> Outcomes);

/// <summary>
/// The state of the connection to the broker, kept in memory by the hosted service and read by the pages. It is not curated data:
/// it is lost when the program stops, like the state of any connection.
/// </summary>
public sealed class LiveTelemetryStatus
{
    private readonly object gate=new();
    private bool configured,connected;
    private string broker="",lastError="";
    private DateTime? connectedSinceUtc,lastMessageUtc,lastErrorUtc;
    private long pendingNow,lost,repeated;
    private string problem="";
    private long received,stored,duplicate,tooClose,unreadable,outOfScope,unknownTopic,storeFailures,conflictingDuplicate;
    // v0.4.31 · the sensor collector as a second source (pull, outbound only: ADR 0001 still holds)
    private bool collectorOn,collectorUp;
    private string collectorAddress="",collectorError="";
    private DateTime? collectorLastPullUtc,collectorErrorUtc;

    public void Configure(string brokerLabel){lock(gate){configured=true;broker=brokerLabel;}}
    public void Connected(DateTime nowUtc){lock(gate){if(!connected)connectedSinceUtc=nowUtc;connected=true;lastError="";lastErrorUtc=null;}}
    /// <summary>v0.4.31 · The collector is configured (address without any key, shown only to the administrator).</summary>
    public void CollectorConfigured(string address=""){lock(gate){collectorOn=true;collectorAddress=address;}}
    /// <summary>v0.4.31 · The collector answered a request correctly.</summary>
    public void CollectorReachable(DateTime nowUtc){lock(gate){collectorUp=true;collectorLastPullUtc=nowUtc;collectorError="";collectorErrorUtc=null;}}
    /// <summary>v0.4.31 · The collector did not answer correctly (down, wrong key, broken answer, answer too large).</summary>
    public void CollectorUnreachable(string reason,DateTime nowUtc){lock(gate){collectorUp=false;collectorError=reason.Length>200?reason[..200]:reason;collectorErrorUtc=nowUtc;}}
    /// <summary>v0.4.31 · Rows of the collector that are not a reading (missing field, bad number or date) are counted as unreadable.</summary>
    public void CollectorSkipped(int count){if(count>0)lock(gate){unreadable+=count;}}
    /// <summary>Something the person must know while connected (for example: the broker refuses a subscription). Empty clears it.</summary>
    public void Problem(string sentence){lock(gate){problem=sentence;}}
    /// <summary>Readings dropped because too many were already waiting for the database.</summary>
    public void Lost(){lock(gate){lost++;}}
    public void Disconnected(string reason,DateTime nowUtc){lock(gate){connected=false;connectedSinceUtc=null;if(reason.Length>0){lastError=reason.Length>200?reason[..200]:reason;lastErrorUtc=nowUtc;}}}
    /// <summary>Readings received but not yet written because the database did not answer.</summary>
    public void Pending(int count){lock(gate){pendingNow=count;}}
    public void StoreFailed(string reason,DateTime nowUtc){lock(gate){storeFailures++;lastError=reason.Length>200?reason[..200]:reason;lastErrorUtc=nowUtc;}}
    public void Count(LiveIngestResult r,DateTime nowUtc)
    {
        lock(gate)
        {
            received++;lastMessageUtc=nowUtc;repeated+=r.Repeated;stored+=r.Stored;duplicate+=r.Duplicate;conflictingDuplicate+=r.ConflictingDuplicate;tooClose+=r.TooClose;unreadable+=r.Unreadable;outOfScope+=r.OutOfScope;
            if(r.Matched==0)unknownTopic++;
        }
    }
    /// <summary>One state and one sentence for the page (the rule lives here, on the server: CODING_STANDARDS 6).</summary>
    /// <summary>Address of the broker and text of the last error only for the administrator; the others get the state and the sentence.</summary>
    public object Snapshot(bool admin=false)
    {
        lock(gate)
        {
            string state=!configured?"OFF":connected?"CONNECTED":"WAITING";
            string sentence=state switch
            {
                "OFF"=>"Il collegamento ai sensori è spento: le letture si inseriscono a mano o da file.",
                "CONNECTED"=>problem.Length>0?problem:pendingNow>0?"Collegato, ma la banca dati non si lascia scrivere: "+pendingNow.ToString("#,0",CultureInfo.InvariantCulture).Replace(",","’")+" letture aspettano e vengono scritte appena possibile."
                    :"Collegato al punto di raccolta dei sensori: le letture arrivano da sole.",
                _=>"Il punto di raccolta dei sensori non risponde: il programma riprova da solo. Le letture inviate nel frattempo restano in attesa presso il punto di raccolta."
            };
            string collectorState=!collectorOn?"OFF":collectorUp?"CONNECTED":"WAITING";
            if(collectorOn&&!configured)
            {
                // v0.4.31 · only the collector is configured: the state follows the collector
                state=collectorState;
                sentence=collectorUp?"Collegato al raccoglitore dei sensori: le letture arrivano da sole."
                    :"Il raccoglitore dei sensori non risponde: il programma riprova da solo. Le letture restano conservate nel raccoglitore.";
            }
            else if(collectorOn&&!collectorUp)sentence+=" Anche il raccoglitore dei sensori non risponde: il programma riprova da solo.";   // both configured: MQTT state, plus one short sentence
            var collector=new{state=collectorState,last_pull_utc=Stamp(collectorLastPullUtc),address=admin?collectorAddress:"",last_error=admin?collectorError:"",last_error_utc=Stamp(collectorErrorUtc)};
            return new{state,sentence,broker=admin?broker:"",connected_since_utc=Stamp(connectedSinceUtc),last_message_utc=Stamp(lastMessageUtc),
                last_error=admin?lastError:"",last_error_utc=Stamp(lastErrorUtc),
                counters=new{received,stored,duplicate,conflicting_duplicate=conflictingDuplicate,too_close=tooClose,unreadable,out_of_scope=outOfScope,unknown_topic=unknownTopic,store_failures=storeFailures,waiting=pendingNow,lost,repeated},collector};
        }
    }
    private static string? Stamp(DateTime? utc)=>utc?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
}

public sealed class LiveTelemetryService
{
    private readonly SqliteStore db;
    private readonly LiveTelemetryStatus status;
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private const string Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";
    public const int MaxPayloadBytes=4096;
    private static readonly DateTime Earliest=new(2000,1,1,0,0,0,DateTimeKind.Utc);
    /// <summary>How far back the clock of a sensor is believed (a broker that kept the readings while the program was closed).</summary>
    public static readonly TimeSpan MaxBacklog=TimeSpan.FromDays(7);
    public LiveTelemetryService(SqliteStore store,LiveTelemetryStatus liveStatus){db=store;status=liveStatus;}
    private static long Long(object? x)=>Convert.ToInt64(x,Inv);

    /// <summary>A topic a sensor publishes on: exact (no wildcard), no system topic, no empty level, at most 200 characters.</summary>
    public static string Topic(string? raw)
    {
        string t=DomainRules.Required(raw,"topic",200);
        if(t!=raw!.Trim()||t.Contains('+')||t.Contains('#')||t.StartsWith('$')||t.StartsWith('/')||t.EndsWith('/')||t.Contains("//",StringComparison.Ordinal)
           ||t.Any(ch=>char.IsControl(ch)||char.IsWhiteSpace(ch)))
            throw new ArgumentException("Indirizzo del sensore non valido: scrivere l'argomento esatto su cui il sensore pubblica, senza spazi e senza i segni + e #, per esempio edificio/sala-1/co2.");
        return t;
    }
    /// <summary>The name of the value inside a JSON message (levels divided by a dot); empty for a message that is only a number.</summary>
    public static string ValueKey(string? raw)
    {
        string k=(raw??"").Trim();
        if(k.Length==0)return "";
        if(k.Length>80||!Regex.IsMatch(k,@"^[A-Za-z0-9_\-]+(?:\.[A-Za-z0-9_\-]+)*$",RegexOptions.CultureInvariant))
            throw new ArgumentException("Nome del valore non valido: solo lettere senza accenti, cifre, _ e -, con il punto fra i livelli, per esempio co2 oppure dati.co2.");
        return k;
    }

    public object AddBinding(Actor actor,LiveBindingCreate r)
    {
        string topic=Topic(r.Topic),key=ValueKey(r.ValueKey),evidence=DomainRules.Required(r.EvidenceRef,"evidence_ref",240);
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var p=SqliteStore.Row(c,tx,"""
                SELECT building_id,origin,state,sampling_seconds,reading_kind FROM fm_telemetry_points_v031 WHERE id=@p0 AND portfolio_id=@p1
                """,r.PointId,r.PortfolioId)??throw new KeyNotFoundException("Canale di misura non trovato: controllare il numero.");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,Long(p["building_id"]),true);
            if((p["state"] as string)!="ACTIVE")throw new RuleConflictException("LIVE_POINT_INACTIVE","Il canale di misura non è attivo: non si può collegare a un sensore.");
            if((p["origin"] as string) is not ("SENSOR" or "METER"))
                throw new RuleConflictException("LIVE_POINT_ORIGIN","Si collegano a un sensore solo i canali con origine «sensore» o «contatore».");
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_telemetry_live_bindings_v0430 WHERE point_id=@p0 AND state='ACTIVE'",r.PointId))
                throw new RuleConflictException("LIVE_ALREADY_BOUND","Questo canale è già collegato a un sensore: scollegarlo prima di collegarlo di nuovo.");
            // v0.4.30 (independent review): an address belongs to one portfolio. Otherwise a person of another portfolio could link
            // a channel of theirs to the address of a sensor that is not theirs and receive a copy of its readings.
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_telemetry_live_bindings_v0430 WHERE topic=@p0 AND state='ACTIVE' AND portfolio_id<>@p1",topic,r.PortfolioId))
                throw new RuleConflictException("LIVE_TOPIC_TAKEN","Questo indirizzo non si può usare: è già collegato in un altro portafoglio.");
            // Default: half the declared sampling interval (a sensor that sends a little early is still accepted), at least 10 seconds.
            long sampling=p["sampling_seconds"] is null?120:Long(p["sampling_seconds"]);
            int interval=r.MinIntervalSeconds??(int)Math.Clamp(sampling/2,10,86400);
            if(interval is < 1 or > 86400)throw new ArgumentException("Intervallo minimo fra due letture non valido: da 1 secondo a 1 giorno.");
            long id=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_telemetry_live_bindings_v0430(portfolio_id,point_id,topic,value_key,min_interval_seconds,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)
                """,r.PortfolioId,r.PointId,topic,key,interval,evidence,actor.Id);
            Log(c,tx,actor,r.PortfolioId,id,"CREATE",evidence);
            return new{id,portfolio_id=r.PortfolioId,point_id=r.PointId,topic,value_key=key,min_interval_seconds=interval};
        });
    }
    public object RetireBinding(Actor actor,long id,LiveRetire r)
    {
        string evidence=DomainRules.Required(r.EvidenceRef,"evidence_ref",240);
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var b=SqliteStore.Row(c,tx,"""
                SELECT b.state,p.building_id FROM fm_telemetry_live_bindings_v0430 b JOIN fm_telemetry_points_v031 p ON p.id=b.point_id
                WHERE b.id=@p0 AND b.portfolio_id=@p1
                """,id,r.PortfolioId)??throw new KeyNotFoundException("Collegamento al sensore non trovato.");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,Long(b["building_id"]),true);
            if((b["state"] as string)!="ACTIVE")throw new RuleConflictException("LIVE_ALREADY_RETIRED","Questo collegamento è già stato tolto.");
            SqliteStore.Execute(c,tx,"UPDATE fm_telemetry_live_bindings_v0430 SET state='RETIRED',retired_by=@p1,retired_at_utc=@p2 WHERE id=@p0",
                id,actor.Id,DateTime.UtcNow.ToString(Iso,Inv));
            Log(c,tx,actor,r.PortfolioId,id,"RETIRE",evidence);
            return new{id,state="RETIRED"};
        });
    }
    private static void Log(SqliteConnection c,SqliteTransaction tx,Actor a,long pid,long id,string action,string evidence)
        =>SqliteStore.Execute(c,tx,"""
            INSERT INTO fm_activity_log_v030(portfolio_id,resource_type,resource_id,actor_id,operation,evidence_ref)
            VALUES(@p0,'telemetry_live_binding',@p1,@p2,@p3,@p4)
            """,pid,id,a.Id,action,evidence);

    /// <summary>The links of one building, the state of the connection and, for each link, when the last reading arrived.</summary>
    public object Building(Actor actor,long pid,long bid)
    {
        using var c=db.Read();
        AuthService.RequireBuilding(c,null,actor,pid,bid);
        string conflictColumn=SqliteStore.HasLiveConflictSchema(c,null)?", (SELECT COUNT(*) FROM fm_live_conflicts_dev q WHERE q.binding_id=b.id) AS conflict_count":"";
        var bindings=SqliteStore.Rows(c,null,$"""
            SELECT b.id,b.point_id,p.channel_code,p.label,p.unit_code,b.topic,b.value_key,b.min_interval_seconds,b.state,b.created_at_utc,b.retired_at_utc,
                   (SELECT MAX(s.observed_at_utc) FROM fm_telemetry_samples_v031 s WHERE s.point_id=b.point_id) AS latest_utc{conflictColumn}
            FROM fm_telemetry_live_bindings_v0430 b JOIN fm_telemetry_points_v031 p ON p.id=b.point_id
            WHERE b.portfolio_id=@p0 AND p.building_id=@p1 AND (p.privacy_class='BUILDING' OR @p2=1)
            ORDER BY (b.state='ACTIVE') DESC,b.id DESC LIMIT 250
            """,pid,bid,actor.Role=="ANALYST"?0:1);
        return new{portfolio_id=pid,building_id=bid,connection=status.Snapshot(actor.Role=="ADMIN"),bindings,
            can_edit=AuthService.CanBuilding(c,null,actor,pid,bid,true)};
    }

    /// <summary>Every topic with at least one active link: what the network client subscribes to.</summary>
    public List<string> ActiveTopics()
    {
        using var c=db.Read();
        return SqliteStore.Rows(c,null,"SELECT DISTINCT topic FROM fm_telemetry_live_bindings_v0430 WHERE state='ACTIVE' ORDER BY topic LIMIT 2000")
            .Select(r=>(string)r["topic"]!).ToList();
    }

    /// <summary>Topics that once had a link and now have none: the broker may still remember the subscription (persistent session).</summary>
    public List<string> RetiredTopics()
    {
        using var c=db.Read();
        return SqliteStore.Rows(c,null,"""
            SELECT DISTINCT topic FROM fm_telemetry_live_bindings_v0430 r WHERE state='RETIRED'
            AND NOT EXISTS(SELECT 1 FROM fm_telemetry_live_bindings_v0430 a WHERE a.topic=r.topic AND a.state='ACTIVE') ORDER BY topic LIMIT 2000
            """).Select(r=>(string)r["topic"]!).ToList();
    }

    // ---------- reading one message ----------

    /// <summary>The value and, when the sensor says it, the instant of a message. Null when the bytes are not a reading.</summary>
    public static (decimal Value,DateTime? Utc)? Parse(ReadOnlySpan<byte> payload,string valueKey)
    {
        if(payload.Length is 0 or > MaxPayloadBytes)return null;
        string text;
        try{text=new UTF8Encoding(false,true).GetString(payload).Trim();}
        catch(DecoderFallbackException){return null;}
        if(text.Length==0)return null;
        if(text[0]!='{')
        {
            if(valueKey.Length>0)return null;   // the link expects a JSON message
            return Number(text) is decimal plain?(plain,null):null;
        }
        try
        {
            using var doc=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=8});
            JsonElement node=doc.RootElement;
            foreach(string part in (valueKey.Length==0?"value":valueKey).Split('.'))
            {
                if(node.ValueKind!=JsonValueKind.Object||!node.TryGetProperty(part,out node))return null;
            }
            decimal? value=node.ValueKind switch
            {
                JsonValueKind.Number=>node.TryGetDecimal(out var d)?d:null,
                JsonValueKind.String=>Number(node.GetString()??""),
                JsonValueKind.True=>1m,
                JsonValueKind.False=>0m,
                _=>null
            };
            if(value is null)return null;
            DateTime? utc=null;
            foreach(string name in new[]{"ts","timestamp","time"})
            {
                if(!doc.RootElement.TryGetProperty(name,out var t))continue;
                utc=Instant(t);
                if(utc is null)return null;   // a clock the program cannot read: the reading is not placed at a guessed instant
                break;
            }
            return (value.Value,utc);
        }
        catch(JsonException){return null;}
    }
    private static decimal? Number(string text)
    {
        string v=text.Trim();
        if(v.Length is 0 or > 40)return null;
        // decimal has no NaN and no infinity: anything that is not a plain finite number is refused here
        return decimal.TryParse(v,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint|NumberStyles.AllowExponent,Inv,out var d)?d:null;
    }
    private static DateTime? Instant(JsonElement t)
    {
        if(t.ValueKind==JsonValueKind.String)
        {
            return DateTimeOffset.TryParse(t.GetString(),Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var o)?o.UtcDateTime:null;
        }
        if(t.ValueKind==JsonValueKind.Number&&t.TryGetDouble(out double epoch)&&double.IsFinite(epoch)&&epoch>0)
        {
            if(epoch>1e11)epoch/=1000.0;   // milliseconds
            return epoch<4e9?DateTime.UnixEpoch.AddSeconds(Math.Floor(epoch)):null;
        }
        return null;
    }

    /// <summary>
    /// The quality the program gives to a reading that nobody has looked at. A value outside what the unit can physically be is kept
    /// as REJECTED (the sensor is faulty and that must stay visible); a meter index that goes down is SUSPECT, because only a person
    /// with a proof can say that the meter was reset.
    /// </summary>
    public static string Quality(string unit,string kind,long valueMilli,long? previousValidMilli,long? nextValidMilli=null)
    {
        bool impossible=RegistroMetrologico.FuoriDominioLegacy(unit,valueMilli);
        if(impossible||(kind=="CUMULATIVE"&&valueMilli<0))return "REJECTED";
        if(kind=="CUMULATIVE"&&previousValidMilli is long before&&valueMilli<before)return "SUSPECT";
        if(kind=="CUMULATIVE"&&nextValidMilli is long after&&valueMilli>after)return "SUSPECT";   // arrived late and higher than what follows
        return "VALID";
    }

    /// <summary>
    /// Writes the reading of one message in every channel linked to its topic. Nothing is thrown for a message that is not a reading
    /// (it is counted); an exception means the database could not be written, and the caller must not confirm the message to the broker.
    /// </summary>
    /// <param name="mayBeRepeat">The broker marked the message as kept («retain») or sent again: without the clock of the sensor it
    /// cannot be told from a new reading, so it is not written (a sensor that died would otherwise look alive at every reconnection).</param>
    public LiveIngestResult Ingest(string topic,byte[] payload,DateTime receivedUtc,bool mayBeRepeat=false)
        =>IngestCore(topic,null,receivedUtc,mayBeRepeat,key=>Parse(payload,key));

    /// <summary>
    /// v0.4.31 · Writes ONE reading whose value and instant are already known (it comes from the sensor collector, not from a message)
    /// in every channel linked to this topic AND this value name. Same rules as <see cref="Ingest"/> (they live in one place,
    /// <see cref="IngestCore"/>); reproducible qualities are recalculated here, never taken from the collector. The single exception
    /// is the arrival fact ORA_INCERTA, which cannot be reconstructed here and can only lower an otherwise VALID reading to SUSPECT.
    /// An exception means the database could not be written: the caller must not move on.
    /// </summary>
    public LiveIngestResult IngestReading(string topic,string valueKey,decimal value,DateTime sensorUtc,DateTime receivedUtc,bool oraIncerta=false)
    {
        string key=(valueKey??"").Trim();
        if(sensorUtc.Kind==DateTimeKind.Local)sensorUtc=sensorUtc.ToUniversalTime();
        else sensorUtc=DateTime.SpecifyKind(sensorUtc,DateTimeKind.Utc);
        (decimal Value,DateTime? Utc)? reading=(value,sensorUtc);
        return IngestCore(topic,key,receivedUtc,false,_=>reading,oraIncerta);
    }

    // v0.4.44.16 DEV: no retimestamping, including after a long offline period. The bound is pinned in the checkpoint.
    public static bool IstanteStoricoAmmesso(DateTime sensorUtc,DateTime receivedUtc,DateTime fromUtc)
        =>sensorUtc.Kind==DateTimeKind.Utc&&receivedUtc.Kind==DateTimeKind.Utc&&fromUtc.Kind==DateTimeKind.Utc&&
          fromUtc>=Earliest&&sensorUtc>=fromUtc&&sensorUtc<=receivedUtc.AddMinutes(10)&&sensorUtc.Ticks%TimeSpan.TicksPerSecond==0;

    public LiveIngestResult IngestCheckpointedReading(string topic,string valueKey,decimal value,DateTime sensorUtc,DateTime receivedUtc,
        bool oraIncerta,CollectorCheckpointAdvance checkpoint)
    {
        if(!CollectorCheckpointStore.TryUtc(checkpoint.Before.FromUtc,out var from)||!IstanteStoricoAmmesso(sensorUtc,receivedUtc,from)||
           Topic(topic)!=topic||ValueKey(valueKey)!=valueKey||!RegistroMetrologico.TryMilli(value,false,out _))
            throw new ArgumentException("Invalid historical collector reading");
        return IngestCore(topic,valueKey,receivedUtc,false,_=>(value,sensorUtc),oraIncerta,checkpoint);
    }

    // Pull from an archive has an already established observation time. Reject a time outside the
    // accepted window rather than silently relocating it to arrival. Direct/legacy ingestion is unchanged.
    public static bool IstanteArchivioAmmesso(DateTime sensorUtc,DateTime receivedUtc)
        =>sensorUtc.Kind==DateTimeKind.Utc&&receivedUtc.Kind==DateTimeKind.Utc&&sensorUtc>=Earliest&&
            sensorUtc>=receivedUtc-MaxBacklog&&sensorUtc<=receivedUtc.AddMinutes(10);

    /// <param name="onlyValueKey">Null: every link of the topic (a message carries all the values). Otherwise only the links with exactly this value name.</param>
    /// <param name="readValue">What the message is worth for a link with the given value name; null when it is not a reading.</param>
    private LiveIngestResult IngestCore(string topic,string? onlyValueKey,DateTime receivedUtc,bool mayBeRepeat,Func<string,(decimal Value,DateTime? Utc)?> readValue,bool oraIncerta=false,CollectorCheckpointAdvance? checkpoint=null)
    {
        int keyFlag=onlyValueKey is null?0:1;string keyText=onlyValueKey??"";
        receivedUtc=new DateTime(receivedUtc.Ticks-receivedUtc.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
        LiveIngestResult result;
        try
        {
            // A topic nobody is linked to costs one read and no write lock (a flood on an unknown topic must not stop the pages).
            if(checkpoint is null)
            {
                bool known;
                using(var read=db.Read())known=SqliteStore.Exists(read,null,"SELECT 1 FROM fm_telemetry_live_bindings_v0430 WHERE topic=@p0 AND state='ACTIVE' AND (@p1=0 OR value_key=@p2)",topic,keyFlag,keyText);
                if(!known){result=new LiveIngestResult(0,0,0,0,0,0);status.Count(result,receivedUtc);return result;}
            }
            result=db.Transaction((c,tx)=>IngestTransaction(c,tx,topic,onlyValueKey,receivedUtc,mayBeRepeat,readValue,oraIncerta,checkpoint));
        }
        catch(Exception ex)
        {
            status.StoreFailed(ex.Message,DateTime.UtcNow);
            throw;
        }
        status.Count(result,receivedUtc);
        return result;
    }

    // Same ingestion rules, transaction supplied by the caller. No status publication here.
    private static LiveIngestResult IngestTransaction(SqliteConnection c,SqliteTransaction tx,string topic,string? onlyValueKey,
        DateTime receivedUtc,bool mayBeRepeat,Func<string,(decimal Value,DateTime? Utc)?> readValue,bool oraIncerta,CollectorCheckpointAdvance? checkpoint)
    {
        int keyFlag=onlyValueKey is null?0:1;string keyText=onlyValueKey??"";
        // The link is honoured only while the building is still in the portfolio today (same rule as the scope triggers of v0.3.1).
        var links=SqliteStore.Rows(c,tx,"""
            SELECT b.id,b.point_id,b.value_key,b.min_interval_seconds,p.unit_code,p.reading_kind,
                   EXISTS(SELECT 1 FROM portfolio_buildings m WHERE m.portfolio_id=b.portfolio_id AND m.building_id=p.building_id
                          AND m.valid_from<=date('now') AND (m.valid_to IS NULL OR m.valid_to>=date('now'))) AS in_scope,
                   p.state AS point_state,b.created_at_utc,p.portfolio_id,p.building_id
            FROM fm_telemetry_live_bindings_v0430 b JOIN fm_telemetry_points_v031 p ON p.id=b.point_id
            WHERE b.topic=@p0 AND b.state='ACTIVE' AND (@p1=0 OR b.value_key=@p2) ORDER BY b.id LIMIT @p3
            """,topic,keyFlag,keyText,checkpoint is null?50:51);
        if(checkpoint is not null&&links.Count>50)throw new InvalidOperationException("Historical collector link limit exceeded");
        int stored=0,duplicate=0,tooClose=0,unreadable=0,outOfScope=0,repeated=0,conflictingDuplicate=0;
        var dispositions=new List<(long BindingId,string Outcome)>();
        foreach(var link in links)
        {
            void Record(string outcome){if(checkpoint is not null)dispositions.Add((Long(link["id"]),outcome));}
            if(Long(link["in_scope"])==0||(link["point_state"] as string)!="ACTIVE"){outOfScope++;Record("OUT_OF_SCOPE");continue;}
            var parsed=readValue((string)link["value_key"]!);
            if(parsed is null){unreadable++;Record("UNREADABLE");continue;}
            if(checkpoint is not null)
            {
                string observed=parsed.Value.Utc!.Value.ToString(Iso,Inv);
                // Historical data must belong to an active link already created at that instant, with portfolio membership then AND now.
                if(string.CompareOrdinal((string)link["created_at_utc"]!,observed)>0||!SqliteStore.Exists(c,tx,"""
                    SELECT 1 FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1
                      AND valid_from<=date(@p2) AND (valid_to IS NULL OR valid_to>=date(@p2))
                    """,Long(link["portfolio_id"]),Long(link["building_id"]),observed)){outOfScope++;Record("HISTORICAL_SCOPE");continue;}
            }
            if(mayBeRepeat&&parsed.Value.Utc is null){repeated++;continue;}
            string unit=(string)link["unit_code"]!,kind=(string)link["reading_kind"]!;
            if(!RegistroMetrologico.TryMilli(parsed.Value.Value,true,out long milli)){unreadable++;Record("UNREADABLE");continue;}
            if(kind=="STATE"&&milli is not (0 or 1000)){unreadable++;Record("UNREADABLE");continue;}
            // The clock of the sensor is believed between the year 2000 and ten minutes from now (the rule of a reading typed
            // by hand); outside, the instant is the one of arrival.
            // v0.4.30 (independent review): and not older than a week, so that a faulty sensor cannot fill the channel with
            // readings spread over twenty years; an older backlog is placed at the instant of arrival (and mostly left out as too close).
            DateTime at=checkpoint is not null?parsed.Value.Utc!.Value:
                parsed.Value.Utc is DateTime sensor&&sensor>=Earliest&&sensor>=receivedUtc-MaxBacklog&&sensor<=receivedUtc.AddMinutes(10)
                ?new DateTime(sensor.Ticks-sensor.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc):receivedUtc;
            string stamp=at.ToString(Iso,Inv);
            long point=Long(link["point_id"]),gap=Long(link["min_interval_seconds"]);
            var existing=SqliteStore.Row(c,tx,"SELECT id,value_milli FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc=@p1",point,stamp);
            if(existing is not null)
            {
                duplicate++;
                if(Long(existing["value_milli"])!=milli)
                {
                    if(SqliteStore.HasLiveConflictSchema(c,tx))SqliteStore.Execute(c,tx,SqliteStore.InsertLiveConflictSql,Long(existing["id"]),Long(link["id"]),milli,
                        onlyValueKey is null?"MQTT":"COLLECTOR",receivedUtc.ToString(Iso,Inv));
                    conflictingDuplicate++;Record("CONFLICT");
                }
                else Record("DUPLICATE");
                continue;
            }
            if(gap>1&&SqliteStore.Exists(c,tx,"""
                SELECT 1 FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc>@p1 AND observed_at_utc<@p2 AND quality<>'REJECTED'
                """,point,at.AddSeconds(-gap).ToString(Iso,Inv),at.AddSeconds(gap).ToString(Iso,Inv))){tooClose++;Record("TOO_CLOSE");continue;}
            long? previous=null,next=null;
            if(kind=="CUMULATIVE")
            {
                var later=SqliteStore.Scalar(c,tx,"""
                    SELECT value_milli FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc>@p1 AND quality='VALID' AND reset_flag=0
                    ORDER BY observed_at_utc ASC LIMIT 1
                    """,point,stamp);
                if(later is not null and not DBNull)next=Long(later);
                var before=SqliteStore.Scalar(c,tx,"""
                    SELECT value_milli FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc<@p1 AND quality='VALID'
                    ORDER BY observed_at_utc DESC LIMIT 1
                    """,point,stamp);
                if(before is not null and not DBNull)previous=Long(before);
            }
            string quality=Quality(unit,kind,milli,previous,next);
            // ORA_INCERTA is a fact observed by the collector at arrival and cannot be reconstructed here. It only lowers
            // an otherwise VALID reading; a reproducible SUSPECT or REJECTED result keeps its more specific quality.
            if(oraIncerta&&quality=="VALID")quality="SUSPECT";
            // v0.4.34 (collector design 15.2; threat model M1) · A REJECTED reading never hides a valid one that is close (rule of v0.4.30, unchanged), but a second
            // REJECTED reading of the same channel closer than the minimum interval is left out and counted as «too close»: a faulty or hostile sensor cannot fill the channel.
            if(quality=="REJECTED"&&gap>1&&SqliteStore.Exists(c,tx,"""
                SELECT 1 FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc>@p1 AND observed_at_utc<@p2 AND quality='REJECTED'
                """,point,at.AddSeconds(-gap).ToString(Iso,Inv),at.AddSeconds(gap).ToString(Iso,Inv))){tooClose++;Record("TOO_CLOSE");continue;}
            string evidence="Lettura automatica, collegamento n. "+Long(link["id"]).ToString(Inv);
            if(oraIncerta)evidence+="; ORA_INCERTA";
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality,reset_flag,source_event_id,evidence_ref)
                VALUES(@p0,@p1,@p2,@p3,0,'',@p4)
                """,point,stamp,milli,quality,evidence);
            stored++;Record("STORED_"+quality);
        }
        var outcome=new LiveIngestResult(links.Count,stored,duplicate,tooClose,unreadable,outOfScope,repeated){ConflictingDuplicate=conflictingDuplicate};
        if(checkpoint is not null)CollectorCheckpointStore.Advance(c,tx,checkpoint,outcome,dispositions);
        return outcome;
    }

    public const int MaxCollectorBatch=32;

    // Validate a frozen copy BEFORE acquiring the SQLite writer lock. Every row still has its own receipt and CAS.
    public CollectorBatchResult IngestCheckpointedBatch(CollectorCheckpoint before,long highWater,
        IReadOnlyList<CollectorBatchReading> readings,DateTime receivedUtc,CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(before);ArgumentNullException.ThrowIfNull(readings);
        if(readings.Count is <1 or >MaxCollectorBatch)throw new ArgumentException("Invalid collector batch size");
        var batch=readings.ToArray();
        if(batch.Length is <1 or >MaxCollectorBatch||!CollectorCheckpointStore.TryUtc(before.FromUtc,out var from)||
           highWater<before.HighWater||highWater<before.LastId||receivedUtc.Kind!=DateTimeKind.Utc)
            throw new ArgumentException("Invalid collector batch metadata");
        long previous=before.LastId;
        foreach(var row in batch)
        {
            ct.ThrowIfCancellationRequested();
            if(row is null||row.Id<=previous||row.Id>highWater||!CollectorCheckpointStore.Hex(row.Anchor)||
               !IstanteStoricoAmmesso(row.SensorUtc,receivedUtc,from)||Topic(row.Topic)!=row.Topic||ValueKey(row.ValueKey)!=row.ValueKey||
               !RegistroMetrologico.TryMilli(row.Value,false,out _))throw new ArgumentException("Invalid historical collector batch row");
            previous=row.Id;
        }
        receivedUtc=new DateTime(receivedUtc.Ticks-receivedUtc.Ticks%TimeSpan.TicksPerSecond,DateTimeKind.Utc);
        CollectorBatchResult committed;
        try
        {
            committed=db.Transaction((c,tx)=>
            {
                var current=before;
                var outcomes=new List<LiveIngestResult>(batch.Length);
                foreach(var row in batch)
                {
                    ct.ThrowIfCancellationRequested();
                    var advance=new CollectorCheckpointAdvance(current,row.Id,row.Anchor,highWater);
                    outcomes.Add(IngestTransaction(c,tx,row.Topic,row.ValueKey,receivedUtc,false,_=>(row.Value,row.SensorUtc),row.OraIncerta,advance));
                    current=current with{LastId=row.Id,Anchor=row.Anchor,HighWater=highWater};
                }
                ct.ThrowIfCancellationRequested();
                return new CollectorBatchResult(current,outcomes.AsReadOnly());
            });
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception ex){status.StoreFailed(ex.Message,DateTime.UtcNow);throw;}
        // Only publish volatile counters after commit; uncertain commit is resolved by reopening the checkpoint next round.
        foreach(var outcome in committed.Outcomes)status.Count(outcome,receivedUtc);
        return committed;
    }

}
