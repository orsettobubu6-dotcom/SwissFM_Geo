using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;
using System.Globalization;

namespace SwissFm.Application;

// v0.4.5 · Preventive diagnostics. Nine rules read the data already in the database and point at what deserves a look.
// Every rule is a plain statistical comparison that can be checked by hand: each finding carries the measured value, the
// reference it was compared with and the threshold. A rule that has too little history says so instead of guessing.
// Nothing is written and nothing is decided here: a finding is a pointer for a person, not a verdict.
public sealed class DiagnosticsService(SqliteStore db,Func<DateTime>? clock=null)
{
    public const int MaxPerRule=40;
    public sealed record Finding(string Rule,string Severity,long? BuildingId,string Building,string Subject,string What,string? Value,string? Reference,string? Threshold,string? Since,string Section,long? ObjectId);
    public sealed record RuleInfo(string Code,string Title,string How,string Status,int Examined,int Findings,string? Reason);
    private sealed record Period(DateOnly Start,DateOnly End,double Quantity){public int Days=>End.DayNumber-Start.DayNumber+1;public double Daily=>Quantity/Days;}

    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static long L(object? v)=>Convert.ToInt64(v,Inv);
    private static long? LN(object? v)=>v is null or DBNull?null:Convert.ToInt64(v,Inv);
    private static DateOnly D(object? v)=>DateOnly.ParseExact(((string)v!)[..10],"yyyy-MM-dd",Inv);
    private static string Iso(DateOnly d)=>d.ToString("yyyy-MM-dd",Inv);
    private static string It(DateOnly d)=>d.ToString("dd.MM.yyyy",Inv);
    private static string N(double v,int decimals=0)=>v.ToString("N"+decimals,Inv).Replace(",","’");
    private static string Chf(long rappen)=>"CHF "+N(rappen/100.0,2);
    private static string Pct(double ratio)=>(ratio>=0?"+":"−")+Math.Abs(ratio*100).ToString("0",Inv)+"%";

    public static double Median(IReadOnlyList<double> values)
    {
        if(values.Count==0)throw new ArgumentException("empty");
        var s=values.OrderBy(v=>v).ToArray();return s.Length%2==1?s[s.Length/2]:(s[s.Length/2-1]+s[s.Length/2])/2;
    }
    /// <summary>Median absolute deviation scaled to be comparable with a standard deviation (×1.4826).</summary>
    public static double RobustSpread(IReadOnlyList<double> values){double m=Median(values);return 1.4826*Median(values.Select(v=>Math.Abs(v-m)).ToArray());}
    /// <summary>Theil–Sen: the median of the slopes between every pair of points, and the share of pairs that agree with its sign.</summary>
    public static (double Slope,double Agreement) Trend(IReadOnlyList<(double X,double Y)> points)
    {
        var slopes=new List<double>();
        for(int i=0;i<points.Count;i++)for(int j=i+1;j<points.Count;j++)if(points[j].X!=points[i].X)slopes.Add((points[j].Y-points[i].Y)/(points[j].X-points[i].X));
        if(slopes.Count==0)return (0,0);
        double slope=Median(slopes);
        return (slope,slope==0?0:slopes.Count(s=>Math.Sign(s)==Math.Sign(slope))/(double)slopes.Count);
    }
    private static TimeZoneInfo SwissTime()
    {
        // v0.4.25: the zone id differs between Linux and Windows; a missing id only means «try the next one», the fixed CET below is the last resort
        foreach(string id in new[]{"Europe/Zurich","W. Europe Standard Time"})try{return TimeZoneInfo.FindSystemTimeZoneById(id);}catch(TimeZoneNotFoundException){}
        return TimeZoneInfo.CreateCustomTimeZone("CET-fixed",TimeSpan.FromHours(1),"CET","CET");
    }
    private static string Service(string vector)=>vector switch{"electricity"=>"ELE","water"=>"ACQ",_=>"RISC"};
    private static string VectorLabel(string v)=>v switch{"electricity"=>"elettricità","heat"=>"calore","water"=>"acqua","gas"=>"gas","oil"=>"olio combustibile",_=>v};
    private static bool Seasonal(string vector)=>vector is "heat" or "gas" or "oil";

    public object Board(Actor actor,long pid,long? building)
    {
        DateTime now=(clock??(()=>DateTime.Now))();DateOnly today=DateOnly.FromDateTime(now);DateTime utcNow=now.Kind==DateTimeKind.Utc?now:now.ToUniversalTime();
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        var members=SqliteStore.Rows(c,tx,"""
            SELECT DISTINCT b.id,b.name FROM portfolio_buildings pb JOIN buildings b ON b.id=pb.building_id
            WHERE pb.portfolio_id=@p0 AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1) ORDER BY b.name,b.id
            """,pid,Iso(today)).ToDictionary(r=>L(r["id"]),r=>(string?)r["name"]??"");
        if(building is long only)
        {
            if(!members.ContainsKey(only))throw new UnauthorizedAccessException("Edificio non presente in questo portafoglio");
            members=new(){[only]=members[only]};
        }
        string ids=members.Count==0?"-1":string.Join(",",members.Keys);   // numbers read from the database, never user text
        var findings=new List<Finding>();var rules=new List<RuleInfo>();
        void Close(string code,string title,string how,int examined,List<Finding> found,string? insufficient)
        {
            var ordered=found.OrderBy(f=>f.Severity switch{"HIGH"=>0,"MEDIUM"=>1,_=>2}).ToList();
            rules.Add(new(code,title,how,examined==0?"INSUFFICIENT_DATA":"ACTIVE",examined,ordered.Count,examined==0?insufficient:null));
            findings.AddRange(ordered.Take(MaxPerRule));
        }
        string Name(long b)=>members.TryGetValue(b,out var n)?n:"";

