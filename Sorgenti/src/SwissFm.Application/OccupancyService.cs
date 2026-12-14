using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SwissFm.Application;

// v0.4.30 · People present, ESTIMATED from the CO2 of a room. It is a calculated channel (origin CALCULATED, restricted access):
// never a count, never a measure. The estimate is only as good as the two numbers the person declares for the room (volume and
// air changes per hour); it gets worse with open windows or a ventilation that changes during the day.
public sealed record OccupancyModelCreate(long PortfolioId,long Co2PointId,string VolumeM3,string AirChangesPerHour,string EvidenceRef);
public sealed record OccupancyRun(int Models,int Estimates,int Failed,List<string> Errors);

public sealed class OccupancyService
{
    private readonly SqliteStore db;
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private const string Iso="yyyy-MM-dd'T'HH:mm:ss'Z'";
    /// <summary>The two readings compared are at least ten minutes apart (closer, the noise of the sensor counts more than the people)…</summary>
    public static readonly TimeSpan MinStep=TimeSpan.FromMinutes(10);
    /// <summary>…and at most three hours apart (further, it is a hole in the data and nothing is estimated across it).</summary>
    public static readonly TimeSpan MaxStep=TimeSpan.FromHours(3);
    private const int PerRun=500;
    public OccupancyService(SqliteStore store)=>db=store;
    private static long Long(object? x)=>Convert.ToInt64(x,Inv);

    /// <summary>
    /// Mass balance of one well-mixed room, solved exactly over the step: C(t+dt)=Ceq+(C(t)−Ceq)·e^(−n·dt), Ceq=Cout+G·N/(V·n).
    /// Returns the people N (never negative), or null when the inputs cannot give an estimate. ppm, m³, 1/h, hours, litres/hour per person.
    /// </summary>
    public static double? Estimate(double co2BeforePpm,double co2NowPpm,double volumeM3,double airChangesPerHour,double hours,
        double outdoorPpm=420.0,double litresPerPersonHour=18.0)
    {
        double[] all={co2BeforePpm,co2NowPpm,volumeM3,airChangesPerHour,hours,outdoorPpm,litresPerPersonHour};
        if(all.Any(v=>!double.IsFinite(v))||volumeM3<=0||airChangesPerHour<=0||hours<=0||litresPerPersonHour<=0)return null;
        double decay=Math.Exp(-airChangesPerHour*hours);
        if(1.0-decay<1e-9)return null;
        double equilibrium=(co2NowPpm-co2BeforePpm*decay)/(1.0-decay);
        // litres/hour → m³/hour → ppm·m³/hour
        double people=(equilibrium-outdoorPpm)*volumeM3*airChangesPerHour/(litresPerPersonHour*1000.0);
        return double.IsFinite(people)?Math.Max(0.0,people):null;
    }

    private static long Milli(string? raw,string label,long min,long max,string range)
    {
        string v=(raw??"").Trim().Replace(',','.');
        if(!Regex.IsMatch(v,@"^\d{1,7}(?:\.\d{1,3})?$",RegexOptions.CultureInvariant)||!decimal.TryParse(v,NumberStyles.AllowDecimalPoint,Inv,out var d))
            throw new ArgumentException($"Numero non valido: {label}. Scrivere un numero con al massimo tre decimali, per esempio 12.5.");
        long milli=decimal.ToInt64(d*1000m);
        if(milli<min||milli>max)throw new ArgumentException($"Valore fuori dai limiti: {label} ({range}).");
        return milli;
    }

