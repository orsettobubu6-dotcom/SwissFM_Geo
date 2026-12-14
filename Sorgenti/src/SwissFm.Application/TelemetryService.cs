using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SwissFm.Application;

// Read-only registry of the twenty categories; a catalogue entry is NOT a connected physical sensor.
public sealed record TelemetryDeviceCreate(long PortfolioId,long BuildingId,long? AssetId,
    string DeviceCode,string Protocol,string Manufacturer,string Model,string SerialNumber,
    string Status,string? CommissionedOn,string EvidenceRef);
public sealed record TelemetryPointCreate(long PortfolioId,long BuildingId,long? AssetId,long? DeviceId,
    string ChannelCode,string Label,int SensorFamily,string MetricCode,string UnitCode,
    string ReadingKind,string Origin,int? SamplingSeconds,string PrivacyClass,string EvidenceRef);
public sealed record TelemetrySampleItem(string ObservedAtUtc,string Value,string Quality,
    bool ResetFlag,string SourceEventId,string EvidenceRef);
public sealed record TelemetrySampleBatch(long PortfolioId,long PointId,List<TelemetrySampleItem> Samples);
public sealed record TelemetryDegreeDayCreate(long PortfolioId,long BuildingId,string WeatherDate,
    string StationCode,string TempAvgC,string BaseTempC,string MethodVersion,string SourceRef);