        // ------------------------------------------------------------------ meters
        var meters=SqliteStore.Rows(c,tx,$"""
            SELECT m.id,m.building_id,m.meter_code,m.vector,m.unit,m.created_at FROM fm_meters m
            JOIN fm_resource_scopes rs ON rs.resource_type='meter' AND rs.resource_id=m.id AND rs.portfolio_id=@p0
            WHERE m.building_id IN ({ids}) ORDER BY m.id
            """,pid);
        var periods=new Dictionary<long,List<Period>>();
        if(meters.Count>0)
            foreach(var r in SqliteStore.Rows(c,tx,$"SELECT meter_id,period_start,period_end,quantity_milli FROM fm_meter_consumption WHERE meter_id IN ({string.Join(",",meters.Select(m=>L(m["id"])))}) ORDER BY meter_id,period_end,period_start"))
            {
                if(!periods.TryGetValue(L(r["meter_id"]),out var list))periods[L(r["meter_id"])]=list=new();
                list.Add(new(D(r["period_start"]),D(r["period_end"]),L(r["quantity_milli"])/1000.0));
            }

        // R1 · jump in a meter
        {
            var found=new List<Finding>();int examined=0;
            foreach(var m in meters)
            {
                if(!periods.TryGetValue(L(m["id"]),out var p)||p.Count<2)continue;
                var last=p[^1];string vector=(string)m["vector"]!,unit=(string)m["unit"]!;long b=L(m["building_id"]);
                string subject=$"Contatore {m["meter_code"]} ({VectorLabel(vector)})";
                if(Seasonal(vector))
                {
                    // Heating follows the season: the only fair reference is the same period one year earlier.
                    var target=(Start:last.Start.AddYears(-1),End:last.End.AddYears(-1));
                    var prior=p.Take(p.Count-1).Where(q=>Math.Min(q.End.DayNumber,target.End.DayNumber)-Math.Max(q.Start.DayNumber,target.Start.DayNumber)+1>=0.8*last.Days&&Math.Abs(q.Days-last.Days)<=0.2*last.Days).ToList();
                    if(prior.Count==0)continue;
                    examined++;double reference=prior[0].Daily;if(reference<=0)continue;double change=last.Daily/reference-1;
                    if(Math.Abs(change)>=0.30)found.Add(new("METER_JUMP",Math.Abs(change)>=0.60?"HIGH":"MEDIUM",b,Name(b),subject,
                        $"Periodo {It(last.Start)}–{It(last.End)}: {N(last.Daily,1)} {unit}/giorno, contro {N(reference,1)} nello stesso periodo dell'anno prima ({Pct(change)}).",
                        N(last.Daily,1)+" "+unit+"/giorno",N(reference,1)+" "+unit+"/giorno (anno prima)","±30%",Iso(last.End),"energy",L(m["id"])));
                }
                else
                {
                    var history=p.Take(p.Count-1).TakeLast(12).Select(q=>q.Daily).ToList();
                    if(history.Count<4)continue;
                    examined++;double median=Median(history),limit=Math.Max(3*RobustSpread(history),0.30*median);
                    if(median<=0||Math.Abs(last.Daily-median)<=limit)continue;double change=last.Daily/median-1;
                    found.Add(new("METER_JUMP",Math.Abs(last.Daily-median)>2*limit?"HIGH":"MEDIUM",b,Name(b),subject,
                        $"Periodo {It(last.Start)}–{It(last.End)}: {N(last.Daily,1)} {unit}/giorno, contro una mediana di {N(median,1)} nei {history.Count} periodi precedenti ({Pct(change)}).",
                        N(last.Daily,1)+" "+unit+"/giorno",N(median,1)+" "+unit+"/giorno (mediana)","±"+N(limit,1)+" "+unit+"/giorno",Iso(last.End),"energy",L(m["id"])));
                }
            }
            Close("METER_JUMP","Anomalie dei contatori",
                "L'ultimo periodo di ogni contatore, espresso al giorno, è confrontato con la mediana dei periodi precedenti (fino a 12, almeno 4). Segnalato se si scosta di oltre il 30% e di oltre 3 scarti robusti (MAD). Per calore, gas e olio il confronto è con lo stesso periodo dell'anno prima, soglia 30%.",
                examined,found,meters.Count==0?"Nessun contatore registrato":"Nessun contatore ha abbastanza periodi: ne servono 5, oppure lo stesso periodo dell'anno prima per il riscaldamento");
        }

        // telemetry points (ANALYST: only the building-level ones, as everywhere else)
        var points=SqliteStore.Rows(c,tx,$"""
            SELECT id,building_id,label,channel_code,metric_code,unit_code,reading_kind,sampling_seconds FROM fm_telemetry_points_v031
            WHERE portfolio_id=@p0 AND building_id IN ({ids}) AND state='ACTIVE' AND (privacy_class='BUILDING' OR @p1=1) ORDER BY id LIMIT 500
            """,pid,actor.Role=="ANALYST"?0:1);
        string PointName(Dictionary<string,object?> p)=>"Canale "+(string.IsNullOrWhiteSpace(p["label"] as string)?(string?)p["channel_code"]:(string?)p["label"]);

