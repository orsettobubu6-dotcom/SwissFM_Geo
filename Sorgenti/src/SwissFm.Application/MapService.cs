using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;

namespace SwissFm.Application;

/// <summary>v0.4.20 · Set or correct the position of a building: either E+N (LV95) or lat+lon (WGS84), never a mix. The note says where it comes from.</summary>
public sealed record BuildingPositionSet(long PortfolioId,long BuildingId,double? E,double? N,double? Lat,double? Lon,string? Note,bool? ConfirmFar=null);

/// <summary>v0.4.20 · One building on the map for one theme: the class is decided here, with the rules of the pages.</summary>
public sealed record MapCell(string Cls,int? Count,string Text);
public sealed record MapLegendTheme(string Key,string Label,Dictionary<string,string> Legend);
public sealed record MapBuilding(long Id,string Name,string Municipality,long? Egid,bool Located,double? Lat,double? Lon,double? E,double? N,
    string? PositionSource,int SharedPortfolios,Dictionary<string,MapCell> Themes);
public sealed record MapResponse(string AsOf,int Year,List<MapLegendTheme> Themes,List<MapBuilding> Buildings,List<long> Unlocated);

/// <summary>v0.4.21 · A new position that is far from the other buildings or from the register: a conflict (409) that says how to confirm.
/// The sentence (<see cref="Exception.Message"/>) is unchanged; the handler adds <c>code</c>, <c>confirm</c> and <c>distance_m</c> to the answer.</summary>
public sealed class PositionFarException:InvalidOperationException
{
    public const string ErrorCode="POSITION_FAR",ConfirmField="confirm_far";
    /// <summary>The distance in whole metres.</summary>
    public int DistanceMetres{get;}
    public PositionFarException(string sentence,double metres):base(sentence){DistanceMetres=(int)Math.Round(metres);}
    /// <summary>The body of the 409 answer: the old fields (<c>error</c>, <c>request_id</c>) plus the code, the field to send and the distance.</summary>
    public object Body(string error,string requestId)=>new{error,code=ErrorCode,confirm=ConfirmField,distance_m=DistanceMetres,request_id=requestId};
}

/// <summary>
/// v0.4.20 · «La mappa al centro»: what every page says about every building of a portfolio, in one read, so that the map can
/// show any page as a theme. Nothing is calculated twice: the operational class, the worst condition grade and the open alarms come
/// from <see cref="OperationsService.BuildingStatus"/>, the amounts from <see cref="OperationsService.CostBoard"/> (the Costi page),
/// the contract reminders from <see cref="ContractService.List"/> (the deadline list). Only the readings theme and the
/// active alarm rules are read here, because no page counts them per building.
/// </summary>
public sealed class MapService
{
    /// <summary>Days without a reading after which a manually read meter is called silent on the map. A measuring channel follows
    /// <see cref="TelemetryService.DataState"/> instead (its own sampling interval), like the telemetry sheet and the Energia page.</summary>
    public const int SilentAfterDays=45;
    /// <summary>v0.4.20 · A new position farther than this from every other building of the portfolio needs <c>confirm_far</c>; from the register position, <see cref="FarFromRegistryMetres"/>.</summary>
    public const double FarMetres=20_000,FarFromRegistryMetres=2_000;
    /// <summary>The limits of the schema of <c>buildings</c> (and of the REA import). v0.4.21: no longer the check of a position (see <c>PosMinE</c>…).</summary>
    public const double MinE=2_400_000,MaxE=2_900_000,MinN=1_000_000,MaxN=1_400_000,MinLat=45,MaxLat=48,MinLon=5,MaxLon=12;
    /// <summary>v0.4.21 · «Inside Switzerland» for a POSITION: the same extent as the web (<c>web/src/position-model.ts</c>; a contract check compares them).
    /// Distinct from the schema limits above, which the register import still uses.</summary>
    public const double PosMinE=2_485_000,PosMaxE=2_834_000,PosMinN=1_075_000,PosMaxN=1_296_000,PosMinLat=45.8,PosMaxLat=47.85,PosMinLon=5.95,PosMaxLon=10.55;
    private const int NoteMax=300;
    public static readonly string[] ThemeKeys={"today","orders","contracts","costs","condition","alarms","energy"};

    private readonly SqliteStore db;
    private readonly OperationsService ops;
    private readonly ContractService contracts;
    private readonly Func<double,double,(double Lon,double Lat)> toWgs;
    private readonly Func<double,double,(double E,double N)> toLv95;
    private readonly Func<DateTime>? clock;
    /// <param name="toWgs">LV95 (E,N) to WGS84 (lon,lat): <c>SwissCrs.ToWgs</c>; passed in because this project does not know the map project.</param>
    /// <param name="toLv95">WGS84 (lon,lat) to LV95 (E,N): <c>SwissCrs.ToLv95</c>.</param>
    /// <param name="clock">Only for tests; the same scheme as <c>ContractService(db,()=>date)</c>.</param>
    public MapService(SqliteStore store,OperationsService operations,ContractService contractService,
        Func<double,double,(double Lon,double Lat)> toWgs,Func<double,double,(double E,double N)> toLv95,Func<DateTime>? clock=null)
    {db=store;ops=operations;contracts=contractService;this.toWgs=toWgs;this.toLv95=toLv95;this.clock=clock;}

    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private DateOnly Today()=>DateOnly.FromDateTime((clock?.Invoke()??DateTime.Now).Date);
    private static string Iso(DateOnly d)=>d.ToString("yyyy-MM-dd",Inv);
    private static string It(string iso)=>DateOnly.ParseExact(iso,"yyyy-MM-dd",Inv).ToString("dd.MM.yyyy",Inv);
    private static long L(object? o)=>o is null or DBNull?0:Convert.ToInt64(o,Inv);
    private static double? Dbl(object? o)=>o is null or DBNull?null:Convert.ToDouble(o,Inv);
    /// <summary>v0.4.21 · every count in a sentence goes through <see cref="SwissFormat.Integer"/>: «1’019 interventi aperti».</summary>
    private static string N(long n)=>SwissFormat.Integer(n);
    private static string Plural(long n,string one,string many)=>n==1?$"1 {one}":$"{N(n)} {many}";
    /// <summary>CHF 1’234.50 (right single quotation mark as thousands separator, like every amount on the pages).</summary>
    public static string Chf(long rappen)
    {
        long abs=Math.Abs(rappen);string whole=(abs/100).ToString("N0",Inv).Replace(",","’");
        return $"CHF {(rappen<0?"-":"")}{whole}.{(abs%100).ToString("00",Inv)}";
    }
    private static MapCell Cell(string cls,int? count,string text)=>new(cls,count,text);