    /// <summary>Creates the calculated channel «Occupanti stimati» next to a CO2 channel, and the model that fills it.</summary>
    public object AddModel(Actor actor,OccupancyModelCreate r)
    {
        long volume=Milli(r.VolumeM3,"volume del locale",5000,100000000,"da 5 a 100’000 m³");
        long changes=Milli(r.AirChangesPerHour,"ricambi d'aria all'ora",50,30000,"da 0.05 a 30");
        string evidence=DomainRules.Required(r.EvidenceRef,"evidence_ref",240);
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var p=SqliteStore.Row(c,tx,"""
                SELECT building_id,asset_id,channel_code,label,unit_code,reading_kind,state,sampling_seconds
                FROM fm_telemetry_points_v031 WHERE id=@p0 AND portfolio_id=@p1
                """,r.Co2PointId,r.PortfolioId)??throw new KeyNotFoundException("Canale di misura non trovato: controllare il numero.");
            long bid=Long(p["building_id"]);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,bid,true);
            if((p["unit_code"] as string)!="ppm"||(p["reading_kind"] as string)!="INSTANT"||(p["state"] as string)!="ACTIVE")
                throw new RuleConflictException("OCC_NOT_CO2","La stima degli occupanti si aggiunge solo a un canale attivo di CO₂ (unità ppm, lettura istantanea).");
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_occupancy_models_v0430 WHERE co2_point_id=@p0 AND state='ACTIVE'",r.Co2PointId))
                throw new RuleConflictException("OCC_ALREADY","Questo canale di CO₂ ha già una stima degli occupanti: toglierla prima di crearne un'altra.");
            // A channel code is unique in the portfolio: a retired model leaves its channel, so the next one takes the next free suffix.
            string baseCode=(string)p["channel_code"]!;
            if(baseCode.Length>90)baseCode=baseCode[..90];
            string code=baseCode+"_OCC";
            for(int i=2;SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_telemetry_points_v031 WHERE portfolio_id=@p0 AND channel_code=@p1",r.PortfolioId,code);i++)
            {
                if(i>99)throw new RuleConflictException("OCC_TOO_MANY","Troppe stime create per questo canale.");
                code=baseCode+"_OCC"+i.ToString(Inv);
            }
            string label="Occupanti stimati · "+(string)p["label"]!;
            if(label.Length>200)label=label[..200];
            long target=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_telemetry_points_v031(portfolio_id,building_id,asset_id,device_id,channel_code,label,sensor_family,metric_code,
                    unit_code,reading_kind,origin,sampling_seconds,privacy_class,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,NULL,@p3,@p4,14,'occupancy_estimate','count','INSTANT','CALCULATED',@p5,'RESTRICTED',@p6,@p7)
                """,r.PortfolioId,bid,p["asset_id"],code,label,p["sampling_seconds"],evidence,actor.Id);
            long id=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_occupancy_models_v0430(portfolio_id,building_id,co2_point_id,target_point_id,volume_milli_m3,air_changes_milli_h,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)
                """,r.PortfolioId,bid,r.Co2PointId,target,volume,changes,evidence,actor.Id);
            Log(c,tx,actor,r.PortfolioId,id,"CREATE",evidence);
            return new{id,portfolio_id=r.PortfolioId,building_id=bid,co2_point_id=r.Co2PointId,target_point_id=target,channel_code=code,
                warning="È una stima: dipende dal volume e dai ricambi d'aria dichiarati e peggiora con le finestre aperte. Non è un conteggio delle persone."};
        });
    }
    public object RetireModel(Actor actor,long id,LiveRetire r)
    {
        string evidence=DomainRules.Required(r.EvidenceRef,"evidence_ref",240);
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var m=SqliteStore.Row(c,tx,"SELECT building_id,state FROM fm_occupancy_models_v0430 WHERE id=@p0 AND portfolio_id=@p1",id,r.PortfolioId)
                ??throw new KeyNotFoundException("Stima degli occupanti non trovata.");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,Long(m["building_id"]),true);
            if((m["state"] as string)!="ACTIVE")throw new RuleConflictException("OCC_ALREADY_RETIRED","Questa stima è già stata tolta.");
            SqliteStore.Execute(c,tx,"UPDATE fm_occupancy_models_v0430 SET state='RETIRED',retired_by=@p1,retired_at_utc=@p2 WHERE id=@p0",
                id,actor.Id,DateTime.UtcNow.ToString(Iso,Inv));
            Log(c,tx,actor,r.PortfolioId,id,"RETIRE",evidence);
            return new{id,state="RETIRED"};
        });
    }
    private static void Log(SqliteConnection c,SqliteTransaction tx,Actor a,long pid,long id,string action,string evidence)
        =>SqliteStore.Execute(c,tx,"""
            INSERT INTO fm_activity_log_v030(portfolio_id,resource_type,resource_id,actor_id,operation,evidence_ref)
            VALUES(@p0,'occupancy_model',@p1,@p2,@p3,@p4)
            """,pid,id,a.Id,action,evidence);

    /// <summary>The models of one building. An analyst does not see them: the estimated presence is a restricted channel.</summary>
    public object Building(Actor actor,long pid,long bid)
    {
        using var c=db.Read();
        AuthService.RequireBuilding(c,null,actor,pid,bid);
        if(actor.Role=="ANALYST")return new{portfolio_id=pid,building_id=bid,models=new List<Dictionary<string,object?>>(),restricted=true};
        var models=SqliteStore.Rows(c,null,"""
            SELECT m.id,m.co2_point_id,m.target_point_id,m.volume_milli_m3,m.air_changes_milli_h,m.state,m.created_at_utc,m.retired_at_utc,
                   s.label AS co2_label,t.channel_code AS target_code,
                   (SELECT x.value_milli FROM fm_telemetry_samples_v031 x WHERE x.point_id=m.target_point_id ORDER BY x.observed_at_utc DESC LIMIT 1) AS latest_milli,
                   (SELECT MAX(x.observed_at_utc) FROM fm_telemetry_samples_v031 x WHERE x.point_id=m.target_point_id) AS latest_utc
            FROM fm_occupancy_models_v0430 m JOIN fm_telemetry_points_v031 s ON s.id=m.co2_point_id JOIN fm_telemetry_points_v031 t ON t.id=m.target_point_id
            WHERE m.portfolio_id=@p0 AND m.building_id=@p1 ORDER BY (m.state='ACTIVE') DESC,m.id DESC LIMIT 100
            """,pid,bid);
        return new{portfolio_id=pid,building_id=bid,models,restricted=false,
            note="Stima dal bilancio della CO₂ del locale: non è un conteggio delle persone."};
    }

    /// <summary>
    /// Estimates for the CO2 readings not used yet, for every active model. Each model has its own transaction and its own try: one
    /// that fails is counted and the others go on. Safe to repeat: an estimate already written for an instant is never written twice.
    /// </summary>
    public OccupancyRun ComputePending()
    {
        List<long> ids;
        using(var c=db.Read())
        {
            if(!SqliteStore.Exists(c,null,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_occupancy_models_v0430'"))return new(0,0,0,new());
            ids=SqliteStore.Rows(c,null,"SELECT id FROM fm_occupancy_models_v0430 WHERE state='ACTIVE' ORDER BY id LIMIT 5000").Select(r=>Long(r["id"])).ToList();
        }
        int estimates=0,failed=0;var errors=new List<string>();
        foreach(long id in ids)
        {
            try{estimates+=db.Transaction((c,tx)=>ComputeOne(c,tx,id));}
            catch(Exception ex){failed++;if(errors.Count<5)errors.Add("stima n. "+id.ToString(Inv)+": "+ex.Message);}
        }
        return new(ids.Count,estimates,failed,errors);
    }
    private static DateTime Utc(object? raw)=>DateTime.ParseExact((string)raw!,Iso,Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
    private static int ComputeOne(SqliteConnection c,SqliteTransaction tx,long id)
    {
        var m=SqliteStore.Row(c,tx,"""
            SELECT m.co2_point_id,m.target_point_id,m.volume_milli_m3,m.air_changes_milli_h,m.outdoor_milli_ppm,m.person_milli_l_h,
                   COALESCE((SELECT last_sample_id FROM fm_occupancy_runtime_v0430 r WHERE r.model_id=m.id),0) AS cursor,
                   (EXISTS(SELECT 1 FROM fm_telemetry_points_v031 p WHERE p.id IN (m.co2_point_id,m.target_point_id) AND p.state<>'ACTIVE')
                    OR NOT EXISTS(SELECT 1 FROM portfolio_buildings b WHERE b.portfolio_id=m.portfolio_id AND b.building_id=m.building_id
                                  AND b.valid_from<=date('now') AND (b.valid_to IS NULL OR b.valid_to>=date('now')))) AS stopped
            FROM fm_occupancy_models_v0430 m WHERE m.id=@p0 AND m.state='ACTIVE'
            """,id);
        if(m is null||Long(m["stopped"])!=0)return 0;
        long co2=Long(m["co2_point_id"]),target=Long(m["target_point_id"]);
        // v0.4.30 (independent review): the readings are taken in order of arrival, not of their instant: with the instant as the
        // cursor, a reading that arrived late or a sensor with its clock a few minutes ahead left readings without an estimate for ever.
        long cursor=Long(m["cursor"]);
        var fresh=SqliteStore.Rows(c,tx,"""
            SELECT id,observed_at_utc,value_milli FROM fm_telemetry_samples_v031
            WHERE point_id=@p0 AND quality='VALID' AND id>@p1 ORDER BY id ASC LIMIT @p2
            """,co2,cursor,PerRun);
        if(fresh.Count==0)return 0;
        int written=0;
        foreach(var now in fresh)
        {
            DateTime at=Utc(now["observed_at_utc"]);
            // The reference: the latest valid reading at least MinStep earlier, if it is not further than MaxStep.
            var before=SqliteStore.Row(c,tx,"""
                SELECT observed_at_utc,value_milli FROM fm_telemetry_samples_v031
                WHERE point_id=@p0 AND quality='VALID' AND observed_at_utc<=@p1 AND observed_at_utc>=@p2 ORDER BY observed_at_utc DESC LIMIT 1
                """,co2,(at-MinStep).ToString(Iso,Inv),(at-MaxStep).ToString(Iso,Inv));
            if(before is null)continue;
            double? people=Estimate(Long(before["value_milli"])/1000.0,Long(now["value_milli"])/1000.0,Long(m["volume_milli_m3"])/1000.0,
                Long(m["air_changes_milli_h"])/1000.0,(at-Utc(before["observed_at_utc"])).TotalHours,Long(m["outdoor_milli_ppm"])/1000.0,Long(m["person_milli_l_h"])/1000.0);
            if(people is null||people>100000)continue;
            written+=Insert(c,tx,target,(string)now["observed_at_utc"]!,(long)Math.Round(people.Value)*1000,id);
        }
        SqliteStore.Execute(c,tx,"""
            INSERT INTO fm_occupancy_runtime_v0430(model_id,last_sample_id) VALUES(@p0,@p1)
            ON CONFLICT(model_id) DO UPDATE SET last_sample_id=excluded.last_sample_id
            """,id,Long(fresh[^1]["id"]));
        return written;
    }
    private static int Insert(SqliteConnection c,SqliteTransaction tx,long point,string stamp,long milli,long model)
    {
        if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_telemetry_samples_v031 WHERE point_id=@p0 AND observed_at_utc=@p1",point,stamp))return 0;
        SqliteStore.Execute(c,tx,"""
            INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality,reset_flag,source_event_id,evidence_ref)
            VALUES(@p0,@p1,@p2,'VALID',0,'',@p3)
            """,point,stamp,milli,"Stima dalla CO₂, modello n. "+model.ToString(Inv)+" (bilancio di massa v1)");
        return 1;
    }
}