        // R2 · missing readings
        {
            var found=new List<Finding>();int examined=0;
            foreach(var m in meters)
            {
                examined++;long b=L(m["building_id"]);string subject=$"Contatore {m["meter_code"]} ({VectorLabel((string)m["vector"]!)})";
                if(!periods.TryGetValue(L(m["id"]),out var p)||p.Count==0)
                {
                    var created=D(m["created_at"]);
                    if(today.DayNumber-created.DayNumber>60)found.Add(new("READING_MISSING","MEDIUM",b,Name(b),subject,$"Registrato il {It(created)}, nessuna lettura da allora ({today.DayNumber-created.DayNumber} giorni).",
                        "0 letture",null,"60 giorni",Iso(created),"energy",L(m["id"])));
                    continue;
                }
                double typical=p.Count>=2?Median(p.Select(q=>(double)q.Days).ToArray()):31;int allowed=(int)Math.Ceiling(1.5*typical)+15,late=today.DayNumber-p[^1].End.DayNumber;
                if(late>allowed)found.Add(new("READING_MISSING",late>2*allowed?"HIGH":"MEDIUM",b,Name(b),subject,
                    $"Ultima lettura fino al {It(p[^1].End)}: {late} giorni fa. Il contatore viene letto di solito ogni {N(typical)} giorni.",late+" giorni",N(typical)+" giorni (cadenza abituale)",allowed+" giorni",Iso(p[^1].End),"energy",L(m["id"])));
                for(int i=1;i<p.Count;i++)
                {
                    int gap=p[i].Start.DayNumber-p[i-1].End.DayNumber-1;
                    if(gap>=2)found.Add(new("READING_MISSING","MEDIUM",b,Name(b),subject,$"Periodo scoperto dal {It(p[i-1].End.AddDays(1))} al {It(p[i].Start.AddDays(-1))}: {gap} giorni senza consumo registrato.",
                        gap+" giorni",null,"2 giorni",Iso(p[i-1].End.AddDays(1)),"energy",L(m["id"])));
                }
            }
            foreach(var p in points)
            {
                examined++;long b=L(p["building_id"]);int sampling=(int)(LN(p["sampling_seconds"])??900);
                var last=SqliteStore.Scalar(c,tx,"SELECT MAX(observed_at_utc) FROM fm_telemetry_samples_v031 WHERE point_id=@p0",L(p["id"])) as string;
                if(last is null){found.Add(new("READING_MISSING","MEDIUM",b,Name(b),PointName(p),"Il canale è attivo ma non ha mai ricevuto una misura: verificare il collegamento.","0 misure",null,null,null,"energy",L(p["id"])));continue;}
                var lastAt=DateTime.Parse(last,Inv,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal);
                double silentHours=(utcNow-lastAt).TotalHours,allowedHours=Math.Max(6,4*sampling/3600.0);
                if(silentHours>allowedHours){found.Add(new("READING_MISSING",silentHours>72?"HIGH":"MEDIUM",b,Name(b),PointName(p),
                    $"Ultima misura il {lastAt:dd.MM.yyyy HH:mm} UTC: silenzio da {N(silentHours)} ore. Il canale misura ogni {sampling/60} minuti.",N(silentHours)+" ore","ogni "+sampling/60+" minuti",N(allowedHours)+" ore",last,"energy",L(p["id"])));continue;}
                long got=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc>=@p1 AND quality='VALID'",L(p["id"]),utcNow.AddDays(-7).ToString("yyyy-MM-ddTHH:mm:ssZ",Inv));
                double expected=7*86400.0/sampling,coverage=got/expected;
                if(coverage<0.90)found.Add(new("READING_MISSING",coverage<0.5?"HIGH":"MEDIUM",b,Name(b),PointName(p),
                    $"Negli ultimi 7 giorni sono arrivate {N(got)} misure valide su {N(expected)} attese ({coverage*100:0}%).",(coverage*100).ToString("0",Inv)+"%","100%","90%",null,"energy",L(p["id"])));
            }
            Close("READING_MISSING","Letture mancanti",
                "Contatori: l'ultima lettura è in ritardo quando supera 1,5 volte la cadenza abituale più 15 giorni; sono segnalati anche i periodi scoperti tra due letture. Canali di misura: silenzio oltre 4 intervalli di misura (almeno 6 ore) oppure meno del 90% delle misure attese in 7 giorni.",
                examined,found,"Nessun contatore e nessun canale di misura attivo");
        }

        // ------------------------------------------------------------------ costs
        var costs=SqliteStore.Rows(c,tx,$"""
            SELECT a.id AS allocation_id,a.building_id,a.fiscal_year,a.allocated_rappen,a.approval_status,l.id AS line_id,l.service_code,l.cost_type,l.gross_rappen AS line_rappen,
                   l.period_start,l.period_end,d.id AS document_id,d.supplier,d.document_ref,d.document_date,d.gross_rappen AS document_rappen,d.verification_status
            FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id JOIN fm_documents d ON d.id=l.document_id
            JOIN fm_resource_scopes rs ON rs.resource_type='document' AND rs.resource_id=d.id AND rs.portfolio_id=@p0
            WHERE a.building_id IN ({ids}) AND d.document_date>=@p1 ORDER BY d.document_date,d.id,l.line_no
            """,pid,Iso(today.AddYears(-3)));
        var serviceNames=SqliteStore.Rows(c,tx,"SELECT code,name FROM services").ToDictionary(r=>(string)r["code"]!,r=>(string?)r["name"]??"");
        string Svc(string code)=>serviceNames.TryGetValue(code,out var n)?n:code;
        string Doc(Dictionary<string,object?> r)=>$"Fattura {r["document_ref"]} · {r["supplier"]}";

        // R3 · unusual expense
        {
            var found=new List<Finding>();int examined=0;
            foreach(var g in costs.Where(r=>(string)r["cost_type"]! =="OPEX").GroupBy(r=>(B:L(r["building_id"]),S:(string)r["service_code"]!)))
            {
                var rows=g.ToList();
                for(int i=0;i<rows.Count;i++)
                {
                    var date=D(rows[i]["document_date"]);if(date<today.AddDays(-90)||date>today)continue;
                    var history=rows.Take(i).Where(r=>D(r["document_date"])>=date.AddDays(-730)).Select(r=>(double)L(r["allocated_rappen"])).ToList();
                    if(history.Count<6)continue;
                    examined++;double amount=L(rows[i]["allocated_rappen"]),median=Median(history),limit=Math.Max(3*RobustSpread(history),0.5*median);
                    if(amount-median<=limit||amount-median<20_000)continue;
                    found.Add(new("COST_UNUSUAL",amount-median>2*limit?"HIGH":"MEDIUM",g.Key.B,Name(g.Key.B),Doc(rows[i]),
                        $"{Svc(g.Key.S)}: {Chf((long)amount)} il {It(date)}, contro una mediana di {Chf((long)median)} nelle {history.Count} fatture precedenti dello stesso servizio per questo edificio ({Pct(amount/median-1)}).",
                        Chf((long)amount),Chf((long)median)+" (mediana)","+"+Chf((long)limit),Iso(date),"costs",L(rows[i]["document_id"])));
                }
            }
            // budget: approved spending of the year against the approved budget of the same building and service
            var budgets=SqliteStore.Rows(c,tx,$"SELECT building_id,service_code,SUM(amount_rappen) AS budget FROM fm_budget_lines_v030 WHERE portfolio_id=@p0 AND fiscal_year=@p1 AND status='APPROVED' AND cost_type='OPEX' AND building_id IN ({ids}) GROUP BY 1,2",pid,today.Year);
            double yearShare=today.DayOfYear/(DateTime.IsLeapYear(today.Year)?366.0:365.0);
            foreach(var bud in budgets)
            {
                examined++;long b=L(bud["building_id"]);string s=(string)bud["service_code"]!;long budget=L(bud["budget"]);if(budget<=0)continue;
                long spent=costs.Where(r=>L(r["building_id"])==b&&(string)r["service_code"]! ==s&&(string)r["cost_type"]! =="OPEX"&&L(r["fiscal_year"])==today.Year&&(string)r["approval_status"]! =="APPROVED").Sum(r=>L(r["allocated_rappen"]));
                double used=spent/(double)budget;
                if(used>1)found.Add(new("COST_UNUSUAL",used>1.10?"HIGH":"MEDIUM",b,Name(b),$"Budget {today.Year} · {Svc(s)}",$"Spesa approvata {Chf(spent)} su un budget di {Chf(budget)}: {used*100:0}% del budget, superato di {Chf(spent-budget)}.",
                    Chf(spent),Chf(budget)+" (budget)","100%",null,"costs",null));
                else if(used>yearShare+0.25)found.Add(new("COST_UNUSUAL","MEDIUM",b,Name(b),$"Budget {today.Year} · {Svc(s)}",
                    $"Speso il {used*100:0}% del budget ({Chf(spent)} su {Chf(budget)}) quando è trascorso il {yearShare*100:0}% dell'anno.",(used*100).ToString("0",Inv)+"%",(yearShare*100).ToString("0",Inv)+"% (anno trascorso)","+25 punti",null,"costs",null));
            }
            Close("COST_UNUSUAL","Spese insolite",
                "Ogni fattura di esercizio (OPEX) degli ultimi 90 giorni è confrontata con la mediana delle fatture dello stesso servizio per lo stesso edificio nei 24 mesi precedenti (almeno 6). Segnalata se supera la mediana di oltre il 50%, di oltre 3 scarti robusti e di almeno CHF 200. Budget: spesa approvata dell'anno oltre il budget approvato, oppure oltre la quota di anno trascorsa più 25 punti. Gli investimenti (CAPEX) sono esclusi perché irregolari per natura.",
                examined,found,"Nessuna fattura recente con almeno 6 precedenti dello stesso servizio e nessun budget approvato per l'anno");
        }

