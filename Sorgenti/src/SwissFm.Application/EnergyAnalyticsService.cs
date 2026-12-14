using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;
using System.Globalization;

namespace SwissFm.Application;

// Deterministic 15-minute analytics, no trained model and no imputation of missing readings.
public sealed record EnergyBin(string ObservedAtUtc,string LocalDate,int LocalHour,int Weekday,
    decimal RatePerHour,decimal? Consumption,decimal? PowerKw);
public sealed record EnergyDaily(string LocalDate,int ValidIntervals,decimal ObservedConsumption,
    decimal? PeakRatePerHour);
public sealed record EnergyHourly(int LocalHour,int Count,decimal MeanRatePerHour);
public sealed record EnergyWeekday(int Weekday,int Count,decimal MeanRatePerHour);
public sealed record EnergySpike(string ObservedAtUtc,decimal RatePerHour,decimal ThresholdPerHour);
public sealed record EnergyProfile(long PointId,string UnitCode,string ReadingKind,string MetricCode,
    string FromUtc,string ToUtc,string Timezone,int IntervalSeconds,
    int ExpectedIntervals,int ValidIntervals,int ValidSamples,int SuspectSamples,int RejectedSamples,
    int ResetSamples,int IrregularIntervals,decimal CoveragePercent,
    decimal? ObservedConsumption,decimal? CompletePeriodConsumption,
    string? ConsumptionUnit,decimal? PeakRatePerHour,string RateUnit,
    string? PeakAtUtc,decimal? MeanRatePerHour,decimal? NightMeanRatePerHour,
    decimal? P95RatePerHour,List<EnergyDaily> Daily,List<EnergyHourly> Hourly,
    List<EnergyWeekday> Weekly,List<EnergySpike> Spikes,string QualityNote);

