using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace SwissFm.Application;

// Additive operational FM workflows. Financial invoice and ledger APIs remain separate.
public sealed record WorkOrderCreate(long PortfolioId,long BuildingId,long? AssetId,long? PlanId,
    string Title,string Description,string Priority,string OrderType,string? DueOn,string EvidenceRef,string? Assignee=null);
public sealed record WorkOrderTransition(long PortfolioId,long OrderId,string NewStatus,string Note,string EvidenceRef,string? Assignee=null);
public sealed record PlanAction(long PortfolioId,long PlanId,string Action,long? WorkOrderId,string EvidenceRef);
public sealed record MaintenancePlanCreate(long PortfolioId,long BuildingId,long? AssetId,string Title,
    int IntervalMonths,string NextDueOn,string StandardRef,string EvidenceRef);
public sealed record AssetSpecUpsert(long PortfolioId,long AssetId,string Manufacturer,string Model,
    string SerialNo,string Location,string? InstalledOn,string? WarrantyUntil,string Criticality,
    long? ParentAssetId,string EvidenceRef);
public sealed record SupplierCreate(long PortfolioId,string Name,string Identifier,string Contact,string EvidenceRef);
public sealed record ContractTermsCreate(long PortfolioId,long ContractId,long? SupplierId,
    string? RecurringChf,string BillingPeriod,int? NoticeDays,string RenewalType,string SlaRef,string EvidenceRef);
public sealed record EvidenceCreate(long PortfolioId,long BuildingId,string Kind,long ResourceId,
    string Filename,string MediaType,string Base64,string EvidenceRef);
public sealed record MeterIndexCreate(long PortfolioId,long MeterId,string ObservedOn,string IndexValue,bool ResetDocumented,string EvidenceRef);
/// <summary>v0.4.12 · A reading entered by mistake is taken out; nothing is lost, it moves to the annulled ones with who, when and why.</summary>
public sealed record MeterIndexAnnul(long PortfolioId,long IndexId,string Reason);
public sealed record BudgetCreate(long PortfolioId,long? BuildingId,int Year,string CostType,
    string? ServiceCode,string AmountChf,string EvidenceRef);
public sealed record BudgetApprove(long PortfolioId,long BudgetId,string EvidenceRef);
public sealed record BudgetWithdraw(long PortfolioId,long BudgetId,string Reason,string EvidenceRef);
public sealed record WorkTimeCreate(long PortfolioId,long OrderId,string PerformedOn,string Technician,int Minutes,string EvidenceRef);
public sealed record WorkMaterialCreate(long PortfolioId,long OrderId,string MaterialName,string Quantity,string Unit,string EvidenceRef);