        // ------------------------------------------------------------------ work orders
        var orders=SqliteStore.Rows(c,tx,$"""
            SELECT o.id,o.building_id,o.asset_id,o.title,o.priority,o.order_type,o.status,o.due_on,o.created_at,a.name AS asset_name,
                   (SELECT MIN(e.at_utc) FROM fm_work_order_events_v030 e WHERE e.work_order_id=o.id AND e.to_status='DONE') AS done_at
            FROM fm_work_orders_v030 o LEFT JOIN assets a ON a.id=o.asset_id WHERE o.portfolio_id=@p0 AND o.building_id IN ({ids}) ORDER BY o.id
            """,pid);
        static string Key(string title){string k=new string(title.ToLowerInvariant().Where(ch=>char.IsLetter(ch)||ch==' ').ToArray()).Trim();return k.Length>40?k[..40]:k;}

        // R4 · repeated maintenance
        {
            var found=new List<Finding>();
            var recent=orders.Where(o=>(string)o["order_type"]! =="CORRECTIVE"&&(string)o["status"]! !="CANCELLED"&&D(o["created_at"])>=today.AddDays(-365)).ToList();
            foreach(var g in recent.Where(o=>LN(o["asset_id"]) is not null).GroupBy(o=>L(o["asset_id"])).Where(g=>g.Count()>=3))
            {
                long b=L(g.First()["building_id"]);var dates=g.Select(o=>D(o["created_at"])).OrderBy(d=>d).ToList();
                found.Add(new("REPEAT_MAINTENANCE",g.Count()>=5?"HIGH":"MEDIUM",b,Name(b),"Impianto: "+g.First()["asset_name"],
                    $"{g.Count()} interventi correttivi in 12 mesi (dal {It(dates[0])} al {It(dates[^1])}): n. {string.Join(", ",g.Select(o=>L(o["id"])).Take(8))}.",g.Count()+" interventi",null,"3 in 12 mesi",Iso(dates[0]),"orders",L(g.Last()["id"])));
            }
            foreach(var g in recent.Where(o=>LN(o["asset_id"]) is null).GroupBy(o=>(B:L(o["building_id"]),T:Key((string)o["title"]!))).Where(g=>g.Key.T.Length>=4&&g.Count()>=3))
            {
                var dates=g.Select(o=>D(o["created_at"])).OrderBy(d=>d).ToList();
                found.Add(new("REPEAT_MAINTENANCE",g.Count()>=5?"HIGH":"MEDIUM",g.Key.B,Name(g.Key.B),"Guasto ricorrente: «"+g.First()["title"]+"»",
                    $"{g.Count()} interventi correttivi con lo stesso titolo in 12 mesi (dal {It(dates[0])} al {It(dates[^1])}), senza impianto indicato: n. {string.Join(", ",g.Select(o=>L(o["id"])).Take(8))}.",g.Count()+" interventi",null,"3 in 12 mesi",Iso(dates[0]),"orders",L(g.Last()["id"])));
            }
            Close("REPEAT_MAINTENANCE","Manutenzioni ripetitive",
                "Interventi correttivi creati negli ultimi 12 mesi, non annullati: segnalati quando lo stesso impianto ne ha almeno 3, oppure, senza impianto indicato, quando lo stesso edificio ne ha almeno 3 con lo stesso titolo (senza cifre e punteggiatura).",
                recent.Count,found,"Nessun intervento correttivo negli ultimi 12 mesi");
        }

