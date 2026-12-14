using System.Globalization;
using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;

namespace SwissFm.Application;

/// <summary>
/// Portfolio energy overview (v0.4.0). No new tables: annual consumption comes from
/// fm_meters / fm_meter_consumption (periods fully contained in the calendar year).
/// There is no baseline or target table; those fields stay null with an explicit reason.
/// Previous-year comparison is only authorised when both years have complete coverage.
/// Telemetry is listed as recorded; INSTANT power is never treated as energy.
/// </summary>
public sealed class EnergyOverviewService
{
    private readonly SqliteStore db;
    public EnergyOverviewService(SqliteStore db)=>this.db=db;
    private static long L(object? o)=>Convert.ToInt64(o,CultureInfo.InvariantCulture);
    private static string Today()=>DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

    /// <summary>
    /// Tone against a reference (previous year, baseline, or target).
    /// Missing or non-positive reference, or missing current: neutral (no invented %).
    /// Current above the reference: alert. Strictly above 90% and at most the reference: soon.
    /// At or below 90%: ok.
    /// </summary>
    public static string DeviationTone(long? currentMilli,long? referenceMilli)
    {
        if(currentMilli is null || referenceMilli is null || referenceMilli.Value<=0)return "neutral";
        long cur=currentMilli.Value,rf=referenceMilli.Value;
        if(cur>rf)return "alert";
        if(checked(cur*10L)>checked(rf*9L))return "soon";
        return "ok";
    }

    public static bool CoversYear(IEnumerable<(string Start,string End)> periods,int year)
        =>CoversRange(periods,new DateOnly(year,1,1),new DateOnly(year,12,31));

    public static bool CoversRange(IEnumerable<(string Start,string End)> periods,DateOnly from,DateOnly to)
    {
        var ranges=periods
            .Select(p=>(S:DateOnly.ParseExact(p.Start,"yyyy-MM-dd",Inv),E:DateOnly.ParseExact(p.End,"yyyy-MM-dd",Inv)))
            .Where(p=>p.S>=from && p.E<=to)
            .OrderBy(p=>p.S).ThenBy(p=>p.E)
            .ToList();
        var cursor=from;
        foreach(var r in ranges)
        {
            if(r.S>cursor)return false;
            if(r.E>=cursor)cursor=r.E.AddDays(1);
        }
        return cursor>to;
    }

    public object Overview(Actor actor,long pid,int year,long? building)
    {
        year=DomainRules.Year(year,true);
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        if(building is long bid)AuthService.RequireBuilding(c,tx,actor,pid,bid);
        string today=Today();
        var yearFrom=new DateOnly(year,1,1);
        var yearTo=new DateOnly(year,12,31);
        var todayDate=DateOnly.ParseExact(today,"yyyy-MM-dd",Inv);
        if(yearTo>todayDate)yearTo=todayDate;
        var buildings=SqliteStore.Rows(c,tx,"""
            SELECT b.id,b.name,b.municipality
            FROM portfolio_buildings pb JOIN buildings b ON b.id=pb.building_id
            WHERE pb.portfolio_id=@p0 AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1)
            """+(building.HasValue?" AND b.id=@p2":"")+" ORDER BY b.name,b.id",
            building is long id?new object?[]{pid,today,id}:new object?[]{pid,today});

        var result=new List<object>();
        long totalCurrent=0,totalPrevious=0;
        bool anyPartial=false,anyComparable=false,anyConsumption=false,anyElecPartial=false;
        foreach(var row in buildings)
        {
            long buildingId=L(row["id"]);
            var built=BuildingEnergy(c,tx,actor,pid,buildingId,year,
                row["name"] as string??"",row["municipality"] as string??"");
            result.Add(built.Payload);
            if(built.HasPartial)anyPartial=true;
            if(built.HasElecPartial)anyElecPartial=true;
            if(built.HasConsumption)anyConsumption=true;
            if(built.ComparableElectricity is { } pair)
            {
                anyComparable=true;
                totalCurrent+=pair.Current;
                totalPrevious+=pair.Previous;
            }
        }