    // ---------------------------------------------------------------------------------------------------- themes (labels and legends)
    /// <summary>The legend of a theme holds only the classes the theme can produce, in the order CRIT, WARN, OK, NONE (an empty text = the class does not exist).</summary>
    private static MapLegendTheme Theme(string key,string label,string crit,string warn,string ok,string none)
    {
        var legend=new Dictionary<string,string>(4);
        if(crit!="")legend["CRIT"]=crit;if(warn!="")legend["WARN"]=warn;if(ok!="")legend["OK"]=ok;if(none!="")legend["NONE"]=none;
        return new(key,label,legend);
    }
    /// <summary>The words of every legend are the ones of the page of the theme (Costi: STATE_LABEL, Stato: gradeTone, Energia: POINT_STATE_LABEL).</summary>
    private static List<MapLegendTheme> Themes()=>new()
    {
        Theme("today","Oggi","Allarme o ritardo","In scadenza","Regolare",""),
        Theme("orders","Interventi","Almeno uno in ritardo","Aperti, nessuno in ritardo","Nessuno aperto",""),
        Theme("contracts","Contratti","Termine entro 7 giorni","Termine entro 90 giorni","Nessun termine vicino","Senza contratti o con dati mancanti"),
        Theme("costs","Costi","Budget superato","Vicino al limite","Nei limiti","Senza budget"),
        Theme("condition","Stato","Grado 5: da risanare","Grado 4: da tenere d'occhio","Gradi 1–3","Non valutato"),
        Theme("alarms","Allarmi","Allarme aperto","","Nessun allarme aperto","Nessuna regola d'allarme"),
        Theme("energy","Energia","","Senza dati recenti o da verificare","Letture recenti","Nessun contatore né canale"),
    };