        // R5 · SLA and resolution times
        var slaSummary=new List<object>();
        {
            var found=new List<Finding>();
            var done=orders.Where(o=>o["done_at"] is string&&D(o["done_at"])>=today.AddDays(-180)).ToList();
            var open=orders.Where(o=>(string)o["status"]! is "OPEN" or "ASSIGNED" or "IN_PROGRESS").ToList();
            var medianDays=new Dictionary<string,double>();
            foreach(string priority in new[]{"URGENT","HIGH","NORMAL","LOW"})
            {
                var mine=done.Where(o=>(string)o["priority"]! ==priority).ToList();
                var days=mine.Select(o=>(double)(D(o["done_at"]).DayNumber-D(o["created_at"]).DayNumber)).ToList();
                var due=mine.Where(o=>o["due_on"] is string).ToList();int onTime=due.Count(o=>D(o["done_at"])<=D(o["due_on"]));
                if(days.Count>=5)medianDays[priority]=Median(days);
                slaSummary.Add(new{priority,done=mine.Count,median_days=days.Count>0?Median(days):(double?)null,with_due_date=due.Count,on_time=onTime,
                    on_time_share=due.Count>0?onTime/(double)due.Count:(double?)null,open=open.Count(o=>(string)o["priority"]! ==priority)});
            }
            foreach(var g in open.Where(o=>o["due_on"] is string&&D(o["due_on"])<today).GroupBy(o=>L(o["building_id"])))
            {
                var worst=g.OrderBy(o=>D(o["due_on"])).First();int late=today.DayNumber-D(worst["due_on"]).DayNumber;int urgent=g.Count(o=>(string)o["priority"]! is "URGENT" or "HIGH");
                found.Add(new("SLA",urgent>0?"HIGH":"MEDIUM",g.Key,Name(g.Key),g.Count()==1?"1 intervento oltre la scadenza":g.Count()+" interventi oltre la scadenza",
                    $"Il più vecchio è il n. {L(worst["id"])} «{worst["title"]}», scaduto il {It(D(worst["due_on"]))} ({late} giorni fa)."+(urgent>0?$" {urgent} con priorità alta o urgente.":""),
                    g.Count()+" in ritardo",null,"scadenza superata",(string)worst["due_on"]!,"orders",L(worst["id"])));
            }
            foreach(var g in done.Where(o=>o["due_on"] is string).GroupBy(o=>L(o["building_id"])).Where(g=>g.Count()>=5))
            {
                int onTime=g.Count(o=>D(o["done_at"])<=D(o["due_on"]));double share=onTime/(double)g.Count();
                if(share<0.80)found.Add(new("SLA",share<0.5?"HIGH":"MEDIUM",g.Key,Name(g.Key),"Puntualità degli interventi",
                    $"Negli ultimi 180 giorni {onTime} interventi su {g.Count()} sono stati eseguiti entro la scadenza ({share*100:0}%).",(share*100).ToString("0",Inv)+"%",null,"80%",null,"orders",null));
            }
            foreach(var o in open)
            {
                string priority=(string)o["priority"]!;if(!medianDays.TryGetValue(priority,out double typical))continue;
                int age=today.DayNumber-D(o["created_at"]).DayNumber;double limit=Math.Max(7,3*typical);
                if(age>limit)found.Add(new("SLA","MEDIUM",L(o["building_id"]),Name(L(o["building_id"])),$"Intervento n. {L(o["id"])} «{o["title"]}»",
                    $"Aperto da {age} giorni. Gli interventi con la stessa priorità vengono eseguiti di solito in {N(typical,1)} giorni (mediana degli ultimi 180 giorni).",age+" giorni",N(typical,1)+" giorni (mediana)",N(limit)+" giorni",Iso(D(o["created_at"])),"orders",L(o["id"])));
            }
            Close("SLA","Rispetto delle scadenze e tempi di risoluzione",
                "Tre controlli: interventi aperti (in corso, assegnati o da avviare) con la scadenza superata, raggruppati per edificio; quota di interventi eseguiti entro la scadenza negli ultimi 180 giorni, segnalata sotto l'80% con almeno 5 interventi; interventi aperti da più del triplo del tempo mediano di esecuzione della stessa priorità (almeno 7 giorni, almeno 5 casi per calcolare la mediana). Le bozze non sono contate. La scadenza è quella scritta sull'intervento: il programma non conosce i termini contrattuali.",
                open.Count+done.Count,found,"Nessun intervento aperto e nessuno eseguito negli ultimi 180 giorni");
        }

        // R6 · spending against use
        {
            var found=new List<Finding>();int examined=0;int y1=today.Year-1,y0=today.Year-2;
            double Use(List<Period> p,int year)
            {
                // consumption of the calendar year, each period weighted by its days inside the year; NaN when fewer than 330 days are covered
                var from=new DateOnly(year,1,1);var to=new DateOnly(year,12,31);double total=0;int covered=0;
                foreach(var q in p){int days=Math.Min(q.End.DayNumber,to.DayNumber)-Math.Max(q.Start.DayNumber,from.DayNumber)+1;if(days>0){total+=q.Daily*days;covered+=days;}}
                return covered>=330?total*(DateTime.IsLeapYear(year)?366:365)/covered:double.NaN;
            }
            foreach(var g in meters.GroupBy(m=>(B:L(m["building_id"]),S:Service((string)m["vector"]!))))
            {
                if(g.Select(m=>(string)m["unit"]!).Distinct().Count()!=1)continue;   // litres and kWh are not added together
                string unit=(string)g.First()["unit"]!;
                double u0=g.Sum(m=>periods.TryGetValue(L(m["id"]),out var p)?Use(p,y0):double.NaN),u1=g.Sum(m=>periods.TryGetValue(L(m["id"]),out var p)?Use(p,y1):double.NaN);
                long Cost(int year)=>costs.Where(r=>L(r["building_id"])==g.Key.B&&(string)r["service_code"]! ==g.Key.S&&(string)r["cost_type"]! =="OPEX"&&L(r["fiscal_year"])==year&&(string)r["approval_status"]! =="APPROVED").Sum(r=>L(r["allocated_rappen"]));
                long c0=Cost(y0),c1=Cost(y1);
                if(double.IsNaN(u0)||double.IsNaN(u1)||u0<=0||u1<=0||c0<=0||c1<=0)continue;
                examined++;double dc=c1/(double)c0-1,du=u1/u0-1;
                if(Math.Abs(dc-du)<0.20||Math.Abs(c1-c0)<50_000)continue;
                string direction=dc>du?"La spesa cresce più del consumo: verificare tariffe, conguagli o fatture attribuite per errore.":"Il consumo cresce più della spesa: verificare se mancano fatture o se un contatore è cambiato.";
                found.Add(new("COST_VS_USE",Math.Abs(dc-du)>=0.40?"HIGH":"MEDIUM",g.Key.B,Name(g.Key.B),Svc(g.Key.S)+" · "+y0+" → "+y1,
                    $"Spesa {Pct(dc)} ({Chf(c0)} → {Chf(c1)}), consumo {Pct(du)} ({N(u0)} → {N(u1)} {unit}). Costo unitario: da {(c0/100.0/u0).ToString("0.000",Inv)} a {(c1/100.0/u1).ToString("0.000",Inv)} CHF/{unit}. {direction}",
                    Pct(dc)+" spesa",Pct(du)+" consumo","20 punti di differenza",null,"costs",null));
            }
            Close("COST_VS_USE","Spesa e consumo a confronto",
                "Per ogni edificio, tra i due ultimi anni interi: variazione della spesa di esercizio approvata (ELE per l'elettricità, RISC per calore, gas e olio, ACQ per l'acqua) e variazione del consumo dei contatori dello stesso vettore. Segnalato quando le due variazioni differiscono di oltre 20 punti percentuali e la spesa cambia di almeno CHF 500. Servono contatori con almeno 330 giorni letti in ciascun anno e la stessa unità di misura.",
                examined,found,"Nessun edificio ha, per i due ultimi anni interi, sia consumi letti per almeno 330 giorni sia spese approvate dello stesso servizio");
        }