public sealed class EnergyAnalyticsService
{
    private readonly SqliteStore db;
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static readonly TimeZoneInfo SwissZone=FindSwissZone();
    private static TimeZoneInfo FindSwissZone()
    {
        try{return TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");}
        catch(TimeZoneNotFoundException){return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");}
    }
    private static DateTime Stamp(string raw)
    {
        if(!DateTime.TryParseExact(raw,"yyyy-MM-dd'T'HH:mm:ss'Z'",Inv,
             DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var d)
             || d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",Inv)!=raw)
            throw new ArgumentException("Data e ora non valide: scrivere l'ora UTC come 2026-11-15T08:00:00Z.");
        return d;
    }
    /// <summary>v0.4.19 · The longest period of an analysis: 31 days of the Swiss calendar. The longest 31 Swiss days are the ones
    /// with the October change of time, 745 hours, and that is the limit: every 31 calendar days pass, 32 never do (at least
    /// 767 hours), and so does the earlier period of the same length used by the comparison. The end is cut to the latest
    /// instant a reading may have (an end today is not a mistake). Both were refused: 744 hours was the limit.</summary>
    public const int MaxAnalysisDays=31;
    internal static (DateTime Start,DateTime End) AnalysisPeriod(string from,string to)
    {
        var start=Stamp(from);var end=Stamp(to);
        var latest=DateTime.UtcNow.AddMinutes(10);
        if(end>latest)end=latest;
        if(start>=end)
            throw new ArgumentException(start>=latest&&Stamp(to)>start
                ?"Il periodo dell'analisi comincia nel futuro: non ci sono ancora letture."
                :"Il periodo dell'analisi non è valido: la data di fine deve venire dopo la data d'inizio.");
        if(end-start>TimeSpan.FromDays(MaxAnalysisDays)+TimeSpan.FromHours(1))
            throw new ArgumentException($"Il periodo dell'analisi può durare al massimo {MaxAnalysisDays} giorni: scegliere un periodo più corto.");
        return (start,end);
    }
    private static long L(object? x)=>Convert.ToInt64(x,Inv);
    private static decimal Round(decimal value)=>decimal.Round(value,3,MidpointRounding.ToEven);
    private sealed record Sample(DateTime Utc,long Milli,string Quality,bool Reset);
    public EnergyAnalyticsService(SqliteStore store)=>db=store;

    public EnergyProfile Profile(Actor actor,long pid,long pointId,string from,string to)
    {
        var (start,end)=AnalysisPeriod(from,to);
        to=end.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",Inv);   // v0.4.19: the end actually analysed
        using var c=db.Read();
        AuthService.RequirePortfolio(c,null,actor,pid); // v0.4.4.3: permission before "not found"
        var p=SqliteStore.Row(c,null,"""
            SELECT portfolio_id,building_id,unit_code,reading_kind,metric_code,sampling_seconds,privacy_class,state
            FROM fm_telemetry_points_v031 WHERE portfolio_id=@p0 AND id=@p1
            """,pid,pointId)??throw new KeyNotFoundException("Canale di misura non trovato: controllare il numero.");
        AuthService.RequireBuilding(c,null,actor,pid,L(p["building_id"]));
        if(actor.Role=="ANALYST" && (p["privacy_class"] as string)!="BUILDING")
            throw new UnauthorizedAccessException("Canale di misura con accesso riservato.");
        if((p["state"] as string)!="ACTIVE")throw new InvalidOperationException("Il canale di misura non è attivo.");
        if(p["sampling_seconds"] is null || L(p["sampling_seconds"])!=900)
            throw new InvalidOperationException("L'analisi dell'energia richiede un canale con una lettura ogni 15 minuti: registrare il canale con 900 secondi come intervallo di campionamento.");
        string kind=(string)p["reading_kind"]!,unit=(string)p["unit_code"]!;
        bool cumulative=kind=="CUMULATIVE"&&(unit is "kWh" or "m3");
        bool instant=kind=="INSTANT"&&(unit is "kW" or "W");
        if(!cumulative&&!instant)
            throw new InvalidOperationException("L'analisi dell'energia è possibile solo per un contatore cumulativo in kWh o m3 oppure per una potenza istantanea in kW o W.");
        var all=SqliteStore.Rows(c,null,"""
            SELECT observed_at_utc,value_milli,quality,reset_flag FROM fm_telemetry_samples_v031
            WHERE point_id=@p0 AND observed_at_utc>=@p1 AND observed_at_utc<=@p2
            ORDER BY observed_at_utc LIMIT 20001
            """,pointId,from,to);
        if(all.Count>20000)throw new InvalidOperationException("Oltre 20000 letture: restringere l'intervallo");
        var samples=all.Select(row=>new Sample(Stamp((string)row["observed_at_utc"]!),
            L(row["value_milli"]),(string)row["quality"]!,L(row["reset_flag"])!=0)).ToList();
        int valid=samples.Count(s=>s.Quality=="VALID"),suspect=samples.Count(s=>s.Quality=="SUSPECT"),
            rejected=samples.Count(s=>s.Quality=="REJECTED"),resets=samples.Count(s=>s.Reset);
        int expected=cumulative?(int)Math.Floor((end-start).TotalSeconds/900.0):
            (int)Math.Floor((end-start).TotalSeconds/900.0)+1;
        // An INSTANT reading is a spot value, not automatically an interval average for billing.
        var (bins,irregular)=BuildBins(samples,start,cumulative,instant,unit);
        var ordered=bins.Select(x=>x.RatePerHour).OrderBy(x=>x).ToList();
        decimal? avg=ordered.Count>0?Round(ordered.Sum()/ordered.Count):null;
        decimal? peak=ordered.Count>0?Round(ordered[^1]):null;
        var peakBin=bins.OrderByDescending(x=>x.RatePerHour).FirstOrDefault();
        var nights=bins.Where(x=>x.LocalHour<6).ToList();
        decimal? night=nights.Count>0?Round(nights.Sum(x=>x.RatePerHour)/nights.Count):null;
        decimal? p95=ordered.Count>0?Round(ordered[(int)Math.Ceiling(0.95*ordered.Count)-1]):null;
        int observed=Math.Min(expected,bins.Count);
        decimal coverage=expected==0?0:decimal.Round(Math.Min(100m,100m*observed/expected),2);
        decimal? consumptionTotal=cumulative?Round(bins.Sum(x=>x.Consumption??0m)):null;
        // The observed sum is ALWAYS partial unless every expected interval is valid; never impute missing energy.
        bool alignedWindow=((end-start).TotalSeconds%900)==0;
        decimal? complete=cumulative&&alignedWindow&&observed==expected&&suspect==0&&rejected==0&&resets==0&&irregular==0
            ?consumptionTotal:null;
        var daily=bins.GroupBy(x=>x.LocalDate).OrderBy(g=>g.Key)
            .Select(g=>new EnergyDaily(g.Key,g.Count(),Round(g.Sum(x=>x.Consumption??0m)),Round(g.Max(x=>x.RatePerHour))))
            .ToList();
        var hourly=bins.GroupBy(x=>x.LocalHour).OrderBy(g=>g.Key)
            .Select(g=>new EnergyHourly(g.Key,g.Count(),Round(g.Average(x=>x.RatePerHour)))).ToList();
        var weekly=bins.GroupBy(x=>x.Weekday).OrderBy(g=>g.Key)
            .Select(g=>new EnergyWeekday(g.Key,g.Count(),Round(g.Average(x=>x.RatePerHour)))).ToList();
        // Robust high spikes: median + six median-absolute-deviations, min 16 VALID bins.
        // Zero MAD or insufficient samples => no automatic 'anomaly' assertion.
        var spikes=new List<EnergySpike>();
        if(ordered.Count>=16)
        {
            decimal median=Median(ordered);
            decimal mad=Median(ordered.Select(v=>Math.Abs(v-median)).OrderBy(v=>v).ToList());
            if(mad>0)
            {
                decimal limit=median+6m*1.4826m*mad;
                spikes=bins.Where(x=>x.RatePerHour>limit).Take(50)
                    .Select(x=>new EnergySpike(x.ObservedAtUtc,Round(x.RatePerHour),Round(limit))).ToList();
            }
        }
        string note=cumulative
           ?"Solo incrementi fra due letture valide distanti 15 minuti e senza azzeramento del contatore. Somma parziale salvo copertura piena; nessuna interpolazione."
           :"Potenza puntuale osservata: i campioni NON sono medie dei 15 minuti, quindi nessun kWh inferito.";
        return new EnergyProfile(pointId,unit,kind,(string)p["metric_code"]!,from,to,"Europe/Zurich",900,
            expected,observed,valid,suspect,rejected,resets,irregular,coverage,
            consumptionTotal,complete,cumulative?unit:null,peak,cumulative?(unit=="kWh"?"kW":"m3/h"):"kW",
            peakBin?.ObservedAtUtc,avg,night,p95,daily,hourly,weekly,spikes,note);
    }
    /// <summary>Turns raw samples into 15-minute bins. Shared by the profile and by the energy board:
    /// only VALID samples, no interpolation, a cumulative interval is attributed to its start.</summary>
    private static (List<EnergyBin> Bins,int Irregular) BuildBins(List<Sample> samples,DateTime start,bool cumulative,bool instant,string unit)
    {
        var bins=new List<EnergyBin>();int irregular=0;
        var seenInstantSlots=new HashSet<int>();
        Sample? previous=null;
        foreach(var current in samples)
        {
            if(instant)
            {
                int slot=(int)Math.Floor((current.Utc-start).TotalSeconds/900.0);
                if(!seenInstantSlots.Add(slot)){irregular++;continue;}
                if(current.Quality=="VALID"&&!current.Reset)
                {
                    decimal kW=unit=="W"?current.Milli/1000000m:current.Milli/1000m;
                    bins.Add(ToBin(current.Utc,kW,null,kW));
                }
                continue;
            }
            if(previous is not null)
            {
                var seconds=(current.Utc-previous.Utc).TotalSeconds;
                if(seconds==900 && current.Quality=="VALID" && previous.Quality=="VALID"
                   && !current.Reset && !previous.Reset && current.Milli>=previous.Milli)
                {
                    decimal consumption=(current.Milli-previous.Milli)/1000m;
                    decimal perHour=consumption*4m;
                    // Attribute the interval to its START (avoids shifting midnight usage to tomorrow).
                    bins.Add(ToBin(previous.Utc,perHour,consumption,unit=="kWh"?perHour:null));
                }
                else irregular++;
            }
            previous=current;
        }
        return (bins,irregular);
    }

    private static string Utc(DateTime d)=>d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",Inv);
    private static bool Analysable(Dictionary<string,object?> p,out bool cumulative,out bool instant)
    {
        string kind=(string)p["reading_kind"]!,unit=(string)p["unit_code"]!;
        cumulative=kind=="CUMULATIVE"&&(unit is "kWh" or "m3");
        instant=kind=="INSTANT"&&(unit is "kW" or "W");
        return (p["state"] as string)=="ACTIVE"&&p["sampling_seconds"] is not null&&L(p["sampling_seconds"])==900&&(cumulative||instant);
    }
    private static List<Sample> LoadSamples(Microsoft.Data.Sqlite.SqliteConnection c,long pointId,DateTime from,DateTime to)
    {
        var rows=SqliteStore.Rows(c,null,"""
            SELECT observed_at_utc,value_milli,quality,reset_flag FROM fm_telemetry_samples_v031
            WHERE point_id=@p0 AND observed_at_utc>=@p1 AND observed_at_utc<=@p2
            ORDER BY observed_at_utc LIMIT 20001
            """,pointId,Utc(from),Utc(to));
        if(rows.Count>20000)throw new InvalidOperationException("Oltre 20000 letture nel periodo di riferimento");
        return rows.Select(row=>new Sample(Stamp((string)row["observed_at_utc"]!),
            L(row["value_milli"]),(string)row["quality"]!,L(row["reset_flag"])!=0)).ToList();
    }

    /// <summary>Read model of the "Energia" page for one building (v0.3.14): the measuring points with their state,
    /// and for one point today's hourly profile next to a historical reference, data quality, alarm rules and the
    /// latest alarm with its linked intervention. Nothing is estimated: the reference is the plain mean of the same
    /// local hour over the previous 28 days of the same kind (working days or weekend) and is omitted under 3 days.</summary>
    /// <summary>Public holidays of Canton Ticino (fixed dates and the four tied to Easter). School holidays are not known here.</summary>
    public static bool IsTicinoHoliday(DateOnly d)
    {
        if((d.Month,d.Day) is (1,1) or (1,6) or (3,19) or (5,1) or (6,29) or (8,1) or (8,15) or (11,1) or (12,8) or (12,25) or (12,26))return true;
        int y=d.Year,a=y%19,b=y/100,c=y%100,e=b/4,f=b%4,g=(8*b+13)/25,h=(19*a+b-e-g+15)%30,i=c/4,k=c%4,l=(32+2*f+2*i-h-k)%7,m=(a+11*h+19*l)/433;
        int month=(h+l-7*m+90)/25,day=(h+l-7*m+33*month+19)%32;
        int offset=d.DayNumber-new DateOnly(y,month,day).DayNumber;
        return offset is 1 or 39 or 50 or 60; // Easter Monday, Ascension, Whit Monday, Corpus Christi
    }
    private static bool NonWorking(DateOnly d)=>d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday||IsTicinoHoliday(d);
    private static bool NonWorking(string isoDate)=>NonWorking(DateOnly.ParseExact(isoDate,"yyyy-MM-dd",Inv));
    public object Board(Actor actor,long pid,long bid,long? pointId)
    {
        using var c=db.Read();
        AuthService.RequireBuilding(c,null,actor,pid,bid);
        int privileged=actor.Role=="ANALYST"?0:1;
        DateTime now=DateTime.UtcNow;
        DateTime localNow=TimeZoneInfo.ConvertTimeFromUtc(now,SwissZone);
        string today=localNow.ToString("yyyy-MM-dd",Inv);
        DateTime dayStart=TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localNow.Date,DateTimeKind.Unspecified),SwissZone);
        DateTime referenceStart=dayStart.AddDays(-28);
        bool weekendToday=NonWorking(DateOnly.FromDateTime(localNow));bool holidayToday=IsTicinoHoliday(DateOnly.FromDateTime(localNow));

        var points=SqliteStore.Rows(c,null,"""
            SELECT p.id,p.channel_code,p.label,p.sensor_family,p.metric_code,p.unit_code,p.reading_kind,p.sampling_seconds,p.state,
              s.observed_at_utc AS latest_utc,s.value_milli AS latest_milli,s.quality AS latest_quality,
              (SELECT COUNT(*) FROM fm_alarm_cases_v032 ca JOIN fm_alarm_rules_v032 r ON r.id=ca.rule_id
                 WHERE r.point_id=p.id AND ca.status IN ('RAISED','ACKNOWLEDGED')) AS open_cases,
              (SELECT COUNT(*) FROM fm_alarm_cases_v032 ca JOIN fm_alarm_rules_v032 r ON r.id=ca.rule_id
                 WHERE r.point_id=p.id AND ca.status IN ('RAISED','ACKNOWLEDGED') AND r.severity IN ('HIGH','CRITICAL')) AS open_severe
            FROM fm_telemetry_points_v031 p LEFT JOIN fm_telemetry_samples_v031 s
              ON s.id=(SELECT id FROM fm_telemetry_samples_v031 WHERE point_id=p.id ORDER BY observed_at_utc DESC LIMIT 1)
            WHERE p.portfolio_id=@p0 AND p.building_id=@p1 AND (p.privacy_class='BUILDING' OR @p2=1)
            ORDER BY p.sensor_family,p.channel_code LIMIT 60
            """,pid,bid,privileged);
        var binsByPoint=new Dictionary<long,List<EnergyBin>>();
        var samplesByPoint=new Dictionary<long,List<Sample>>();
        var cards=new List<object>();
        long? firstAnalysable=null,firstAlarmed=null;
        foreach(var p in points)
        {
            long id=L(p["id"]);
            bool ok=Analysable(p,out bool cumulative,out bool instant);
            string unit=(string)p["unit_code"]!;
            string dataState="UNAVAILABLE";decimal? latest=null;
            if(p["latest_milli"] is not null)
            {
                var time=Stamp((string)p["latest_utc"]!);
                long seconds=p["sampling_seconds"] is null?86400L:Math.Max(60L,L(p["sampling_seconds"])*2);
                string quality=(string)p["latest_quality"]!;
                dataState=quality!="VALID"?quality:now-time>TimeSpan.FromSeconds(seconds)?"STALE":"VALID";
                latest=L(p["latest_milli"])/1000m;
            }
            decimal?[]? spark=null;
            if(ok)
            {
                var samples=LoadSamples(c,id,referenceStart,now);
                var (bins,_)=BuildBins(samples,referenceStart,cumulative,instant,unit);
                binsByPoint[id]=bins;samplesByPoint[id]=samples;
                spark=new decimal?[24];
                foreach(var g in bins.Where(b=>b.LocalDate==today).GroupBy(b=>b.LocalHour))spark[g.Key]=Round(g.Average(b=>b.RatePerHour));
                firstAnalysable??=id;
            }
            long open=L(p["open_cases"]),severe=L(p["open_severe"]);
            if(open>0&&ok)firstAlarmed??=id;
            string state=severe>0?"CRIT":open>0?"WARN":dataState is "STALE" or "UNAVAILABLE"?"NODATA":dataState=="VALID"?"OK":"WARN";
            cards.Add(new{id,label=p["label"],channel_code=p["channel_code"],sensor_family=p["sensor_family"],metric_code=p["metric_code"],
                unit_code=unit,reading_kind=p["reading_kind"],point_state=p["state"],analysable=ok,
                rate_unit=ok?(cumulative?(unit=="kWh"?"kW":"m3/h"):"kW"):null,
                latest_value=latest,latest_utc=p["latest_utc"],data_state=dataState,state,open_cases=open,spark});
        }
        long? chosen=pointId??firstAlarmed??firstAnalysable??(points.Count>0?L(points[0]["id"]):null);
        object? selected=null;
        var row=chosen is long cid?points.FirstOrDefault(p=>L(p["id"])==cid):null;
        if(pointId is not null&&row is null)throw new KeyNotFoundException("Canale di misura non trovato: controllare il numero.");
        if(row is not null)
        {
            long id=L(row["id"]);
            bool ok=Analysable(row,out bool cumulative,out _);
            string unit=(string)row["unit_code"]!;
            var rules=SqliteStore.Rows(c,null,"""
                SELECT r.id,r.rule_code,r.comparator,r.threshold_milli,r.consecutive_samples,r.stale_after_seconds,r.severity,r.procedure_ref,
                  (SELECT e.action FROM fm_alarm_rule_events_v032 e WHERE e.rule_id=r.id ORDER BY e.id DESC LIMIT 1) AS last_action,
                  rt.last_outcome,rt.evaluated_at_utc,
                  (SELECT ca.id FROM fm_alarm_cases_v032 ca WHERE ca.rule_id=r.id AND ca.status IN ('RAISED','ACKNOWLEDGED') ORDER BY ca.id DESC LIMIT 1) AS open_case_id
                FROM fm_alarm_rules_v032 r LEFT JOIN fm_alarm_runtime_v032 rt ON rt.rule_id=r.id
                WHERE r.portfolio_id=@p0 AND r.point_id=@p1 ORDER BY r.id LIMIT 50
                """,pid,id);
            foreach(var r in rules)
            {
                r["status"]=(string?)r["last_action"] switch{"APPROVE" or "ENABLE"=>"ACTIVE","DISABLE"=>"DISABLED",_=>"DRAFT"};
                r["threshold"]=r["threshold_milli"] is null?null:L(r["threshold_milli"])/1000m;
                r["unit_code"]=unit;r.Remove("last_action");r.Remove("threshold_milli");
            }
            var cases=SqliteStore.Rows(c,null,"""
                SELECT ca.id,ca.status,ca.raised_at_utc,ca.closed_at_utc,r.id AS rule_id,r.rule_code,r.severity,r.comparator,r.threshold_milli,
                  rt.last_outcome,s.value_milli AS raised_milli,s.observed_at_utc AS raised_sample_utc,
                  link.work_order_id,o.status AS order_status,o.assignee AS order_assignee,o.title AS order_title
                FROM fm_alarm_cases_v032 ca JOIN fm_alarm_rules_v032 r ON r.id=ca.rule_id
                LEFT JOIN fm_alarm_runtime_v032 rt ON rt.rule_id=r.id
                LEFT JOIN fm_telemetry_samples_v031 s ON s.id=ca.raised_sample_id
                LEFT JOIN fm_alarm_work_orders_v032 link ON link.case_id=ca.id
                LEFT JOIN fm_work_orders_v030 o ON o.id=link.work_order_id
                WHERE r.portfolio_id=@p0 AND r.point_id=@p1 ORDER BY (ca.status IN ('RAISED','ACKNOWLEDGED')) DESC,
                  CASE WHEN ca.status NOT IN ('RAISED','ACKNOWLEDGED') THEN 0 WHEN r.severity='CRITICAL' THEN 0 WHEN r.severity='HIGH' THEN 1 WHEN r.severity='WARNING' THEN 2 ELSE 3 END,ca.id DESC LIMIT 12
                """,pid,id);
            object Flow(Dictionary<string,object?> last)=>new{case_id=L(last["id"]),status=last["status"],raised_at_utc=last["raised_at_utc"],closed_at_utc=last["closed_at_utc"],
                rule_id=L(last["rule_id"]),rule_code=last["rule_code"],severity=last["severity"],comparator=last["comparator"],
                threshold=last["threshold_milli"] is null?(decimal?)null:L(last["threshold_milli"])/1000m,
                raised_value=last["raised_milli"] is null?(decimal?)null:L(last["raised_milli"])/1000m,raised_sample_utc=last["raised_sample_utc"],
                rule_outcome=last["last_outcome"],unit_code=unit,
                work_order=last["work_order_id"] is null?null:new{id=L(last["work_order_id"]),status=last["order_status"],assignee=last["order_assignee"],title=last["order_title"]}};
            // Every open case is actionable; with none open, the most recent closed one tells how the last alarm ended.
            var open=cases.Where(x=>(x["status"] as string) is "RAISED" or "ACKNOWLEDGED").Select(Flow).ToList();
            object? flow=open.Count>0?open[0]:cases.Count>0?Flow(cases[0]):null;
            var flows=open.Count>0?open:flow is null?new List<object>():new List<object>{flow};
            if(!ok)
                selected=new{point_id=id,analysable=false,
                    reason="Il profilo richiede un canale attivo a 15 minuti: indice cumulativo in kWh o m3, oppure potenza istantanea in kW o W.",rules,flow,flows};
            else
            {
                var bins=binsByPoint[id];var samples=samplesByPoint[id];
                var todayBins=bins.Where(b=>b.LocalDate==today).ToList();
                var history=bins.Where(b=>string.CompareOrdinal(b.LocalDate,today)<0&&NonWorking(b.LocalDate)==weekendToday).ToList();
                // Per hour: the mean of every past day, then the mean and the 10th-90th percentile across those days.
                var reference=history.GroupBy(b=>b.LocalHour).ToDictionary(g=>g.Key,g=>
                {
                    var perDay=g.GroupBy(b=>b.LocalDate).Select(d=>d.Average(b=>b.RatePerHour)).OrderBy(v=>v).ToList();
                    decimal At(decimal q)=>perDay[Math.Clamp((int)Math.Ceiling(q*perDay.Count)-1,0,perDay.Count-1)];
                    return (Days:perDay.Count,Mean:Round(perDay.Average()),Low:Round(At(0.10m)),High:Round(At(0.90m)));
                });
                var hours=Enumerable.Range(0,24).Select(hour=>
                {
                    var mine=todayBins.Where(b=>b.LocalHour==hour).ToList();
                    bool hasReference=reference.TryGetValue(hour,out var r)&&r.Days>=3;
                    return new{hour,skipped=SwissZone.IsInvalidTime(localNow.Date.AddHours(hour).AddMinutes(30)),measured=mine.Count>0?Round(mine.Average(b=>b.RatePerHour)):(decimal?)null,intervals=mine.Count,
                        reference=hasReference?r.Mean:(decimal?)null,reference_low=hasReference?r.Low:(decimal?)null,
                        reference_high=hasReference?r.High:(decimal?)null,reference_days=reference.TryGetValue(hour,out var d)?d.Days:0};
                }).ToList();
                decimal? observed=cumulative?Round(todayBins.Sum(b=>b.Consumption??0m)):null;
                // Like with like: the reference is summed only over the intervals that were actually measured today.
                decimal? referenceSoFar=null;decimal? delta=null;
                if(cumulative&&todayBins.Count>0&&todayBins.All(b=>reference.TryGetValue(b.LocalHour,out var r)&&r.Days>=3))
                {
                    referenceSoFar=Round(todayBins.Sum(b=>reference[b.LocalHour].Mean/4m));
                    if(referenceSoFar>0)delta=decimal.Round((observed!.Value/referenceSoFar.Value-1m)*100m,1);
                }
                var peak=todayBins.OrderByDescending(b=>b.RatePerHour).FirstOrDefault();
                int expected=(int)Math.Floor((now-dayStart).TotalSeconds/900.0)+(cumulative?0:1);
                var todaySamples=samples.Where(x=>x.Utc>=dayStart).ToList();
                decimal coverage=expected<=0?0:decimal.Round(Math.Min(100m,100m*todayBins.Count/expected),1);
                var days=Enumerable.Range(0,7).Select(i=>localNow.Date.AddDays(i-6).ToString("yyyy-MM-dd",Inv)).Select(date=>
                {
                    var mine=bins.Where(b=>b.LocalDate==date).ToList();
                    return new{date,valid_intervals=mine.Count,consumption=cumulative&&mine.Count>0?Round(mine.Sum(b=>b.Consumption??0m)):(decimal?)null,
                        peak_rate=mine.Count>0?Round(mine.Max(b=>b.RatePerHour)):(decimal?)null,mean_rate=mine.Count>0?Round(mine.Average(b=>b.RatePerHour)):(decimal?)null};
                }).ToList();
                // A threshold is drawn only where the rule compares the same quantity the chart shows (instantaneous power).
                var thresholds=cumulative?new List<object>():rules.Where(r=>(r["status"] as string)=="ACTIVE"&&r["threshold"] is not null&&(r["comparator"] as string) is "GT" or "GE")
                    .Select(r=>(object)new{rule_id=L(r["id"]),rule_code=r["rule_code"],severity=r["severity"],
                        value=unit=="W"?(decimal)r["threshold"]!/1000m:(decimal)r["threshold"]!}).ToList();
                selected=new{point_id=id,analysable=true,rate_unit=cumulative?(unit=="kWh"?"kW":"m3/h"):"kW",consumption_unit=cumulative?unit:null,
                    hours,days,observed_today=observed,reference_so_far=referenceSoFar,delta_percent=delta,
                    peak_rate=peak is null?(decimal?)null:Round(peak.RatePerHour),peak_at_utc=peak?.ObservedAtUtc,
                    reference_basis=new{days=28,same_day_kind=weekendToday?"NON_WORKING":"WORKING_DAY",holiday_today=holidayToday,holiday_calendar="TI",min_days=3,
                        hours_with_reference=hours.Count(x=>x.reference is not null)},
                    quality=new{expected_intervals=Math.Max(0,expected),valid_intervals=todayBins.Count,coverage_percent=coverage,
                        suspect=todaySamples.Count(x=>x.Quality=="SUSPECT"),rejected=todaySamples.Count(x=>x.Quality=="REJECTED"),
                        last_sample_utc=samples.Count>0?Utc(samples[^1].Utc):null,interval_seconds=900},
                    thresholds,rules,flow,flows};
            }
        }
        return new{portfolio_id=pid,building_id=bid,as_of_utc=Utc(now),evaluation_worker=Environment.GetEnvironmentVariable("SWISSFM_ALARM_WORKER_ENABLED")=="1",local_date=today,local_hour=localNow.Hour,timezone="Europe/Zurich",
            points=cards,selected,evaluation="ON_DEMAND_OR_OPT_IN_SCHEDULED",
            note="Nessuna stima: il riferimento è la media della stessa ora nei 28 giorni precedenti dello stesso tipo (feriali o fine settimana), con la fascia fra 10° e 90° percentile; omesso sotto i 3 giorni."};
    }

    private static EnergyBin ToBin(DateTime utc,decimal rate,decimal? consumption,decimal? kW)
    {
        var local=TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc,DateTimeKind.Utc),SwissZone);
        return new EnergyBin(utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",Inv),
            local.ToString("yyyy-MM-dd",Inv),local.Hour,(int)local.DayOfWeek,rate,consumption,kW);
    }
    private static decimal Median(List<decimal> sorted)
    {
        int n=sorted.Count;
        return n%2==0?(sorted[n/2-1]+sorted[n/2])/2m:sorted[n/2];
    }
    public object Compare(Actor actor,long pid,long pointId,string from,string to,string otherFrom,string otherTo)
    {
        var a=Profile(actor,pid,pointId,from,to);
        var b=Profile(actor,pid,pointId,otherFrom,otherTo);
        // v0.4.19: the periods as analysed (an end in the future is cut to now)
        bool equalDuration=(Stamp(a.ToUtc)-Stamp(a.FromUtc))==(Stamp(b.ToUtc)-Stamp(b.FromUtc));
        // Never compare incomplete summed energy as if it were full-period consumption.
        bool complete=equalDuration && a.CompletePeriodConsumption is not null && b.CompletePeriodConsumption is not null;
        decimal? delta=complete?Round(b.CompletePeriodConsumption!.Value-a.CompletePeriodConsumption!.Value):null;
        decimal? percent=complete && a.CompletePeriodConsumption!=0
            ?Round((b.CompletePeriodConsumption!.Value-a.CompletePeriodConsumption!.Value)*100m/a.CompletePeriodConsumption.Value):null;
        return new{point_id=pointId,baseline=a,candidate=b,periods_equal_duration=equalDuration,
            consumption_delta=delta,change_percent=percent,
            comparison_valid=complete,
            reason=complete?"Confronto osservato tra due periodi di pari durata e copertura totale, NON normalizzato per meteo."
                :"Confronto non possibile: i due periodi non hanno la stessa durata, oppure almeno uno non ha letture complete di un contatore."};
    }
    public object DegreeDaySummary(Actor actor,long pid,long bid,string fromDate,string toDate,string station,string method)
    {
        DateTime a=DateTime.ParseExact(fromDate,"yyyy-MM-dd",Inv),b=DateTime.ParseExact(toDate,"yyyy-MM-dd",Inv);
        if(a>b||b-a>TimeSpan.FromDays(366)||b>DateTime.UtcNow.AddDays(1))throw new ArgumentException("Periodo HDD non valido");
        if(station.Length is < 2 or > 20||method.Length is < 1 or > 80)throw new ArgumentException("Stazione o metodo non valido");
        using var c=db.Read();AuthService.RequireBuilding(c,null,actor,pid,bid);
        var rows=SqliteStore.Rows(c,null,"""
            SELECT weather_date,heating_degree_days_milli,base_temp_milli_c,source_ref
            FROM fm_weather_degree_days_v031 WHERE portfolio_id=@p0 AND building_id=@p1
            AND station_code=@p2 AND method_version=@p3 AND weather_date BETWEEN @p4 AND @p5
            ORDER BY weather_date
            """,pid,bid,station,method,fromDate,toDate);
        int expected=(b-a).Days+1;
        var bases=rows.Select(x=>L(x["base_temp_milli_c"])).Distinct().ToArray();
        bool valid=rows.Count==expected && bases.Length==1;
        return new{portfolio_id=pid,building_id=bid,from_date=fromDate,to_date=toDate,
            station_code=station,method_version=method,expected_days=expected,observed_days=rows.Count,
            base_temp_c=bases.Length==1?(decimal?)(bases[0]/1000m):null,
            heating_degree_days=valid?(decimal?)(rows.Sum(x=>L(x["heating_degree_days_milli"]))/1000m):null,
            complete=valid,source_references=rows.Select(x=>x["source_ref"]).Distinct().Take(20).ToArray(),
            note="HDD semplici per stazione/metodo scelti: nessuna conversione automatica in consumo, costo o certificazione energetica."};
    }
}