    // ---------------------------------------------------------------------------------------------------- GET map
    /// <summary>The seven themes of every building the person may see in the portfolio. Same access rule as the building status.</summary>
    public MapResponse Build(Actor actor,long pid,int? yearOrNull)
    {
        var today=Today();int year=yearOrNull??today.Year;
        // The three sources of the pages first (each opens its own read and checks the access of the portfolio itself).
        var status=JsonSerializer.SerializeToElement(ops.BuildingStatus(actor,pid));
        var board=JsonSerializer.SerializeToElement(ops.CostBoard(actor,pid,year));
        var deadlines=JsonSerializer.SerializeToElement(contracts.List(actor,pid,null));
        string iso=Iso(today);

        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        bool wholeSight=actor.Role!="ANALYST";   // the same privacy rule as the status: a read-only user does not see restricted channels
        var members=SqliteStore.Rows(c,tx,"""
            SELECT b.id,b.egid,b.name,b.municipality,b.lv95_e,b.lv95_n,b.lat,b.lon,b.source FROM portfolio_buildings pb JOIN buildings b ON b.id=pb.building_id
            WHERE pb.portfolio_id=@p0 AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1) GROUP BY b.id ORDER BY b.id
            """,pid,iso);

        // position: where it comes from (the last manual position, unless a later register update took the coordinates over)
        var manualAt=SqliteStore.Rows(c,tx,"SELECT resource_id,MAX(occurred_at) AS at FROM fm_activity_log_v030 WHERE resource_type='building_position' AND evidence_ref NOT LIKE @p0 GROUP BY resource_id",RegistryLinePattern)
            .ToDictionary(r=>L(r["resource_id"]),r=>Stamp((string?)r["at"]));
        var registryAt=new Dictionary<long,string>();
        if(SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_registry_changes_v045'"))
            registryAt=SqliteStore.Rows(c,tx,"SELECT building_id,MAX(applied_at_utc) AS at FROM fm_registry_changes_v045 WHERE field='coordinates' GROUP BY building_id")
                .ToDictionary(r=>L(r["building_id"]),r=>Stamp((string?)r["at"]));

        // operational status, condition and open alarms (OperationsService.BuildingStatus)
        var st=new Dictionary<long,JsonElement>();
        foreach(var b in status.GetProperty("buildings").EnumerateArray())st[b.GetProperty("building_id").GetInt64()]=b;

        // costs (OperationsService.CostBoard = the Costi page)
        // v0.4.20: the state (OVER, NEAR, OK, NOBUDGET) is the one the board gives for the page; the map decides nothing of its own
        var cost=new Dictionary<long,(string State,long Spent,long? Budget,long Pending)>();
        foreach(var b in board.GetProperty("buildings").EnumerateArray())
            cost[b.GetProperty("id").GetInt64()]=(b.GetProperty("state").GetString()!,Rappen(b.GetProperty("spent_chf")),
                b.GetProperty("budget_chf").ValueKind==JsonValueKind.Null?null:Rappen(b.GetProperty("budget_chf")),Rappen(b.GetProperty("pending_chf")));

        // contracts (ContractService.List = the deadline list): near terms per building, and how many contracts run
        var near=new Dictionary<long,List<(string Stage,int Days,string Date)>>();var running=new Dictionary<long,int>();var missing=new Dictionary<long,int>();
        foreach(string group in new[]{"dated","insufficient","ended"})
            foreach(var k in deadlines.GetProperty(group).EnumerateArray())
            {
                long bid=k.GetProperty("building_id").GetInt64();
                if(k.GetProperty("running").GetBoolean())
                {
                    running[bid]=running.GetValueOrDefault(bid)+1;
                    // v0.4.20: the deadline list says «dati mancanti» for these (group insufficient): never «nessun termine vicino»
                    if(group=="insufficient")missing[bid]=missing.GetValueOrDefault(bid)+1;
                }
                if(k.GetProperty("alert").ValueKind!=JsonValueKind.String)continue;
                // the date to respect: the last day for a notice (or for the decision), or the end for a contract that only ends
                string? date=k.GetProperty("notice_by").ValueKind==JsonValueKind.String?k.GetProperty("notice_by").GetString():k.GetProperty("ends_on").GetString();
                if(!near.TryGetValue(bid,out var list))near[bid]=list=new();
                list.Add((k.GetProperty("alert").GetString()!,k.GetProperty("days_left").ValueKind==JsonValueKind.Number?k.GetProperty("days_left").GetInt32():0,date??iso));
            }

        // active alarm rules per building (a rule is active after APPROVE or ENABLE, on a channel that is active)
        var rules=SqliteStore.Rows(c,tx,"""
            SELECT r.building_id,COUNT(*) AS n FROM fm_alarm_rules_v032 r JOIN fm_telemetry_points_v031 p ON p.id=r.point_id
            WHERE r.portfolio_id=@p0 AND p.state='ACTIVE' AND (p.privacy_class='BUILDING' OR @p1=1)
              AND (SELECT e.action FROM fm_alarm_rule_events_v032 e WHERE e.rule_id=r.id ORDER BY e.id DESC LIMIT 1) IN ('APPROVE','ENABLE')
            GROUP BY r.building_id
            """,pid,wholeSight?1:0).ToDictionary(r=>L(r["building_id"]),r=>(int)L(r["n"]));

        // readings: meters of the portfolio (last reading entered; 45 days, or never read) and active measuring channels (the state of the
        // telemetry sheet and of the Energia page: stale after twice the sampling interval)
        var meterTotal=new Dictionary<long,int>();var meterSilent=new Dictionary<long,int>();var meterNever=new Dictionary<long,int>();
        foreach(var m in SqliteStore.Rows(c,tx,"""
            SELECT m.building_id,(SELECT MAX(i.observed_on) FROM fm_meter_indexes_v030 i WHERE i.meter_id=m.id) AS last_on
            FROM fm_meters m JOIN fm_resource_scopes rs ON rs.resource_type='meter' AND rs.resource_id=m.id AND rs.portfolio_id=@p0
            JOIN portfolio_buildings pb ON pb.portfolio_id=@p0 AND pb.building_id=m.building_id AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1)
            """,pid,iso))
        {
            long bid=L(m["building_id"]);meterTotal[bid]=meterTotal.GetValueOrDefault(bid)+1;
            if(m["last_on"] is null)meterNever[bid]=meterNever.GetValueOrDefault(bid)+1;
            else if(Silent(today,m["last_on"] as string))meterSilent[bid]=meterSilent.GetValueOrDefault(bid)+1;
        }
        var chanTotal=new Dictionary<long,int>();var chanStale=new Dictionary<long,int>();var chanNone=new Dictionary<long,int>();var chanCheck=new Dictionary<long,int>();
        var nowUtc=clock is null?DateTime.UtcNow:clock().ToUniversalTime();
        foreach(var p in SqliteStore.Rows(c,tx,"""
            SELECT p.building_id,p.sampling_seconds,p.reading_kind,s.observed_at_utc AS latest_utc,s.value_milli AS latest_milli,s.quality AS latest_quality
            FROM fm_telemetry_points_v031 p JOIN portfolio_buildings pb ON pb.portfolio_id=@p0 AND pb.building_id=p.building_id AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1)
            LEFT JOIN fm_telemetry_samples_v031 s ON s.id=(SELECT id FROM fm_telemetry_samples_v031 WHERE point_id=p.id ORDER BY observed_at_utc DESC LIMIT 1)
            WHERE p.portfolio_id=@p0 AND p.state='ACTIVE' AND (p.privacy_class='BUILDING' OR @p2=1)
            """,pid,iso,wholeSight?1:0))
        {
            long bid=L(p["building_id"]);chanTotal[bid]=chanTotal.GetValueOrDefault(bid)+1;
            string ds=TelemetryService.DataState(p["latest_milli"] is not null,p["latest_utc"] as string,p["latest_quality"] as string,
                p["sampling_seconds"] is null?null:L(p["sampling_seconds"]),(string?)p["reading_kind"]??"",nowUtc);
            if(ds=="STALE")chanStale[bid]=chanStale.GetValueOrDefault(bid)+1;
            else if(ds=="UNAVAILABLE")chanNone[bid]=chanNone.GetValueOrDefault(bid)+1;
            // v0.4.21: the last reading is doubtful or was discarded (the telemetry sheet says SUSPECT or REJECTED): to be checked, not «recent»
            else if(ds is "SUSPECT" or "REJECTED")chanCheck[bid]=chanCheck.GetValueOrDefault(bid)+1;
        }

        // v0.4.20: how many OTHER portfolios hold each building today (a number only: never their names)
        var shared=SqliteStore.Rows(c,tx,"""
            SELECT pb.building_id,COUNT(DISTINCT pb.portfolio_id) AS n FROM portfolio_buildings pb
            WHERE pb.portfolio_id<>@p0 AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1)
              AND pb.building_id IN (SELECT building_id FROM portfolio_buildings WHERE portfolio_id=@p0)
            GROUP BY pb.building_id
            """,pid,iso).ToDictionary(r=>L(r["building_id"]),r=>(int)L(r["n"]));

        var result=new List<MapBuilding>();var unlocated=new List<long>();
        foreach(var m in members)
        {
            long id=L(m["id"]);
            var s=st.TryGetValue(id,out var se)?se:default;bool hasStatus=st.ContainsKey(id);
            long open=hasStatus?s.GetProperty("orders_open").GetInt64():0,overdue=hasStatus?s.GetProperty("orders_overdue").GetInt64():0,
                soon=hasStatus?s.GetProperty("orders_due_soon").GetInt64():0,alarms=hasStatus?s.GetProperty("alarms_open").GetInt64():0;
            int? grade=hasStatus&&s.GetProperty("condition_worst_grade").ValueKind==JsonValueKind.Number?s.GetProperty("condition_worst_grade").GetInt32():null;
            string state=hasStatus?s.GetProperty("state").GetString()!:"OK";

            var themes=new Dictionary<string,MapCell>(7)
            {
                ["today"]=Today_(state,alarms,overdue,soon),
                ["orders"]=Orders(open,overdue),
                ["contracts"]=Contracts(near.GetValueOrDefault(id),running.GetValueOrDefault(id),missing.GetValueOrDefault(id)),
                ["costs"]=cost.TryGetValue(id,out var cc)?Costs(cc.State,cc.Spent,cc.Budget,cc.Pending):Costs("NOBUDGET",0,null,0),
                ["condition"]=Condition(grade),
                ["alarms"]=Alarms(alarms,rules.GetValueOrDefault(id)),
                ["energy"]=Energy(meterTotal.GetValueOrDefault(id),meterSilent.GetValueOrDefault(id),meterNever.GetValueOrDefault(id),
                    chanTotal.GetValueOrDefault(id),chanStale.GetValueOrDefault(id),chanNone.GetValueOrDefault(id),chanCheck.GetValueOrDefault(id)),
            };

            var pos=Position(m,manualAt.GetValueOrDefault(id),registryAt.GetValueOrDefault(id));
            if(pos is null)unlocated.Add(id);
            result.Add(new(id,(string?)m["name"]??"",(string?)m["municipality"]??"",m["egid"] is null?null:L(m["egid"]),pos is not null,
                pos?.Lat,pos?.Lon,pos?.E,pos?.N,pos?.Source,shared.GetValueOrDefault(id),themes));
        }
        return new(iso,year,Themes(),result,unlocated);
    }

    private static string Stamp(string? s)=>(s??"").Replace('T',' ').TrimEnd('Z');
    private static long Rappen(JsonElement chf)=>(long)Math.Round(chf.GetDecimal()*100m,0,MidpointRounding.AwayFromZero);
    private static bool Silent(DateOnly today,string? lastIso)
        =>lastIso is null||!DateOnly.TryParseExact(lastIso,"yyyy-MM-dd",Inv,DateTimeStyles.None,out var last)||today.DayNumber-last.DayNumber>SilentAfterDays;

    /// <summary>v0.4.20 · «manual» after a position was set here (unless a later register update took the coordinates over) or for a building entered by hand, otherwise «REA».</summary>
    public static string SourceOf(string? rowSource,string? manualAt,string? registryAt)
        =>manualAt is not null&&(registryAt is null||string.CompareOrdinal(manualAt,registryAt)>=0)||rowSource=="manual"?"manual":"REA";
    /// <summary>The same origin for one building, read from the database (the building sheet uses it: the sheet said «REA» for a position that was manual).</summary>
    public static string SourceOf(SqliteConnection c,SqliteTransaction? tx,long buildingId,string? rowSource)
    {
        string? manual=SqliteStore.Scalar(c,tx,"SELECT MAX(occurred_at) FROM fm_activity_log_v030 WHERE resource_type='building_position' AND resource_id=@p0 AND evidence_ref NOT LIKE @p1",buildingId,RegistryLinePattern) as string;
        return SourceOf(rowSource,manual is null?null:Stamp(manual),RegistryAt(c,tx,buildingId));
    }
    private static string? RegistryAt(SqliteConnection c,SqliteTransaction? tx,long buildingId)
        =>SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_registry_changes_v045'")
            &&SqliteStore.Scalar(c,tx,"SELECT MAX(applied_at_utc) FROM fm_registry_changes_v045 WHERE field='coordinates' AND building_id=@p0",buildingId) is string a?Stamp(a):null;

    private sealed record Pos(double E,double N,double Lat,double Lon,string Source);
    /// <summary>The position of a building and where it comes from: «manual» after a position was set here (unless the register took the
    /// coordinates over later), «REA» for the federal register; null when there is no position. A system missing in the row is computed.</summary>
    private Pos? Position(Dictionary<string,object?> m,string? manual,string? registry)
    {
        double? e=Dbl(m["lv95_e"]),n=Dbl(m["lv95_n"]),lat=Dbl(m["lat"]),lon=Dbl(m["lon"]);
        if(e is null||n is null)
        {
            if(lat is null||lon is null)return null;
            (e,n)=toLv95(lon.Value,lat.Value);
        }
        else if(lat is null||lon is null)(lon,lat)=toWgs(e.Value,n.Value);
        string source=SourceOf((string?)m["source"],manual,registry);
        return new(Math.Round(e.Value,2),Math.Round(n.Value,2),Math.Round(lat.Value,6),Math.Round(lon.Value,6),source);
    }

    // ---------------------------------------------------------------------------------------------------- one cell per theme
    private static MapCell Today_(string state,long alarms,long overdue,long soon)
    {
        // the same sentence as the legend of the map (stateSentence in map-status.ts)
        var parts=new List<string>();
        if(alarms>0)parts.Add(Plural(alarms,"allarme aperto","allarmi aperti"));
        if(overdue>0)parts.Add(Plural(overdue,"intervento in ritardo","interventi in ritardo"));
        if(soon>0)parts.Add(Plural(soon,"intervento in scadenza entro 7 giorni","interventi in scadenza entro 7 giorni"));
        return Cell(state,(int)(alarms+overdue+soon),parts.Count>0?string.Join(" · ",parts):"Nessuna urgenza");
    }
    private static MapCell Orders(long open,long overdue)
    {
        if(open==0)return Cell("OK",0,"Nessun intervento aperto");
        string head=Plural(open,"intervento aperto","interventi aperti");
        if(overdue==0)return Cell("WARN",(int)open,head+", nessuno in ritardo");
        return Cell("CRIT",(int)open,head+(overdue==open?(open==1?", in ritardo":", tutti in ritardo"):$", {N(overdue)} in ritardo"));
    }
    private static MapCell Contracts(List<(string Stage,int Days,string Date)>? terms,int running,int missing)
    {
        // v0.4.20: a running contract for which the deadline list says «dati mancanti» is never «nessun termine vicino»
        string gap=missing>0?(missing==1?"per 1 mancano i dati":$"per {N(missing)} mancano i dati"):"";
        if(terms is {Count:>0})
        {
            var first=terms.OrderBy(t=>t.Days).ThenBy(t=>t.Date,StringComparer.Ordinal).First();
            // the step of the reminder of the deadline list: D7 is the critical one
            int urgent=terms.Count(t=>t.Stage=="D7");string cls=urgent>0?"CRIT":"WARN";
            int within=first.Stage switch{"D7"=>7,"D30"=>30,_=>90};
            string text=terms.Count==1?$"1 termine entro {within} giorni: {It(first.Date)}"
                :urgent>0?$"{N(terms.Count)} termini entro 90 giorni, {N(urgent)} entro 7 giorni: il più vicino il {It(first.Date)}"
                :$"{N(terms.Count)} termini entro 90 giorni, il più vicino il {It(first.Date)}";
            return Cell(cls,terms.Count,gap.Length>0?text+"; "+gap:text);
        }
        if(missing>0)return Cell("NONE",null,Plural(running,"contratto in corso","contratti in corso")+"; "+gap+" per calcolare il termine");
        if(running>0)return Cell("OK",0,Plural(running,"contratto in corso","contratti in corso")+", nessun termine entro 90 giorni");
        return Cell("NONE",null,"Nessun contratto in corso");
    }
    /// <summary>v0.4.20 · The class is the state of the Costi page: OVER=CRIT, NEAR=WARN, OK=OK, NOBUDGET=NONE (also when something was spent).</summary>
    private static MapCell Costs(string state,long spent,long? budget,long pending)
    {
        string wait=pending>0?$"; {Chf(pending)} in attesa di verifica":"";
        long b=budget??0;
        return state switch
        {
            "OVER"=>Cell("CRIT",null,$"Speso {Chf(spent)} su {Chf(b)} di budget: superato di {Chf(spent-b)}{wait}"),
            "NEAR"=>Cell("WARN",null,$"Speso {Chf(spent)} su {Chf(b)} di budget: vicino al limite{wait}"),
            "OK"=>Cell("OK",null,(spent==0?$"Nessuna spesa su {Chf(b)} di budget":$"Speso {Chf(spent)} su {Chf(b)} di budget")+wait),
            _=>Cell("NONE",null,(spent>0?$"Speso {Chf(spent)}, nessun budget approvato":"Nessuna spesa e nessun budget approvato")+wait),
        };
    }
    /// <summary>v0.4.20 · The tones of the Stato page (<c>gradeTone</c>): grade 5 red, 4 amber, 1–3 not alarming.</summary>
    private static MapCell Condition(int? grade)
    {
        if(grade is not int g)return Cell("NONE",null,"Stato di conservazione non valutato");
        return Cell(g>=5?"CRIT":g==4?"WARN":"OK",g,$"Stato di conservazione: grado {g.ToString(Inv)} su 5 (il peggiore fra i componenti valutati)");
    }
    private static MapCell Alarms(long open,int rules)
    {
        if(open>0)return Cell("CRIT",(int)open,Plural(open,"allarme aperto","allarmi aperti"));
        if(rules>0)return Cell("OK",0,"Nessun allarme aperto");
        return Cell("NONE",null,"Nessuna regola d'allarme attiva");
    }
    private static MapCell Energy(int meters,int silentMeters,int neverMeters,int channels,int staleChannels,int emptyChannels,int checkChannels)
    {
        if(meters+channels==0)return Cell("NONE",null,"Nessun contatore né canale di misura");
        int problems=silentMeters+neverMeters+staleChannels+emptyChannels+checkChannels;
        if(problems==0)
        {
            var have=new List<string>();
            if(meters>0)have.Add(Plural(meters,"contatore","contatori"));
            if(channels>0)have.Add(Plural(channels,"canale di misura","canali di misura"));
            return Cell("OK",0,"Letture recenti: "+string.Join(" e ",have));
        }
        // v0.4.20: the words of the pages: «non aggiornato» and «nessuna lettura» for a channel, «mai letto» for a meter never read
        var lack=new List<string>();
        if(staleChannels>0)lack.Add(Plural(staleChannels,"canale non aggiornato","canali non aggiornati"));
        if(emptyChannels>0)lack.Add(Plural(emptyChannels,"canale senza letture","canali senza letture"));
        if(checkChannels>0)lack.Add(Plural(checkChannels,"canale con l'ultima lettura da verificare","canali con l'ultima lettura da verificare"));
        if(silentMeters>0)lack.Add(Plural(silentMeters,"contatore","contatori")+$" senza letture da più di {SilentAfterDays} giorni");
        if(neverMeters>0)lack.Add(Plural(neverMeters,"contatore mai letto","contatori mai letti"));
        return Cell("WARN",problems,string.Join(" · ",lack));
    }

    // ---------------------------------------------------------------------------------------------------- GET map.geojson
    /// <summary>The portfolio as a GeoJSON file for QGIS (RFC 7946: WGS84, [lon,lat], flat properties). Only buildings with a position.</summary>
    public (byte[] Bytes,string FileName) GeoJson(Actor actor,long pid,int? year)
    {
        var map=Build(actor,pid,year);
        using var ms=new MemoryStream();
        using(var w=new Utf8JsonWriter(ms,new JsonWriterOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping,Indented=false}))
        {
            w.WriteStartObject();w.WriteString("type","FeatureCollection");
            w.WriteNumber("portfolio_id",pid);w.WriteString("as_of",map.AsOf);w.WriteNumber("anno",map.Year);
            w.WriteStartArray("features");
            foreach(var b in map.Buildings.Where(x=>x.Located))
            {
                w.WriteStartObject();w.WriteString("type","Feature");w.WriteNumber("id",b.Id);
                w.WriteStartObject("geometry");w.WriteString("type","Point");
                w.WriteStartArray("coordinates");w.WriteNumberValue(b.Lon!.Value);w.WriteNumberValue(b.Lat!.Value);w.WriteEndArray();w.WriteEndObject();
                w.WriteStartObject("properties");
                w.WriteNumber("id",b.Id);
                if(b.Egid is long eg)w.WriteNumber("egid",eg);else w.WriteNull("egid");
                w.WriteString("nome",b.Name);w.WriteString("comune",b.Municipality);
                w.WriteNumber("e_lv95",b.E!.Value);w.WriteNumber("n_lv95",b.N!.Value);w.WriteString("origine_posizione",b.PositionSource=="manual"?"manuale":"registro federale");
                foreach(string key in ThemeKeys)
                {
                    var cell=b.Themes[key];
                    w.WriteString(key+"_classe",cell.Cls);
                    if(cell.Count is int n)w.WriteNumber(key+"_numero",n);else w.WriteNull(key+"_numero");
                    w.WriteString(key+"_testo",cell.Text);
                }
                w.WriteEndObject();w.WriteEndObject();
            }
            w.WriteEndArray();w.WriteEndObject();
        }
        return (ms.ToArray(),$"swissfm-portafoglio-{pid.ToString(Inv)}-{map.AsOf}.geojson");
    }