public sealed class TelemetryService
{
    private readonly SqliteStore db;
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static readonly string[] Families={
        "Elettricità generale e curva di carico", "Combustibile e calore", "Acqua generale",
        "Gradi-giorno", "Perdite d'acqua", "Mandata e ritorno riscaldamento",
        "Contaore e avviamenti", "Guasti ascensori e pompe", "Sottocontatori elettrici",
        "Calore per circuito e acqua calda", "Pompa di calore e fotovoltaico", "Temperatura ACS",
        "Temperatura e CO₂ locali", "Presenza aggregata", "Pressione filtri",
        "Contatti finestre", "Ripartizione inquilini", "Umidità tetti e cantine",
        "Irrigazione", "Rifiuti e registro interventi"};
    private static string[] Units=>RegistroMetrologico.CodiciStorici();
    private static string Required(string? s,string key,int max=200)=>DomainRules.Required(s,key,max);
    /// <summary>v0.4.19: words for the fields of this service that the shared table of labels does not know.</summary>
    private static readonly Dictionary<string,string> Words=new(StringComparer.Ordinal)
    {
        ["protocol"]="protocollo",["unit_code"]="unità di misura",["reading_kind"]="tipo di lettura",["origin"]="origine",
        ["privacy_class"]="accesso",["quality"]="qualità",["value"]="valore",["temp_avg_c"]="temperatura media",
        ["base_temp_c"]="temperatura di base",["commissioned_on"]="data di messa in servizio",
    };
    private static string Label(string key)=>Words.TryGetValue(key,out var w)?w:DomainRules.FieldLabel(key);
    /// <summary>v0.4.19: the earliest reading or date accepted, as on the other routes (the year 0001 and 1970 were accepted).</summary>
    private static readonly DateTime Earliest=new(2000,1,1,0,0,0,DateTimeKind.Utc);
    private const string Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";
    private static string Choice(string? s,string key,params string[] allowed)
    {
        var v=Required(s,key,80);
        if(!allowed.Contains(v,StringComparer.Ordinal))throw new ArgumentException($"Valore non ammesso: {Label(key)}.");
        return v;
    }
    private static long Long(object? x)=>Convert.ToInt64(x,Inv);
    private static string Date(string raw,string field)
    {
        if(!DateOnly.TryParseExact(raw,"yyyy-MM-dd",Inv,DateTimeStyles.None,out var d)||
            d.ToString("yyyy-MM-dd",Inv)!=raw)throw new ArgumentException($"Data non valida: {Label(field)}.");
        if(d.Year<Earliest.Year)throw new ArgumentException($"Data non valida: {Label(field)}. Sono accettate le date dal 01.01.2000 in poi.");
        if(d> DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1))throw new ArgumentException($"La data non può essere futura: {Label(field)}.");
        return raw;
    }
    private static DateTime? ParseUtc(string? raw)=>raw is not null && DateTime.TryParseExact(raw,Iso,Inv,
        DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var utc) && utc.ToString(Iso,Inv)==raw ? utc : null;
    /// <summary>The instant of one reading: from 2000 on and not in the future (ten minutes of tolerance for clocks).</summary>
    private static string Timestamp(string raw)
    {
        var utc=ParseUtc(raw)??throw new ArgumentException("Data e ora della lettura non valide: scrivere l'ora UTC come 2026-11-15T08:00:00Z.");
        if(utc<Earliest)throw new ArgumentException("La data e l'ora della lettura sono troppo vecchie: sono accettate le letture dal 01.01.2000 in poi.");
        if(utc>DateTime.UtcNow.AddMinutes(10))throw new ArgumentException("La lettura non può avere una data e ora future.");
        return raw;
    }
    /// <summary>v0.4.19 · The ends of a period asked for (series, difference of meter indices). A different rule from the one of
    /// a reading: an end in the future is not a mistake (the last day chosen is today), it is cut to the latest instant a
    /// reading may have, so no reading is hidden. An end before the start has its own sentence.</summary>
    private static (string Start,string End) Period(string? from,string? to,bool allowEmpty)
    {
        var start=ParseUtc(from)??throw new ArgumentException("Inizio del periodo non valido: scegliere la data d'inizio.");
        var end=ParseUtc(to)??throw new ArgumentException("Fine del periodo non valida: scegliere la data di fine.");
        if(allowEmpty?start>end:start>=end)
            throw new ArgumentException("Il periodo non è valido: la data di fine viene prima della data d'inizio.");
        var latest=DateTime.UtcNow.AddMinutes(10);
        if(end>latest)end=start>latest?start:latest;
        return (start.ToString(Iso,Inv),end.ToString(Iso,Inv));
    }
    private static long Milli(string input,string key)
    {
        var value=(input??"").Trim().Replace(',','.');
        if(value.Length>23||!Regex.IsMatch(value,@"^-?\d{1,13}(?:\.\d{1,3})?$",RegexOptions.CultureInvariant))
            throw new ArgumentException($"Numero non valido: {Label(key)}. Scrivere un numero con al massimo tre decimali, per esempio 12.5.");
        if(!decimal.TryParse(value,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,Inv,out var num))
            throw new ArgumentException($"Numero non valido: {Label(key)}.");
        if(!RegistroMetrologico.TryMilli(num,false,out long milli))
            throw new ArgumentException($"Numero troppo grande: {Label(key)}.");
        return milli;
    }
    private static string Bounded(string? raw,string name,int max=100)
    {
        var value=(raw??"").Trim();
        if(value.Length>max)throw new ArgumentException($"Testo troppo lungo: {Label(name)} (al massimo {max} caratteri).");
        return value;
    }
    private static string Code(string? raw,string name,int max=80)
    {
        var text=Required(raw,name,max);
        if(!Regex.IsMatch(text,@"^[A-Za-z0-9][A-Za-z0-9_:.\-/]{0,99}$",RegexOptions.CultureInvariant))
            throw new ArgumentException($"Valore non ammesso per «{DomainRules.FieldLabel(name)}»: solo lettere senza accenti, cifre e i segni _ : . - / senza spazi.");
        return text;
    }
    public TelemetryService(SqliteStore store)=>db=store;
    public object Catalogue() => new {
        categories=Families.Select((name,index)=>new {id=index+1,level=index<4?1:index<8?2:index<12?3:index<16?4:5,name}).ToArray(),
        units=Units,
        protocols=new[]{"MANUAL","CSV","REST","MQTT","MODBUS","BACNET","OTHER"},
        qualities=new[]{"VALID","SUSPECT","REJECTED"},
        origins=new[]{"MANUAL","METER","SENSOR","FEDERAL_OPEN_DATA","CALCULATED"},
        note="Catalogo di classificazione: nessuna acquisizione da sensore attivata automaticamente."
    };
    public object AddDevice(Actor actor,TelemetryDeviceCreate r)
    {
        var code=Code(r.DeviceCode,"device_code",100);
        var protocol=Choice(r.Protocol,"protocol","BACNET","MODBUS","MQTT","REST","CSV","MANUAL","OTHER");
        var status=Choice(r.Status,"status","PLANNED","ACTIVE","OUT_OF_SERVICE","RETIRED");
        var evidence=Required(r.EvidenceRef,"evidence_ref",240);
        var commissioned=string.IsNullOrWhiteSpace(r.CommissionedOn)?null:Date(r.CommissionedOn,"commissioned_on");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true);
            if(r.AssetId is long asset && !SqliteStore.Exists(c,tx,"SELECT 1 FROM assets WHERE id=@p0 AND building_id=@p1",asset,r.BuildingId))
                throw new UnauthorizedAccessException("Il componente indicato appartiene a un altro edificio.");
            long id=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_telemetry_devices_v031(portfolio_id,building_id,asset_id,device_code,protocol,
                    manufacturer,model,serial_number,status,commissioned_on,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11)
                """,r.PortfolioId,r.BuildingId,r.AssetId,code,protocol,Bounded(r.Manufacturer,"manufacturer"),
                Bounded(r.Model,"model"),Bounded(r.SerialNumber,"serial_number"),status,commissioned,evidence,actor.Id);
            Log(c,tx,actor,r.PortfolioId,"telemetry_device",id,"CREATE",evidence);
            return new{id,portfolio_id=r.PortfolioId,building_id=r.BuildingId};
        });
    }
    public object AddPoint(Actor actor,TelemetryPointCreate r)
    {
        var evidence=Required(r.EvidenceRef,"evidence_ref",240);
        var code=Code(r.ChannelCode,"channel_code",100);
        var metric=Code(r.MetricCode,"metric_code");
        var label=Required(r.Label,"label",200);
        if(r.SensorFamily is < 1 or > 20)throw new ArgumentException("Famiglia sensore: 1–20");
        var unit=Choice(r.UnitCode,"unit_code",Units);
        var kind=Choice(r.ReadingKind,"reading_kind","CUMULATIVE","INSTANT","STATE","EVENT","DAILY_DERIVED");
        var origin=Choice(r.Origin,"origin","SENSOR","METER","MANUAL","FEDERAL_OPEN_DATA","CALCULATED");
        var privacy=Choice(r.PrivacyClass,"privacy_class","BUILDING","RESTRICTED");
        if(r.SamplingSeconds is < 1 or > 2592000)throw new ArgumentException("Intervallo campionamento non valido");
        if((origin is "SENSOR" or "METER") && r.DeviceId is null)throw new ArgumentException("Serve un dispositivo registrato");
        if(kind=="STATE" && unit!="bool")throw new ArgumentException("Stato binario: unità bool richiesta");
        if(kind=="CUMULATIVE" && (unit is "C" or "K" or "ppm" or "bool"))throw new ArgumentException("L'unità scelta non è adatta a una lettura cumulativa.");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true);
            if(r.AssetId is long asset && !SqliteStore.Exists(c,tx,"SELECT 1 FROM assets WHERE id=@p0 AND building_id=@p1",asset,r.BuildingId))
                throw new UnauthorizedAccessException("Il componente indicato appartiene a un altro edificio.");
            if(r.DeviceId is long device && !SqliteStore.Exists(c,tx,"""
                SELECT 1 FROM fm_telemetry_devices_v031 WHERE id=@p0 AND portfolio_id=@p1 AND building_id=@p2
                AND status NOT IN ('OUT_OF_SERVICE','RETIRED')
                """,device,r.PortfolioId,r.BuildingId))
                throw new UnauthorizedAccessException("Dispositivo non attivo o fuori edificio");
            long id=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_telemetry_points_v031(portfolio_id,building_id,asset_id,device_id,channel_code,
                    label,sensor_family,metric_code,unit_code,reading_kind,origin,sampling_seconds,privacy_class,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14)
                """,r.PortfolioId,r.BuildingId,r.AssetId,r.DeviceId,code,label,r.SensorFamily,metric,unit,kind,
                origin,r.SamplingSeconds,privacy,evidence,actor.Id);
            Log(c,tx,actor,r.PortfolioId,"telemetry_point",id,"CREATE",evidence);
            return new{id,portfolio_id=r.PortfolioId,building_id=r.BuildingId};
        });
    }
    private static Dictionary<string,object?> RequirePoint(SqliteConnection c,SqliteTransaction? tx,
        Actor actor,long pid,long pointId,bool edit)
    {
        AuthService.RequirePortfolio(c,tx,actor,pid,edit); // v0.4.4.3: permission before "not found"
        var row=SqliteStore.Row(c,tx,"""
            SELECT id,portfolio_id,building_id,unit_code,reading_kind,origin,privacy_class,state,sampling_seconds
            FROM fm_telemetry_points_v031 WHERE id=@p0 AND portfolio_id=@p1
            """,pointId,pid)??throw new KeyNotFoundException("Canale di misura non trovato: controllare il numero.");
        AuthService.RequireBuilding(c,tx,actor,pid,Long(row["building_id"]),edit);
        if(actor.Role=="ANALYST" && (row["privacy_class"] as string)!="BUILDING")
            throw new UnauthorizedAccessException("Canale con accesso riservato");
        return row;
    }
    private static void Log(SqliteConnection c,SqliteTransaction tx,Actor a,long pid,
        string kind,long id,string action,string evidence)
    {
        SqliteStore.Execute(c,tx,"""
            INSERT INTO fm_activity_log_v030(portfolio_id,resource_type,resource_id,actor_id,operation,evidence_ref)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5)
            """,pid,kind,id,a.Id,action,evidence);
    }
    public object AddSamples(Actor actor,TelemetrySampleBatch r)
    {
        if(r.Samples is null || r.Samples.Count is < 1 or > 500)
            throw new ArgumentException("Inviare da 1 a 500 campioni per lotto");
        return db.Transaction<object>((c,tx)=>
        {
            var p=RequirePoint(c,tx,actor,r.PortfolioId,r.PointId,true);
            if((p["state"] as string)!="ACTIVE")throw new InvalidOperationException("Il canale di misura non è attivo.");
            string kind=(string)p["reading_kind"]!;
            long lastId=0;
            var incoming=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in r.Samples)
            {
                string stamp=Timestamp(item.ObservedAtUtc);
                if(!incoming.Add(stamp))throw new ArgumentException("La stessa data e ora compare due volte nelle letture inviate.");
                long value=Milli(item.Value,"value");
                var quality=Choice(item.Quality,"quality","VALID","SUSPECT","REJECTED");
                var evidence=(item.EvidenceRef??"").Trim();
                if(evidence.Length>240)throw new ArgumentException("Riferimento troppo lungo");
                if(item.ResetFlag && (kind!="CUMULATIVE" || evidence.Length==0))
                    throw new ArgumentException("Reset cumulativo: prova documentale obbligatoria");
                if(kind=="CUMULATIVE" && value<0)throw new ArgumentException("Indice cumulativo negativo");
                if(kind=="STATE" && value is not (0 or 1000))throw new ArgumentException("Per questo canale il valore deve essere 0 oppure 1.");
                string eventId=(item.SourceEventId??"").Trim();
                if(eventId.Length>200)throw new ArgumentException("ID evento troppo lungo");
                // Bitemporal checks also cover out-of-order imports, not only chronological batches.
                if(kind=="CUMULATIVE" && quality=="VALID")
                {
                    var before=SqliteStore.Row(c,tx,"""
                        SELECT value_milli,reset_flag FROM fm_telemetry_samples_v031
                        WHERE point_id=@p0 AND observed_at_utc<@p1 AND quality='VALID'
                        ORDER BY observed_at_utc DESC LIMIT 1
                        """,r.PointId,stamp);
                    if(before is not null && !item.ResetFlag && value<Long(before["value_milli"]))
                        throw new InvalidOperationException("Indice cumulativo decrescente: reset con prova o lettura da verificare");
                    var after=SqliteStore.Row(c,tx,"""
                        SELECT value_milli,reset_flag FROM fm_telemetry_samples_v031
                        WHERE point_id=@p0 AND observed_at_utc>@p1 AND quality='VALID'
                        ORDER BY observed_at_utc ASC LIMIT 1
                        """,r.PointId,stamp);
                    if(after is not null && Long(after["reset_flag"])==0 && value>Long(after["value_milli"]))
                        throw new InvalidOperationException("Indice incoerente con lettura successiva");
                }
                lastId=SqliteStore.Execute(c,tx,"""
                    INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality,
                        reset_flag,source_event_id,evidence_ref) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)
                    """,r.PointId,stamp,value,quality,item.ResetFlag?1:0,eventId,evidence);
            }
            // v0.4.19: the message said "evidence_ref (ultimo campione)"
            if(string.IsNullOrWhiteSpace(r.Samples[^1].EvidenceRef))
                throw new ArgumentException("Campo obbligatorio mancante: prova documentale dell'ultima lettura.");
            Log(c,tx,actor,r.PortfolioId,"telemetry_point",r.PointId,"IMPORT_"+r.Samples.Count,
                Required(r.Samples[^1].EvidenceRef,"evidence_ref",240));
            return new{point_id=r.PointId,imported=r.Samples.Count,last_sample_id=lastId};
        });
    }
    public object AddDegreeDay(Actor actor,TelemetryDegreeDayCreate r)
    {
        string date=Date(r.WeatherDate,"weather_date");
        var station=Code(r.StationCode,"station_code",20);
        var method=Code(r.MethodVersion,"method_version",80);
        var source=Required(r.SourceRef,"source_ref",240);
        long temp=Milli(r.TempAvgC,"temp_avg_c"),baseTemp=Milli(r.BaseTempC,"base_temp_c");
        if(temp is < -90000 or > 70000 || baseTemp is < -50000 or > 50000)
            throw new ArgumentException("Temperature fuori campo plausibile");
        long hdd=Math.Max(0,baseTemp-temp);
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true);
            long id=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_weather_degree_days_v031(portfolio_id,building_id,weather_date,station_code,
                  temp_avg_milli_c,base_temp_milli_c,heating_degree_days_milli,method_version,source_ref)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)
                """,r.PortfolioId,r.BuildingId,date,station,temp,baseTemp,hdd,method,source);
            Log(c,tx,actor,r.PortfolioId,"telemetry_hdd",id,"CREATE",source);
            return new{id,heating_degree_days_milli=hdd,method_version=method,
                warning="Gradi-giorno semplici, calcolati sulla media giornaliera: non sono un indice normativo certificato."};
        });
    }
    /// <summary>v0.4.20 · The state of a channel's data, as the telemetry sheet says it (VALID, STALE «non aggiornato», UNAVAILABLE «nessuna lettura»,
    /// or the quality of the last sample). A channel is stale after twice its sampling interval (at least 60 s); without an interval, after a
    /// day for an instant reading and after 30 days for the others. One rule for the sheet and for the map.</summary>
    public static string DataState(bool hasValue,string? latestUtc,string? quality,long? samplingSeconds,string readingKind,DateTime nowUtc)
    {
        if(!hasValue||latestUtc is null)return "UNAVAILABLE";
        var time=DateTime.ParseExact(latestUtc,"yyyy-MM-dd'T'HH:mm:ss'Z'",Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
        long seconds=samplingSeconds is null?(readingKind=="INSTANT"?86400L:2592000L):Math.Max(60L,samplingSeconds.Value*2);
        return quality!="VALID"?(quality??"VALID"):nowUtc-time>TimeSpan.FromSeconds(seconds)?"STALE":"VALID";
    }
    public object Building(Actor actor,long pid,long bid)
    {
        using var c=db.Read();
        AuthService.RequireBuilding(c,null,actor,pid,bid);
        var devices=SqliteStore.Rows(c,null,"""
            SELECT id,asset_id,device_code,protocol,manufacturer,model,status,evidence_ref
            FROM fm_telemetry_devices_v031 WHERE portfolio_id=@p0 AND building_id=@p1 ORDER BY id DESC LIMIT 200
            """,pid,bid);
        var points=SqliteStore.Rows(c,null,"""
            SELECT p.id,p.device_id,p.channel_code,p.label,p.sensor_family,p.metric_code,p.unit_code,
                   p.reading_kind,p.origin,p.sampling_seconds,p.privacy_class,p.state,
                   s.observed_at_utc AS latest_utc,s.value_milli AS latest_milli,s.quality AS latest_quality,
                   s.reset_flag AS latest_reset
            FROM fm_telemetry_points_v031 p LEFT JOIN fm_telemetry_samples_v031 s
              ON s.id=(SELECT id FROM fm_telemetry_samples_v031
                       WHERE point_id=p.id ORDER BY observed_at_utc DESC LIMIT 1)
            WHERE p.portfolio_id=@p0 AND p.building_id=@p1
            AND (p.privacy_class='BUILDING' OR @p2=1) ORDER BY p.sensor_family,p.channel_code LIMIT 250
            """,pid,bid,actor.Role=="ANALYST"?0:1);
        foreach(var point in points)
        {
            point["data_state"]=DataState(point["latest_milli"] is not null,point["latest_utc"] as string,point["latest_quality"] as string,
                point["sampling_seconds"] is null?null:Long(point["sampling_seconds"]),(string)point["reading_kind"]!,DateTime.UtcNow);
            if(point["latest_milli"] is null)continue;
            point["latest_value"]=Long(point["latest_milli"])/1000m;
        }
        var hdd=SqliteStore.Rows(c,null,"""
            SELECT station_code,method_version,base_temp_milli_c,COUNT(*) AS days,
                SUM(heating_degree_days_milli) AS degree_days_milli,MAX(weather_date) AS latest_date
            FROM fm_weather_degree_days_v031 WHERE portfolio_id=@p0 AND building_id=@p1
            GROUP BY station_code,method_version,base_temp_milli_c ORDER BY latest_date DESC LIMIT 30
            """,pid,bid);
        long totalDevices=SqliteStore.Count(c,null,"SELECT count(*) FROM fm_telemetry_devices_v031 WHERE portfolio_id=@p0 AND building_id=@p1",pid,bid);
        long totalPoints=SqliteStore.Count(c,null,"SELECT count(*) FROM fm_telemetry_points_v031 WHERE portfolio_id=@p0 AND building_id=@p1 AND (privacy_class='BUILDING' OR @p2=1)",pid,bid,actor.Role=="ANALYST"?0:1);
        return new{portfolio_id=pid,building_id=bid,devices,points,degree_days=hdd,
            device_total=totalDevices,point_total=totalPoints,
            devices_truncated=totalDevices>devices.Count,points_truncated=totalPoints>points.Count,
            acquisition="MANUAL_OR_DOCUMENTED_IMPORT_ONLY",automatic_ot_connection=false};
    }
    public object Series(Actor actor,long pid,long pointId,string from,string to,int limit)
    {
        if(limit is < 1 or > 500)throw new ArgumentException("Limite da 1 a 500");
        var (start,end)=Period(from,to,true);   // v0.4.19: was the rule of a reading, which refused any period ending today
        using var c=db.Read();
        var p=RequirePoint(c,null,actor,pid,pointId,false);
        var data=SqliteStore.Rows(c,null,"""
            SELECT observed_at_utc,value_milli,quality,reset_flag,source_event_id,evidence_ref
            FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc BETWEEN @p1 AND @p2
            ORDER BY observed_at_utc DESC LIMIT @p3
            """,pointId,start,end,limit+1);
        // v0.4.19 (independent verification): when the period holds more readings than the limit, the most recent ones are returned (it was
        // the oldest: on a channel read every 15 minutes the proposed period of 30 days never showed the readings of today).
        bool more=data.Count>limit;
        if(more)data.RemoveAt(data.Count-1);
        data.Reverse();
        return new{point_id=pointId,unit_code=p["unit_code"],reading_kind=p["reading_kind"],samples=data,has_more=more,
            note="Valori value_milli in millesimi dell'unità del canale. Nessuna interpolazione. Con has_more sono le letture più recenti del periodo."};
    }
    public object Consumption(Actor actor,long pid,long pointId,string from,string to)
    {
        var (start,end)=Period(from,to,false);   // v0.4.19
        using var c=db.Read();
        var point=RequirePoint(c,null,actor,pid,pointId,false);
        if((point["reading_kind"] as string)!="CUMULATIVE")throw new ArgumentException("La differenza fra due indici si calcola solo per i contatori cumulativi.");
        var earlier=SqliteStore.Row(c,null,"""
            SELECT observed_at_utc,value_milli FROM fm_telemetry_samples_v031
            WHERE point_id=@p0 AND observed_at_utc<=@p1 AND quality='VALID' ORDER BY observed_at_utc DESC LIMIT 1
            """,pointId,start);
        var later=SqliteStore.Row(c,null,"""
            SELECT observed_at_utc,value_milli FROM fm_telemetry_samples_v031
            WHERE point_id=@p0 AND observed_at_utc<=@p1 AND quality='VALID' ORDER BY observed_at_utc DESC LIMIT 1
            """,pointId,end);
        if(earlier is null||later is null || Equals(earlier["observed_at_utc"],later["observed_at_utc"]))
            return new{point_id=pointId,unit_code=point["unit_code"],consumption=(decimal?)null,
                reason="Per la differenza fra indici occorrono due letture valide: una entro l'inizio del periodo e una successiva."};
        long exceptions=SqliteStore.Count(c,null,"""
            SELECT COUNT(*) FROM fm_telemetry_samples_v031 WHERE point_id=@p0
            AND observed_at_utc>@p1 AND observed_at_utc<=@p2 AND (quality<>'VALID' OR reset_flag=1)
            """,pointId,earlier["observed_at_utc"],later["observed_at_utc"]);
        long delta=Long(later["value_milli"])-Long(earlier["value_milli"]);
        if(exceptions>0||delta<0)
            return new{point_id=pointId,unit_code=point["unit_code"],consumption=(decimal?)null,
                reason="Reset o letture non validate nell'intervallo: consumo non calcolabile automaticamente."};
        return new{point_id=pointId,unit_code=point["unit_code"],consumption=(decimal?)(delta/1000m),
            actual_start_utc=earlier["observed_at_utc"],actual_end_utc=later["observed_at_utc"],
            reason="Differenza tra la prima e l'ultima lettura valida del periodo indicato qui sotto, che può essere più corto di quello richiesto."};
    }
}
