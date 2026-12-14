using Microsoft.Data.Sqlite;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SwissFm.Application;

// Alarm configurations are immutable, approved by a different user, and never issue OT commands.
public sealed record AlarmRuleCreate(long PortfolioId,long PointId,string RuleCode,string Comparator,
    string? Threshold,int ConsecutiveSamples,int MaxGapSeconds,int? StaleAfterSeconds,
    string Severity,string ProcedureRef,string EvidenceRef);
public sealed record AlarmRuleAction(long PortfolioId,long RuleId,string Action,string EvidenceRef);
public sealed record AlarmEvaluateRequest(long PortfolioId,long BuildingId);
public sealed record AlarmCaseAction(long PortfolioId,long CaseId,string Action,string Note,string EvidenceRef);
public sealed record AlarmWorkOrderRequest(long PortfolioId,long CaseId,string Note,string EvidenceRef);

public sealed class AlarmService
{
    private readonly SqliteStore db;
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static string Utc(DateTime now)=>now.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",Inv);
    private static DateTime ParseUtc(string text)=>DateTime.ParseExact(text,"yyyy-MM-dd'T'HH:mm:ss'Z'",Inv,
        DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal);
    private static string Required(string? input,string field,int max=240)
    {
        string text=(input??"").Trim();
        if(text.Length<1 || text.Length>max)throw new ArgumentException(text.Length<1?$"Campo obbligatorio mancante: {SwissFm.Domain.DomainRules.FieldLabel(field)}.":$"Testo troppo lungo: {SwissFm.Domain.DomainRules.FieldLabel(field)} (al massimo {max} caratteri).");
        return text;
    }
    private static string Choice(string input,string field,params string[] values)
    {
        string value=Required(input,field,100);
        if(!values.Contains(value,StringComparer.Ordinal))throw new ArgumentException($"Valore non ammesso: {SwissFm.Domain.DomainRules.FieldLabel(field)}. Sceglierne uno dall'elenco.");
        return value;
    }
    private static long L(object? value)=>Convert.ToInt64(value,Inv);
    private static long Milli(string? text)
    {
        var raw=(text??"").Trim().Replace(',','.');
        if(!Regex.IsMatch(raw,@"^-?\d{1,12}(?:\.\d{1,3})?$",RegexOptions.CultureInvariant)
           || !decimal.TryParse(raw,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,Inv,out var v))
            throw new ArgumentException("Soglia numerica con max tre decimali richiesta");
        decimal scaled=v*1000m;
        if(scaled is < -9000000000000000m or > 9000000000000000m)
            throw new ArgumentException("Soglia fuori intervallo");
        return decimal.ToInt64(scaled);
    }
    public AlarmService(SqliteStore store)=>db=store;
    private static Dictionary<string,object?> Rule(SqliteConnection c,SqliteTransaction? tx,long pid,long id)
        =>SqliteStore.Row(c,tx,"""
          SELECT r.*,p.unit_code,p.privacy_class,p.state AS point_state,p.label AS point_label,
          (SELECT e.action FROM fm_alarm_rule_events_v032 e WHERE e.rule_id=r.id ORDER BY e.id DESC LIMIT 1) AS last_action
          FROM fm_alarm_rules_v032 r JOIN fm_telemetry_points_v031 p ON p.id=r.point_id
          WHERE r.id=@p0 AND r.portfolio_id=@p1
          """,id,pid)??throw new KeyNotFoundException("Regola assente nel portafoglio");
    private static string RuleStatus(Dictionary<string,object?> r)=>(string?)r["last_action"] switch
    {"APPROVE" or "ENABLE"=>"ACTIVE","DISABLE"=>"DISABLED",_=>"DRAFT"};
    private static void Audit(SqliteConnection c,SqliteTransaction tx,Actor actor,long pid,string kind,long id,string action,string proof)
        =>SqliteStore.Execute(c,tx,"""
            INSERT INTO fm_activity_log_v030(portfolio_id,resource_type,resource_id,actor_id,operation,evidence_ref)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5)
            """,pid,kind,id,actor.Id,action,proof);
    private static void Permission(SqliteConnection c,SqliteTransaction? tx,Actor actor,Dictionary<string,object?> rule,bool edit)
    {
        AuthService.RequireBuilding(c,tx,actor,L(rule["portfolio_id"]),L(rule["building_id"]),edit);
        if(actor.Role=="ANALYST" && (rule["privacy_class"] as string)!="BUILDING")
            throw new UnauthorizedAccessException("Canale di misura con accesso riservato.");
    }
    public object AddRule(Actor actor,AlarmRuleCreate r)
    {
        string code=Required(r.RuleCode,"rule_code",100);
        if(!Regex.IsMatch(code,@"^[A-Za-z][A-Za-z0-9_:\-.]{0,99}$",RegexOptions.CultureInvariant))
            throw new ArgumentException("Codice regola non valido");
        string op=Choice(r.Comparator,"comparator","GT","GE","LT","LE","EQ","NE","STALE");
        string severity=Choice(r.Severity,"severity","INFO","WARNING","HIGH","CRITICAL");
        var threshold=op=="STALE"?(long?)null:Milli(r.Threshold);
        if(r.ConsecutiveSamples is < 1 or > 12 || r.MaxGapSeconds is < 60 or > 86400)
            throw new ArgumentException("Campioni consecutivi 1–12, gap 60–86400 s");
        if(op=="STALE"&&(r.StaleAfterSeconds is null or < 60 or > 2592000 || r.ConsecutiveSamples!=1))
            throw new ArgumentException("STALE richiede ritardo 60–2592000 s e un solo campione");
        if(op!="STALE" && r.StaleAfterSeconds is not null)
            throw new ArgumentException("stale_after_seconds consentito solo per STALE");
        string proof=Required(r.EvidenceRef,"evidence_ref");
        string procedure=Required(r.ProcedureRef,"procedure_ref");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true); // v0.4.4.3: permission before "not found"
            var point=SqliteStore.Row(c,tx,"""
                SELECT portfolio_id,building_id,privacy_class,state FROM fm_telemetry_points_v031
                WHERE id=@p0 AND portfolio_id=@p1
                """,r.PointId,r.PortfolioId)??throw new KeyNotFoundException("Canale di misura non trovato: controllare il numero.");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,L(point["building_id"]),true);
            if((point["state"] as string)!="ACTIVE")throw new InvalidOperationException("Il canale di misura è sospeso.");
            long id=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_alarm_rules_v032(portfolio_id,building_id,point_id,rule_code,comparator,threshold_milli,
                  consecutive_samples,max_gap_seconds,stale_after_seconds,severity,procedure_ref,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12)
                """,r.PortfolioId,point["building_id"],r.PointId,code,op,threshold,r.ConsecutiveSamples,
                r.MaxGapSeconds,r.StaleAfterSeconds,severity,procedure,proof,actor.Id);
            Audit(c,tx,actor,r.PortfolioId,"alarm_rule",id,"CREATE_DRAFT",proof);
            return new{id,status="DRAFT",requires_second_approver=true,ot_commands=false};
        });
    }
    public object ActOnRule(Actor actor,AlarmRuleAction r)
    {
        var action=Choice(r.Action,"action","APPROVE","ENABLE","DISABLE");
        string proof=Required(r.EvidenceRef,"evidence_ref");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true); // v0.4.4.3: permission before "not found"
            var rule=Rule(c,tx,r.PortfolioId,r.RuleId);
            Permission(c,tx,actor,rule,true);
            string before=RuleStatus(rule);
            if(!((action=="APPROVE"&&before=="DRAFT") ||
                 (action=="ENABLE"&&before=="DISABLED") ||
                 (action=="DISABLE"&&before=="ACTIVE")))
                throw new InvalidOperationException("Cambio stato regola non consentito");
            if(action=="APPROVE" && L(rule["created_by"])==actor.Id)
                throw new UnauthorizedAccessException("Approvazione indipendente obbligatoria");
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) VALUES(@p0,@p1,@p2,@p3)
                """,r.RuleId,action,actor.Id,proof);
            Audit(c,tx,actor,r.PortfolioId,"alarm_rule",r.RuleId,action,proof);
            return new{id=r.RuleId,status=action=="DISABLE"?"DISABLED":"ACTIVE"};
        });
    }
    private sealed record AlarmEvaluation(bool Signal,string Outcome,long? SampleId);
    private sealed record AlarmEvaluationResponse(long rule_id,string status,bool raised,long? case_id);
    private static bool Breached(string cmp,long value,long threshold)=>cmp switch
    {"GT"=>value>threshold,"GE"=>value>=threshold,"LT"=>value<threshold,
     "LE"=>value<=threshold,"EQ"=>value==threshold,"NE"=>value!=threshold,_=>false};
    private static AlarmEvaluation Check(SqliteConnection c,SqliteTransaction tx,Dictionary<string,object?> rule,DateTime now)
    {
        long pointId=L(rule["point_id"]);
        if((rule["point_state"] as string)!="ACTIVE")return new(false,"DISABLED",null);
        string op=(string)rule["comparator"]!;
        if(op=="STALE")
        {
            var recent=SqliteStore.Row(c,tx,"""
                SELECT id,observed_at_utc FROM fm_telemetry_samples_v031
                WHERE point_id=@p0 AND quality='VALID' ORDER BY observed_at_utc DESC LIMIT 1
                """,pointId);
            if(recent is null)return new(false,"NO_DATA",null); // no fabricated outage for an uncommissioned channel
            var last=ParseUtc((string)recent["observed_at_utc"]!);
            bool overdue=(now-last).TotalSeconds>L(rule["stale_after_seconds"]);
            return new(overdue,overdue?"STALE":"NORMAL",L(recent["id"]));
        }
        int n=(int)L(rule["consecutive_samples"]);
        var samples=SqliteStore.Rows(c,tx,"""
            SELECT id,observed_at_utc,value_milli,quality,reset_flag FROM fm_telemetry_samples_v031
            WHERE point_id=@p0 ORDER BY observed_at_utc DESC LIMIT @p1
            """,pointId,n);
        if(samples.Count==0)return new(false,"NO_DATA",null);
        long latest=L(samples[0]["id"]);
        if(samples.Any(s=>(s["quality"] as string)!="VALID" || L(s["reset_flag"])!=0))
            return new(false,"BAD_QUALITY",latest);
        if(samples.Count<n)return new(false,"INSUFFICIENT",latest);
        DateTime earlier=ParseUtc((string)samples[0]["observed_at_utc"]!);
        if((now-earlier).TotalSeconds>L(rule["max_gap_seconds"])*2)
            return new(false,"STALE",latest); // old historical values must not create live threshold alerts
        foreach(var s in samples)
        {
            DateTime stamp=ParseUtc((string)s["observed_at_utc"]!);
            if((earlier-stamp).TotalSeconds>L(rule["max_gap_seconds"]))
                return new(false,"INSUFFICIENT",latest);
            earlier=stamp;
        }
        bool signal=samples.All(s=>Breached(op,L(s["value_milli"]),L(rule["threshold_milli"])));
        return new(signal,signal?"BREACH":"NORMAL",latest);
    }
    private static AlarmEvaluationResponse Evaluate(SqliteConnection c,SqliteTransaction tx,Dictionary<string,object?> rule,DateTime now)
    {
        long id=L(rule["id"]);
        if(RuleStatus(rule)!="ACTIVE")return new AlarmEvaluationResponse(id,"DISABLED",false,null);
        var result=Check(c,tx,rule,now);
        var prior=SqliteStore.Row(c,tx,"SELECT active_signal FROM fm_alarm_runtime_v032 WHERE rule_id=@p0",id);
        bool before=prior is not null && L(prior["active_signal"])==1;
        bool raise=result.Signal && !before;
        // Idempotent edge detection inside a BEGIN IMMEDIATE transaction.
        SqliteStore.Execute(c,tx,"""
            INSERT INTO fm_alarm_runtime_v032(rule_id,last_sample_id,active_signal,evaluated_at_utc,last_outcome)
            VALUES(@p0,@p1,@p2,@p3,@p4)
            ON CONFLICT(rule_id) DO UPDATE SET last_sample_id=excluded.last_sample_id,
            active_signal=excluded.active_signal,evaluated_at_utc=excluded.evaluated_at_utc,
            last_outcome=excluded.last_outcome
            """,id,result.SampleId,result.Signal?1:0,Utc(now),result.Outcome);
        if(raise && !SqliteStore.Exists(c,tx,"""
            SELECT 1 FROM fm_alarm_cases_v032 WHERE rule_id=@p0 AND status IN ('RAISED','ACKNOWLEDGED')
            """,id))
        {
            long caseId=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_alarm_cases_v032(rule_id,raised_sample_id,raised_at_utc,evidence_ref)
                VALUES(@p0,@p1,@p2,@p3)
                """,id,result.SampleId,Utc(now),rule["evidence_ref"]);
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_alarm_case_events_v032(case_id,event,actor_id,note,evidence_ref)
                VALUES(@p0,'RAISED',NULL,@p1,@p2)
                """,caseId,$"RULE:{rule["rule_code"]}; CONDITION:{result.Outcome}; SAMPLE:{result.SampleId}",rule["evidence_ref"]);
            return new AlarmEvaluationResponse(id,result.Outcome,true,caseId);
        }
        return new AlarmEvaluationResponse(id,result.Outcome,false,null);
    }
    public object EvaluateBuilding(Actor actor,long pid,long bid)
    {
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,pid,bid,true);
            var rules=SqliteStore.Rows(c,tx,"SELECT id FROM fm_alarm_rules_v032 WHERE portfolio_id=@p0 AND building_id=@p1 ORDER BY id LIMIT 251",pid,bid);
            if(rules.Count>250)throw new InvalidOperationException("Troppi allarmi nell'edificio per una singola valutazione");
            var now=DateTime.UtcNow;
            var evaluated=new List<AlarmEvaluationResponse>();
            foreach(var item in rules)
            {
                var rule=Rule(c,tx,pid,L(item["id"]));
                if(RuleStatus(rule)=="ACTIVE")evaluated.Add(Evaluate(c,tx,rule,now));
            }
            return new{portfolio_id=pid,building_id=bid,evaluated_count=evaluated.Count,results=evaluated,
                note="Valutazione richiesta: nessun comando inviato a impianti o fornitori"};
        });
    }
    /// <summary>v0.4.25 · Outcome of one scheduled run: rules evaluated, cases raised, rules that failed (one line each, with the reason), rules whose building was not a member of the portfolio on the day.</summary>
    public sealed record ScheduledAlarmRun(int Evaluated,int Raised,int Failed,int Skipped,IReadOnlyList<string> Errors);
    private const int ScheduledPage=500,ScheduledMaxErrors=50;
    // Opt-in background job. Never accepts client-controlled system identity; evaluates only independently approved rules.
    // v0.4.25: kept for the worker (it expects the number of new cases); failures are written to the error output, one line each.
    public int EvaluateScheduled()
    {
        var run=EvaluateScheduledDetailed();
        foreach(string error in run.Errors)Console.Error.WriteLine("Alarm evaluation failed for one rule: "+error);
        return run.Raised;
    }
    /// <summary>
    /// v0.4.25 · Every active rule, in pages of 500 read with the read connection (no write lock for listing); each rule has its own
    /// transaction and its own try, so one failing rule is counted and the next ones are still evaluated. <paramref name="localToday"/> is the
    /// local day of the place where the program runs (the rule of DomainRules.Date), not the UTC day of SQLite.
    /// </summary>
    public ScheduledAlarmRun EvaluateScheduledDetailed(DateOnly? localToday=null)
    {
        string day=(localToday??DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd",Inv);
        int evaluated=0,raised=0,failed=0,skipped=0;
        var errors=new List<string>();
        long after=0;
        while(true)
        {
            List<Dictionary<string,object?>> page;
            try
            {
                using var c=db.Read();
                page=SqliteStore.Rows(c,null,"""
                    SELECT r.id,r.portfolio_id FROM fm_alarm_rules_v032 r
                    WHERE r.id>@p0 AND (SELECT e.action FROM fm_alarm_rule_events_v032 e WHERE e.rule_id=r.id ORDER BY e.id DESC LIMIT 1)
                         IN ('APPROVE','ENABLE') ORDER BY r.id LIMIT @p1
                    """,after,ScheduledPage);
            }
            catch(Exception ex)
            {
                // The list itself could not be read: what was done so far is reported, the rest waits for the next run.
                failed++;if(errors.Count<ScheduledMaxErrors)errors.Add("elenco delle regole dopo il numero "+after.ToString(Inv)+": "+ex.Message);
                break;
            }
            foreach(var item in page)
            {
                long id=L(item["id"]);after=id;
                try
                {
                    int outcome=db.Transaction((c,tx)=>
                    {
                        var rule=Rule(c,tx,L(item["portfolio_id"]),id);
                        // Do not evaluate a building no longer belonging to the stated portfolio.
                        if(!SqliteStore.Exists(c,tx,"""
                            SELECT 1 FROM portfolio_buildings pb WHERE pb.portfolio_id=@p0 AND pb.building_id=@p1
                            AND pb.valid_from<=@p2 AND (pb.valid_to IS NULL OR pb.valid_to>=@p2)
                            """,rule["portfolio_id"],rule["building_id"],day))return -1;
                        return Evaluate(c,tx,rule,DateTime.UtcNow).raised?1:0;
                    });
                    if(outcome<0)skipped++;else{evaluated++;if(outcome==1)raised++;}
                }
                catch(Exception ex)
                {
                    failed++;if(errors.Count<ScheduledMaxErrors)errors.Add("regola "+id.ToString(Inv)+": "+ex.Message);
                }
            }
            if(page.Count<ScheduledPage)break;
        }
        return new(evaluated,raised,failed,skipped,errors);
    }
    public object Building(Actor actor,long pid,long bid)
    {
        using var c=db.Read();
        AuthService.RequireBuilding(c,null,actor,pid,bid);
        var rules=SqliteStore.Rows(c,null,"""
            SELECT r.id,r.point_id,r.rule_code,r.comparator,r.threshold_milli,r.consecutive_samples,
            r.max_gap_seconds,r.stale_after_seconds,r.severity,r.procedure_ref,r.created_by,
            p.label AS point_label,p.unit_code,p.privacy_class,
            (SELECT e.action FROM fm_alarm_rule_events_v032 e WHERE e.rule_id=r.id ORDER BY e.id DESC LIMIT 1) AS last_action,
            rt.last_outcome,rt.evaluated_at_utc
            FROM fm_alarm_rules_v032 r JOIN fm_telemetry_points_v031 p ON p.id=r.point_id
            LEFT JOIN fm_alarm_runtime_v032 rt ON rt.rule_id=r.id
            WHERE r.portfolio_id=@p0 AND r.building_id=@p1
            AND (p.privacy_class='BUILDING' OR @p2=1)
            ORDER BY r.id DESC LIMIT 201
            """,pid,bid,actor.Role=="ANALYST"?0:1);
        bool truncated=rules.Count>200;
        if(truncated)rules.RemoveAt(rules.Count-1);
        foreach(var r in rules)r["state"]=(string?)r["last_action"] switch
        {"APPROVE" or "ENABLE"=>"ACTIVE","DISABLE"=>"DISABLED",_=>"DRAFT"};
        var cases=SqliteStore.Rows(c,null,"""
            SELECT ca.id,ca.rule_id,ca.raised_at_utc,ca.status,ca.closed_at_utc,
             r.rule_code,r.severity,p.channel_code,p.label AS point_label,
             link.work_order_id
            FROM fm_alarm_cases_v032 ca JOIN fm_alarm_rules_v032 r ON r.id=ca.rule_id
            JOIN fm_telemetry_points_v031 p ON p.id=r.point_id
            LEFT JOIN fm_alarm_work_orders_v032 link ON link.case_id=ca.id
            WHERE r.portfolio_id=@p0 AND r.building_id=@p1 AND (p.privacy_class='BUILDING' OR @p2=1)
            ORDER BY ca.id DESC LIMIT 201
            """,pid,bid,actor.Role=="ANALYST"?0:1);
        bool casesTruncated=cases.Count>200;
        if(casesTruncated)cases.RemoveAt(cases.Count-1);
        return new{portfolio_id=pid,building_id=bid,rules,cases,rules_truncated=truncated,cases_truncated=casesTruncated,
            evaluation="ON_DEMAND_OR_OPT_IN_SCHEDULED",actuators=false};
    }
    public object ActOnCase(Actor actor,AlarmCaseAction req)
    {
        string action=Choice(req.Action,"action","ACKNOWLEDGE","RESOLVE","FALSE_POSITIVE");
        string proof=Required(req.EvidenceRef,"evidence_ref"),note=Required(req.Note,"note",1000);
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,req.PortfolioId,true); // v0.4.4.3: permission before "not found"
            var row=SqliteStore.Row(c,tx,"""
                SELECT ca.status,ca.id,r.portfolio_id,r.building_id
                FROM fm_alarm_cases_v032 ca JOIN fm_alarm_rules_v032 r ON r.id=ca.rule_id
                WHERE ca.id=@p0 AND r.portfolio_id=@p1
                """,req.CaseId,req.PortfolioId)??throw new KeyNotFoundException("Allarme non trovato in questo portafoglio.");
            AuthService.RequireBuilding(c,tx,actor,req.PortfolioId,L(row["building_id"]),true);
            string previous=(string)row["status"]!;
            string next=action switch
            {"ACKNOWLEDGE" when previous=="RAISED"=>"ACKNOWLEDGED",
             "RESOLVE" when previous=="ACKNOWLEDGED"=>"RESOLVED",
             "FALSE_POSITIVE" when previous=="ACKNOWLEDGED"=>"FALSE_POSITIVE",
             _=>throw new InvalidOperationException("Per chiudere serve prima la presa in carico, senza transizioni duplicate")};
            SqliteStore.Execute(c,tx,"UPDATE fm_alarm_cases_v032 SET status=@p0,closed_at_utc=@p1 WHERE id=@p2",
                next,next is "RESOLVED" or "FALSE_POSITIVE"?Utc(DateTime.UtcNow):null,req.CaseId);
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_alarm_case_events_v032(case_id,event,actor_id,note,evidence_ref)
                VALUES(@p0,@p1,@p2,@p3,@p4)
                """,req.CaseId,next,actor.Id,note,proof);
            Audit(c,tx,actor,req.PortfolioId,"alarm_case",req.CaseId,next,proof);
            return new{id=req.CaseId,previous,status=next};
        });
    }
    public object LinkWorkOrder(Actor actor,AlarmWorkOrderRequest req)
    {
        string proof=Required(req.EvidenceRef,"evidence_ref");
        string note=Required(req.Note,"note",1000);
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,req.PortfolioId,true); // v0.4.4.3: permission before "not found"
            var row=SqliteStore.Row(c,tx,"""
                SELECT ca.status,r.portfolio_id,r.building_id,r.rule_code,r.severity,r.procedure_ref,p.asset_id
                FROM fm_alarm_cases_v032 ca JOIN fm_alarm_rules_v032 r ON r.id=ca.rule_id
                JOIN fm_telemetry_points_v031 p ON p.id=r.point_id
                WHERE ca.id=@p0 AND r.portfolio_id=@p1
                """,req.CaseId,req.PortfolioId)??throw new KeyNotFoundException("Allarme non trovato in questo portafoglio.");
            AuthService.RequireBuilding(c,tx,actor,req.PortfolioId,L(row["building_id"]),true);
            if(row["status"] is "RESOLVED" or "FALSE_POSITIVE")
                throw new InvalidOperationException("Allarme già chiuso");
            var exists=SqliteStore.Scalar(c,tx,"SELECT work_order_id FROM fm_alarm_work_orders_v032 WHERE case_id=@p0",req.CaseId);
            if(exists is not null)return new{case_id=req.CaseId,work_order_id=L(exists),created=false};
            string title=($"Allarme {row["rule_code"]} · caso #{req.CaseId}");
            if(title.Length>200)title=title[..200];
            string priority=((string)row["severity"]!) switch
            {"CRITICAL"=>"URGENT","HIGH"=>"HIGH","INFO"=>"LOW",_=>"NORMAL"};
            long order=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_work_orders_v030(portfolio_id,building_id,asset_id,maintenance_plan_id,title,description,
                  priority,order_type,due_on,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,NULL,@p3,@p4,@p5,'CORRECTIVE',NULL,@p6,@p7)
                """,req.PortfolioId,row["building_id"],row["asset_id"],title,
                $"Caso allarme #{req.CaseId}. Procedura: {row["procedure_ref"]}. {note}",priority,proof,actor.Id);
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_work_order_events_v030(work_order_id,portfolio_id,from_status,to_status,note,evidence_ref,actor_id)
                VALUES(@p0,@p1,NULL,'DRAFT',@p2,@p3,@p4)
                """,order,req.PortfolioId,$"Proposto da allarme #{req.CaseId}",proof,actor.Id);
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_alarm_work_orders_v032(case_id,work_order_id,linked_by,evidence_ref)
                VALUES(@p0,@p1,@p2,@p3)
                """,req.CaseId,order,actor.Id,proof);
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_alarm_case_events_v032(case_id,event,actor_id,note,evidence_ref)
                VALUES(@p0,'WORK_ORDER_LINKED',@p1,@p2,@p3)
                """,req.CaseId,actor.Id,note,proof);
            Audit(c,tx,actor,req.PortfolioId,"work_order",order,"CREATE_FROM_ALARM",proof);
            return new{case_id=req.CaseId,work_order_id=order,created=true,order_status="DRAFT"};
        });
    }

    public object ListCases(Actor actor,long pid,string? status,string? severity,long? building,int page,int pageSize)
    {
        if(page<1||page>10000)throw new ArgumentException("Numero di pagina non valido: da 1 a 10000.");
        if(pageSize<1||pageSize>100)throw new ArgumentException("Righe per pagina non valide: da 1 a 100.");
        var states=new List<string>();
        if(!string.IsNullOrWhiteSpace(status))
        {
            foreach(var part in status.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
            {
                string v=part.ToUpperInvariant();
                if(v is not ("RAISED" or "ACKNOWLEDGED" or "RESOLVED" or "FALSE_POSITIVE"))
                    throw new ArgumentException("Valore non ammesso nel filtro: stato.");
                if(!states.Contains(v,StringComparer.Ordinal))states.Add(v);
            }
        }
        var sevs=new List<string>();
        if(!string.IsNullOrWhiteSpace(severity))
        {
            foreach(var part in severity.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
            {
                string v=part.ToUpperInvariant();
                if(v is not ("INFO" or "WARNING" or "HIGH" or "CRITICAL"))   // v0.4.22: exactly the values AddRule stores
                    throw new ArgumentException("Valore non ammesso nel filtro: gravità.");
                if(!sevs.Contains(v,StringComparer.Ordinal))sevs.Add(v);
            }
        }
        string today=DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",Inv);
        using var c=db.Read();
        AuthService.RequirePortfolio(c,null,actor,pid);
        if(building is long bid) AuthService.RequireBuilding(c,null,actor,pid,bid);
        var args=new List<object?>{pid,actor.Role=="ANALYST"?0:1,today};
        var where=new List<string>{"r.portfolio_id=@p0","(p.privacy_class='BUILDING' OR @p1=1)",
            "EXISTS(SELECT 1 FROM portfolio_buildings pb WHERE pb.portfolio_id=r.portfolio_id AND pb.building_id=r.building_id AND pb.valid_from<=@p2 AND (pb.valid_to IS NULL OR pb.valid_to>=@p2))"};
        if(states.Count>0)
        {
            var ph=new List<string>();
            foreach(var s in states){ph.Add("@p"+args.Count);args.Add(s);}
            where.Add("ca.status IN ("+string.Join(",",ph)+")");
        }
        if(sevs.Count>0)
        {
            var ph=new List<string>();
            foreach(var s in sevs){ph.Add("@p"+args.Count);args.Add(s);}
            where.Add("r.severity IN ("+string.Join(",",ph)+")");
        }
        if(building is long b){where.Add("r.building_id=@p"+args.Count);args.Add(b);}
        string whereSql=string.Join(" AND ",where);
        string from="""
            FROM fm_alarm_cases_v032 ca
            JOIN fm_alarm_rules_v032 r ON r.id=ca.rule_id
            JOIN fm_telemetry_points_v031 p ON p.id=r.point_id
            JOIN buildings b ON b.id=r.building_id
            LEFT JOIN fm_alarm_work_orders_v032 link ON link.case_id=ca.id
            """;
        long total=SqliteStore.Count(c,null,"SELECT COUNT(*) "+from+" WHERE "+whereSql,args.ToArray());
        args.Add(pageSize);args.Add((page-1)*pageSize);
        var cases=SqliteStore.Rows(c,null,"""
            SELECT ca.id,ca.rule_id,ca.raised_at_utc,ca.status,ca.closed_at_utc,ca.evidence_ref,
              r.rule_code,r.severity,r.procedure_ref,r.building_id,
              b.name AS building_name,b.municipality AS building_municipality,b.egid AS building_egid,
              p.channel_code,p.label AS point_label,p.unit_code,
              link.work_order_id
            """+"\n"+from+" WHERE "+whereSql+" ORDER BY ca.id DESC LIMIT @p"+(args.Count-2)+" OFFSET @p"+(args.Count-1),args.ToArray());
        return new{portfolio_id=pid,page,page_size=pageSize,case_total=total,has_more=page*(long)pageSize<total,cases,
            can_create_work_order=actor.Role!="ANALYST",
            evaluation="ON_DEMAND_OR_OPT_IN_SCHEDULED",actuators=false};
    }

}