    // ---------------------------------------------------------------------------------------------------- POST position
    private const string AreaE="E fra 2’485’000 e 2’834’000, N fra 1’075’000 e 1’296’000",AreaLl="latitudine fra 45,8 e 47,85, longitudine fra 5,95 e 10,55";
    /// <summary>v0.4.22 · The note of the line written when the register's coordinates are accepted. Such a line is part of the history of positions, but it is not
    /// a manual position: it does not make the origin «manual» (the origin stays the register's).</summary>
    internal const string RegistryNote="Posizione presa dal registro federale (verifica del registro)";
    private const string RegistryLinePattern="Nota: "+RegistryNote+" · %";
    private const string OtherPortfolio="posizione cambiata da un altro portafoglio";

    /// <summary>A complete position: both systems always (E, N, lat, lon).</summary>
    public sealed record PosPoint(double E,double N,double Lat,double Lon);
    private sealed record JournalEntry(long Id,long PortfolioId,string At,string By,string Note,PosPoint? Before,PosPoint? After,bool FromOther);

    /// <summary>A position with both systems, whichever the row has: the missing one is computed. Null when the row has no position.</summary>
    private PosPoint? Complete(double? e,double? n,double? lat,double? lon)
    {
        if(e is null||n is null)
        {
            if(lat is null||lon is null)return null;
            (e,n)=toLv95(lon.Value,lat.Value);
        }
        else if(lat is null||lon is null)(lon,lat)=toWgs(e.Value,n.Value);
        return new(Math.Round(e.Value,2),Math.Round(n.Value,2),Math.Round(lat.Value,7),Math.Round(lon.Value,7));
    }
    private static string Txt(PosPoint? p)=>p is null?"nessuna posizione":$"E {Num(p.E)} N {Num(p.N)} (lat {p.Lat.ToString("0.0000000",Inv)}, lon {p.Lon.ToString("0.0000000",Inv)})";
    private const string DataMark=" · Dati: ";
    /// <summary>The line of the journal: a sentence for people, then the same values as a small JSON object for the program (the journal has one text field).</summary>
    private static string JournalText(string note,PosPoint? before,PosPoint? after,bool fromOther)
    {
        string json=JsonSerializer.Serialize(new{before=Obj(before),after=Obj(after),from_other=fromOther},new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        return $"Nota: {note} · Prima: {Txt(before)} · Dopo: {Txt(after)}"+(fromOther?$" ({OtherPortfolio})":"")+DataMark+json;
    }
    private static object? Obj(PosPoint? p)=>p is null?null:new{e=p.E,n=p.N,lat=p.Lat,lon=p.Lon};

    private static readonly System.Text.RegularExpressions.Regex OldPos=new(@"E (-?\d+(?:\.\d+)?) N (-?\d+(?:\.\d+)?)(?: \(lat (-?\d+(?:\.\d+)?), lon (-?\d+(?:\.\d+)?)\))?",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private PosPoint? ParseText(string? part)
    {
        var m=OldPos.Match(part??"");if(!m.Success)return null;
        double D(int i)=>double.Parse(m.Groups[i].Value,Inv);
        return m.Groups[3].Success?Complete(D(1),D(2),D(3),D(4)):Complete(D(1),D(2),null,null);
    }
    private PosPoint? ParseObj(JsonElement o)
        =>o.ValueKind!=JsonValueKind.Object?null:new(o.GetProperty("e").GetDouble(),o.GetProperty("n").GetDouble(),o.GetProperty("lat").GetDouble(),o.GetProperty("lon").GetDouble());
    /// <summary>Reads one line of the journal: the JSON of v0.4.20 when there is one, otherwise the sentence of the older lines (their lat/lon is computed).</summary>
    private (string Note,PosPoint? Before,PosPoint? After,bool FromOther) ParseJournal(string text)
    {
        int dm=text.LastIndexOf(DataMark+"{",StringComparison.Ordinal);
        int pi=text.LastIndexOf(" · Prima: ",StringComparison.Ordinal);
        string note=text.StartsWith("Nota: ",StringComparison.Ordinal)?text[6..(pi>=6?pi:text.Length)]:"";
        if(dm>=0)
            try
            {
                using var doc=JsonDocument.Parse(text[(dm+DataMark.Length)..]);var r=doc.RootElement;
                return (note,ParseObj(r.GetProperty("before")),ParseObj(r.GetProperty("after")),r.TryGetProperty("from_other",out var f)&&f.ValueKind==JsonValueKind.True);
            }
            catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException){}
        int di=text.LastIndexOf(" · Dopo: ",StringComparison.Ordinal);
        if(pi<0||di<pi)return (note,null,null,false);
        string was=text[(pi+" · Prima: ".Length)..di],now=text[(di+" · Dopo: ".Length)..];
        return (note,was.StartsWith("nessuna",StringComparison.Ordinal)?null:ParseText(was),ParseText(now),now.Contains(OtherPortfolio,StringComparison.Ordinal));
    }
    private List<JournalEntry> Journal(SqliteConnection c,SqliteTransaction? tx,long buildingId,long? portfolio)
        =>SqliteStore.Rows(c,tx,"""
            SELECT l.id,l.portfolio_id,l.occurred_at,l.evidence_ref,COALESCE(NULLIF(u.display_name,''),u.username,'') AS by_name
            FROM fm_activity_log_v030 l LEFT JOIN fm_users u ON u.id=l.actor_id
            WHERE l.resource_type='building_position' AND l.resource_id=@p0 AND (@p1 IS NULL OR l.portfolio_id=@p1)
            ORDER BY l.id
            """,buildingId,portfolio).Select(r=>
        {
            var (note,before,after,other)=ParseJournal((string?)r["evidence_ref"]??"");
            return new JournalEntry(L(r["id"]),L(r["portfolio_id"]),((string?)r["occurred_at"]??"").Replace(' ','T').TrimEnd('Z')+"Z",(string?)r["by_name"]??"",note,before,after,other);
        }).ToList();

    /// <summary>v0.4.20 · The position of a building and every change of it in this portfolio, the latest first, so that the page can offer
    /// «Torna alla posizione precedente» as an ordinary POST. Same access as the map. A change made from another portfolio is shown without who made it.</summary>
    public object Positions(Actor actor,long pid,long bid)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequireBuilding(c,tx,actor,pid,bid);
        var row=SqliteStore.Row(c,tx,"SELECT egid,lv95_e,lv95_n,lat,lon,source FROM buildings WHERE id=@p0",bid)??throw new KeyNotFoundException("Edificio non trovato: controllare il numero.");
        var cur=Complete(Dbl(row["lv95_e"]),Dbl(row["lv95_n"]),Dbl(row["lat"]),Dbl(row["lon"]));
        var history=Journal(c,tx,bid,pid).AsEnumerable().Reverse().Select(j=>new
        {
            at=j.At,by=j.FromOther?"un altro portafoglio":j.By,note=j.Note,before=Obj(j.Before),after=Obj(j.After),from_other_portfolio=j.FromOther,
        }).ToList();
        return new{building_id=bid,
            current=cur is null?null:new{e=cur.E,n=cur.N,lat=cur.Lat,lon=cur.Lon,position_source=SourceOf(c,tx,bid,(string?)row["source"])},
            history};
    }