public sealed class OperationsService
{
    private readonly SqliteStore db;
    public OperationsService(SqliteStore store) => db=store;
    private static string Req(string? s,string field,int len=240)=>DomainRules.Required(s,field,len);
    private static string D(string s,string name)
    {
        // v0.4.19: hours worked and an installation have already happened: not in the future (they accepted up to 30 years ahead)
        var d=DomainRules.Date(s,name,DomainRules.MayBeFuture(name));
        if(d.Year>2200)throw new ArgumentException($"Data troppo lontana: {DomainRules.FieldLabel(name)}.");
        return d.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    }
    private static string? OptionalDate(string? s,string name)=>string.IsNullOrWhiteSpace(s)?null:D(s,name);
    private static long L(object? o)=>Convert.ToInt64(o,CultureInfo.InvariantCulture);
    private static string Up(string? s,string name,params string[] allowed)
    {
        string value=Req(s,name,40);
        if(!allowed.Contains(value,StringComparer.Ordinal))throw new ArgumentException($"Valore non ammesso: {DomainRules.FieldLabel(name)}. Sceglierne uno dall'elenco.");
        return value;
    }
    private static void Record(SqliteConnection c,SqliteTransaction tx,Actor a,long pid,string kind,long id,string operation,string evidence)
    {
        SqliteStore.Execute(c,tx,"INSERT INTO fm_activity_log_v030(portfolio_id,resource_type,resource_id,actor_id,operation,evidence_ref) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",pid,kind,id,a.Id,operation,Req(evidence,"evidence_ref"));
    }
    private static long BuildingFor(SqliteConnection c,SqliteTransaction tx,string kind,long id,long pid)
    {
        string table=kind switch {"asset"=>"assets","contract"=>"fm_contracts","control"=>"fm_controls","meter"=>"fm_meters",_=>throw new ArgumentException("Risorsa sconosciuta")};
        AuthService.RequireResource(c,tx,kind,id,pid);
        var value=SqliteStore.Scalar(c,tx,$"SELECT building_id FROM {table} WHERE id=@p0",id);
        if(value is null)throw new KeyNotFoundException("Elemento non trovato in questo portafoglio: controllare il numero.");
        return L(value);
    }
    private static void VerifyAsset(SqliteConnection c,SqliteTransaction tx,Actor a,long pid,long bid,long? asset)
    {
        if(asset is null)return;
        if(BuildingFor(c,tx,"asset",asset.Value,pid)!=bid)throw new UnauthorizedAccessException("Il componente indicato appartiene a un altro edificio.");
    }
    /// <summary>
    /// v0.4.3: an assignee may be an external person written as free text (a technician, a company): that stays allowed.
    /// But when the text is the username of someone in this program, that person must be able to open the order:
    /// active, not read-only, with access to this portfolio. v0.4.4.3: the same rule applies when the order is created,
    /// otherwise a user of one portfolio could put a colleague's name on work the colleague is not allowed to see.
    /// </summary>
    private static string ResolveAssignee(SqliteConnection c,SqliteTransaction tx,string assignee,long portfolioId)
    {
        var known=SqliteStore.Row(c,tx,"""
            SELECT u.username,(u.disabled=0 AND u.role<>'ANALYST' AND (u.role='ADMIN' OR EXISTS(
                SELECT 1 FROM fm_user_portfolios p WHERE p.user_id=u.id AND p.portfolio_id=@p1))) AS can_work
            FROM fm_users u WHERE u.username=@p0 COLLATE NOCASE
            """,assignee.Trim(),portfolioId);
        if(known is null)return assignee;
        if(Convert.ToInt64(known["can_work"],CultureInfo.InvariantCulture)==0)
            throw new ArgumentException("Questo utente non può ricevere l'intervento: è disattivato, di sola lettura o senza accesso a questo portafoglio");
        return (string)known["username"]!;
    }
    public object CreateOrder(Actor actor,WorkOrderCreate r,string key,string payloadHash)
    {
        var title=Req(r.Title,"title",200);var evidence=Req(r.EvidenceRef,"evidence_ref");
        if((r.Description??"").Length>2000)throw new ArgumentException("Descrizione troppo lunga");
        var priority=Up(r.Priority,"priority","LOW","NORMAL","HIGH","URGENT");
        var kind=Up(r.OrderType,"order_type","PREVENTIVE","CORRECTIVE","INSPECTION");
        var due=OptionalDate(r.DueOn,"due_on");
        // Optional at creation: a username of the portfolio or a free-text external party. The order
        // still starts as DRAFT; the ASSIGNED transition keeps or replaces this value.
        var assignee=string.IsNullOrWhiteSpace(r.Assignee)?"":Req(r.Assignee,"assignee",160);
        if(key.Length<16||key.Length>96||payloadHash.Length!=64)throw new ArgumentException("Idempotency-Key richiesta");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true);
            if(assignee.Length>0)assignee=ResolveAssignee(c,tx,assignee,r.PortfolioId);
            var cached=SqliteStore.Row(c,tx,"SELECT request_hash,response_json FROM fm_idempotency WHERE actor_user_id=@p0 AND action='create-work-order' AND request_key=@p1",actor.Id,key);
            if(cached!=null)
            {
                if((string)cached["request_hash"]! !=payloadHash)throw new InvalidOperationException("Chiave idempotente usata per un'altra richiesta");
                return JsonSerializer.Deserialize<JsonElement>((string)cached["response_json"]!);
            }
            VerifyAsset(c,tx,actor,r.PortfolioId,r.BuildingId,r.AssetId);
            if(r.PlanId is long plan)
            {
                var planRow=SqliteStore.Row(c,tx,"SELECT asset_id,status,next_due_on FROM fm_maintenance_plans_v030 WHERE id=@p0 AND portfolio_id=@p1 AND building_id=@p2",plan,r.PortfolioId,r.BuildingId);
                if(planRow is null)throw new UnauthorizedAccessException("Il piano periodico indicato appartiene a un altro edificio o componente.");
                // v0.4.19: the real reason, instead of "another building" for a plan of this building that is only suspended or closed
                if((planRow["status"] as string)!="ACTIVE")
                    throw new InvalidOperationException((planRow["status"] as string)=="SUSPENDED"?"Il piano periodico è sospeso: riprenderlo prima di creare un intervento del piano."
                        :"Il piano periodico è chiuso: non si possono più creare interventi del piano.");
                if(planRow["asset_id"] is not null && L(planRow["asset_id"])!=r.AssetId)
                    throw new ArgumentException("Piano e ordine riferiti ad asset diversi");
                if((planRow["next_due_on"] as string)!=due)
                    throw new ArgumentException("Ordine periodico: scadenza diversa dall'occorrenza pianificata");
            }
            long id=SqliteStore.Execute(c,tx,"""
              INSERT INTO fm_work_orders_v030(portfolio_id,building_id,asset_id,maintenance_plan_id,title,description,priority,order_type,due_on,evidence_ref,created_by,assignee)
              VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11)
              """,r.PortfolioId,r.BuildingId,r.AssetId,r.PlanId,title,r.Description??"",priority,kind,due,evidence,actor.Id,assignee);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_work_order_events_v030(work_order_id,portfolio_id,from_status,to_status,note,evidence_ref,actor_id) VALUES(@p0,@p1,NULL,'DRAFT','Creazione ordine',@p2,@p3)",id,r.PortfolioId,evidence,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"work_order",id,"CREATE",evidence);
            var response=new {id,status="DRAFT"};
            SqliteStore.Execute(c,tx,"INSERT INTO fm_idempotency(actor_user_id,action,request_key,request_hash,response_json) VALUES(@p0,'create-work-order',@p1,@p2,@p3)",actor.Id,key,payloadHash,JsonSerializer.Serialize(response));
            return response;
        });
    }
    public object Transition(Actor actor,WorkOrderTransition r)
    {
        string next=Up(r.NewStatus,"status","OPEN","ASSIGNED","IN_PROGRESS","DONE","CLOSED","CANCELLED");
        var note=Req(r.Note,"note",1000);var evidence=Req(r.EvidenceRef,"evidence_ref");
        return db.Transaction<object>((c,tx)=>
        {
            // v0.4.4.3: permission first, so that "not found" is never an answer to someone outside the portfolio.
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var row=SqliteStore.Row(c,tx,"SELECT * FROM fm_work_orders_v030 WHERE id=@p0 AND portfolio_id=@p1",r.OrderId,r.PortfolioId)
                ?? throw new KeyNotFoundException("Intervento non trovato in questo portafoglio: controllare il numero.");
            long bid=L(row["building_id"]);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,bid,true);
            string previous=(string)row["status"]!;
            bool valid=(previous,next) switch
            {
                ("DRAFT","OPEN") or ("DRAFT","CANCELLED") or ("OPEN","ASSIGNED") or
                ("OPEN","IN_PROGRESS") or ("OPEN","CANCELLED") or
                ("ASSIGNED","IN_PROGRESS") or ("ASSIGNED","CANCELLED") or
                ("IN_PROGRESS","DONE") or ("DONE","CLOSED") => true,
                _=>false
            };
            if(!valid)throw new InvalidOperationException("Questo passaggio di stato non è possibile dallo stato attuale dell'intervento.");
            if(next=="CLOSED"&&L(row["created_by"])==actor.Id)
                throw new UnauthorizedAccessException("La chiusura va fatta da una persona diversa da chi ha creato l'intervento.");
            string assignee=next=="ASSIGNED"?Req(r.Assignee,"assignee",160):(string)row["assignee"]!;
            if(next=="ASSIGNED")assignee=ResolveAssignee(c,tx,assignee,r.PortfolioId);
            SqliteStore.Execute(c,tx,"UPDATE fm_work_orders_v030 SET status=@p0,assignee=@p1,closed_by=@p2,updated_at=CURRENT_TIMESTAMP WHERE id=@p3",next,assignee,next=="CLOSED"?(object?)actor.Id:null,r.OrderId);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_work_order_events_v030(work_order_id,portfolio_id,from_status,to_status,note,evidence_ref,actor_id) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",r.OrderId,r.PortfolioId,previous,next,note,evidence,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"work_order",r.OrderId,"STATE_"+next,evidence);
            return new {id=r.OrderId,previous,status=next};
        });
    }
    public object CreatePlan(Actor actor,MaintenancePlanCreate r)
    {
        string due=D(r.NextDueOn,"next_due_on");string ev=Req(r.EvidenceRef,"evidence_ref");
        if(r.IntervalMonths is <1 or >120)throw new ArgumentException("Intervallo non valido: da 1 a 120 mesi.");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true);
            VerifyAsset(c,tx,actor,r.PortfolioId,r.BuildingId,r.AssetId);
            long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_maintenance_plans_v030(portfolio_id,building_id,asset_id,title,interval_months,next_due_on,standard_ref,evidence_ref,created_by) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",r.PortfolioId,r.BuildingId,r.AssetId,Req(r.Title,"title",200),r.IntervalMonths,due,DomainRules.Optional(r.StandardRef,"standard_ref"),ev,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"maintenance_plan",id,"CREATE",ev);
            return new{id};
        });
    }
    public object UpdatePlan(Actor actor,PlanAction r)
    {
        var action=Up(r.Action,"action","ADVANCE","SUSPEND","RESUME","CLOSE");
        var evidence=Req(r.EvidenceRef,"evidence_ref");
        return db.Transaction<object>((c,tx)=>
        {
            // v0.4.4.3: permission first, so that "not found" is never an answer to someone outside the portfolio.
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var row=SqliteStore.Row(c,tx,"SELECT * FROM fm_maintenance_plans_v030 WHERE id=@p0 AND portfolio_id=@p1",r.PlanId,r.PortfolioId)
                ??throw new KeyNotFoundException("Piano periodico non trovato in questo portafoglio: controllare il numero.");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,L(row["building_id"]),true);
            string prior=(string)row["status"]!,next=prior;
            string oldDue=(string)row["next_due_on"]!,newDue=oldDue;
            if(action=="ADVANCE")
            {
                // v0.4.19: two reasons, each said as it is (there is no "verified" state of an intervention)
                if(prior!="ACTIVE")
                    throw new InvalidOperationException(prior=="SUSPENDED"?"Il piano periodico è sospeso: riprenderlo prima di farlo avanzare.":"Il piano periodico è chiuso: non avanza più.");
                if(r.WorkOrderId is not long id||!SqliteStore.Exists(c,tx,
                    "SELECT 1 FROM fm_work_orders_v030 WHERE id=@p0 AND maintenance_plan_id=@p1 AND portfolio_id=@p2 AND due_on=@p3 AND status='CLOSED'",id,r.PlanId,r.PortfolioId,oldDue))
                    throw new InvalidOperationException("Per far avanzare il piano serve un suo intervento chiuso con la scadenza attuale del piano.");
                var computedDue=DateOnly.ParseExact(oldDue,"yyyy-MM-dd",CultureInfo.InvariantCulture)
                    .AddMonths((int)L(row["interval_months"]));
                if(computedDue.Year>2200)throw new InvalidOperationException("Prossima scadenza oltre l'orizzonte supportato");
                newDue=computedDue.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_plan_events_v030 WHERE plan_id=@p0 AND work_order_id=@p1",r.PlanId,id))
                    throw new InvalidOperationException("Ordine già usato per avanzare il piano");
            }
            else
            {
                if(r.WorkOrderId is not null)throw new ArgumentException("Ordine richiesto soltanto per avanzamento");
                next=action switch{"SUSPEND" when prior=="ACTIVE"=>"SUSPENDED",
                    "RESUME" when prior=="SUSPENDED"=>"ACTIVE",
                    "CLOSE" when prior is "ACTIVE" or "SUSPENDED"=>"CLOSED",
                    _=>throw new InvalidOperationException("Questa azione non è possibile nello stato attuale del piano periodico.")};
            }
            SqliteStore.Execute(c,tx,"UPDATE fm_maintenance_plans_v030 SET next_due_on=@p0,status=@p1 WHERE id=@p2",newDue,next,r.PlanId);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_plan_events_v030(plan_id,portfolio_id,action,work_order_id,old_due_on,new_due_on,old_status,new_status,evidence_ref,actor_id) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)",r.PlanId,r.PortfolioId,action,r.WorkOrderId,oldDue,newDue,prior,next,evidence,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"maintenance_plan",r.PlanId,action,evidence);
            return new{id=r.PlanId,status=next,next_due_on=newDue};
        });
    }
    public object UpsertSpec(Actor actor,AssetSpecUpsert r)
    {
        string criticality=Up(r.Criticality,"criticality","UNASSESSED","LOW","MEDIUM","HIGH","CRITICAL");
        string ev=Req(r.EvidenceRef,"evidence_ref");
        string? installed=OptionalDate(r.InstalledOn,"installed_on"),warranty=OptionalDate(r.WarrantyUntil,"warranty_until");
        return db.Transaction<object>((c,tx)=>
        {
            long bid=BuildingFor(c,tx,"asset",r.AssetId,r.PortfolioId);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,bid,true);
            VerifyAsset(c,tx,actor,r.PortfolioId,bid,r.ParentAssetId);
            if(r.ParentAssetId==r.AssetId)throw new ArgumentException("Componente non può essere genitore di sé");
            var ancestor=r.ParentAssetId;
            var visited=new HashSet<long>();
            while(ancestor is long parent)
            {
                if(parent==r.AssetId || !visited.Add(parent) || visited.Count>64)
                    throw new InvalidOperationException("Un componente non può essere parte di sé stesso, nemmeno indirettamente.");
                VerifyAsset(c,tx,actor,r.PortfolioId,bid,parent);
                var link=SqliteStore.Scalar(c,tx,"SELECT parent_asset_id FROM fm_asset_specs_v030 WHERE asset_id=@p0 AND portfolio_id=@p1",parent,r.PortfolioId);
                ancestor=link is null?null:L(link);
            }
            var existing=SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_asset_specs_v030 WHERE asset_id=@p0",r.AssetId);
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_asset_specs_v030(asset_id,portfolio_id,manufacturer,model,serial_no,location,installed_on,warranty_until,criticality,parent_asset_id,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11)
                ON CONFLICT(asset_id) DO UPDATE SET manufacturer=excluded.manufacturer,model=excluded.model,serial_no=excluded.serial_no,location=excluded.location,
                 installed_on=excluded.installed_on,warranty_until=excluded.warranty_until,criticality=excluded.criticality,parent_asset_id=excluded.parent_asset_id,
                 evidence_ref=excluded.evidence_ref,created_by=excluded.created_by
                WHERE fm_asset_specs_v030.portfolio_id=excluded.portfolio_id
                """,r.AssetId,r.PortfolioId,DomainRules.Optional(r.Manufacturer,"manufacturer"),DomainRules.Optional(r.Model,"model"),DomainRules.Optional(r.SerialNo,"serial_no"),DomainRules.Optional(r.Location,"location"),installed,warranty,criticality,r.ParentAssetId,ev,actor.Id);
            var row=SqliteStore.Row(c,tx,"SELECT * FROM fm_asset_specs_v030 WHERE asset_id=@p0 AND portfolio_id=@p1",r.AssetId,r.PortfolioId)
                ??throw new UnauthorizedAccessException("Scheda asset assegnata ad altro portafoglio");
            SqliteStore.Execute(c,tx,"INSERT INTO fm_asset_spec_events_v030(asset_id,portfolio_id,snapshot_json,action,evidence_ref,actor_id) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",r.AssetId,r.PortfolioId,JsonSerializer.Serialize(row),existing?"REVISE":"CREATE",ev,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"asset_spec",r.AssetId,existing?"REVISE":"CREATE",ev);
            return new {asset_id=r.AssetId,status=existing?"REVISED":"CREATED"};
        });
    }
    public object CreateSupplier(Actor actor,SupplierCreate r)
        => db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            string ev=Req(r.EvidenceRef,"evidence_ref");
            long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_suppliers_v030(portfolio_id,name,identifier,contact,evidence_ref,created_by) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",r.PortfolioId,Req(r.Name,"name",180),DomainRules.Optional(r.Identifier,"identifier"),DomainRules.Optional(r.Contact,"contact"),ev,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"supplier",id,"CREATE",ev);
            return new{id};
        });
    public object SetContractTerms(Actor actor,ContractTermsCreate r)
    {
        string period=Up(r.BillingPeriod,"billing_period","UNSPECIFIED","MONTH","QUARTER","YEAR","ONE_TIME");
        string renewal=Up(r.RenewalType,"renewal_type","UNKNOWN","AUTOMATIC","MANUAL","NO_RENEWAL");
        if(r.NoticeDays is <0 or >3650)throw new ArgumentException("Giorni di preavviso non validi: da 0 a 3650.");
        long? amount=string.IsNullOrWhiteSpace(r.RecurringChf)?null:Money.Parse(r.RecurringChf).Rappen;
        return db.Transaction<object>((c,tx)=>
        {
            long bid=BuildingFor(c,tx,"contract",r.ContractId,r.PortfolioId);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,bid,true);
            if(r.SupplierId is long supplier)
            {
                var supplierName=SqliteStore.Scalar(c,tx,"SELECT name FROM fm_suppliers_v030 WHERE id=@p0 AND portfolio_id=@p1",supplier,r.PortfolioId) as string;
                if(supplierName is null)throw new UnauthorizedAccessException("Il fornitore indicato appartiene a un altro portafoglio.");
                var contractProvider=SqliteStore.Scalar(c,tx,"SELECT provider FROM fm_contracts WHERE id=@p0",r.ContractId) as string;
                if(contractProvider is null || CanonicalInvoice.Canonical(contractProvider)!=CanonicalInvoice.Canonical(supplierName))
                    throw new ArgumentException("Fornitore non corrisponde al contratto: richiede revisione documentata");
            }
            var ev=Req(r.EvidenceRef,"evidence_ref");
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_contract_terms_v030(contract_id,portfolio_id,supplier_id,recurring_amount_rappen,billing_period,notice_days,renewal_type,sla_ref,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
                ON CONFLICT(contract_id) DO UPDATE SET supplier_id=excluded.supplier_id,recurring_amount_rappen=excluded.recurring_amount_rappen,
                billing_period=excluded.billing_period,notice_days=excluded.notice_days,renewal_type=excluded.renewal_type,sla_ref=excluded.sla_ref,
                evidence_ref=excluded.evidence_ref,created_by=excluded.created_by WHERE fm_contract_terms_v030.portfolio_id=excluded.portfolio_id
                """,r.ContractId,r.PortfolioId,r.SupplierId,amount,period,r.NoticeDays,renewal,DomainRules.Optional(r.SlaRef,"sla_ref"),ev,actor.Id);
            var row=SqliteStore.Row(c,tx,"SELECT * FROM fm_contract_terms_v030 WHERE contract_id=@p0 AND portfolio_id=@p1",r.ContractId,r.PortfolioId)
                ??throw new UnauthorizedAccessException("Termini contrattuali non accessibili");
            SqliteStore.Execute(c,tx,"INSERT INTO fm_contract_term_events_v030(contract_id,portfolio_id,snapshot_json,actor_id,evidence_ref) VALUES(@p0,@p1,@p2,@p3,@p4)",r.ContractId,r.PortfolioId,JsonSerializer.Serialize(row),actor.Id,ev);
            Record(c,tx,actor,r.PortfolioId,"contract_terms",r.ContractId,"REVISE",ev);
            return new {contract_id=r.ContractId,recurring_rappen=amount};
        });
    }
    public object AddMeterIndex(Actor actor,MeterIndexCreate r)
    {
        var day=D(r.ObservedOn,"observed_on");
        // v0.4.12: a reading cannot be dated after today. One typed with the wrong year (2036 for 2026) used to be accepted
        // and then every real reading was refused as "inconsistent with the following one".
        if(string.CompareOrdinal(day,DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture))>0)
            throw new ArgumentException("La data della lettura non può essere futura.");
        if(!decimal.TryParse((r.IndexValue??"").Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var index)||index<0||index>9000000000000m||index*1000m!=decimal.Truncate(index*1000m))
            throw new ArgumentException("Indice contatore: massimo 3 decimali");
        long milli=checked((long)(index*1000m));
        return db.Transaction<object>((c,tx)=>
        {
            long bid=BuildingFor(c,tx,"meter",r.MeterId,r.PortfolioId);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,bid,true);
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_meter_indexes_v030 WHERE meter_id=@p0 AND observed_on=@p1",r.MeterId,day))
                throw new InvalidOperationException("Per questo giorno c'è già una lettura di questo contatore: per correggerla, annullarla e registrare quella giusta.");
            var previous=SqliteStore.Row(c,tx,"SELECT index_milli FROM fm_meter_indexes_v030 WHERE meter_id=@p0 AND observed_on<@p1 ORDER BY observed_on DESC LIMIT 1",r.MeterId,day);
            var following=SqliteStore.Row(c,tx,"SELECT index_milli,reset_documented,observed_on FROM fm_meter_indexes_v030 WHERE meter_id=@p0 AND observed_on>@p1 ORDER BY observed_on ASC LIMIT 1",r.MeterId,day);
            if(previous!=null && L(previous["index_milli"])>milli && !r.ResetDocumented)
                throw new InvalidOperationException("Indice inferiore: reset documentato necessario");
            if(following!=null && L(following["index_milli"])<milli && L(following["reset_documented"])==0)
            {
                var next=DateOnly.ParseExact((string)following["observed_on"]!,"yyyy-MM-dd",CultureInfo.InvariantCulture);
                throw new InvalidOperationException($"Il valore è più alto della lettura successiva, del {next:dd.MM.yyyy} ({(L(following["index_milli"])/1000m).ToString("0.###",CultureInfo.InvariantCulture)}): controllare il valore, oppure annullare quella lettura se è sbagliata.");
            }
            string ev=Req(r.EvidenceRef,"evidence_ref");
            // v0.4.19: the number of a reading is never used again. Without AUTOINCREMENT SQLite gives the number of the last
            // reading annulled to the next one, and the log could not tell them apart: the next number is past both tables.
            long id=NextMeterIndexId(c,tx);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_meter_indexes_v030(id,portfolio_id,meter_id,observed_on,index_milli,reset_documented,evidence_ref,recorded_by) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",id,r.PortfolioId,r.MeterId,day,milli,r.ResetDocumented?1:0,ev,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"meter_index",id,"CREATE",ev);
            return new{id,index_value=index.ToString(CultureInfo.InvariantCulture)};
        });
    }
    private static long NextMeterIndexId(SqliteConnection c,SqliteTransaction tx)
    {
        bool annulled=SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_meter_index_annulled_v0412'");
        return SqliteStore.Count(c,tx,"SELECT MAX(COALESCE((SELECT MAX(id) FROM fm_meter_indexes_v030),0)"
            +(annulled?",COALESCE((SELECT MAX(id) FROM fm_meter_index_annulled_v0412),0)":",0")+")")+1;
    }
    // v0.4.19: one line per annulment (annul_id), the reading's own number in id. The v0.4.12 table had the reading's number as its
    // key, so a number reused by SQLite could not be annulled twice (409); such a table is rebuilt once, at the first annulment.
    private const string AnnulledSchema="""
        CREATE TABLE IF NOT EXISTS fm_meter_index_annulled_v0412(
          annul_id INTEGER PRIMARY KEY AUTOINCREMENT,
          id INTEGER NOT NULL,
          portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
          meter_id INTEGER NOT NULL REFERENCES fm_meters(id),
          observed_on TEXT NOT NULL,index_milli INTEGER NOT NULL,reset_documented INTEGER NOT NULL,
          evidence_ref TEXT NOT NULL,recorded_by INTEGER NOT NULL REFERENCES fm_users(id),created_at TEXT NOT NULL,
          reason TEXT NOT NULL CHECK(length(trim(reason))>0 AND length(reason)<=300),
          annulled_by INTEGER NOT NULL REFERENCES fm_users(id),annulled_at_utc TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_fm_meter_index_annulled_v0412 ON fm_meter_index_annulled_v0412(meter_id,annulled_at_utc);
        """;
    /// <summary>
    /// v0.4.12 · Takes a reading out. The row moves to the annulled ones (who, when, why) and its date becomes free again,
    /// so that the right value can be entered. The readings around it stay consistent: a middle value between two others is removed.
    /// </summary>
    public object AnnulMeterIndex(Actor actor,MeterIndexAnnul r)
    {
        string reason=(r.Reason??"").Trim();
        if(reason.Length==0||reason.Length>300)throw new ArgumentException("Motivo dell'annullamento obbligatorio (al massimo 300 caratteri)");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var row=SqliteStore.Row(c,tx,"SELECT * FROM fm_meter_indexes_v030 WHERE id=@p0 AND portfolio_id=@p1",r.IndexId,r.PortfolioId);
            if(row is null)
            {
                // v0.4.19: a reading annulled already is said as such (it answered "not accessible in this portfolio")
                bool gone=SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_meter_index_annulled_v0412'")
                    &&SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_meter_index_annulled_v0412 WHERE id=@p0 AND portfolio_id=@p1",r.IndexId,r.PortfolioId);
                if(gone)throw new InvalidOperationException("Questa lettura è già stata annullata.");
                throw new UnauthorizedAccessException("Lettura non accessibile in questo portafoglio");
            }
            long meter=L(row["meter_id"]);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,BuildingFor(c,tx,"meter",meter,r.PortfolioId),true);
            EnsureAnnulledTable(c,tx);
            string now=DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture);
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_meter_index_annulled_v0412(id,portfolio_id,meter_id,observed_on,index_milli,reset_documented,evidence_ref,recorded_by,created_at,reason,annulled_by,annulled_at_utc)
                SELECT id,portfolio_id,meter_id,observed_on,index_milli,reset_documented,evidence_ref,recorded_by,created_at,@p1,@p2,@p3 FROM fm_meter_indexes_v030 WHERE id=@p0
                """,r.IndexId,reason,actor.Id,now);
            SqliteStore.Execute(c,tx,"DELETE FROM fm_meter_indexes_v030 WHERE id=@p0",r.IndexId);
            Record(c,tx,actor,r.PortfolioId,"meter_index",r.IndexId,"ANNUL",reason);
            return new{id=r.IndexId,meter_id=meter,observed_on=(string)row["observed_on"]!,status="ANNULLED"};
        });
    }
    private static void EnsureAnnulledTable(SqliteConnection c,SqliteTransaction tx)
    {
        bool old=SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_meter_index_annulled_v0412'")
            &&!SqliteStore.Exists(c,tx,"SELECT 1 FROM pragma_table_info('fm_meter_index_annulled_v0412') WHERE name='annul_id'");
        void Run(string sql){using var cmd=c.CreateCommand();cmd.Transaction=tx;cmd.CommandText=sql;cmd.ExecuteNonQuery();}
        if(old)Run("DROP INDEX IF EXISTS ix_fm_meter_index_annulled_v0412;ALTER TABLE fm_meter_index_annulled_v0412 RENAME TO fm_meter_index_annulled_v0412_before0419;");
        Run(AnnulledSchema);
        if(!old)return;
        Run("""
            INSERT INTO fm_meter_index_annulled_v0412(id,portfolio_id,meter_id,observed_on,index_milli,reset_documented,evidence_ref,recorded_by,created_at,reason,annulled_by,annulled_at_utc)
            SELECT id,portfolio_id,meter_id,observed_on,index_milli,reset_documented,evidence_ref,recorded_by,created_at,reason,annulled_by,annulled_at_utc FROM fm_meter_index_annulled_v0412_before0419 ORDER BY id;
            DROP TABLE fm_meter_index_annulled_v0412_before0419;
            """);
    }
    /// <summary>v0.4.12 · The meters of a building with their readings, the newest first, and the annulled ones apart. Reads only.</summary>
    public object MeterReadings(Actor actor,long pid,long building)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequireBuilding(c,tx,actor,pid,building);
        string today=DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        static string Value(object? milli)=>(L(milli)/1000m).ToString("0.###",CultureInfo.InvariantCulture);
        bool hasAnnulled=SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_meter_index_annulled_v0412'");
        var meters=SqliteStore.Rows(c,tx,"""
            SELECT m.id,m.meter_code,m.vector,m.unit FROM fm_meters m
            WHERE m.building_id=@p0 AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='meter' AND s.resource_id=m.id AND s.portfolio_id=@p1) ORDER BY m.meter_code LIMIT 200
            """,building,pid).Select(m=>
        {
            long id=L(m["id"]);
            var readings=SqliteStore.Rows(c,tx,"""
                SELECT i.id,i.observed_on,i.index_milli,i.reset_documented,i.evidence_ref,u.username FROM fm_meter_indexes_v030 i JOIN fm_users u ON u.id=i.recorded_by
                WHERE i.meter_id=@p0 AND i.portfolio_id=@p1 ORDER BY i.observed_on DESC LIMIT 24
                """,id,pid).Select(i=>new{id=L(i["id"]),observed_on=(string)i["observed_on"]!,value=Value(i["index_milli"]),reset_documented=L(i["reset_documented"])==1,
                    evidence_ref=(string)i["evidence_ref"]!,recorded_by=(string)i["username"]!,
                    // a reading already stored with a date after today (entered before this version): it blocks the meter until it is annulled
                    in_future=string.CompareOrdinal((string)i["observed_on"]!,today)>0}).ToList();
            var annulled=!hasAnnulled?new():SqliteStore.Rows(c,tx,"""
                SELECT a.id,a.observed_on,a.index_milli,a.reason,a.annulled_at_utc,u.username FROM fm_meter_index_annulled_v0412 a JOIN fm_users u ON u.id=a.annulled_by
                WHERE a.meter_id=@p0 AND a.portfolio_id=@p1 ORDER BY a.annulled_at_utc DESC,a.rowid DESC LIMIT 24
                """,id,pid).Select(a=>(object)new{id=L(a["id"]),observed_on=(string)a["observed_on"]!,value=Value(a["index_milli"]),reason=(string)a["reason"]!,
                    annulled_by=(string)a["username"]!,annulled_at_utc=(string)a["annulled_at_utc"]!}).ToList();
            long total=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_meter_indexes_v030 WHERE meter_id=@p0 AND portfolio_id=@p1",id,pid);
            return new{id,meter_code=(string)m["meter_code"]!,vector=(string)m["vector"]!,unit=(string)m["unit"]!,readings,reading_total=total,annulled,blocked=readings.Any(x=>x.in_future)};
        }).ToList();
        return new{portfolio_id=pid,building_id=building,as_of=today,can_edit=actor.Role!="ANALYST",meters};
    }
    public object CreateBudget(Actor actor,BudgetCreate r)
    {
        int year=DomainRules.Year(r.Year,true);string kind=Up(r.CostType,"cost_type","OPEX","CAPEX");
        var amount=Money.Parse(r.AmountChf).Rappen;
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            if(r.BuildingId is long bid){AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,bid,true);AuthService.RequireMemberInYear(c,tx,r.PortfolioId,bid,year);}
            if(!string.IsNullOrWhiteSpace(r.ServiceCode)&&!SqliteStore.Exists(c,tx,"SELECT 1 FROM services WHERE code=@p0",r.ServiceCode))
                throw new ArgumentException("Codice prestazione sconosciuto");
            string ev=Req(r.EvidenceRef,"evidence_ref");
            long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_budget_lines_v030(portfolio_id,building_id,fiscal_year,cost_type,service_code,amount_rappen,evidence_ref,created_by) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",r.PortfolioId,r.BuildingId,year,kind,string.IsNullOrWhiteSpace(r.ServiceCode)?null:r.ServiceCode,amount,ev,actor.Id);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_budget_events_v030(budget_id,portfolio_id,action,actor_id,evidence_ref) VALUES(@p0,@p1,'DRAFT_CREATE',@p2,@p3)",id,r.PortfolioId,actor.Id,ev);
            Record(c,tx,actor,r.PortfolioId,"budget",id,"DRAFT_CREATE",ev);
            return new{id,status="DRAFT",amount_chf=amount/100m};
        });
    }
    public object ApproveBudget(Actor actor,BudgetApprove r)
        => db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var budget=SqliteStore.Row(c,tx,"SELECT created_by,status FROM fm_budget_lines_v030 WHERE id=@p0 AND portfolio_id=@p1 AND NOT EXISTS(SELECT 1 FROM fm_budget_events_v030 w WHERE w.budget_id=fm_budget_lines_v030.id AND w.action='WITHDRAW')",r.BudgetId,r.PortfolioId)
                ??throw new KeyNotFoundException("Budget non trovato in questo portafoglio, oppure già ritirato.");
            if((budget["status"] as string)!="DRAFT"||L(budget["created_by"])==actor.Id)
                throw new UnauthorizedAccessException("Budget non approvabile dallo stesso autore o già approvato");
            var ev=Req(r.EvidenceRef,"evidence_ref");
            SqliteStore.Execute(c,tx,"UPDATE fm_budget_lines_v030 SET status='APPROVED',approved_by=@p0,approved_at=CURRENT_TIMESTAMP WHERE id=@p1 AND status='DRAFT'",actor.Id,r.BudgetId);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_budget_events_v030(budget_id,portfolio_id,action,actor_id,evidence_ref) VALUES(@p0,@p1,'APPROVE',@p2,@p3)",r.BudgetId,r.PortfolioId,actor.Id,ev);
            Record(c,tx,actor,r.PortfolioId,"budget",r.BudgetId,"APPROVE",ev);
            return new{id=r.BudgetId,status="APPROVED"};
        });
    /// <summary>v0.3.16: a budget line is never edited or deleted. A wrong one is withdrawn with an append-only event and
    /// stops counting everywhere. A draft can be withdrawn by any editor; an approved line only by someone other than its author.</summary>
    public object WithdrawBudget(Actor actor,BudgetWithdraw r)
        => db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var budget=SqliteStore.Row(c,tx,"SELECT created_by,status FROM fm_budget_lines_v030 WHERE id=@p0 AND portfolio_id=@p1",r.BudgetId,r.PortfolioId)
                ??throw new KeyNotFoundException("Budget non trovato in questo portafoglio: controllare il numero.");
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_budget_events_v030 WHERE budget_id=@p0 AND action='WITHDRAW'",r.BudgetId))
                throw new InvalidOperationException("Budget già ritirato");
            if((budget["status"] as string)=="APPROVED"&&L(budget["created_by"])==actor.Id)
                throw new UnauthorizedAccessException("Un budget approvato può essere ritirato solo da una persona diversa dall'autore");
            string reason=Req(r.Reason,"reason");string ev=Req(r.EvidenceRef,"evidence_ref");
            if(reason.Length>300)throw new ArgumentException("Motivo troppo lungo");
            string note=ev+" · "+reason;
            SqliteStore.Execute(c,tx,"INSERT INTO fm_budget_events_v030(budget_id,portfolio_id,action,actor_id,evidence_ref) VALUES(@p0,@p1,'WITHDRAW',@p2,@p3)",r.BudgetId,r.PortfolioId,actor.Id,note);
            Record(c,tx,actor,r.PortfolioId,"budget",r.BudgetId,"WITHDRAW",note);
            return new{id=r.BudgetId,status="WITHDRAWN"};
        });
    public object UploadEvidence(Actor actor,EvidenceCreate r)
    {
        var kind=Up(r.Kind,"kind","asset","contract","control","invoice","work_order");
        var ev=Req(r.EvidenceRef,"evidence_ref");
        string filename=Req(r.Filename,"filename",120);
        if(filename.Contains('/')||filename.Contains('\\')||filename.Contains('"')||filename.Any(char.IsControl))throw new ArgumentException("Nome file non valido");
        byte[] data;
        try {data=Convert.FromBase64String(r.Base64??"");} catch(FormatException){throw new ArgumentException("Base64 non valido");}
        if(data.Length<8)throw new ArgumentException("L'allegato è vuoto o troppo piccolo per essere un documento: scegliere di nuovo il file.");
        if(data.Length>524288)throw new ArgumentException("L'allegato è troppo grande: al massimo 512 KiB.");
        string media=r.MediaType switch
        {
            "application/pdf" when data.AsSpan().StartsWith("%PDF-"u8)=>"application/pdf",
            "image/png" when data.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})=>"image/png",
            "image/jpeg" when data[0]==255&&data[1]==216&&data[^2]==255&&data[^1]==217=>"image/jpeg",
            _=>throw new ArgumentException("Tipo file non riconosciuto o firma non valida")
        };
        string hash=Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true);
            if(kind=="work_order")
            {
                if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_work_orders_v030 WHERE id=@p0 AND portfolio_id=@p1 AND building_id=@p2",r.ResourceId,r.PortfolioId,r.BuildingId))
                    throw new UnauthorizedAccessException("L'intervento indicato appartiene a un altro edificio o portafoglio.");
            }
            else if(kind=="invoice")
            {
                AuthService.RequireResource(c,tx,"document",r.ResourceId,r.PortfolioId);
                if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id WHERE l.document_id=@p0 AND a.building_id=@p1",r.ResourceId,r.BuildingId))
                    throw new UnauthorizedAccessException("Fattura non allocata a questo edificio");
            }
            else if(BuildingFor(c,tx,kind,r.ResourceId,r.PortfolioId)!=r.BuildingId)
                throw new UnauthorizedAccessException("Risorsa collegata a un altro edificio");
            long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_private_evidence_v030(portfolio_id,building_id,resource_kind,resource_id,filename,media_type,sha256,byte_length,blob,evidence_ref,uploaded_by) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10)",r.PortfolioId,r.BuildingId,kind,r.ResourceId,filename,media,hash,data.Length,data,ev,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"evidence",id,"UPLOAD",ev);
            return new{id,sha256=hash,bytes=data.Length};
        });
    }
    public (byte[] Bytes,string Media,string FileName) DownloadEvidence(Actor actor,long pid,long id)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        var row=SqliteStore.Row(c,tx,"SELECT * FROM fm_private_evidence_v030 WHERE id=@p0 AND portfolio_id=@p1",id,pid)
            ??throw new KeyNotFoundException("Allegato non trovato.");
        AuthService.RequireBuilding(c,tx,actor,pid,L(row["building_id"]));
        byte[] bytes=(byte[])row["blob"]!;
        if(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()!=(string)row["sha256"]!)
            throw new DataIntegrityException("ATTACHMENT_CHECKSUM","L'allegato è danneggiato nella banca dati: il controllo di integrità non corrisponde. Non è un problema di internet. Ripristinare l'ultima copia di sicurezza e avvisare chi gestisce il programma.");
        return(bytes,(string)row["media_type"]!,(string)row["filename"]!);
    }
    private static void RequireExecutable(SqliteConnection c,SqliteTransaction tx,Actor actor,long pid,long orderId)
    {
        AuthService.RequirePortfolio(c,tx,actor,pid,true); // v0.4.4.3: permission before "not found"
        var row=SqliteStore.Row(c,tx,"SELECT building_id,status FROM fm_work_orders_v030 WHERE id=@p0 AND portfolio_id=@p1",orderId,pid)
            ??throw new KeyNotFoundException("Intervento non trovato in questo portafoglio: controllare il numero.");
        AuthService.RequireBuilding(c,tx,actor,pid,L(row["building_id"]),true);
        if(row["status"] is not ("ASSIGNED" or "IN_PROGRESS" or "DONE"))
            throw new InvalidOperationException("Ore e materiale si registrano da quando l'intervento è assegnato fino a quando è eseguito."); // v0.4.19: the real rule
    }
    public object RecordTime(Actor actor,WorkTimeCreate r)
    {
        string day=D(r.PerformedOn,"performed_on");
        if(r.Minutes is <1 or >1440)throw new ArgumentException("Minuti non validi: da 1 a 1440 (un giorno).");
        string tech=Req(r.Technician,"technician",160),ev=Req(r.EvidenceRef,"evidence_ref");
        return db.Transaction<object>((c,tx)=>
        {
            RequireExecutable(c,tx,actor,r.PortfolioId,r.OrderId);
            long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_work_time_v030(work_order_id,portfolio_id,performed_on,technician,minutes,evidence_ref,actor_id) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",r.OrderId,r.PortfolioId,day,tech,r.Minutes,ev,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"work_time",id,"CREATE",ev);
            return new {id,minutes=r.Minutes,no_financial_value=true};
        });
    }
    public object RecordMaterial(Actor actor,WorkMaterialCreate r)
    {
        string unit=Up(r.Unit,"unit","pcs","m","m2","m3","L","kg");
        if(!decimal.TryParse((r.Quantity??"").Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out decimal q)||q<=0||q>1000000000m||q*1000m!=decimal.Truncate(q*1000m))
            throw new ArgumentException("Quantità materiale non valida");
        string name=Req(r.MaterialName,"material_name",180),ev=Req(r.EvidenceRef,"evidence_ref");
        return db.Transaction<object>((c,tx)=>
        {
            RequireExecutable(c,tx,actor,r.PortfolioId,r.OrderId);
            long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_work_material_v030(work_order_id,portfolio_id,material_name,quantity_milli,unit,evidence_ref,actor_id) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",r.OrderId,r.PortfolioId,name,(long)(q*1000m),unit,ev,actor.Id);
            Record(c,tx,actor,r.PortfolioId,"work_material",id,"CREATE",ev);
            return new {id,quantity=q,no_financial_value=true};
        });
    }
    public object BuildingOperations(Actor actor,long pid,long bid,int year,int page=1)
    {
        DomainRules.Year(year);
        if(page<1||page>10000)throw new ArgumentException("Numero di pagina non valido: da 1 a 10000.");
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequireBuilding(c,tx,actor,pid,bid);
        var orders=SqliteStore.Rows(c,tx,"""
            SELECT o.id,o.title,o.priority,o.order_type,o.status,o.due_on,o.assignee,o.created_at,
              (SELECT COALESCE(SUM(minutes),0) FROM fm_work_time_v030 WHERE work_order_id=o.id) AS recorded_minutes,
              (SELECT COUNT(*) FROM fm_work_material_v030 WHERE work_order_id=o.id) AS materials_recorded
            FROM fm_work_orders_v030 o WHERE portfolio_id=@p0 AND building_id=@p1 ORDER BY id DESC LIMIT 50 OFFSET @p2
            """,pid,bid,(page-1)*50);
        long count=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_work_orders_v030 WHERE portfolio_id=@p0 AND building_id=@p1",pid,bid);
        var plans=SqliteStore.Rows(c,tx,"SELECT id,title,interval_months,next_due_on,status FROM fm_maintenance_plans_v030 WHERE portfolio_id=@p0 AND building_id=@p1 ORDER BY next_due_on LIMIT 100",pid,bid);
        var specs=SqliteStore.Rows(c,tx,"SELECT t.* FROM fm_asset_specs_v030 t JOIN assets a ON a.id=t.asset_id WHERE t.portfolio_id=@p0 AND a.building_id=@p1 ORDER BY t.asset_id LIMIT 100",pid,bid);
        var budgets=SqliteStore.Rows(c,tx,"SELECT id,fiscal_year,cost_type,service_code,amount_rappen,status FROM fm_budget_lines_v030 WHERE portfolio_id=@p0 AND building_id=@p1 AND fiscal_year=@p2 AND NOT EXISTS(SELECT 1 FROM fm_budget_events_v030 w WHERE w.budget_id=fm_budget_lines_v030.id AND w.action='WITHDRAW') ORDER BY id DESC",pid,bid,year);
        var contracts=SqliteStore.Rows(c,tx,"SELECT c.id,c.provider,c.contract_ref,c.valid_to,t.recurring_amount_rappen,t.billing_period,t.renewal_type,t.notice_days FROM fm_contracts c LEFT JOIN fm_contract_terms_v030 t ON t.contract_id=c.id AND t.portfolio_id=@p0 WHERE c.building_id=@p1 AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='contract' AND s.resource_id=c.id AND s.portfolio_id=@p0) LIMIT 100",pid,bid);
        var evidences=SqliteStore.Rows(c,tx,"SELECT id,filename,resource_kind,resource_id,sha256,byte_length FROM fm_private_evidence_v030 WHERE portfolio_id=@p0 AND building_id=@p1 ORDER BY id DESC LIMIT 100",pid,bid);
        long planTotal=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_maintenance_plans_v030 WHERE portfolio_id=@p0 AND building_id=@p1",pid,bid);
        long specTotal=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_asset_specs_v030 t JOIN assets a ON a.id=t.asset_id WHERE t.portfolio_id=@p0 AND a.building_id=@p1",pid,bid);
        long contractTotal=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_contracts x WHERE x.building_id=@p0 AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='contract' AND s.resource_id=x.id AND s.portfolio_id=@p1)",bid,pid);
        long evidenceTotal=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_private_evidence_v030 WHERE portfolio_id=@p0 AND building_id=@p1",pid,bid);
        return new {portfolio_id=pid,building_id=bid,year,orders,order_total=count,page,page_size=50,has_more=page*50<count,
            plans,plans_total=planTotal,plans_truncated=planTotal>plans.Count,
            asset_specs=specs,asset_specs_total=specTotal,asset_specs_truncated=specTotal>specs.Count,
            budgets,contracts,contracts_total=contractTotal,contracts_truncated=contractTotal>contracts.Count,
            evidences,evidences_total=evidenceTotal,evidences_truncated=evidenceTotal>evidences.Count,
            provenance="Dati gestionali documentati; budget non equivale a consuntivo"};
    }
    /// <summary>
    /// v0.4.16 · What the forms of the building sheet let the person choose from, so that no internal number has to be typed:
    /// interventions, periodic plans, components, controls, contracts and invoices of the building, the suppliers of the
    /// portfolio and the budgets that wait for approval. Read only; each list holds at most 300 lines, the newest first.
    /// </summary>
    public object Choices(Actor actor,long pid,long bid)
    {
        const int top=300;
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequireBuilding(c,tx,actor,pid,bid);
        var truncated=new List<string>();
        List<Dictionary<string,object?>> Q(string name,string sql,params object[] args)
        {
            var rows=SqliteStore.Rows(c,tx,sql+" LIMIT "+(top+1),args);
            if(rows.Count>top){rows.RemoveAt(top);truncated.Add(name);}
            return rows;
        }
        const string scope="EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='{0}' AND s.resource_id=x.id AND s.portfolio_id=@p0)";
        var orders=Q("orders","SELECT id,title,status,due_on,maintenance_plan_id AS plan_id FROM fm_work_orders_v030 WHERE portfolio_id=@p0 AND building_id=@p1 ORDER BY id DESC",pid,bid);
        var plans=Q("plans","SELECT id,title,status,next_due_on FROM fm_maintenance_plans_v030 WHERE portfolio_id=@p0 AND building_id=@p1 ORDER BY CASE status WHEN 'ACTIVE' THEN 0 ELSE 1 END,next_due_on,id",pid,bid);
        var assets=Q("assets","SELECT x.id,x.name FROM assets x WHERE x.building_id=@p1 AND "+string.Format(CultureInfo.InvariantCulture,scope,"asset")+" ORDER BY x.name COLLATE NOCASE,x.id",pid,bid);
        var controls=Q("controls","SELECT x.id,x.title,x.due_on FROM fm_controls x WHERE x.building_id=@p1 AND "+string.Format(CultureInfo.InvariantCulture,scope,"control")+" ORDER BY x.id DESC",pid,bid);
        var contracts=Q("contracts","SELECT x.id,x.provider,x.contract_ref FROM fm_contracts x WHERE x.building_id=@p1 AND "+string.Format(CultureInfo.InvariantCulture,scope,"contract")+" ORDER BY x.provider COLLATE NOCASE,x.id",pid,bid);
        var suppliers=Q("suppliers","SELECT id,name,identifier FROM fm_suppliers_v030 WHERE portfolio_id=@p0 ORDER BY name COLLATE NOCASE,id",pid);
        var invoices=Q("invoices","""
            SELECT d.id,d.supplier,d.document_ref,d.document_type,d.document_date,d.gross_rappen,d.verification_status,CASE WHEN s.created_by=@p2 THEN 1 ELSE 0 END AS own
            FROM fm_documents d JOIN fm_resource_scopes s ON s.resource_type='document' AND s.resource_id=d.id AND s.portfolio_id=@p0
            WHERE EXISTS(SELECT 1 FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id WHERE l.document_id=d.id AND a.building_id=@p1)
            ORDER BY CASE d.verification_status WHEN 'PENDING' THEN 0 ELSE 1 END,d.document_date DESC,d.id DESC
            """,pid,bid,actor.Id);
        var budgets=Q("budgets","""
            SELECT x.id,x.fiscal_year,x.cost_type,x.amount_rappen,x.building_id,CASE WHEN x.created_by=@p2 THEN 1 ELSE 0 END AS own
            FROM fm_budget_lines_v030 x WHERE x.portfolio_id=@p0 AND (x.building_id=@p1 OR x.building_id IS NULL) AND x.status='DRAFT'
              AND NOT EXISTS(SELECT 1 FROM fm_budget_events_v030 w WHERE w.budget_id=x.id AND w.action='WITHDRAW')
            ORDER BY x.fiscal_year DESC,x.id DESC
            """,pid,bid,actor.Id);
        return new{portfolio_id=pid,building_id=bid,limit=top,truncated,orders,plans,assets,controls,contracts,suppliers,invoices,budgets};
    }
    public object ServiceCodes(Actor actor)
    {
        using var c=db.Read();
        return SqliteStore.Rows(c,null,"SELECT code,name FROM services ORDER BY code");
    }
    public object DailyQueue(Actor actor,long pid,string asOf)
    {
        string today=D(asOf,"as_of");
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        var openOrders=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_work_orders_v030 WHERE portfolio_id=@p0 AND status NOT IN ('CLOSED','CANCELLED')",pid);
        var overdue=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_work_orders_v030 WHERE portfolio_id=@p0 AND status NOT IN ('CLOSED','CANCELLED','DONE') AND due_on<@p1",pid,today);
        var plansDue=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_maintenance_plans_v030 WHERE portfolio_id=@p0 AND status='ACTIVE' AND next_due_on<@p1",pid,today);
        // v0.4.13: the same rule as the contract list and "Oggi" (tacit renewals and decisions included); it was "first end date within 60 days"
        var contractsDue=ContractService.AlertCount(c,tx,pid,DateOnly.ParseExact(today,"yyyy-MM-dd",CultureInfo.InvariantCulture));
        var drafts=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_budget_lines_v030 WHERE portfolio_id=@p0 AND status='DRAFT' AND NOT EXISTS(SELECT 1 FROM fm_budget_events_v030 w WHERE w.budget_id=fm_budget_lines_v030.id AND w.action='WITHDRAW')",pid);
        return new {portfolio_id=pid,as_of=today,work_orders_open=openOrders,work_orders_overdue=overdue,maintenance_plans_due=plansDue,contract_terms_90d=contractsDue,budgets_awaiting_approval=drafts,warning="Coda operativa, non attestazione di conformità normativa"};
    }

    internal static string[] NextStates(string status)=>status switch
    {
        "DRAFT"=>new[]{"OPEN","CANCELLED"},
        "OPEN"=>new[]{"ASSIGNED","IN_PROGRESS","CANCELLED"},
        "ASSIGNED"=>new[]{"IN_PROGRESS","CANCELLED"},
        "IN_PROGRESS"=>new[]{"DONE"},
        "DONE"=>new[]{"CLOSED"},
        _=>Array.Empty<string>()
    };
    internal static bool FourEyesBlocksClose(string status,long createdBy,long actorId)
        =>status=="CLOSED" ? false : status=="DONE" && createdBy==actorId;
    private static string LikePattern(string q)
        =>"%"+q.Replace("!","!!",StringComparison.Ordinal).Replace("%","!%",StringComparison.Ordinal).Replace("_","!_",StringComparison.Ordinal)+"%";
    private static object? Person(object? id,object? username,object? display=null)
        =>id is null or DBNull ? null : new {id=L(id),username=username as string ?? "",
            display_name=display is string s && !string.IsNullOrWhiteSpace(s)?s.Trim():null};
    private static string Today()=>DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static void BoundPage(ref int page,ref int pageSize)
    {
        if(page<1||page>10000)throw new ArgumentException("Numero di pagina non valido: da 1 a 10000.");
        if(pageSize<1||pageSize>100)throw new ArgumentException("Righe per pagina non valide: da 1 a 100.");
    }
    public object ListOrders(Actor actor,long pid,string? status,string? priority,long? building,string? q,bool? overdue,int page,int pageSize,string? sort,string? dir,
        string? mine=null,string? dueFrom=null,string? dueTo=null)
    {
        string? scope=string.IsNullOrWhiteSpace(mine)?null:mine.Trim().ToLowerInvariant();
        if(scope is not (null or "created" or "assigned"))throw new ArgumentException("Filtro «i miei interventi» non valido.");
        string? from0=OptionalDate(dueFrom,"due_from"),to0=OptionalDate(dueTo,"due_to");
        BoundPage(ref page,ref pageSize);
        var statuses=ParseList(status,"status","DRAFT","OPEN","ASSIGNED","IN_PROGRESS","DONE","CLOSED","CANCELLED");
        string? prio=string.IsNullOrWhiteSpace(priority)?null:Up(priority,"priority","LOW","NORMAL","HIGH","URGENT");
        string today=Today();
        string orderBy=SortClause(sort,dir);
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        if(building is long bid) AuthService.RequireBuilding(c,tx,actor,pid,bid);
        var args=new List<object?>{pid,today};
        var where=new List<string>{"o.portfolio_id=@p0",
            "EXISTS(SELECT 1 FROM portfolio_buildings pb WHERE pb.portfolio_id=o.portfolio_id AND pb.building_id=o.building_id AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1))"};
        if(statuses.Count>0)
        {
            var ph=new List<string>();
            foreach(var s in statuses){ph.Add("@p"+args.Count);args.Add(s);}
            where.Add("o.status IN ("+string.Join(",",ph)+")");
        }
        if(prio is not null){where.Add("o.priority=@p"+args.Count);args.Add(prio);}
        if(building is long bfilter){where.Add("o.building_id=@p"+args.Count);args.Add(bfilter);}
        if(overdue==true)where.Add("o.due_on IS NOT NULL AND o.due_on<@p1 AND o.status NOT IN ('CLOSED','CANCELLED','DONE')");
        if(scope=="created"){where.Add("o.created_by=@p"+args.Count);args.Add(actor.Id);}
        if(scope=="assigned"){where.Add("o.assignee=@p"+args.Count+" COLLATE NOCASE");args.Add(actor.Username);}
        if(from0 is not null){where.Add("o.due_on>=@p"+args.Count);args.Add(from0);}
        if(to0 is not null){where.Add("o.due_on<=@p"+args.Count);args.Add(to0);}
        if(!string.IsNullOrWhiteSpace(q))
        {
            string term=q.Trim();
            if(term.Length>80)throw new ArgumentException("q troppo lungo");
            var like=LikePattern(term);
            int i=args.Count;
            args.Add(like);
            string idMatch="0";
            var digits=term.StartsWith("OL-",StringComparison.OrdinalIgnoreCase)?term[3..]:term;
            if(long.TryParse(digits,NumberStyles.None,CultureInfo.InvariantCulture,out long oid) && oid>0)
            {idMatch="o.id=@p"+(i+1);args.Add(oid);}
            where.Add($"(o.title LIKE @p{i} ESCAPE '!' OR o.assignee LIKE @p{i} ESCAPE '!' OR u.username LIKE @p{i} ESCAPE '!' OR IFNULL(u.display_name,'') LIKE @p{i} ESCAPE '!' OR {idMatch})");
        }
        string whereSql=string.Join(" AND ",where);
        string from="""
            FROM fm_work_orders_v030 o
            JOIN buildings b ON b.id=o.building_id
            JOIN fm_users u ON u.id=o.created_by
            """;
        long total=SqliteStore.Count(c,tx,"SELECT COUNT(*) "+from+" WHERE "+whereSql,args.ToArray());
        args.Add(pageSize);args.Add((page-1)*pageSize);
        var rows=SqliteStore.Rows(c,tx,"""
            SELECT o.id,o.title,o.priority,o.order_type,o.status,o.due_on,o.assignee,o.created_at,
              o.building_id,o.created_by,u.username AS created_by_username,u.display_name AS created_by_display_name,
              b.name AS building_name,b.municipality AS building_municipality,b.egid AS building_egid,
              (SELECT COALESCE(SUM(minutes),0) FROM fm_work_time_v030 WHERE work_order_id=o.id) AS recorded_minutes,
              (SELECT COUNT(*) FROM fm_work_material_v030 WHERE work_order_id=o.id) AS materials_recorded
            """+"\n"+from+" WHERE "+whereSql+" ORDER BY "+orderBy+" LIMIT @p"+(args.Count-2)+" OFFSET @p"+(args.Count-1),args.ToArray());
        var orders=rows.Select(r=>MapOrder(r,actor.Id,includeDescription:false)).ToList();
        return new{portfolio_id=pid,page,page_size=pageSize,order_total=total,has_more=page*(long)pageSize<total,orders,
            filters=new{status,priority,building,q,overdue,mine=scope,due_from=from0,due_to=to0}};
    }

    private const string CurrentMember="EXISTS(SELECT 1 FROM portfolio_buildings pb WHERE pb.portfolio_id=o.portfolio_id AND pb.building_id=o.building_id AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1))";

    /// <summary>v0.4.20 · The state of a building on the Costi page (OVER, NEAR, OK, NOBUDGET). One rule for the board and for the map; the page
    /// has the same one in <c>costState</c> of <c>costs-model.ts</c> (a contract check keeps the two equal). "Near the limit" is 85% of the
    /// budget spent, unless in the current year that is not more than the share of the year already gone.
    /// <paramref name="currentYear"/>: the board is about the year in progress; <paramref name="elapsedPercent"/>: share of the year gone, in percent.</summary>
    public static string CostState(long? budget,long spent,bool currentYear,decimal elapsedPercent)
        =>budget is null?"NOBUDGET":spent>budget?"OVER":budget>0&&spent*100>=budget*85&&(!currentYear||spent*100m>budget.Value*elapsedPercent)?"NEAR":"OK";

    /// <summary>v0.3.15 cost board: approved operating budget next to what invoices actually confirm.
    /// "Spent" counts only postings the ledger accepts (verified document, approved and balanced allocation,
    /// second-person review); everything else is shown apart as pending. Nothing is forecast or apportioned here.</summary>
    public object CostBoard(Actor actor,long pid,int year)
    {
        DomainRules.Year(year,true); // a budget can be prepared for a coming year, so the board must open on it too
        string today=Today();
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        static long L(object? v)=>v is null or DBNull?0:Convert.ToInt64(v,CultureInfo.InvariantCulture);
        static decimal Chf(long rappen)=>rappen/100m;
        var members=SqliteStore.Rows(c,tx,"""
            SELECT DISTINCT b.id,b.name,b.municipality FROM portfolio_buildings pb JOIN buildings b ON b.id=pb.building_id
            WHERE pb.portfolio_id=@p0 AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p2)
            ORDER BY b.name,b.id
            """,pid,year.ToString(CultureInfo.InvariantCulture)+"-12-31",year.ToString(CultureInfo.InvariantCulture)+"-01-01");
        var names=members.ToDictionary(m=>L(m["id"]),m=>(string?)m["name"]??"");
        var confirmed=LedgerService.ConfirmedAllocationIds(c,tx,pid,year);
        var rows=SqliteStore.Rows(c,tx,"""
            SELECT a.id,a.building_id,a.allocated_rappen,a.approval_status,l.service_code,s.name AS service_name,
              d.id AS document_id,d.supplier,d.document_ref,d.document_type,d.document_date,d.gross_rappen,d.verification_status
            FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id JOIN fm_documents d ON d.id=l.document_id
            LEFT JOIN services s ON s.code=l.service_code
            WHERE a.fiscal_year=@p0 AND l.cost_type='OPEX'
              AND EXISTS(SELECT 1 FROM fm_resource_scopes sc WHERE sc.resource_type='document' AND sc.resource_id=d.id AND sc.portfolio_id=@p1)
            ORDER BY d.document_date DESC,d.id DESC,a.id DESC LIMIT 5001
            """,year,pid);
        bool truncated=rows.Count>5000;if(truncated)rows.RemoveAt(5000);
        var budgets=SqliteStore.Rows(c,tx,"""
            SELECT g.id,g.building_id,g.cost_type,g.service_code,s.name AS service_name,g.amount_rappen,g.status,g.evidence_ref,
              g.created_by,g.created_at,g.approved_at,COALESCE(NULLIF(u.display_name,''),u.username) AS created_by_name,
              (SELECT w.evidence_ref FROM fm_budget_events_v030 w WHERE w.budget_id=g.id AND w.action='WITHDRAW' LIMIT 1) AS withdrawn_note,
              (SELECT w.at_utc FROM fm_budget_events_v030 w WHERE w.budget_id=g.id AND w.action='WITHDRAW' LIMIT 1) AS withdrawn_at
            FROM fm_budget_lines_v030 g LEFT JOIN services s ON s.code=g.service_code LEFT JOIN fm_users u ON u.id=g.created_by
            WHERE g.portfolio_id=@p0 AND g.fiscal_year=@p1 ORDER BY g.status DESC,g.id DESC
            """,pid,year);
        // What this page does not compare with the budget is said, not hidden: investments and every other non-operating cost.
        var excluded=SqliteStore.Rows(c,tx,"""
            SELECT l.cost_type,COUNT(*) AS n,COALESCE(SUM(a.allocated_rappen),0) AS total
            FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id JOIN fm_documents d ON d.id=l.document_id
            WHERE a.fiscal_year=@p0 AND l.cost_type<>'OPEX'
              AND EXISTS(SELECT 1 FROM fm_resource_scopes sc WHERE sc.resource_type='document' AND sc.resource_id=d.id AND sc.portfolio_id=@p1)
            GROUP BY l.cost_type ORDER BY l.cost_type
            """,year,pid).Select(x=>new{cost_type=x["cost_type"],rows=L(x["n"]),amount_chf=Chf(L(x["total"]))}).ToList();
        var spent=new Dictionary<long,long>();var pending=new Dictionary<long,long>();
        var byService=new SortedDictionary<string,(string Name,long Spent,long Pending,long Budget)>(StringComparer.Ordinal);
        var months=new long[12];
        // v0.4.6: who entered each invoice, so that the page can offer "Verifica" only to someone else (the server checks again).
        var creators=SqliteStore.Rows(c,tx,"SELECT resource_id,created_by FROM fm_resource_scopes WHERE resource_type='document' AND portfolio_id=@p0",pid)
            .ToDictionary(r=>L(r["resource_id"]),r=>L(r["created_by"]));
        var invoices=new List<object>();
        foreach(var r in rows)
        {
            long bid=L(r["building_id"]);if(!names.ContainsKey(bid))continue;
            long amount=L(r["allocated_rappen"]);
            string state=confirmed.Contains(L(r["id"]))?"CONFIRMED"
                :(string?)r["verification_status"]=="REJECTED"||(string?)r["approval_status"]=="REJECTED"?"REJECTED":"PENDING";
            string code=(string?)r["service_code"]??"";
            var sv=byService.TryGetValue(code,out var cur)?cur:((string?)r["service_name"]??code,0L,0L,0L);
            if(state=="CONFIRMED")
            {
                spent[bid]=spent.GetValueOrDefault(bid)+amount;sv.Item2+=amount;
                if(r["document_date"] is string date&&date.Length>=7&&int.TryParse(date.AsSpan(5,2),NumberStyles.None,CultureInfo.InvariantCulture,out int mo)
                   &&mo is >=1 and <=12&&date.StartsWith(year.ToString(CultureInfo.InvariantCulture),StringComparison.Ordinal))months[mo-1]+=amount;
            }
            else if(state=="PENDING"){pending[bid]=pending.GetValueOrDefault(bid)+amount;sv.Item3+=amount;}
            byService[code]=sv;
            invoices.Add(new{allocation_id=L(r["id"]),document_id=L(r["document_id"]),building_id=bid,building=names[bid],supplier=r["supplier"],
                document_ref=r["document_ref"],document_type=r["document_type"],document_date=r["document_date"],service_code=r["service_code"],
                service_name=r["service_name"],amount_chf=Chf(amount),document_gross_chf=Chf(L(r["gross_rappen"])),state,
                created_by_you=creators.TryGetValue(L(r["document_id"]),out long by)&&by==actor.Id});
        }
        // A line "building + service" is a part of that building's budget, not an addition: where a general line exists it is
        // the budget, and the service lines only split it. Without a general line the service lines add up to the budget.
        var general=new Dictionary<(long Scope,bool Ok),long>();var split=new Dictionary<(long Scope,bool Ok),long>();
        foreach(var g in budgets)
        {
            if((string?)g["cost_type"]!="OPEX"||g["withdrawn_at"] is string)continue;
            long amount=L(g["amount_rappen"]);bool ok=(string?)g["status"]=="APPROVED";
            long scope=g["building_id"] is null or DBNull?0:L(g["building_id"]);
            bool hasService=g["service_code"] is string code&&code.Length>0;
            var into=hasService?split:general;into[(scope,ok)]=into.GetValueOrDefault((scope,ok))+amount;
            // A service budget of one building is not compared with the spend of the whole portfolio.
            if(ok&&scope==0&&hasService)
            {
                string sc=(string)g["service_code"]!;
                var sv=byService.TryGetValue(sc,out var cur)?cur:((string?)g["service_name"]??sc,0L,0L,0L);
                sv.Item4+=amount;byService[sc]=sv;
            }
        }
        long? Budget(long scope,bool ok)=>general.TryGetValue((scope,ok),out long gen)?gen:split.TryGetValue((scope,ok),out long parts)?parts:null;
        string Basis(long scope)=>general.ContainsKey((scope,true))?(split.ContainsKey((scope,true))?"GENERAL_WITH_SPLIT":"GENERAL"):split.ContainsKey((scope,true))?"SERVICES":"NONE";
        long sharedApproved=Budget(0,true)??0,sharedDraft=Budget(0,false)??0;
        // Share of the fiscal year already elapsed: a fact about the calendar, used only to avoid calling "near the limit"
        // a building that has spent 85% of its budget at the end of November.
        int thisYear=int.Parse(today.AsSpan(0,4),NumberStyles.None,CultureInfo.InvariantCulture);
        int dayOfYear=DateOnly.ParseExact(today,"yyyy-MM-dd",CultureInfo.InvariantCulture).DayOfYear;
        decimal elapsed=year<thisYear?100m:year>thisYear?0m:Math.Round(dayOfYear*100m/(DateTime.IsLeapYear(year)?366:365),1);
        var coverage=SqliteStore.Rows(c,tx,"SELECT building_id,coverage_status FROM fm_ledger_coverage WHERE portfolio_id=@p0 AND fiscal_year=@p1",pid,year)
            .ToDictionary(r=>L(r["building_id"]),r=>(string?)r["coverage_status"]??"UNKNOWN");
        string State(long? budget,long spent)=>CostState(budget,spent,year==thisYear,elapsed);   // v0.4.20: the rule lives in CostState, also used by the map
        long totalSpent=0,totalPending=0,totalApproved=sharedApproved,totalDraft=sharedDraft;bool anyBudget=sharedApproved>0;
        var buildings=members.Select(m=>
        {
            long bid=L(m["id"]);long sp=spent.GetValueOrDefault(bid),pe=pending.GetValueOrDefault(bid);
            long? bu=Budget(bid,true);long dr=Budget(bid,false)??0;
            totalSpent+=sp;totalPending+=pe;totalApproved+=bu??0;totalDraft+=dr;anyBudget|=bu is not null;
            return (object)new{id=bid,name=m["name"],municipality=m["municipality"],budget_chf=bu is long x?Chf(x):(decimal?)null,
                budget_draft_chf=Chf(dr),budget_basis=Basis(bid),spent_chf=Chf(sp),pending_chf=Chf(pe),
                remaining_chf=bu is long y?Chf(y-sp):(decimal?)null,
                used_percent=bu is long z&&z>0?Math.Round(sp*100m/z,1):(decimal?)null,
                state=State(bu,sp),ledger_coverage=coverage.GetValueOrDefault(bid,"UNKNOWN")};
        }).ToList();
        return new
        {
            portfolio_id=pid,year,as_of=today,scope="OPEX",year_elapsed_percent=elapsed,excluded,
            totals=new{budget_chf=anyBudget?Chf(totalApproved):(decimal?)null,budget_draft_chf=Chf(totalDraft),budget_shared_chf=Chf(sharedApproved),
                spent_chf=Chf(totalSpent),pending_chf=Chf(totalPending),remaining_chf=anyBudget?Chf(totalApproved-totalSpent):(decimal?)null,
                used_percent=anyBudget&&totalApproved>0?Math.Round(totalSpent*100m/totalApproved,1):(decimal?)null,
                state=State(anyBudget?totalApproved:null,totalSpent)},
            buildings,
            services=byService.Select(kv=>new{code=kv.Key,name=kv.Value.Name,spent_chf=Chf(kv.Value.Spent),pending_chf=Chf(kv.Value.Pending),
                budget_chf=kv.Value.Budget>0?Chf(kv.Value.Budget):(decimal?)null}).OrderByDescending(x=>x.spent_chf+x.pending_chf).ToList(),
            months=months.Select((v,i)=>new{month=i+1,spent_chf=Chf(v)}).ToList(),
            invoices,invoices_truncated=truncated,
            budgets=budgets.Select(g=>new{id=L(g["id"]),building_id=g["building_id"] is null or DBNull?(long?)null:L(g["building_id"]),
                building=g["building_id"] is null or DBNull?null:names.GetValueOrDefault(L(g["building_id"])),
                cost_type=g["cost_type"],service_code=g["service_code"],service_name=g["service_name"],amount_chf=Chf(L(g["amount_rappen"])),
                status=g["withdrawn_at"] is string?"WITHDRAWN":g["status"],withdrawn_note=g["withdrawn_note"],withdrawn_at=g["withdrawn_at"],
                can_withdraw=g["withdrawn_at"] is not string&&actor.Role!="ANALYST"&&((string?)g["status"]=="DRAFT"||L(g["created_by"])!=actor.Id),
                evidence_ref=g["evidence_ref"],created_by_name=g["created_by_name"],created_at=g["created_at"],approved_at=g["approved_at"],
                can_approve=g["withdrawn_at"] is not string&&(string?)g["status"]=="DRAFT"&&actor.Role!="ANALYST"&&L(g["created_by"])!=actor.Id}).ToList(),
            service_codes=SqliteStore.Rows(c,tx,"SELECT code,name FROM services ORDER BY name"),
            note="Speso = solo fatture verificate, ripartite e controllate da una seconda persona. Nessuna previsione, nessun costo stimato."
        };
    }
    /// <summary>Operational state of every building of the portfolio, for the map: one read, no per-building calls.
    /// CRIT = open alarm or overdue intervention; WARN = something due within 7 days; OK otherwise.</summary>
    public object BuildingStatus(Actor actor,long pid)
    {
        string today=Today();
        string soon=DateOnly.FromDateTime(DateTime.Today).AddDays(7).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        // Worst grade in force per building (latest dated assessment of each component and element). Shown next to the
        // operational state, not mixed into it: the map colour keeps meaning "something to do now".
        var worstGrade=new Dictionary<long,int>();
        if(ConditionService.Available(c,tx))
            foreach(var g in SqliteStore.Rows(c,tx,"""
                SELECT v.building_id,MAX(v.grade) AS worst FROM fm_condition_assessments_v0318 v
                WHERE v.portfolio_id=@p0 AND v.id=(SELECT x.id FROM fm_condition_assessments_v0318 x
                  WHERE x.portfolio_id=v.portfolio_id AND x.building_id=v.building_id
                    AND COALESCE(x.asset_id,-1)=COALESCE(v.asset_id,-1) AND COALESCE(x.element_code,'')=COALESCE(v.element_code,'')
                  ORDER BY x.assessed_on DESC,x.id DESC LIMIT 1)
                GROUP BY v.building_id
                """,pid))worstGrade[L(g["building_id"])]=(int)L(g["worst"]);
        var rows=SqliteStore.Rows(c,tx,"""
            SELECT pb.building_id,
              (SELECT COUNT(*) FROM fm_work_orders_v030 o WHERE o.portfolio_id=@p0 AND o.building_id=pb.building_id
                 AND o.status NOT IN ('CLOSED','CANCELLED')) AS orders_open,
              (SELECT COUNT(*) FROM fm_work_orders_v030 o WHERE o.portfolio_id=@p0 AND o.building_id=pb.building_id
                 AND o.due_on IS NOT NULL AND o.due_on<@p1 AND o.status NOT IN ('CLOSED','CANCELLED','DONE')) AS orders_overdue,
              (SELECT COUNT(*) FROM fm_work_orders_v030 o WHERE o.portfolio_id=@p0 AND o.building_id=pb.building_id
                 AND o.due_on IS NOT NULL AND o.due_on BETWEEN @p1 AND @p2 AND o.status NOT IN ('CLOSED','CANCELLED','DONE')) AS orders_due_soon,
              (SELECT COUNT(*) FROM fm_alarm_cases_v032 ca JOIN fm_alarm_rules_v032 r ON r.id=ca.rule_id
                 JOIN fm_telemetry_points_v031 p ON p.id=r.point_id
                 WHERE r.portfolio_id=@p0 AND r.building_id=pb.building_id AND ca.status IN ('RAISED','ACKNOWLEDGED')
                   AND (p.privacy_class='BUILDING' OR @p3=1)) AS alarms_open
            FROM portfolio_buildings pb
            WHERE pb.portfolio_id=@p0 AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1)
            ORDER BY pb.building_id
            """,pid,today,soon,actor.Role=="ANALYST"?0:1);
        long crit=0,warn=0,ok=0;
        var buildings=rows.Select(r=>
        {
            long open=L(r["orders_open"]),overdue=L(r["orders_overdue"]),dueSoon=L(r["orders_due_soon"]),alarms=L(r["alarms_open"]);
            string state=alarms>0||overdue>0?"CRIT":dueSoon>0?"WARN":"OK";
            if(state=="CRIT")crit++;else if(state=="WARN")warn++;else ok++;
            worstGrade.TryGetValue(L(r["building_id"]),out int worst);
            return new{building_id=L(r["building_id"]),state,orders_open=open,orders_overdue=overdue,orders_due_soon=dueSoon,alarms_open=alarms,
                condition_worst_grade=worst==0?(int?)null:worst};
        }).ToList();
        return new{portfolio_id=pid,as_of=today,due_soon_until=soon,totals=new{crit,warn,ok},buildings};
    }

    /// <summary>Counters for the filter chips and the board columns, in one read.</summary>
    public object OrderCounts(Actor actor,long pid,long? building)
    {
        var day=DateOnly.FromDateTime(DateTime.Today);string today=Today();
        string monthStart=new DateOnly(day.Year,day.Month,1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        string monthEnd=new DateOnly(day.Year,day.Month,DateTime.DaysInMonth(day.Year,day.Month)).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        if(building is long bid) AuthService.RequireBuilding(c,tx,actor,pid,bid);
        var r=SqliteStore.Row(c,tx,"""
            SELECT COUNT(*) AS total,
              COALESCE(SUM(o.status NOT IN ('CLOSED','CANCELLED')),0) AS open,
              COALESCE(SUM(o.status NOT IN ('CLOSED','CANCELLED') AND o.created_by=@p2),0) AS created_by_me,
              COALESCE(SUM(o.status NOT IN ('CLOSED','CANCELLED') AND o.assignee=@p3 COLLATE NOCASE),0) AS assigned_to_me,
              COALESCE(SUM(o.status NOT IN ('CLOSED','CANCELLED') AND o.priority='URGENT'),0) AS urgent,
              COALESCE(SUM(o.due_on IS NOT NULL AND o.due_on<@p1 AND o.status NOT IN ('CLOSED','CANCELLED','DONE')),0) AS overdue,
              COALESCE(SUM(o.status NOT IN ('CLOSED','CANCELLED') AND o.due_on IS NOT NULL AND o.due_on BETWEEN @p4 AND @p5),0) AS this_month,
              COALESCE(SUM(o.status='DONE'),0) AS to_verify,
              COALESCE(SUM(o.status IN ('DRAFT','OPEN','ASSIGNED')),0) AS todo,
              COALESCE(SUM(o.status='IN_PROGRESS'),0) AS doing,
              COALESCE(SUM(o.status='CLOSED'),0) AS done
            FROM fm_work_orders_v030 o
            """+" WHERE o.portfolio_id=@p0 AND "+CurrentMember+" AND (@p6 IS NULL OR o.building_id=@p6)",
            pid,today,actor.Id,actor.Username,monthStart,monthEnd,building)!;
        return new{portfolio_id=pid,building_id=building,as_of=today,month_from=monthStart,month_to=monthEnd,
            total=L(r["total"]),open=L(r["open"]),created_by_me=L(r["created_by_me"]),assigned_to_me=L(r["assigned_to_me"]),
            urgent=L(r["urgent"]),overdue=L(r["overdue"]),this_month=L(r["this_month"]),to_verify=L(r["to_verify"]),
            board=new{todo=L(r["todo"]),doing=L(r["doing"]),review=L(r["to_verify"]),done=L(r["done"])}};
    }

    /// <summary>People who can be chosen as assignee: active, non read-only users of the portfolio.</summary>
    public object Assignees(Actor actor,long pid)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        var rows=SqliteStore.Rows(c,tx,"""
            SELECT u.id,u.username,u.display_name,u.role FROM fm_users u
            WHERE u.disabled=0 AND u.role<>'ANALYST'
              AND (u.role='ADMIN' OR EXISTS(SELECT 1 FROM fm_user_portfolios p WHERE p.user_id=u.id AND p.portfolio_id=@p0))
            ORDER BY COALESCE(NULLIF(TRIM(u.display_name),''),u.username) COLLATE NOCASE LIMIT 200
            """,pid);
        return new{portfolio_id=pid,assignees=rows.Select(u=>new{id=L(u["id"]),username=(string)u["username"]!,
            display_name=u["display_name"] as string,role=(string)u["role"]!,you=L(u["id"])==actor.Id}).ToList()};
    }

    /// <summary>
    /// Read model of the "Oggi" inbox: work due today or late, and what waits for a second person
    /// (orders to verify, invoices to verify, budgets to approve). Alarms come from AlarmService.
    /// </summary>
    public object Inbox(Actor actor,long pid)
    {
        string today=Today();const int top=6;
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        string baseSql=" FROM fm_work_orders_v030 o JOIN buildings b ON b.id=o.building_id WHERE o.portfolio_id=@p0 AND "+CurrentMember;
        const string cols="SELECT o.id,o.title,o.priority,o.status,o.due_on,o.assignee,o.building_id,o.created_by,b.name AS building_name,b.municipality AS building_municipality";
        const string dueWhere=" AND o.due_on IS NOT NULL AND o.due_on<=@p1 AND o.status NOT IN ('DONE','CLOSED','CANCELLED')";
        const string verifyWhere=" AND o.status='DONE'";
        object Order(Dictionary<string,object?> o)=>new{id=L(o["id"]),title=(string)o["title"]!,priority=(string)o["priority"]!,status=(string)o["status"]!,
            due_on=o["due_on"] as string,assignee=o["assignee"] as string,building_id=L(o["building_id"]),
            building_name=o["building_name"] as string,building_municipality=o["building_municipality"] as string,
            overdue=o["due_on"] is string d&&string.CompareOrdinal(d,today)<0,created_by_you=L(o["created_by"])==actor.Id};
        var due=SqliteStore.Rows(c,tx,cols+baseSql+dueWhere+" ORDER BY o.due_on,o.id LIMIT "+top,pid,today).Select(Order).ToList();
        var verify=SqliteStore.Rows(c,tx,cols+baseSql+verifyWhere+" ORDER BY o.updated_at,o.id LIMIT "+top,pid,today).Select(Order).ToList();
        // v0.4.15: the three lists of things waiting for a second person are read by one piece of code each,
        // here for the first six and in Approvals for every page of the full list.
        bool hasPlan=ConditionService.Available(c,tx);
        return new{portfolio_id=pid,as_of=today,
            due=new{total=SqliteStore.Count(c,tx,"SELECT COUNT(*)"+baseSql+dueWhere,pid,today),orders=due},
            approvals=new{
                orders_total=SqliteStore.Count(c,tx,"SELECT COUNT(*)"+baseSql+verifyWhere,pid,today),orders=verify,
                invoices_total=SqliteStore.Count(c,tx,"SELECT COUNT(*)"+PendingInvoicesFrom,pid),invoices=PendingInvoices(c,tx,actor,pid,top,0),
                budgets_total=SqliteStore.Count(c,tx,"SELECT COUNT(*)"+PendingBudgetsFrom,pid),budgets=PendingBudgets(c,tx,actor,pid,top,0),
                investments_total=hasPlan?SqliteStore.Count(c,tx,"SELECT COUNT(*)"+PendingInvestmentsFrom,pid):0,
                investments=hasPlan?PendingInvestments(c,tx,actor,pid,top,0):new List<object>()}};
    }
    private static string ChfText(object? rappen)=>(Convert.ToInt64(rappen,CultureInfo.InvariantCulture)/100m).ToString("0.00",CultureInfo.InvariantCulture);
    private const string PendingInvoicesFrom=" FROM fm_documents d JOIN fm_resource_scopes s ON s.resource_type='document' AND s.resource_id=d.id WHERE s.portfolio_id=@p0 AND d.verification_status='PENDING'";
    private const string PendingBudgetsFrom=" FROM fm_budget_lines_v030 x LEFT JOIN buildings b ON b.id=x.building_id WHERE x.portfolio_id=@p0 AND x.status='DRAFT' AND NOT EXISTS(SELECT 1 FROM fm_budget_events_v030 w WHERE w.budget_id=x.id AND w.action='WITHDRAW')";
    private const string PendingInvestmentsFrom=" FROM fm_investment_items_v0318 i JOIN buildings b ON b.id=i.building_id WHERE i.portfolio_id=@p0 AND i.status='DRAFT' AND NOT EXISTS(SELECT 1 FROM fm_investment_events_v0318 w WHERE w.item_id=i.id AND w.action='WITHDRAW')";
    // v0.4.19: `where` narrows to the lines after a page key (@p3 = sort value, @p4 = id); `key` receives the key of each line read.
    private static List<object> PendingInvoices(SqliteConnection c,SqliteTransaction tx,Actor actor,long pid,int limit,long offset,string where="",object? k1=null,long k2=0,Action<string,long>? key=null)=>SqliteStore.Rows(c,tx,"""
            SELECT d.id,d.supplier,d.document_ref,d.document_type,d.document_date,d.gross_rappen,s.created_by,
              (SELECT a.building_id FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id WHERE l.document_id=d.id ORDER BY a.id LIMIT 1) AS building_id
            """+PendingInvoicesFrom+where+" ORDER BY d.document_date,d.id LIMIT @p1 OFFSET @p2",pid,limit,offset,k1,k2)
        .Select(d=>{key?.Invoke((string)d["document_date"]!,L(d["id"]));return d;})
        .Select(d=>(object)new{id=L(d["id"]),supplier=(string)d["supplier"]!,document_ref=(string)d["document_ref"]!,
            document_type=(string)d["document_type"]!,document_date=(string)d["document_date"]!,gross_chf=ChfText(d["gross_rappen"]),
            building_id=d["building_id"] is null or DBNull?(long?)null:L(d["building_id"]),created_by_you=L(d["created_by"])==actor.Id}).ToList();
    private static List<object> PendingBudgets(SqliteConnection c,SqliteTransaction tx,Actor actor,long pid,int limit,long offset,string where="",object? k1=null,long k2=0,Action<string,long>? key=null)=>SqliteStore.Rows(c,tx,
            "SELECT x.id,x.fiscal_year,x.cost_type,x.service_code,x.amount_rappen,x.building_id,x.created_by,b.name AS building_name"+PendingBudgetsFrom+where+" ORDER BY x.id LIMIT @p1 OFFSET @p2",pid,limit,offset,k1,k2)
        .Select(x=>{key?.Invoke("",L(x["id"]));return x;})
        .Select(x=>(object)new{id=L(x["id"]),fiscal_year=L(x["fiscal_year"]),cost_type=(string)x["cost_type"]!,service_code=x["service_code"] as string,
            amount_chf=ChfText(x["amount_rappen"]),building_id=x["building_id"] is null or DBNull?(long?)null:L(x["building_id"]),building_name=x["building_name"] as string,
            created_by_you=L(x["created_by"])==actor.Id}).ToList();
    private static List<object> PendingInvestments(SqliteConnection c,SqliteTransaction tx,Actor actor,long pid,int limit,long offset,string where="",object? k1=null,long k2=0,Action<string,long>? key=null)=>SqliteStore.Rows(c,tx,
            "SELECT i.id,i.building_id,i.title,i.planned_year,i.amount_rappen,i.created_by,b.name AS building_name"+PendingInvestmentsFrom+where+" ORDER BY i.planned_year,i.id LIMIT @p1 OFFSET @p2",pid,limit,offset,k1,k2)
        .Select(x=>{key?.Invoke(L(x["planned_year"]).ToString(CultureInfo.InvariantCulture),L(x["id"]));return x;})
        .Select(x=>(object)new{id=L(x["id"]),building_id=L(x["building_id"]),building_name=(string?)x["building_name"],title=(string)x["title"]!,planned_year=(int)L(x["planned_year"]),
            amount_chf=ChfText(x["amount_rappen"]),created_by_you=L(x["created_by"])==actor.Id}).ToList();
    /// <summary>
    /// v0.4.15 · Every invoice, budget or investment that waits for a second person, one page at a time, in the same order and
    /// with the same fields as the first six shown in "Oggi". Read only.
    /// v0.4.19 · Pages by number shifted when someone else approved lines of the pages already seen (LIMIT/OFFSET on a list that
    /// gets shorter): lines were skipped. Now every answer gives `next`, an opaque key made of the order columns of its last line,
    /// and `after=next` returns the lines that come after it, whatever happened meanwhile. `before` counts the lines still
    /// waiting ahead of the page, read in the same transaction as `total`, so that «righe 26–50 di 796» stays true.
    /// </summary>
    public object Approvals(Actor actor,long pid,string? kind,int page,int pageSize,string? after=null)
    {
        if(page<1||page>100000)throw new ArgumentException("Numero di pagina non valido: scrivere un numero intero da 1 a 100000.");
        if(pageSize<1||pageSize>100)throw new ArgumentException("Le righe per pagina vanno da 1 a 100.");
        if(kind is not ("invoices" or "budgets" or "investments"))throw new ArgumentException("Tipo di elenco non valido: scegliere fatture, budget o investimenti.");
        if(after is not null&&page!=1)throw new ArgumentException("Indicare il numero di pagina oppure il punto da cui continuare, non entrambi.");
        var from=after is null?((string Sort,long Id)?)null:ParseApprovalKey(kind,after);
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        // the same columns as the ORDER BY of each list: (date, id) for invoices, id for budgets, (year, id) for investments
        var (afterWhere,beforeWhere)=kind switch{
            "invoices"=>(" AND (d.document_date>@p3 OR (d.document_date=@p3 AND d.id>@p4))"," AND (d.document_date<@p3 OR (d.document_date=@p3 AND d.id<=@p4))"),
            "budgets"=>(" AND x.id>@p4"," AND x.id<=@p4"),
            _=>(" AND (i.planned_year>@p3 OR (i.planned_year=@p3 AND i.id>@p4))"," AND (i.planned_year<@p3 OR (i.planned_year=@p3 AND i.id<=@p4))")};
        object? k1=from is null?null:kind=="investments"?long.Parse(from.Value.Sort,CultureInfo.InvariantCulture):from.Value.Sort;long k2=from?.Id??0;
        long offset=from is null?(long)(page-1)*pageSize:0;string where=from is null?"":afterWhere;
        (string Sort,long Id)? last=null;void Seen(string sort,long id)=>last=(sort,id);
        long total,before;List<object> items;
        string fromSql=kind switch{"invoices"=>PendingInvoicesFrom,"budgets"=>PendingBudgetsFrom,_=>PendingInvestmentsFrom};
        bool has=kind!="investments"||ConditionService.Available(c,tx);
        if(!has){total=0;before=0;items=new List<object>();}
        else
        {
            total=SqliteStore.Count(c,tx,"SELECT COUNT(*)"+fromSql,pid);
            before=from is null?Math.Min(offset,total):SqliteStore.Count(c,tx,"SELECT COUNT(*)"+fromSql+beforeWhere,pid,null,null,k1,k2);
            items=kind switch{
                "invoices"=>PendingInvoices(c,tx,actor,pid,pageSize,offset,where,k1,k2,Seen),
                "budgets"=>PendingBudgets(c,tx,actor,pid,pageSize,offset,where,k1,k2,Seen),
                _=>PendingInvestments(c,tx,actor,pid,pageSize,offset,where,k1,k2,Seen)};
        }
        bool more=before+items.Count<total;
        return new{portfolio_id=pid,kind,page,page_size=pageSize,total,has_more=more,items,
            next=more&&last is not null?ApprovalKey(kind,last.Value.Sort,last.Value.Id):null,before};
    }
    /// <summary>v0.4.19 · The key of a page of "Da approvare": opaque for the caller (base64url of kind, sort value and id).</summary>
    public static string ApprovalKey(string kind,string sort,long id)=>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(kind+"|"+sort+"|"+id.ToString(CultureInfo.InvariantCulture))).TrimEnd('=').Replace('+','-').Replace('/','_');
    /// <summary>v0.4.19 · Reads a page key back; anything not made by <see cref="ApprovalKey"/> for the same list is refused in words.</summary>
    public static (string Sort,long Id) ParseApprovalKey(string kind,string token)
    {
        const string bad="Punto da cui continuare l'elenco non valido: tornare alla prima pagina.";
        if(token.Length is 0 or >120||token.Any(ch=>!(ch is >='A' and <='Z' or >='a' and <='z' or >='0' and <='9' or '-' or '_')))throw new ArgumentException(bad);
        string text;
        try{var b64=token.Replace('-','+').Replace('_','/');text=System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64.PadRight(b64.Length+(4-b64.Length%4)%4,'=')));}
        catch(FormatException){throw new ArgumentException(bad);}
        var parts=text.Split('|');
        if(parts.Length!=3||parts[0]!=kind||!long.TryParse(parts[2],NumberStyles.None,CultureInfo.InvariantCulture,out long id)||id<1)throw new ArgumentException(bad);
        bool sortOk=kind switch{
            "invoices"=>DateOnly.TryParseExact(parts[1],"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _),
            "budgets"=>parts[1].Length==0,
            _=>int.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out int y)&&y is >=1900 and <=9999};
        if(!sortOk)throw new ArgumentException(bad);
        return (parts[1],id);
    }
    public object GetOrder(Actor actor,long pid,long oid)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        var r=SqliteStore.Row(c,tx,"""
            SELECT o.*,u.username AS created_by_username,u.display_name AS created_by_display_name,cl.username AS closed_by_username,cl.display_name AS closed_by_display_name,
              b.name AS building_name,b.municipality AS building_municipality,b.egid AS building_egid,
              (SELECT COALESCE(SUM(minutes),0) FROM fm_work_time_v030 WHERE work_order_id=o.id) AS recorded_minutes,
              (SELECT COUNT(*) FROM fm_work_material_v030 WHERE work_order_id=o.id) AS materials_recorded
            FROM fm_work_orders_v030 o
            JOIN buildings b ON b.id=o.building_id
            JOIN fm_users u ON u.id=o.created_by
            LEFT JOIN fm_users cl ON cl.id=o.closed_by
            WHERE o.id=@p0 AND o.portfolio_id=@p1
            """,oid,pid)??throw new KeyNotFoundException("Intervento non trovato in questo portafoglio: controllare il numero.");
        AuthService.RequireBuilding(c,tx,actor,pid,L(r["building_id"]));
        var evidences=SqliteStore.Rows(c,tx,"""
            SELECT id,filename,resource_kind,resource_id,sha256,byte_length,evidence_ref,created_at,uploaded_by
            FROM fm_private_evidence_v030
            WHERE portfolio_id=@p0 AND resource_kind='work_order' AND resource_id=@p1
            ORDER BY id
            """,pid,oid);
        var time=SqliteStore.Rows(c,tx,"""
            SELECT t.id,t.performed_on,t.technician,t.minutes,t.evidence_ref,t.created_at,t.actor_id,u.username AS actor_username,u.display_name AS actor_display_name
            FROM fm_work_time_v030 t JOIN fm_users u ON u.id=t.actor_id
            WHERE t.portfolio_id=@p0 AND t.work_order_id=@p1 ORDER BY t.id
            """,pid,oid);
        var notes=SqliteStore.Rows(c,tx,"""
            SELECT e.id,e.from_status,e.to_status,e.note,e.evidence_ref,e.at_utc,e.actor_id,u.username AS actor_username,u.display_name AS actor_display_name
            FROM fm_work_order_events_v030 e JOIN fm_users u ON u.id=e.actor_id
            WHERE e.portfolio_id=@p0 AND e.work_order_id=@p1 ORDER BY e.id
            """,pid,oid);
        string status=(string)r["status"]!;
        long creator=L(r["created_by"]);
        bool fourEyesRequired=status=="DONE";
        bool fourEyesBlocked=FourEyesBlocksClose(status,creator,actor.Id);
        bool canEdit=AuthService.CanPortfolio(c,tx,actor,pid,true);
        var transitions=NextStates(status).Select(next=>
        {
            bool blocked=next=="CLOSED" && fourEyesBlocked;
            bool allowed=canEdit && !blocked;
            string? reason=!canEdit?"Sola lettura":blocked?"La chiusura va fatta da una persona diversa da chi ha creato l'intervento.":null;
            return new{status=next,allowed,blocked_reason=reason};
        }).ToList();
        return new{
            id=L(r["id"]),portfolio_id=pid,building_id=L(r["building_id"]),
            building_name=r["building_name"] as string??"",building_municipality=r["building_municipality"] as string??"",
            building_egid=r["building_egid"] is long or int ? L(r["building_egid"]) : (long?)null,
            asset_id=r["asset_id"] is null?null:(long?)L(r["asset_id"]),
            plan_id=r["maintenance_plan_id"] is null?null:(long?)L(r["maintenance_plan_id"]),
            title=(string)r["title"]!,description=r["description"] as string??"",
            priority=(string)r["priority"]!,order_type=(string)r["order_type"]!,status,
            due_on=r["due_on"] as string,assignee=r["assignee"] as string??"",
            evidence_ref=r["evidence_ref"] as string??"",
            created_by=Person(r["created_by"],r["created_by_username"],r["created_by_display_name"]),
            created_by_you=creator==actor.Id,
            closed_by=Person(r["closed_by"],r["closed_by_username"],r["closed_by_display_name"]),
            created_at=r["created_at"] as string,updated_at=r["updated_at"] as string,
            recorded_minutes=L(r["recorded_minutes"]),materials_recorded=L(r["materials_recorded"]),
            notes,evidences,time_entries=time,
            next_transitions=transitions,
            four_eyes_required=fourEyesRequired,four_eyes_blocked=fourEyesBlocked,
            read_only=!canEdit
        };
    }
    public object OrderEvents(Actor actor,long pid,long oid)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        var head=SqliteStore.Row(c,tx,"SELECT building_id FROM fm_work_orders_v030 WHERE id=@p0 AND portfolio_id=@p1",oid,pid)
            ??throw new KeyNotFoundException("Intervento non trovato in questo portafoglio: controllare il numero.");
        AuthService.RequireBuilding(c,tx,actor,pid,L(head["building_id"]));
        var events=SqliteStore.Rows(c,tx,"""
            SELECT * FROM (
              SELECT e.id AS source_id,'status' AS kind,e.at_utc AS at,e.from_status,e.to_status,e.note,e.evidence_ref,
                e.actor_id,u.username AS actor_username,u.display_name AS actor_display_name,NULL AS minutes,NULL AS technician,NULL AS filename,
                NULL AS material_name,NULL AS quantity_milli,NULL AS unit
              FROM fm_work_order_events_v030 e JOIN fm_users u ON u.id=e.actor_id
              WHERE e.work_order_id=@p0 AND e.portfolio_id=@p1
              UNION ALL
              SELECT t.id,'time',t.created_at,NULL,NULL,'Tempo registrato: '||t.technician,t.evidence_ref,
                t.actor_id,u.username,u.display_name,t.minutes,t.technician,NULL,NULL,NULL,NULL
              FROM fm_work_time_v030 t JOIN fm_users u ON u.id=t.actor_id
              WHERE t.work_order_id=@p0 AND t.portfolio_id=@p1
              UNION ALL
              SELECT ev.id,'evidence',ev.created_at,NULL,NULL,ev.filename,ev.evidence_ref,
                ev.uploaded_by,u.username,u.display_name,NULL,NULL,ev.filename,NULL,NULL,NULL
              FROM fm_private_evidence_v030 ev JOIN fm_users u ON u.id=ev.uploaded_by
              WHERE ev.resource_kind='work_order' AND ev.resource_id=@p0 AND ev.portfolio_id=@p1
              UNION ALL
              SELECT m.id,'material',m.created_at,NULL,NULL,m.material_name,m.evidence_ref,
                m.actor_id,u.username,u.display_name,NULL,NULL,NULL,m.material_name,m.quantity_milli,m.unit
              FROM fm_work_material_v030 m JOIN fm_users u ON u.id=m.actor_id
              WHERE m.work_order_id=@p0 AND m.portfolio_id=@p1
            ) x ORDER BY x.at,x.source_id
            """,oid,pid);
        return new{portfolio_id=pid,order_id=oid,events,
            source="fm_work_order_events_v030 + fm_work_time_v030 + fm_private_evidence_v030 + fm_work_material_v030"};
    }
    public object ListPlans(Actor actor,long pid,string? status,long? building,int page,int pageSize)
    {
        BoundPage(ref page,ref pageSize);
        var statuses=ParseList(status,"status","ACTIVE","SUSPENDED","CLOSED");
        string today=Today();
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        if(building is long bid) AuthService.RequireBuilding(c,tx,actor,pid,bid);
        var args=new List<object?>{pid,today};
        var where=new List<string>{"p.portfolio_id=@p0",
            "EXISTS(SELECT 1 FROM portfolio_buildings pb WHERE pb.portfolio_id=p.portfolio_id AND pb.building_id=p.building_id AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1))"};
        if(statuses.Count>0)
        {
            var ph=new List<string>();
            foreach(var s in statuses){ph.Add("@p"+args.Count);args.Add(s);}
            where.Add("p.status IN ("+string.Join(",",ph)+")");
        }
        if(building is long b){where.Add("p.building_id=@p"+args.Count);args.Add(b);}
        string whereSql=string.Join(" AND ",where);
        string from="FROM fm_maintenance_plans_v030 p JOIN buildings b ON b.id=p.building_id JOIN fm_users u ON u.id=p.created_by ";
        long total=SqliteStore.Count(c,tx,"SELECT COUNT(*) "+from+" WHERE "+whereSql,args.ToArray());
        args.Add(pageSize);args.Add((page-1)*pageSize);
        var plans=SqliteStore.Rows(c,tx,"""
            SELECT p.id,p.title,p.interval_months,p.next_due_on,p.status,p.standard_ref,p.evidence_ref,p.asset_id,
              p.building_id,b.name AS building_name,b.municipality AS building_municipality,b.egid AS building_egid,
              p.created_by,u.username AS created_by_username,u.display_name AS created_by_display_name,p.created_at,
              CASE WHEN p.status='ACTIVE' AND p.next_due_on<@p1 THEN 1 ELSE 0 END AS overdue
            """+"\n"+from+" WHERE "+whereSql+" ORDER BY p.next_due_on ASC,p.id LIMIT @p"+(args.Count-2)+" OFFSET @p"+(args.Count-1),args.ToArray());
        return new{portfolio_id=pid,page,page_size=pageSize,plan_total=total,has_more=page*(long)pageSize<total,plans};
    }
    public object ListControls(Actor actor,long pid,string? result,long? building,int page,int pageSize)
    {
        BoundPage(ref page,ref pageSize);
        var results=ParseList(result,"result","NOT_ASSESSED","PASSED","ISSUES_RECORDED");
        string today=Today();
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        if(building is long bid) AuthService.RequireBuilding(c,tx,actor,pid,bid);
        var args=new List<object?>{pid,today};
        var where=new List<string>{
            "s.resource_type='control' AND s.portfolio_id=@p0",
            "EXISTS(SELECT 1 FROM portfolio_buildings pb WHERE pb.portfolio_id=s.portfolio_id AND pb.building_id=x.building_id AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1))"};
        if(results.Count>0)
        {
            var ph=new List<string>();
            foreach(var s in results){ph.Add("@p"+args.Count);args.Add(s);}
            where.Add("x.result IN ("+string.Join(",",ph)+")");
        }
        if(building is long b){where.Add("x.building_id=@p"+args.Count);args.Add(b);}
        string whereSql=string.Join(" AND ",where);
        string from="""
            FROM fm_controls x
            JOIN fm_resource_scopes s ON s.resource_type='control' AND s.resource_id=x.id
            JOIN buildings b ON b.id=x.building_id
            """;
        long total=SqliteStore.Count(c,tx,"SELECT COUNT(*) "+from+" WHERE "+whereSql,args.ToArray());
        args.Add(pageSize);args.Add((page-1)*pageSize);
        var controls=SqliteStore.Rows(c,tx,"""
            SELECT x.id,x.title,x.result,x.checked_on,x.due_on,x.standard_ref,x.document_ref,x.notes,x.asset_id,x.created_at,
              x.building_id,b.name AS building_name,b.municipality AS building_municipality,b.egid AS building_egid,
              CASE WHEN x.result='NOT_ASSESSED' AND x.due_on IS NOT NULL AND x.due_on<@p1 THEN 1 ELSE 0 END AS overdue
            """+"\n"+from+" WHERE "+whereSql+" ORDER BY COALESCE(x.due_on,'9999-12-31') ASC,x.id DESC LIMIT @p"+(args.Count-2)+" OFFSET @p"+(args.Count-1),args.ToArray());
        return new{portfolio_id=pid,page,page_size=pageSize,control_total=total,has_more=page*(long)pageSize<total,controls};
    }
    private static List<string> ParseList(string? raw,string name,params string[] allowed)
    {
        var list=new List<string>();
        if(string.IsNullOrWhiteSpace(raw))return list;
        foreach(var part in raw.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
        {
            string v=part.ToUpperInvariant();
            if(!allowed.Contains(v,StringComparer.Ordinal))throw new ArgumentException($"Valore non ammesso nel filtro: {DomainRules.FieldLabel(name)}.");
            if(!list.Contains(v,StringComparer.Ordinal))list.Add(v);
        }
        return list;
    }
    private static string SortClause(string? sort,string? dir)
    {
        string direction=(dir??"desc").Trim().ToLowerInvariant() switch {"asc"=>"ASC","desc"=>"DESC",_=>throw new ArgumentException("Verso dell'ordinamento non valido: crescente (asc) o decrescente (desc).")};
        return (sort??"id").Trim().ToLowerInvariant() switch
        {
            "id"=>"o.id "+direction,
            "created_at"=>"o.created_at "+direction+",o.id "+direction,
            "title"=>"o.title COLLATE NOCASE "+direction+",o.id "+direction,
            "status"=>"o.status "+direction+",o.id "+direction,
            "priority"=>"CASE o.priority WHEN 'URGENT' THEN 1 WHEN 'HIGH' THEN 2 WHEN 'NORMAL' THEN 3 ELSE 4 END "+direction+",o.id "+direction,
            "due_on"=>"CASE WHEN o.due_on IS NULL THEN 1 ELSE 0 END,o.due_on "+direction+",o.id "+direction,
            _=>throw new ArgumentException("Ordinamento non ammesso per questo elenco.")
        };
    }
    private static object MapOrder(Dictionary<string,object?> r,long actorId,bool includeDescription)
    {
        long creator=L(r["created_by"]);
        var body=new Dictionary<string,object?>(StringComparer.Ordinal)
        {
            ["id"]=L(r["id"]),["title"]=r["title"],["priority"]=r["priority"],["order_type"]=r["order_type"],
            ["status"]=r["status"],["due_on"]=r["due_on"],["assignee"]=r["assignee"] as string??"",
            ["created_at"]=r["created_at"],
            ["created_by"]=Person(r["created_by"],r["created_by_username"],r.TryGetValue("created_by_display_name",out var dn)?dn:null),
            ["created_by_you"]=creator==actorId,
            ["building_id"]=L(r["building_id"]),
            ["building_name"]=r["building_name"] as string??"",
            ["building_municipality"]=r["building_municipality"] as string??"",
            ["building_egid"]=r["building_egid"] is long or int ? L(r["building_egid"]) : null,
            ["recorded_minutes"]=L(r["recorded_minutes"]),
            ["materials_recorded"]=L(r["materials_recorded"])
        };
        if(includeDescription)body["description"]=r["description"] as string??"";
        return body;
    }

}