        // ------------------------------------------------------------------ telemetry patterns
        var residential=new HashSet<long>();
        if(SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_registry_snapshot_v045'"))
            foreach(var r in SqliteStore.Rows(c,tx,$"SELECT building_id,json_extract(accepted_json,'$.category') AS category FROM fm_registry_snapshot_v045 WHERE building_id IN ({ids})"))
                if(r["category"] is string cat&&cat is "1020" or "1030")residential.Add(L(r["building_id"]));

        // R7 · outside working hours
        {
            var found=new List<Finding>();int examined=0;var zone=SwissTime();
            foreach(var p in points.Where(p=>(string)p["reading_kind"]! =="INSTANT"&&((string)p["unit_code"]!).ToLowerInvariant() is "kw" or "w" or "m3/h" or "l/h"&&!residential.Contains(L(p["building_id"]))))
            {
                var samples=SqliteStore.Rows(c,tx,"SELECT observed_at_utc,value_milli FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc>=@p1 AND quality='VALID'",
                    L(p["id"]),utcNow.AddDays(-28).ToString("yyyy-MM-ddTHH:mm:ssZ",Inv));
                double work=0,night=0,weekend=0;int nWork=0,nNight=0,nWeekend=0;var days=new HashSet<DateOnly>();
                foreach(var s in samples)
                {
                    var local=TimeZoneInfo.ConvertTimeFromUtc(DateTime.Parse((string)s["observed_at_utc"]!,Inv,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal),zone);
                    double v=L(s["value_milli"])/1000.0;days.Add(DateOnly.FromDateTime(local));bool weekendDay=local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
                    if(local.Hour>=23||local.Hour<5){night+=v;nNight++;}
                    else if(local.Hour>=7&&local.Hour<19){if(weekendDay){weekend+=v;nWeekend++;}else{work+=v;nWork++;}}
                }
                if(days.Count<14||nWork<100||nNight<100||nWeekend<50)continue;
                examined++;work/=nWork;night/=nNight;weekend/=nWeekend;if(work<=0)continue;long b=L(p["building_id"]);string unit=(string)p["unit_code"]!;
                if(night/work>=0.60)found.Add(new("OFF_HOURS",night/work>=0.85?"HIGH":"MEDIUM",b,Name(b),PointName(p),
                    $"Di notte (23–5) la media è {N(night,2)} {unit}, pari al {night/work*100:0}% della media nelle ore di lavoro ({N(work,2)} {unit}, lun–ven 7–19). Ultimi 28 giorni.",(night/work*100).ToString("0",Inv)+"%",N(work,2)+" "+unit+" (ore di lavoro)","60%",null,"energy",L(p["id"])));
                if(weekend/work>=0.80)found.Add(new("OFF_HOURS","MEDIUM",b,Name(b),PointName(p),
                    $"Nel fine settimana (7–19) la media è {N(weekend,2)} {unit}, pari al {weekend/work*100:0}% di quella dei giorni feriali ({N(work,2)} {unit}). Ultimi 28 giorni.",(weekend/work*100).ToString("0",Inv)+"%",N(work,2)+" "+unit+" (giorni feriali)","80%",null,"energy",L(p["id"])));
            }
            Close("OFF_HOURS","Consumi fuori orario",
                "Per i canali che misurano una potenza o una portata istantanea, negli ultimi 28 giorni (ora svizzera): media di notte (23–5) e nel fine settimana (7–19) rispetto alla media nelle ore di lavoro (lun–ven 7–19). Segnalato se la notte raggiunge il 60% o il fine settimana l'80%. Servono almeno 14 giorni di misure. Le soglie valgono per edifici non abitativi: gli edifici che il registro indica come abitativi (categorie 1020 e 1030, se registrate) sono esclusi. I giorni festivi non sono distinti.",
                examined,found,"Nessun canale di potenza o portata con almeno 14 giorni di misure negli ultimi 28");
        }

        // R8 · slow drift
        {
            var found=new List<Finding>();int examined=0;
            foreach(var m in meters)
            {
                if(!periods.TryGetValue(L(m["id"]),out var p))continue;string vector=(string)m["vector"]!,unit=(string)m["unit"]!;long b=L(m["building_id"]);
                string subject=$"Contatore {m["meter_code"]} ({VectorLabel(vector)})";
                if(Seasonal(vector))
                {
                    // seasonal vectors: the last twelve months against the twelve before, never month against month
                    DateOnly end=p.Count>0?p[^1].End:today;double Sum(DateOnly from,DateOnly to,out int covered){double t=0;covered=0;foreach(var q in p){int d=Math.Min(q.End.DayNumber,to.DayNumber)-Math.Max(q.Start.DayNumber,from.DayNumber)+1;if(d>0){t+=q.Daily*d;covered+=d;}}return t;}
                    double recent=Sum(end.AddYears(-1).AddDays(1),end,out int c1),before=Sum(end.AddYears(-2).AddDays(1),end.AddYears(-1),out int c0);
                    if(c1<350||c0<350||before<=0)continue;
                    examined++;double change=recent/before-1;
                    if(Math.Abs(change)>=0.10)found.Add(new("SLOW_DRIFT",Math.Abs(change)>=0.20?"HIGH":"MEDIUM",b,Name(b),subject,
                        $"Ultimi 12 mesi {N(recent)} {unit}, i 12 precedenti {N(before)} {unit} ({Pct(change)}). Il clima non è considerato: confrontare con i gradi-giorno nella pagina Energia.",Pct(change),N(before)+" "+unit+" (12 mesi prima)","±10%",null,"energy",L(m["id"])));
                    continue;
                }
                var last=p.TakeLast(12).ToList();if(last.Count<6)continue;
                examined++;var (slope,agreement)=Trend(last.Select(q=>((double)(q.Start.DayNumber+q.End.DayNumber)/2,q.Daily)).ToList());double median=Median(last.Select(q=>q.Daily).ToArray());
                if(median<=0)continue;double yearly=slope*365/median;
                if(Math.Abs(yearly)>=0.10&&agreement>=0.70)found.Add(new("SLOW_DRIFT",Math.Abs(yearly)>=0.25?"HIGH":"MEDIUM",b,Name(b),subject,
                    $"Negli ultimi {last.Count} periodi (dal {It(last[0].Start)}) il consumo giornaliero cambia in modo costante: {Pct(yearly)} all'anno su una mediana di {N(median,1)} {unit}/giorno. Il {agreement*100:0}% dei confronti tra periodi va nella stessa direzione.",
                    Pct(yearly)+" all'anno",N(median,1)+" "+unit+"/giorno (mediana)","±10% all'anno, 70% di accordo",Iso(last[0].Start),"energy",L(m["id"])));
            }
            foreach(var p in points)
            {
                var weeks=SqliteStore.Rows(c,tx,"""
                    SELECT CAST((julianday(@p2)-julianday(substr(observed_at_utc,1,10)))/7 AS INTEGER) AS week,AVG(value_milli)/1000.0 AS mean,COUNT(*) AS n
                    FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc>=@p1 AND quality='VALID' GROUP BY 1 ORDER BY 1 DESC
                    """,L(p["id"]),utcNow.AddDays(-84).ToString("yyyy-MM-ddTHH:mm:ssZ",Inv),utcNow.ToString("yyyy-MM-dd",Inv));
                int sampling=(int)(LN(p["sampling_seconds"])??900);
                var full=weeks.Where(w=>L(w["n"])>=0.7*7*86400.0/sampling&&L(w["week"])<12).Select(w=>(X:-(double)L(w["week"]),Y:Convert.ToDouble(w["mean"],Inv))).ToList();
                if(full.Count<8||(string)p["reading_kind"]! !="INSTANT")continue;
                examined++;var (slope,agreement)=Trend(full);double median=Median(full.Select(w=>w.Y).ToArray());if(median<=0)continue;
                double change=slope*(full.Count-1)/median;long b=L(p["building_id"]);string unit=(string)p["unit_code"]!;
                if(Math.Abs(change)>=0.10&&agreement>=0.70)found.Add(new("SLOW_DRIFT",Math.Abs(change)>=0.25?"HIGH":"MEDIUM",b,Name(b),PointName(p),
                    $"La media settimanale cambia in modo costante da {full.Count} settimane: {Pct(change)} nel periodo, su una mediana di {N(median,2)} {unit}. Il {agreement*100:0}% dei confronti tra settimane va nella stessa direzione.",
                    Pct(change)+" in "+full.Count+" settimane",N(median,2)+" "+unit+" (mediana)","±10%, 70% di accordo",null,"energy",L(p["id"])));
            }
            Close("SLOW_DRIFT","Deriva lenta",
                "Cerca i cambiamenti piccoli ma costanti, che nessun singolo periodo fa notare. Contatori: sugli ultimi 6–12 periodi, pendenza di Theil–Sen (mediana delle pendenze tra tutte le coppie di periodi) del consumo giornaliero; segnalata oltre il 10% all'anno se almeno il 70% delle coppie va nella stessa direzione. Calore, gas e olio: ultimi 12 mesi contro i 12 precedenti, soglia 10%, senza correzione climatica. Canali di misura: stessa pendenza sulle medie settimanali di 8–12 settimane complete.",
                examined,found,"Nessun contatore con almeno 6 periodi (24 mesi per il riscaldamento) e nessun canale con 8 settimane complete");
        }

        // R9 · billing
        {
            var found=new List<Finding>();
            var documents=SqliteStore.Rows(c,tx,"""
                SELECT d.id,d.supplier,d.document_ref,d.document_date,d.gross_rappen,d.verification_status,
                       (SELECT COALESCE(SUM(l.gross_rappen),0) FROM fm_document_lines l WHERE l.document_id=d.id) AS lines_rappen,
                       (SELECT MIN(a.building_id) FROM fm_document_lines l JOIN fm_cost_allocations a ON a.line_id=l.id WHERE l.document_id=d.id) AS building_id
                FROM fm_documents d JOIN fm_resource_scopes rs ON rs.resource_type='document' AND rs.resource_id=d.id AND rs.portfolio_id=@p0
                WHERE d.document_date>=@p1 ORDER BY d.document_date,d.id
                """,pid,Iso(today.AddDays(-400))).Where(d=>LN(d["building_id"]) is long b?members.ContainsKey(b):building is null).ToList();
            long? B(Dictionary<string,object?> d)=>LN(d["building_id"]);
            foreach(var g in documents.GroupBy(d=>(S:((string?)d["supplier"]??"").Trim().ToLowerInvariant(),A:L(d["gross_rappen"]))).Where(g=>g.Count()>1&&g.Key.A>0))
            {
                var list=g.OrderBy(d=>D(d["document_date"])).ToList();
                for(int i=1;i<list.Count;i++)
                {
                    int apart=D(list[i]["document_date"]).DayNumber-D(list[i-1]["document_date"]).DayNumber;
                    if(apart<=10)found.Add(new("BILLING","HIGH",B(list[i]),B(list[i]) is long b?Name(b):"",Doc(list[i]),
                        $"Stesso fornitore e stesso importo ({Chf(g.Key.A)}) della fattura {list[i-1]["document_ref"]} del {It(D(list[i-1]["document_date"]))}, a {apart} giorni di distanza: possibile doppia registrazione.",
                        Chf(g.Key.A),"fattura "+list[i-1]["document_ref"],"stesso importo entro 10 giorni",(string)list[i]["document_date"]!,"costs",L(list[i]["id"])));
                }
            }
            foreach(var d in documents)
            {
                long? b=B(d);string name=b is long x?Name(x):"";var date=D(d["document_date"]);
                if(L(d["gross_rappen"])!=L(d["lines_rappen"]))found.Add(new("BILLING","HIGH",b,name,Doc(d),
                    $"Il totale della fattura è {Chf(L(d["gross_rappen"]))}, la somma delle righe è {Chf(L(d["lines_rappen"]))}: differenza di {Chf(Math.Abs(L(d["gross_rappen"])-L(d["lines_rappen"])))}.",Chf(L(d["gross_rappen"])),Chf(L(d["lines_rappen"]))+" (righe)","nessuna differenza",(string)d["document_date"]!,"costs",L(d["id"])));
                if(date>today)found.Add(new("BILLING","MEDIUM",b,name,Doc(d),$"Data della fattura nel futuro: {It(date)}.",It(date),It(today)+" (oggi)",null,(string)d["document_date"]!,"costs",L(d["id"])));
                if((string)d["verification_status"]! !="VERIFIED"&&today.DayNumber-date.DayNumber>30&&date<=today)found.Add(new("BILLING","MEDIUM",b,name,Doc(d),
                    $"Registrata con data {It(date)} e non ancora verificata da un secondo utente dopo {today.DayNumber-date.DayNumber} giorni: non entra nei costi.",(today.DayNumber-date.DayNumber)+" giorni",null,"30 giorni",(string)d["document_date"]!,"costs",L(d["id"])));
            }
            var recentLines=costs.Where(r=>D(r["document_date"])>=today.AddDays(-400)).GroupBy(r=>L(r["line_id"])).Select(g=>g.First()).ToList();
            foreach(var g in costs.Where(r=>D(r["document_date"])>=today.AddDays(-400)).GroupBy(r=>L(r["line_id"])))
            {
                var first=g.First();long allocated=g.Sum(r=>L(r["allocated_rappen"])),line=L(first["line_rappen"]);
                if(allocated>line)found.Add(new("BILLING","HIGH",L(first["building_id"]),Name(L(first["building_id"])),Doc(first),
                    $"Riga di {Chf(line)} attribuita agli edifici per {Chf(allocated)}: attribuito più dell'importo.",Chf(allocated),Chf(line)+" (riga)","non oltre l'importo",(string)first["document_date"]!,"costs",L(first["document_id"])));
                var end=D(first["period_end"]);var date=D(first["document_date"]);
                if(date.DayNumber-end.DayNumber>400)found.Add(new("BILLING","MEDIUM",L(first["building_id"]),Name(L(first["building_id"])),Doc(first),
                    $"Fattura del {It(date)} per un periodo terminato il {It(end)}: {date.DayNumber-end.DayNumber} giorni dopo.",(date.DayNumber-end.DayNumber)+" giorni",null,"400 giorni",(string)first["document_date"]!,"costs",L(first["document_id"])));
            }
            // v0.4.25: a line without a service (CAPEX, FINANCING, OTHER) groups under "" and is named in words; a null key made the whole board fail.
            foreach(var g in recentLines.GroupBy(r=>(S:((string?)r["supplier"]??"").Trim().ToLowerInvariant(),C:(string?)r["service_code"]??"",B:L(r["building_id"]),T:(string)r["cost_type"]!)).Where(g=>g.Count()>1))
            {
                var list=g.OrderBy(r=>D(r["period_start"])).ToList();
                for(int i=1;i<list.Count;i++)
                {
                    var a=list[i-1];var z=list[i];if(L(a["document_id"])==L(z["document_id"]))continue;
                    int la=D(a["period_end"]).DayNumber-D(a["period_start"]).DayNumber+1,lz=D(z["period_end"]).DayNumber-D(z["period_start"]).DayNumber+1;
                    int overlap=Math.Min(D(a["period_end"]).DayNumber,D(z["period_end"]).DayNumber)-Math.Max(D(a["period_start"]).DayNumber,D(z["period_start"]).DayNumber)+1;
                    if(la>=20&&lz>=20&&overlap>=0.5*Math.Min(la,lz))found.Add(new("BILLING","MEDIUM",g.Key.B,Name(g.Key.B),Doc(z),
                        $"{(g.Key.C.Length==0?"Righe senza servizio":Svc(g.Key.C))}: periodo {It(D(z["period_start"]))}–{It(D(z["period_end"]))} sovrapposto per {overlap} giorni a quello della fattura {a["document_ref"]} dello stesso fornitore ({It(D(a["period_start"]))}–{It(D(a["period_end"]))}): possibile periodo fatturato due volte.",
                        overlap+" giorni in comune","fattura "+a["document_ref"],"metà del periodo più breve",(string)z["document_date"]!,"costs",L(z["document_id"])));
                }
            }
            Close("BILLING","Anomalie di fatturazione",
                "Controlli amministrativi sulle fatture degli ultimi 400 giorni: stesso fornitore e stesso importo entro 10 giorni; totale diverso dalla somma delle righe; importo attribuito superiore alla riga; data nel futuro; fattura emessa oltre 400 giorni dopo la fine del periodo; periodi di almeno 20 giorni dello stesso fornitore, servizio ed edificio che si sovrappongono per almeno metà; fatture non ancora verificate dopo 30 giorni.",
                documents.Count,found,"Nessuna fattura negli ultimi 400 giorni");
        }

        var order=new Dictionary<string,int>{["HIGH"]=0,["MEDIUM"]=1,["INFO"]=2};
        return new
        {
            portfolio_id=pid,building_id=building,generated_at=now.ToString("yyyy-MM-ddTHH:mm:ss",Inv),buildings=members.Count,
            summary=new{findings=rules.Sum(r=>r.Findings),high=findings.Count(f=>f.Severity=="HIGH"),medium=findings.Count(f=>f.Severity=="MEDIUM"),
                rules_active=rules.Count(r=>r.Status=="ACTIVE"),rules_without_data=rules.Count(r=>r.Status!="ACTIVE"),max_per_rule=MaxPerRule},
            rules,sla_summary=slaSummary,
            findings=findings.OrderBy(f=>order.GetValueOrDefault(f.Severity,3)).ThenBy(f=>f.Rule).ThenBy(f=>f.Building).ToList(),
            notice="Ogni segnalazione è un invito a controllare, non una conclusione: riporta il valore misurato, il riferimento e la soglia. Una regola senza dati sufficienti lo dichiara e non segnala nulla."
        };
    }
}