    private static double Km(double metres)=>metres/1000;
    private static string KmText(double metres)=>metres<10_000?Km(metres).ToString("0.0",Inv)+" km":Math.Round(Km(metres),0).ToString("0",Inv)+" km";

    /// <summary>The position of the register for a building that came from it: what the row held before the first change made here
    /// (or before the first one after the last register update). Null for a building entered by hand, or when it had no position.</summary>
    private PosPoint? RegistryPosition(SqliteConnection c,SqliteTransaction tx,long bid,string? rowSource,PosPoint? current)
    {
        if(rowSource=="manual")return null;
        var entries=Journal(c,tx,bid,null).Where(j=>j.Note!=RegistryNote).ToList();   // the line of the register's own take-over is not a change made here
        string? lastRegistry=RegistryAt(c,tx,bid);
        var first=entries.FirstOrDefault(j=>lastRegistry is null||string.CompareOrdinal(j.At.Replace('T',' ').TrimEnd('Z'),lastRegistry)>=0);
        return first is null?current:first.Before;
    }

    /// <summary>The journal of the writes (append only): who, when (the row's own time), before and after, and the note. The line goes to the journal of
    /// <paramref name="portfolioId"/> and, without the name of this portfolio, to every other one that holds the building (the building table is common to the
    /// portfolios). Shared by <see cref="SetPosition"/> and by the acceptance of the register's coordinates (v0.4.22).</summary>
    internal static void WritePositionJournal(SqliteConnection c,SqliteTransaction tx,long actorId,long portfolioId,long buildingId,string note,PosPoint? before,PosPoint after,string today)
    {
        string operation=before is null?"POSITION_SET":"POSITION_CORRECT";
        const string insert="INSERT INTO fm_activity_log_v030(portfolio_id,resource_type,resource_id,actor_id,operation,evidence_ref) VALUES(@p0,'building_position',@p1,@p2,@p3,@p4)";
        SqliteStore.Execute(c,tx,insert,portfolioId,buildingId,actorId,operation,JournalText(note,before,after,false));
        foreach(var other in SqliteStore.Rows(c,tx,"""
            SELECT DISTINCT portfolio_id FROM portfolio_buildings WHERE building_id=@p0 AND portfolio_id<>@p1 AND valid_from<=@p2 AND (valid_to IS NULL OR valid_to>=@p2) ORDER BY portfolio_id
            """,buildingId,portfolioId,today))
            SqliteStore.Execute(c,tx,insert,L(other["portfolio_id"]),buildingId,actorId,operation,JournalText(note,before,after,true));
    }

