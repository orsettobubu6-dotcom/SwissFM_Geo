using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;

namespace SwissFm.Application;

// v0.3.18 · State of conservation, component life cycle and multi-year investment plan.
// Everything here is a statement made by a person with a reference to a proof. The program adds, sorts and compares
// what was stated; it never grades a component, never assumes a service life and never prices a replacement by itself.
public sealed record ConditionAssess(long PortfolioId,long BuildingId,long? AssetId,string? ElementCode,int Grade,string AssessedOn,
    string Assessor,string? Note,string EvidenceRef);
public sealed record LifecycleSet(long PortfolioId,long AssetId,int InstalledYear,int ExpectedLifeYears,string? ReplacementCostChf,string Basis,string EvidenceRef);
public sealed record InvestmentCreate(long PortfolioId,long BuildingId,long? AssetId,string Title,int PlannedYear,string AmountChf,string Priority,
    string? Reason,string EvidenceRef);
/// <summary>Action = APPROVE | WITHDRAW | COMPLETE. The last three fields are read only by COMPLETE.</summary>
public sealed record InvestmentAction(long PortfolioId,long ItemId,string Action,string? Reason,string EvidenceRef,
    string? CompletedOn=null,string? ActualChf=null,long? WorkOrderId=null);
public sealed record FundWithdraw(long PortfolioId,long BalanceId,string Reason,string EvidenceRef);
public sealed record FundSnapshot(long PortfolioId,long BuildingId,string AsOf,string BalanceChf,string DocumentRef);

public sealed class ConditionService
{
    private readonly SqliteStore db;
    public ConditionService(SqliteStore store)=>db=store;

    /// <summary>Grades as the pages show them. 1 is the best, 5 the worst.</summary>
    public static readonly (int Grade,string Label)[] Scale={(1,"Ottimo"),(2,"Buono"),(3,"Discreto"),(4,"Scadente"),(5,"Critico")};
    public static readonly (string Code,string Label)[] Elements={("STRUTTURA","Struttura portante"),("TETTO","Tetto"),("FACCIATA","Facciata"),
        ("FINESTRE","Finestre e porte esterne"),("INTERNI","Finiture interne"),("RISCALDAMENTO","Riscaldamento"),("VENTILAZIONE","Ventilazione e clima"),
        ("SANITARI","Impianti sanitari"),("ELETTRICO","Impianto elettrico"),("ASCENSORI","Ascensori"),("ESTERNI","Sistemazione esterna")};
    public const int HorizonYears=10;
    /// <summary>After this many years an assessment is shown as "to be renewed". A display rule of the program, not a norm: it changes no grade.</summary>
    public const int ReviewAfterYears=5;
    private const string MissingSchema="Database non aggiornato alla v0.3.19: creare una copia con --upgrade-condition-copy.";

    private static long L(object? v)=>v is null or DBNull?0:Convert.ToInt64(v,CultureInfo.InvariantCulture);
    private static long? N(object? v)=>v is null or DBNull?null:Convert.ToInt64(v,CultureInfo.InvariantCulture);
    private static decimal Chf(long rappen)=>rappen/100m;
    private static string Req(string? s,string field,int len=240)=>DomainRules.Required(s,field,len);
    private static string Today()=>DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static bool Ready(SqliteConnection c,SqliteTransaction? tx)
        =>SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_fund_balances_v0319'");
    private static void RequireReady(SqliteConnection c,SqliteTransaction? tx){if(!Ready(c,tx))throw new InvalidOperationException(MissingSchema);}
    private static void Log(SqliteConnection c,SqliteTransaction tx,Actor a,long pid,string kind,long id,string operation,string evidence)
        =>SqliteStore.Execute(c,tx,"INSERT INTO fm_activity_log_v030(portfolio_id,resource_type,resource_id,actor_id,operation,evidence_ref) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",
            pid,kind,id,a.Id,operation,evidence);
    /// <summary>The component must belong to the portfolio and return its building.</summary>
    private static long AssetBuilding(SqliteConnection c,SqliteTransaction tx,long pid,long assetId)
    {
        AuthService.RequireResource(c,tx,"asset",assetId,pid);
        return N(SqliteStore.Scalar(c,tx,"SELECT building_id FROM assets WHERE id=@p0",assetId))??throw new KeyNotFoundException("Componente non trovato in questo edificio: controllare il numero.");
    }