        string? totalTone=anyComparable?DeviationTone(totalCurrent,totalPrevious):"neutral";
        string? totalLabel=anyComparable?SwissFormat.Measure(totalCurrent,"kWh"):null;
        string? prevLabel=anyComparable?SwissFormat.Measure(totalPrevious,"kWh"):null;
        decimal? deltaPct=anyComparable && totalPrevious>0
            ?decimal.Round((totalCurrent-totalPrevious)*100m/totalPrevious,1,MidpointRounding.AwayFromZero)
            :null;

        return new{
            portfolio_id=pid,year,building_id=building,
            period_from=yearFrom.ToString("yyyy-MM-dd",Inv),
            period_to=yearTo.ToString("yyyy-MM-dd",Inv),
            in_progress=yearTo<new DateOnly(year,12,31),
            electricity_current_milli=anyComparable?(long?)totalCurrent:null,
            electricity_current=totalLabel,
            electricity_previous_milli=anyComparable?(long?)totalPrevious:null,
            electricity_previous=prevLabel,
            electricity_change_percent=deltaPct,
            electricity_tone=totalTone,
            comparable=anyComparable,
            has_consumption=anyConsumption,
            electricity_partial=anyElecPartial,
            electricity_partial_label=anyElecPartial?"dati parziali (copertura incompleta)":null,
            partial=anyPartial,
            partial_label=anyPartial?"Altri vettori con copertura incompleta":null,
            missing_label=anyConsumption?null:"Nessun consumo di periodo registrato per l’esercizio.",
            baseline=null as decimal?,
            baseline_reason="Nessun baseline registrato (non esiste una tabella di riferimento).",
            target=null as decimal?,
            target_reason="Nessun obiettivo registrato (non esiste una tabella di obiettivo).",
            buildings=result};
    }

    private sealed record Built(object Payload,bool HasPartial,bool HasConsumption,bool HasElecPartial,(long Current,long Previous)? ComparableElectricity);