    /// <summary>Sets or corrects the position of a building (origin «manual»). Only someone who can write on that building; the note is required;
    /// the change is written to the journal of this portfolio and of every other one that holds the building (with the values before and after).
    /// v0.4.20: a position that is the same as the current manual one writes nothing; one far from the other buildings (20 km) or from the
    /// register (2 km) is refused with 409 until <c>confirm_far</c> says that it is meant.</summary>
    public object SetPosition(Actor actor,BuildingPositionSet r)
    {
        // who may do it first, so that a refusal does not depend on what was typed
        if(actor.Role=="ANALYST")throw new UnauthorizedAccessException("Il tuo profilo è in sola lettura: non può cambiare la posizione di un edificio.");
        if(r.PortfolioId<=0)throw new ArgumentException("Indicare il portafoglio in cui si trova l'edificio.");
        if(r.BuildingId<=0)throw new ArgumentException("Indicare l'edificio di cui cambiare la posizione.");
        bool enGiven=r.E is not null||r.N is not null,llGiven=r.Lat is not null||r.Lon is not null;
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            if(!AuthService.CanBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true))
                throw new UnauthorizedAccessException($"L'edificio n. {r.BuildingId.ToString(Inv)} non fa parte di questo portafoglio: la posizione non può essere cambiata da qui.");
            // what was typed
            if(enGiven&&llGiven)throw new ArgumentException("Indicare la posizione in un solo sistema: o E e N (LV95) oppure latitudine e longitudine (WGS84), non tutti e due.");
            if(!enGiven&&!llGiven)throw new ArgumentException("Indicare la posizione: E e N (LV95) oppure latitudine e longitudine (WGS84).");
            if(enGiven&&(r.E is null||r.N is null))throw new ArgumentException("Per le coordinate LV95 servono sia E sia N.");
            if(llGiven&&(r.Lat is null||r.Lon is null))throw new ArgumentException("Per le coordinate WGS84 servono sia la latitudine sia la longitudine.");
            string note=(r.Note??"").Trim();
            if(note.Length==0)throw new ArgumentException("Scrivere la nota: da dove viene la posizione (per esempio «Rilievo del 12.11.2026»).");
            if(note.Length>NoteMax)throw new ArgumentException($"Nota troppo lunga: al massimo {NoteMax} caratteri.");
            // v0.4.20: what the check really is: a rectangle of coordinates, not the border of the country (Milan and Como pass it)
            string outside="La posizione è fuori dall'area delle coordinate svizzere (";
            double e,n,lat,lon;
            if(enGiven)
            {
                e=r.E!.Value;n=r.N!.Value;
                if(!double.IsFinite(e)||!double.IsFinite(n)||e<PosMinE||e>PosMaxE||n<PosMinN||n>PosMaxN)throw new ArgumentException(outside+AreaE+").");
                (lon,lat)=toWgs(e,n);
                if(!(lat is >=PosMinLat and <=PosMaxLat&&lon is >=PosMinLon and <=PosMaxLon))throw new ArgumentException(outside+AreaLl+").");
            }
            else
            {
                lat=r.Lat!.Value;lon=r.Lon!.Value;
                if(!double.IsFinite(lat)||!double.IsFinite(lon)||lat<PosMinLat||lat>PosMaxLat||lon<PosMinLon||lon>PosMaxLon)throw new ArgumentException(outside+AreaLl+").");
                (e,n)=toLv95(lon,lat);
                if(e<PosMinE||e>PosMaxE||n<PosMinN||n>PosMaxN)throw new ArgumentException(outside+AreaE+").");
            }
            // stored with centimetre precision: what was typed stays as typed, the other system is computed
            e=Math.Round(e,2);n=Math.Round(n,2);lat=Math.Round(lat,7);lon=Math.Round(lon,7);
            if(enGiven)
            {
                (double LonW,double LatW)=toWgs(e,n);lat=Math.Round(LatW,7);lon=Math.Round(LonW,7);
            }
            else
            {
                var back=toLv95(lon,lat);e=Math.Round(back.E,2);n=Math.Round(back.N,2);
            }
            var after=new PosPoint(e,n,lat,lon);
            var row=SqliteStore.Row(c,tx,"SELECT lv95_e,lv95_n,lat,lon,source FROM buildings WHERE id=@p0",r.BuildingId)
                ??throw new UnauthorizedAccessException($"L'edificio n. {r.BuildingId.ToString(Inv)} non fa parte di questo portafoglio: la posizione non può essere cambiata da qui.");
            var before=Complete(Dbl(row["lv95_e"]),Dbl(row["lv95_n"]),Dbl(row["lat"]),Dbl(row["lon"]));   // «Prima» is always complete
            string? rowSource=(string?)row["source"];
            string today=Iso(Today());
            int sharedCount=(int)SqliteStore.Count(c,tx,"""
                SELECT COUNT(DISTINCT portfolio_id) FROM portfolio_buildings WHERE building_id=@p0 AND portfolio_id<>@p1 AND valid_from<=@p2 AND (valid_to IS NULL OR valid_to>=@p2)
                """,r.BuildingId,r.PortfolioId,today);
            object Answer()=>new{building_id=r.BuildingId,e,n,lat,lon,position_source="manual",shared_portfolios=sharedCount};