    /// <summary>For the map and the inbox, which must keep working on a database that has not been upgraded yet.</summary>
    public static bool Available(SqliteConnection c,SqliteTransaction? tx)=>Ready(c,tx);
    public object Assess(Actor actor,ConditionAssess r)
        =>db.Transaction<object>((c,tx)=>
        {
            RequireReady(c,tx);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true);
            if(r.Grade is <1 or >5)throw new ArgumentException("Voto di stato: intero da 1 (ottimo) a 5 (critico)");
            bool hasAsset=r.AssetId is not null;bool hasElement=!string.IsNullOrWhiteSpace(r.ElementCode);
            if(hasAsset==hasElement)throw new ArgumentException("Indicare un componente oppure un elemento dell'edificio");
            string? element=null;
            if(hasAsset)
            {
                if(AssetBuilding(c,tx,r.PortfolioId,r.AssetId!.Value)!=r.BuildingId)throw new ArgumentException("Il componente non appartiene all'edificio");
            }
            else
            {
                element=r.ElementCode!.Trim();
                if(!Elements.Any(e=>e.Code==element))throw new ArgumentException("Elemento dell'edificio sconosciuto");
            }
            var day=DomainRules.Date(r.AssessedOn,"assessed_on",true);
            string on=day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            if(string.CompareOrdinal(on,Today())>0)throw new ArgumentException("La valutazione non può avere una data futura");
            string note=(r.Note??"").Trim();if(note.Length>1000)throw new ArgumentException("Nota troppo lunga");
            string ev=Req(r.EvidenceRef,"evidence_ref");
            long id=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_condition_assessments_v0318(portfolio_id,building_id,asset_id,element_code,grade,assessed_on,assessor,note,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
                """,r.PortfolioId,r.BuildingId,r.AssetId,element,r.Grade,on,Req(r.Assessor,"assessor",120),note,ev,actor.Id);
            Log(c,tx,actor,r.PortfolioId,"condition",id,"ASSESS",ev);
            return new{id,grade=r.Grade,assessed_on=on};
        });

    public object SetLifecycle(Actor actor,LifecycleSet r)
        =>db.Transaction<object>((c,tx)=>
        {
            RequireReady(c,tx);
            long bid=AssetBuilding(c,tx,r.PortfolioId,r.AssetId);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,bid,true);
            int thisYear=DateTime.Today.Year;
            if(r.InstalledYear<1800||r.InstalledYear>thisYear)throw new ArgumentException("Anno di installazione non valido: dal 1800 all'anno in corso.");
            if(r.ExpectedLifeYears is <1 or >200)throw new ArgumentException("Vita utile attesa: da 1 a 200 anni");
            long? cost=string.IsNullOrWhiteSpace(r.ReplacementCostChf)?null:Money.Parse(r.ReplacementCostChf).Rappen;
            string ev=Req(r.EvidenceRef,"evidence_ref");
            long id=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_asset_lifecycle_v0318(portfolio_id,asset_id,installed_year,expected_life_years,replacement_cost_rappen,basis,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)
                """,r.PortfolioId,r.AssetId,r.InstalledYear,r.ExpectedLifeYears,cost,Req(r.Basis,"basis",200),ev,actor.Id);
            Log(c,tx,actor,r.PortfolioId,"asset",r.AssetId,"LIFECYCLE_SET",ev);
            return new{id,end_of_life_year=r.InstalledYear+r.ExpectedLifeYears};
        });

    public object CreateInvestment(Actor actor,InvestmentCreate r)
        =>db.Transaction<object>((c,tx)=>
        {
            RequireReady(c,tx);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true);
            if(r.AssetId is long asset&&AssetBuilding(c,tx,r.PortfolioId,asset)!=r.BuildingId)throw new ArgumentException("Il componente non appartiene all'edificio");
            int thisYear=DateTime.Today.Year;
            if(r.PlannedYear<thisYear||r.PlannedYear>thisYear+30)throw new ArgumentException("Anno previsto: dall'anno in corso fino a 30 anni");
            long amount=Money.Parse(r.AmountChf).Rappen;if(amount<=0)throw new ArgumentException("Importo CHF maggiore di zero");
            string priority=Req(r.Priority,"priority",20);
            if(priority is not("NECESSARY" or "RECOMMENDED" or "OPTIONAL"))throw new ArgumentException("Priorità non ammessa");
            string reason=(r.Reason??"").Trim();if(reason.Length>1000)throw new ArgumentException("Motivazione troppo lunga");
            string ev=Req(r.EvidenceRef,"evidence_ref");
            long id=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_investment_items_v0318(portfolio_id,building_id,asset_id,title,planned_year,amount_rappen,priority,reason,evidence_ref,created_by)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9)
                """,r.PortfolioId,r.BuildingId,r.AssetId,Req(r.Title,"title",160),r.PlannedYear,amount,priority,reason,ev,actor.Id);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_investment_events_v0318(item_id,portfolio_id,action,actor_id,evidence_ref) VALUES(@p0,@p1,'DRAFT_CREATE',@p2,@p3)",id,r.PortfolioId,actor.Id,ev);
            Log(c,tx,actor,r.PortfolioId,"investment",id,"DRAFT_CREATE",ev);
            return new{id,status="DRAFT",amount_chf=Chf(amount)};
        });

    /// <summary>APPROVE: only someone other than the author. WITHDRAW: a draft by any editor, an approved line only by someone other than its author.</summary>
    public object ActOnInvestment(Actor actor,InvestmentAction r)
        =>db.Transaction<object>((c,tx)=>
        {
            RequireReady(c,tx);
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var item=SqliteStore.Row(c,tx,"SELECT building_id,created_by,status FROM fm_investment_items_v0318 WHERE id=@p0 AND portfolio_id=@p1",r.ItemId,r.PortfolioId)
                ??throw new KeyNotFoundException("Voce del piano assente");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,L(item["building_id"]),true);
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_investment_events_v0318 WHERE item_id=@p0 AND action='WITHDRAW'",r.ItemId))
                throw new InvalidOperationException("Voce già ritirata");
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_investment_completions_v0319 WHERE item_id=@p0",r.ItemId))
                throw new InvalidOperationException("Voce già realizzata: non si modifica più");
            string ev=Req(r.EvidenceRef,"evidence_ref");bool own=L(item["created_by"])==actor.Id;string status=(string)item["status"]!;
            switch(r.Action)
            {
                case "APPROVE":
                    if(status!="DRAFT")throw new InvalidOperationException("Voce già approvata");
                    if(own)throw new UnauthorizedAccessException("L'approvazione richiede una persona diversa dall'autore");
                    SqliteStore.Execute(c,tx,"UPDATE fm_investment_items_v0318 SET status='APPROVED',approved_by=@p0,approved_at=CURRENT_TIMESTAMP WHERE id=@p1 AND status='DRAFT'",actor.Id,r.ItemId);
                    break;
                case "WITHDRAW":
                    if(status=="APPROVED"&&own)throw new UnauthorizedAccessException("Una voce approvata può essere ritirata solo da una persona diversa dall'autore");
                    string reason=Req(r.Reason,"reason",300);ev=ev+" · "+reason;
                    break;
                case "COMPLETE":
                    // Only what was decided can be reported as done; the actual amount is a statement from the final account.
                    if(status!="APPROVED")throw new InvalidOperationException("Si può segnare come realizzata solo una voce approvata");
                    string done=DomainRules.Date(r.CompletedOn,"completed_on",true).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
                    if(string.CompareOrdinal(done,Today())>0)throw new ArgumentException("La data di realizzazione non può essere futura");
                    long? actual=string.IsNullOrWhiteSpace(r.ActualChf)?null:Money.Parse(r.ActualChf).Rappen;
                    if(r.WorkOrderId is long order&&!SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_work_orders_v030 WHERE id=@p0 AND portfolio_id=@p1 AND building_id=@p2",order,r.PortfolioId,L(item["building_id"])))
                        throw new ArgumentException("Intervento non trovato per questo edificio");
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_investment_completions_v0319(item_id,portfolio_id,completed_on,actual_rappen,work_order_id,evidence_ref,actor_id) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)",
                        r.ItemId,r.PortfolioId,done,actual,r.WorkOrderId,ev,actor.Id);
                    Log(c,tx,actor,r.PortfolioId,"investment",r.ItemId,"COMPLETE",ev);
                    return new{id=r.ItemId,status="COMPLETED"};
                default:throw new ArgumentException("Azione non ammessa");
            }
            SqliteStore.Execute(c,tx,"INSERT INTO fm_investment_events_v0318(item_id,portfolio_id,action,actor_id,evidence_ref) VALUES(@p0,@p1,@p2,@p3,@p4)",r.ItemId,r.PortfolioId,r.Action,actor.Id,ev);
            Log(c,tx,actor,r.PortfolioId,"investment",r.ItemId,r.Action,ev);
            return new{id=r.ItemId,status=r.Action=="APPROVE"?"APPROVED":"WITHDRAWN"};
        });

    public object RecordFund(Actor actor,FundSnapshot r)
        =>db.Transaction<object>((c,tx)=>
        {
            RequireReady(c,tx);
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,r.BuildingId,true);
            string on=DomainRules.Date(r.AsOf,"as_of",true).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            if(string.CompareOrdinal(on,Today())>0)throw new ArgumentException("Il saldo non può avere una data futura");
            long balance=Money.Parse(r.BalanceChf).Rappen;string doc=Req(r.DocumentRef,"document_ref");
            if(SqliteStore.Exists(c,tx,"""
                SELECT 1 FROM fm_fund_balances_v0319 f WHERE f.portfolio_id=@p0 AND f.building_id=@p1 AND f.as_of=@p2
                  AND NOT EXISTS(SELECT 1 FROM fm_fund_withdrawals_v0319 w WHERE w.balance_id=f.id)
                """,r.PortfolioId,r.BuildingId,on))
                throw new InvalidOperationException("Per questa data esiste già un saldo del fondo: se è sbagliato va prima ritirato");
            long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_fund_balances_v0319(portfolio_id,building_id,as_of,balance_rappen,document_ref,created_by) VALUES(@p0,@p1,@p2,@p3,@p4,@p5)",
                r.PortfolioId,r.BuildingId,on,balance,doc,actor.Id);
            Log(c,tx,actor,r.PortfolioId,"fund",id,"SNAPSHOT",doc);
            return new{id,as_of=on,balance_chf=Chf(balance)};
        });

    /// <summary>A wrong balance is withdrawn with a reason and stops counting; the row itself is never changed.</summary>
    public object WithdrawFund(Actor actor,FundWithdraw r)
        =>db.Transaction<object>((c,tx)=>
        {
            RequireReady(c,tx);
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true); // v0.4.4.3: permission before "not found"
            var row=SqliteStore.Row(c,tx,"SELECT building_id FROM fm_fund_balances_v0319 WHERE id=@p0 AND portfolio_id=@p1",r.BalanceId,r.PortfolioId)
                ??throw new KeyNotFoundException("Saldo assente");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,L(row["building_id"]),true);
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM fm_fund_withdrawals_v0319 WHERE balance_id=@p0",r.BalanceId))throw new InvalidOperationException("Saldo già ritirato");
            string reason=Req(r.Reason,"reason",300);string ev=Req(r.EvidenceRef,"evidence_ref");
            SqliteStore.Execute(c,tx,"INSERT INTO fm_fund_withdrawals_v0319(balance_id,portfolio_id,reason,evidence_ref,actor_id) VALUES(@p0,@p1,@p2,@p3,@p4)",r.BalanceId,r.PortfolioId,reason,ev,actor.Id);
            Log(c,tx,actor,r.PortfolioId,"fund",r.BalanceId,"WITHDRAW",ev+" · "+reason);
            return new{id=r.BalanceId,status="WITHDRAWN"};
        });

    private static object CapexInvoiced(SqliteConnection c,SqliteTransaction tx,long pid,int year,long? building)
    {
        var r=SqliteStore.Row(c,tx,"""
            SELECT COUNT(*) AS n,COALESCE(SUM(a.allocated_rappen),0) AS total
            FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id
            WHERE a.fiscal_year=@p0 AND l.cost_type='CAPEX' AND (@p2 IS NULL OR a.building_id=@p2)
              AND EXISTS(SELECT 1 FROM fm_resource_scopes sc WHERE sc.resource_type='document' AND sc.resource_id=l.document_id AND sc.portfolio_id=@p1)
            """,year,pid,building);
        return new{year,rows=L(r?["n"]),amount_chf=Chf(L(r?["total"]))};
    }
    /// <summary>One read for the whole page: every building of the portfolio, the detail of one building when asked, and the plan.</summary>
    public object Board(Actor actor,long pid,long? building)
    {
        string today=Today();int thisYear=DateTime.Today.Year;int lastYear=thisYear+HorizonYears-1;
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        var scale=Scale.Select(s=>new{grade=s.Grade,label=s.Label}).ToList();
        var elementList=Elements.Select(e=>new{code=e.Code,label=e.Label}).ToList();
        if(!Ready(c,tx))return new{portfolio_id=pid,as_of=today,ready=false,reason=MissingSchema,scale,elements=elementList};
        var members=SqliteStore.Rows(c,tx,"""
            SELECT DISTINCT b.id,b.name,b.municipality FROM portfolio_buildings pb JOIN buildings b ON b.id=pb.building_id
            WHERE pb.portfolio_id=@p0 AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1) ORDER BY b.name,b.id
            """,pid,today);
        var names=members.ToDictionary(m=>L(m["id"]),m=>(string?)m["name"]??"");
        if(building is long wanted&&!names.ContainsKey(wanted))throw new UnauthorizedAccessException("Edificio non presente nel portafoglio");
        // Components with the last assessment and the life-cycle data in force. A grade typed when the component was
        // registered (assets.condition_grade) is shown as "initial" until a dated assessment replaces it.
        var assets=SqliteStore.Rows(c,tx,"""
            SELECT a.id,a.building_id,a.name,a.condition_grade AS initial_grade,a.inspected_on AS initial_on,sp.criticality,
              v.grade,v.assessed_on,v.assessor,v.note,
              lc.installed_year,lc.expected_life_years,lc.replacement_cost_rappen,lc.basis,
              CAST(substr(sp.installed_on,1,4) AS INTEGER) AS spec_year
            FROM assets a
            LEFT JOIN fm_asset_specs_v030 sp ON sp.asset_id=a.id
            LEFT JOIN fm_condition_assessments_v0318 v ON v.id=(SELECT x.id FROM fm_condition_assessments_v0318 x
              WHERE x.asset_id=a.id AND x.portfolio_id=@p0 ORDER BY x.assessed_on DESC,x.id DESC LIMIT 1)
            LEFT JOIN fm_asset_lifecycle_v0318 lc ON lc.id=(SELECT y.id FROM fm_asset_lifecycle_v0318 y
              WHERE y.asset_id=a.id AND y.portfolio_id=@p0 ORDER BY y.id DESC LIMIT 1)
            WHERE EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='asset' AND s.resource_id=a.id AND s.portfolio_id=@p0)
            ORDER BY a.name,a.id
            """,pid).Where(a=>names.ContainsKey(L(a["building_id"]))).ToList();
        var elementRows=SqliteStore.Rows(c,tx,"""
            SELECT v.building_id,v.element_code,v.grade,v.assessed_on,v.assessor,v.note FROM fm_condition_assessments_v0318 v
            WHERE v.portfolio_id=@p0 AND v.element_code IS NOT NULL AND v.id=(SELECT x.id FROM fm_condition_assessments_v0318 x
              WHERE x.portfolio_id=v.portfolio_id AND x.building_id=v.building_id AND x.element_code=v.element_code ORDER BY x.assessed_on DESC,x.id DESC LIMIT 1)
            """,pid).Where(e=>names.ContainsKey(L(e["building_id"]))).ToList();
        var items=SqliteStore.Rows(c,tx,"""
            SELECT i.id,i.building_id,i.asset_id,a.name AS asset_name,i.title,i.planned_year,i.amount_rappen,i.priority,i.reason,i.status,i.evidence_ref,
              i.created_by,i.created_at,COALESCE(NULLIF(u.display_name,''),u.username) AS created_by_name,
              (SELECT w.evidence_ref FROM fm_investment_events_v0318 w WHERE w.item_id=i.id AND w.action='WITHDRAW' LIMIT 1) AS withdrawn_note,
              d.completed_on,d.actual_rappen,d.work_order_id,d.evidence_ref AS completion_ref
            FROM fm_investment_items_v0318 i LEFT JOIN assets a ON a.id=i.asset_id LEFT JOIN fm_users u ON u.id=i.created_by
            LEFT JOIN fm_investment_completions_v0319 d ON d.item_id=i.id
            WHERE i.portfolio_id=@p0 ORDER BY i.planned_year,i.id
            """,pid).Where(i=>names.ContainsKey(L(i["building_id"]))).ToList();
        // Fund balances of THIS portfolio only, withdrawn ones excluded. The latest by date is the one shown.
        var fundRows=SqliteStore.Rows(c,tx,"""
            SELECT f.id,f.building_id,f.as_of,f.balance_rappen,f.document_ref,f.created_by,
              (SELECT w.reason FROM fm_fund_withdrawals_v0319 w WHERE w.balance_id=f.id) AS withdrawn_reason
            FROM fm_fund_balances_v0319 f WHERE f.portfolio_id=@p0 ORDER BY f.as_of DESC,f.id DESC
            """,pid).Where(f=>names.ContainsKey(L(f["building_id"]))).ToList();
        var funds=new Dictionary<long,Dictionary<string,object?>>();
        foreach(var f in fundRows)if(f["withdrawn_reason"] is not string)funds.TryAdd(L(f["building_id"]),f);
        string staleBefore=DateOnly.FromDateTime(DateTime.Today).AddYears(-ReviewAfterYears).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        static string? On(Dictionary<string,object?> a)=>(a["grade"] is null or DBNull?a["initial_on"]:a["assessed_on"]) as string;
        bool Stale(string? on)=>on is not null&&string.CompareOrdinal(on,staleBefore)<0;
        // Beyond the stated life is a reason to look again, not a verdict: a component assessed in or after its end-of-life
        // year and found in order (grade 1-3) is "confirmed in service"; one never looked at since is "to be re-assessed".
        string LifeStatus(Dictionary<string,object?> a)
        {
            if(N(a["installed_year"]) is not long iy||N(a["expected_life_years"]) is not long ly)return "UNKNOWN";
            long end=iy+ly;if(end>thisYear)return "WITHIN";
            bool dated=a["grade"] is not(null or DBNull)&&a["assessed_on"] is string on&&on.Length>=4&&
                int.TryParse(on.AsSpan(0,4),NumberStyles.None,CultureInfo.InvariantCulture,out int year)&&year>=end;
            return dated?"PAST_ASSESSED":"PAST_UNCHECKED";
        }
        // 2 = intervention needed, 1 = to be planned or looked at again, 0 = in order.
        int Severity(Dictionary<string,object?> a)
        {
            int? g=Grade(a);string life=LifeStatus(a);
            if(g>=5||(g==4&&life!="WITHIN"&&life!="UNKNOWN"))return 2;
            return g==4||life=="PAST_UNCHECKED"?1:0;
        }
        // One component as the page reads it. End of life = stated year + stated life: an addition of two statements, labelled as such.
        static int? Grade(Dictionary<string,object?> a)=>(int?)N(a["grade"])??(int?)N(a["initial_grade"]);
        object Component(Dictionary<string,object?> a)
        {
            int? installed=(int?)N(a["installed_year"]);int? life=(int?)N(a["expected_life_years"]);int? end=installed+life;
            return new{asset_id=L(a["id"]),building_id=L(a["building_id"]),name=a["name"],criticality=a["criticality"]??"UNASSESSED",
                grade=Grade(a),grade_source=a["grade"] is null or DBNull?(a["initial_grade"] is null or DBNull?null:"INITIAL"):"ASSESSMENT",
                assessed_on=a["grade"] is null or DBNull?a["initial_on"]:a["assessed_on"],assessor=a["assessor"],note=a["note"],
                installed_year=installed,installed_year_from_sheet=installed is null?(int?)N(a["spec_year"]):null,expected_life_years=life,end_of_life_year=end,
                age_years=installed is int iy?thisYear-iy:(int?)null,
                life_used_percent=installed is int i2&&life is int l2?Math.Round((thisYear-i2)*100m/l2,0):(decimal?)null,
                past_end_of_life=end is int e&&e<=thisYear,life_status=LifeStatus(a),severity=Severity(a),stale=Stale(On(a)),
                replacement_cost_chf=N(a["replacement_cost_rappen"]) is long rc?Chf(rc):(decimal?)null,lifecycle_basis=a["basis"]};
        }
        bool Withdrawn(Dictionary<string,object?> i)=>i["withdrawn_note"] is string;
        bool Completed(Dictionary<string,object?> i)=>i["completed_on"] is string;
        // What still has to happen: neither withdrawn nor already carried out.
        bool Live(Dictionary<string,object?> i)=>!Withdrawn(i)&&!Completed(i);
        var summary=members.Select(m=>
        {
            long bid=L(m["id"]);
            var mine=assets.Where(a=>L(a["building_id"])==bid).ToList();
            var els=elementRows.Where(e=>L(e["building_id"])==bid).ToList();
            // Components and building elements are counted apart: a lift graded as a component and as the element
            // "Ascensori" is the same object seen twice, and one distribution would count it twice.
            var compGrades=mine.Select(Grade).Where(g=>g is not null).Select(g=>g!.Value).ToList();
            var elGrades=els.Select(e=>(int)L(e["grade"])).ToList();
            int? worst=compGrades.Concat(elGrades).Cast<int?>().DefaultIfEmpty(null).Max();
            int severity=Math.Max(mine.Select(Severity).DefaultIfEmpty(0).Max(),elGrades.Count==0?0:elGrades.Max()>=5?2:elGrades.Max()==4?1:0);
            long approved=0,draft=0,overdue=0;
            foreach(var i in items.Where(i=>L(i["building_id"])==bid&&Live(i)))
            {
                long y=L(i["planned_year"]);bool ok=(string?)i["status"]=="APPROVED";
                if(y<thisYear){if(ok)overdue+=L(i["amount_rappen"]);continue;}
                if(y>lastYear)continue;
                if(ok)approved+=L(i["amount_rappen"]);else draft+=L(i["amount_rappen"]);
            }
            funds.TryGetValue(bid,out var fund);
            return (object)new{id=bid,name=m["name"],municipality=m["municipality"],components=mine.Count,
                unassessed=mine.Count(a=>Grade(a) is null),assessed_elements=els.Count,
                grades=Enumerable.Range(1,5).Select(g=>compGrades.Count(x=>x==g)).ToArray(),
                element_grades=Enumerable.Range(1,5).Select(g=>elGrades.Count(x=>x==g)).ToArray(),
                worst_grade=worst,past_end_of_life=mine.Count(a=>LifeStatus(a) is "PAST_ASSESSED" or "PAST_UNCHECKED"),
                past_unchecked=mine.Count(a=>LifeStatus(a)=="PAST_UNCHECKED"),
                stale_assessments=mine.Count(a=>Grade(a) is not null&&Stale(On(a)))+els.Count(e=>Stale(e["assessed_on"] as string)),
                state=worst is null&&severity==0?"NODATA":severity==2?"CRIT":severity==1?"WARN":"OK",
                plan_approved_chf=Chf(approved),plan_draft_chf=Chf(draft),plan_overdue_chf=Chf(overdue),
                fund_chf=fund is null?(decimal?)null:Chf(L(fund["balance_rappen"])),fund_as_of=fund?["as_of"],fund_document=fund?["document_ref"]};
        }).ToList();

        // The plan, year by year over the horizon. Next to it, what the stated service lives say will reach their end:
        // a list of facts already written down, not a forecast of what will have to be spent.
        var scoped=building is long only?items.Where(i=>L(i["building_id"])==only).ToList():items;
        var scopedAssets=building is long only2?assets.Where(a=>L(a["building_id"])==only2).ToList():assets;
        var years=Enumerable.Range(thisYear,HorizonYears).Select(y=>
        {
            long approved=0,draft=0;
            foreach(var i in scoped.Where(i=>Live(i)&&L(i["planned_year"])==y))
                if((string?)i["status"]=="APPROVED")approved+=L(i["amount_rappen"]);else draft+=L(i["amount_rappen"]);
            var ending=scopedAssets.Where(a=>N(a["installed_year"]) is long iy&&N(a["expected_life_years"]) is long ly&&
                iy+ly==y).ToList();
            return new{year=y,approved_chf=Chf(approved),draft_chf=Chf(draft),end_of_life_components=ending.Count,
                end_of_life_cost_chf=Chf(ending.Sum(a=>N(a["replacement_cost_rappen"])??0)),
                end_of_life_without_cost=ending.Count(a=>N(a["replacement_cost_rappen"]) is null)};
        }).ToList();
        object? selected=null;
        if(building is long sel)
        {
            var latest=elementRows.Where(e=>L(e["building_id"])==sel).ToDictionary(e=>(string)e["element_code"]!);
            selected=new
            {
                building_id=sel,name=names[sel],
                components=assets.Where(a=>L(a["building_id"])==sel).Select(Component).ToList(),
                elements=Elements.Select(e=>latest.TryGetValue(e.Code,out var v)
                    ?new{code=e.Code,label=e.Label,grade=(int?)L(v["grade"]),assessed_on=v["assessed_on"],assessor=v["assessor"],note=v["note"],stale=Stale(v["assessed_on"] as string)}
                    :new{code=e.Code,label=e.Label,grade=(int?)null,assessed_on=(object?)null,assessor=(object?)null,note=(object?)null,stale=false}).ToList(),
                fund_history=fundRows.Where(f=>L(f["building_id"])==sel).Take(8).Select(f=>new{id=L(f["id"]),as_of=f["as_of"],balance_chf=Chf(L(f["balance_rappen"])),
                    document_ref=f["document_ref"],withdrawn=f["withdrawn_reason"] is string,withdrawn_reason=f["withdrawn_reason"],
                    can_withdraw=f["withdrawn_reason"] is not string&&actor.Role!="ANALYST"}).ToList()
            };
        }
        return new
        {
            portfolio_id=pid,as_of=today,ready=true,scale,elements=elementList,horizon=new{from=thisYear,to=lastYear},review_after_years=ReviewAfterYears,
            // Investments actually invoiced in the current year, as the Costi page sees them: the bridge between plan and accounts.
            capex_invoiced=CapexInvoiced(c,tx,pid,thisYear,building),
            buildings=summary,selected,
            plan=new
            {
                years,
                // Components whose stated life ended before this year: said apart, not piled onto the current year.
                already_past=new{components=scopedAssets.Count(a=>N(a["installed_year"]) is long iy&&N(a["expected_life_years"]) is long ly&&iy+ly<thisYear),
                    cost_chf=Chf(scopedAssets.Where(a=>N(a["installed_year"]) is long iy&&N(a["expected_life_years"]) is long ly&&iy+ly<thisYear).Sum(a=>N(a["replacement_cost_rappen"])??0))},
                overdue_chf=Chf(scoped.Where(i=>Live(i)&&(string?)i["status"]=="APPROVED"&&L(i["planned_year"])<thisYear).Sum(i=>L(i["amount_rappen"]))),
                completed_chf=Chf(scoped.Where(Completed).Sum(i=>N(i["actual_rappen"])??0)),
                items=scoped.Select(i=>new{id=L(i["id"]),building_id=L(i["building_id"]),building=names[L(i["building_id"])],asset_id=N(i["asset_id"]),
                    asset=i["asset_name"],title=i["title"],planned_year=(int)L(i["planned_year"]),amount_chf=Chf(L(i["amount_rappen"])),priority=i["priority"],
                    reason=i["reason"],status=Withdrawn(i)?"WITHDRAWN":Completed(i)?"COMPLETED":i["status"],withdrawn_note=i["withdrawn_note"],evidence_ref=i["evidence_ref"],
                    completed_on=i["completed_on"],actual_chf=N(i["actual_rappen"]) is long ar?Chf(ar):(decimal?)null,work_order_id=N(i["work_order_id"]),completion_ref=i["completion_ref"],
                    overdue=Live(i)&&(string?)i["status"]=="APPROVED"&&L(i["planned_year"])<thisYear,
                    can_complete=Live(i)&&(string?)i["status"]=="APPROVED"&&actor.Role!="ANALYST",
                    created_by_name=i["created_by_name"],created_at=i["created_at"],
                    can_approve=Live(i)&&(string?)i["status"]=="DRAFT"&&actor.Role!="ANALYST"&&L(i["created_by"])!=actor.Id,
                    can_withdraw=Live(i)&&actor.Role!="ANALYST"&&((string?)i["status"]=="DRAFT"||L(i["created_by"])!=actor.Id)}).ToList()
            },
            note="Voti, vite utili e costi sono dichiarati da una persona con riferimento a una prova. Il programma somma e confronta, non stima."
        };
    }
}