    private Built BuildingEnergy(SqliteConnection c,SqliteTransaction tx,Actor actor,long pid,long bid,int year,
        string name,string municipality)
    {
        var meters=SqliteStore.Rows(c,tx,"""
            SELECT id,meter_code,vector,unit FROM fm_meters WHERE building_id=@p0 ORDER BY vector,meter_code,id
            """,bid);
        var today=DateOnly.FromDateTime(DateTime.Today);
        var curFrom=new DateOnly(year,1,1);
        var curTo=new DateOnly(year,12,31);
        if(curTo>today)curTo=today;
        var prevFrom=curFrom.AddYears(-1);
        var prevTo=curTo.AddYears(-1);
        string y0=curFrom.ToString("yyyy-MM-dd",Inv);
        string y1=curTo.ToString("yyyy-MM-dd",Inv);
        string p0=prevFrom.ToString("yyyy-MM-dd",Inv);
        string p1=prevTo.ToString("yyyy-MM-dd",Inv);

        var vectors=new List<object>();
        bool hasPartial=false,hasConsumption=false,hasElecPartial=false;
        (long Current,long Previous)? elec=null;

        var byVector=meters.GroupBy(m=>(Vector:(string)m["vector"]!,Unit:(string)m["unit"]!));
        foreach(var g in byVector)
        {
            var periodsCur=new List<(string,string)>();
            var periodsPrev=new List<(string,string)>();
            long cur=0,prev=0;
            foreach(var m in g)
            {
                long mid=L(m["id"]);
                var contained=SqliteStore.Rows(c,tx,"""
                    SELECT period_start,period_end,quantity_milli FROM fm_meter_consumption
                    WHERE meter_id=@p0 AND period_start>=@p1 AND period_end<=@p2
                    ORDER BY period_start
                    """,mid,y0,y1);
                foreach(var r in contained)
                {
                    cur+=L(r["quantity_milli"]);
                    periodsCur.Add(((string)r["period_start"]!,(string)r["period_end"]!));
                }
                var containedPrev=SqliteStore.Rows(c,tx,"""
                    SELECT period_start,period_end,quantity_milli FROM fm_meter_consumption
                    WHERE meter_id=@p0 AND period_start>=@p1 AND period_end<=@p2
                    ORDER BY period_start
                    """,mid,p0,p1);
                foreach(var r in containedPrev)
                {
                    prev+=L(r["quantity_milli"]);
                    periodsPrev.Add(((string)r["period_start"]!,(string)r["period_end"]!));
                }
            }
            bool complete=periodsCur.Count>0 && CoversRange(periodsCur,curFrom,curTo);
            bool prevComplete=periodsPrev.Count>0 && CoversRange(periodsPrev,prevFrom,prevTo);
            if(periodsCur.Count>0)hasConsumption=true;
            if(periodsCur.Count>0 && !complete){hasPartial=true;if(g.Key.Vector=="electricity")hasElecPartial=true;}
            bool comparable=complete && prevComplete;
            decimal? pct=comparable && prev>0
                ?decimal.Round((cur-prev)*100m/prev,1,MidpointRounding.AwayFromZero):null;
            string tone=comparable?DeviationTone(cur,prev):"neutral";
            string? partialLabel=periodsCur.Count==0?"nessun periodo registrato":complete?null:"dati parziali (copertura incompleta)";
            string? prevReason=prevComplete?null:periodsPrev.Count==0?"anno precedente non disponibile":"anno precedente parziale: confronto non autorizzato";
            if(comparable && g.Key.Vector=="electricity" && g.Key.Unit=="kWh")
                elec=(cur,prev);
            vectors.Add(new{
                vector=g.Key.Vector,vector_label=VectorLabel(g.Key.Vector),unit=g.Key.Unit,
                meter_count=g.Count(),
                current_milli=periodsCur.Count>0?(long?)cur:null,
                current=periodsCur.Count>0?SwissFormat.Measure(cur,g.Key.Unit):null,
                current_complete=complete,
                previous_milli=periodsPrev.Count>0?(long?)prev:null,
                previous=periodsPrev.Count>0?SwissFormat.Measure(prev,g.Key.Unit):null,
                previous_complete=prevComplete,
                previous_reason=prevReason,
                change_percent=pct,
                tone,
                comparable,
                period_from=y0,period_to=y1,
                in_progress=curTo<new DateOnly(year,12,31),
                partial=periodsCur.Count>0 && !complete,
                partial_label=partialLabel,
                baseline_milli=null as long?,baseline_reason="Nessun baseline registrato.",
                target_milli=null as long?,target_reason="Nessun obiettivo registrato."});
        }

        int privacy=actor.Role=="ANALYST"?0:1;
        var points=SqliteStore.Rows(c,tx,"""
            SELECT p.id,p.channel_code,p.label,p.metric_code,p.unit_code,p.reading_kind,p.state,
                   s.observed_at_utc AS latest_utc,s.value_milli AS latest_milli,s.quality AS latest_quality
            FROM fm_telemetry_points_v031 p
            LEFT JOIN fm_telemetry_samples_v031 s
              ON s.id=(SELECT id FROM fm_telemetry_samples_v031 WHERE point_id=p.id ORDER BY observed_at_utc DESC LIMIT 1)
            WHERE p.portfolio_id=@p0 AND p.building_id=@p1 AND (p.privacy_class='BUILDING' OR @p2=1)
            ORDER BY p.channel_code,p.id
            """,pid,bid,privacy);
        var tel=points.Select(p=>{
            string kind=(string)p["reading_kind"]!;
            bool instant=kind=="INSTANT";
            return new{
                point_id=L(p["id"]),
                channel_code=p["channel_code"] as string,
                label=p["label"] as string,
                metric_code=p["metric_code"] as string,
                unit_code=p["unit_code"] as string,
                reading_kind=kind,
                state=p["state"] as string,
                latest_utc=p["latest_utc"] as string,
                latest_quality=p["latest_quality"] as string,
                latest=p["latest_milli"] is null?null:SwissFormat.Measure(L(p["latest_milli"]),(p["unit_code"] as string)??""),
                note=instant?"Potenza o valore istantaneo: non è un consumo di periodo.":null};
        }).ToList();

        var payload=new{
            building_id=bid,building_name=name,building_municipality=municipality,
            vectors,telemetry_points=tel,
            telemetry_note=tel.Count==0?"Nessun canale di telemetria su questo edificio.":null};
        return new Built(payload,hasPartial,hasConsumption,hasElecPartial,elec);
    }

    private static string VectorLabel(string v)=>v switch
    {
        "electricity"=>"Elettricità",
        "heat"=>"Calore",
        "water"=>"Acqua",
        "gas"=>"Gas",
        "oil"=>"Olio",
        _=>v
    };
}