            // the same request again: same answer, no second line in the journal
            if(before is not null&&Math.Abs(before.E-e)<0.005&&Math.Abs(before.N-n)<0.005&&Math.Abs(before.Lat-lat)<1e-7&&Math.Abs(before.Lon-lon)<1e-7
               &&SourceOf(c,tx,r.BuildingId,rowSource)=="manual")
                return Answer();

            // a position that looks like a typing mistake: far from the register, or far from every other building of the portfolio
            if(r.ConfirmFar!=true)
            {
                var reg=RegistryPosition(c,tx,r.BuildingId,rowSource,before);
                if(reg is not null&&Math.Sqrt(Math.Pow(reg.E-e,2)+Math.Pow(reg.N-n,2)) is var dReg&&dReg>FarFromRegistryMetres)
                    throw new PositionFarException($"La posizione dista {KmText(dReg)} da quella del registro federale: controllare le coordinate e confermare.",dReg);
                double? nearest=null;
                foreach(var o in SqliteStore.Rows(c,tx,"""
                    SELECT b.lv95_e,b.lv95_n,b.lat,b.lon FROM portfolio_buildings pb JOIN buildings b ON b.id=pb.building_id
                    WHERE pb.portfolio_id=@p0 AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1) AND b.id<>@p2
                    """,r.PortfolioId,today,r.BuildingId))
                {
                    var q=Complete(Dbl(o["lv95_e"]),Dbl(o["lv95_n"]),Dbl(o["lat"]),Dbl(o["lon"]));
                    if(q is null)continue;
                    double d=Math.Sqrt(Math.Pow(q.E-e,2)+Math.Pow(q.N-n,2));
                    if(nearest is null||d<nearest)nearest=d;
                }
                if(nearest is double near&&near>FarMetres)
                    throw new PositionFarException($"La posizione dista {KmText(near)} dall'edificio più vicino del portafoglio: controllare le coordinate e confermare.",near);
            }

            SqliteStore.Execute(c,tx,"UPDATE buildings SET lv95_e=@p1,lv95_n=@p2,lat=@p3,lon=@p4,updated_at=CURRENT_TIMESTAMP WHERE id=@p0",r.BuildingId,e,n,lat,lon);
            WritePositionJournal(c,tx,actor.Id,r.PortfolioId,r.BuildingId,note,before,after,today);
            AuthService.Log(c,tx,actor.Id,"NET_BUILDING_POSITION","OK");
            return Answer();
        });
    }
    private static string Num(double? v)=>v is null?"-":v.Value.ToString("0.00",Inv);
}
