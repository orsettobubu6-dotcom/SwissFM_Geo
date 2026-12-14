using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SwissFm.Application;

public sealed record PortfolioCreate(string Name);
/// <summary>v0.4.3: add to a portfolio a building read from the federal register by EGID.</summary>
/// <summary>v0.4.4: the administrator corrects the date from which a building is in a portfolio.</summary>
public sealed record MembershipStart(long PortfolioId,long BuildingId,string ValidFrom,string? EvidenceRef);
public sealed record BuildingRemove(long PortfolioId,long BuildingId);
public sealed record BuildingAdd(long PortfolioId,long Egid,string? Name,string? ValidFrom,string? EvidenceRef);
/// <summary>v0.4.26: what the federal register says about a building that this database does not know yet (read by the caller).</summary>
public sealed record NewBuildingFacts(string Name,string? Municipality,string? Canton,int? ConstructionYear,double? FootprintM2,
    double? East,double? North,double? Lon,double? Lat,string? ReferenceDate,string? CoordinateSource);
/// <summary>v0.4.26: the register answered but without a usable value (status 502, like a register error).</summary>
public sealed class RegistryDataException:Exception{public int Status{get;}public RegistryDataException(int status,string message):base(message){Status=status;}}
public sealed record MembershipCreate(long PortfolioId,long BuildingId,string ValidFrom,string? ValidTo,string EvidenceRef);
public sealed record MembershipClose(long PortfolioId,long MembershipId,string ValidTo,string EvidenceRef);
public sealed record AreaCreate(long PortfolioId,long BuildingId,string AreaCode,double AreaM2,
    string ValidFrom,string VerificationStatus,string SourceDocument);
public sealed record AreaClose(long PortfolioId,long AreaId,string ValidTo,string EvidenceRef);
public sealed record MeterCreate(long PortfolioId,long BuildingId,string MeterCode,string Vector,string Unit,string SourceRef);
public sealed record ContractCreate(long PortfolioId,long BuildingId,string ServiceCode,string Provider,
    string ContractRef,string ValidFrom,string? ValidTo,string DocumentRef,string? Notes);
public sealed record ControlCreate(long PortfolioId,long BuildingId,long? AssetId,string Title,
    string? CheckedOn,string? DueOn,string Result,string DocumentRef,string? StandardRef,string? Notes);

public sealed class FacilityService
{
    private readonly SqliteStore db;
    public FacilityService(SqliteStore db) => this.db=db;
    private static string Req(string? v,string k,int max=240)=>DomainRules.Required(v,k,max);
    private static string? OptionalDate(string? value,string name,int horizonYears=DomainRules.FutureYears)
        // v0.4.19: an inspection has already happened: not in the future (it accepted up to 30 years ahead)
        =>string.IsNullOrWhiteSpace(value)?null:DomainRules.Date(value,name,DomainRules.MayBeFuture(name),horizonYears).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    public object CreatePortfolio(Actor actor,PortfolioCreate dto)
    {
        if(actor.Role!="ADMIN") throw new UnauthorizedAccessException("Operazione riservata all'amministratore.");
        var name=Req(dto.Name,"name",160);
        return db.Transaction<object>((c,tx)=>
        {
            long id=SqliteStore.Execute(c,tx,"INSERT INTO portfolios(name) VALUES(@p0)",name);
            AuthService.Log(c,tx,actor.Id,"NET_CREATE_PORTFOLIO","OK");
            return new {id};
        });
    }
    private static string IsoToday=>DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    /// <summary>The checks that need no database, shared by <see cref="AddNeedsRegistry"/> and <see cref="AddBuilding"/>.</summary>
    private static DateOnly CheckAdd(Actor actor,BuildingAdd dto,string idempotencyKey)
    {
        // v0.4.29: the manager adds too, but only to a portfolio assigned to him (checked against the database by RequireAddRight)
        if(actor.Role is not ("ADMIN" or "MANAGER")) throw new UnauthorizedAccessException("Solo l'amministratore o il responsabile del portafoglio può aggiungere edifici");
        if(dto.Egid<1||dto.Egid>=10_000_000_000L) throw new ArgumentException("EGID non valido");
        if(idempotencyKey is null||idempotencyKey.Length<16||idempotencyKey.Length>96) throw new ArgumentException("Idempotency-Key richiesta");
        // v0.4.26: same rule and sentence as SetMembershipStart (a date in the future would hide the building: CanBuilding needs valid_from<=today)
        var from=string.IsNullOrWhiteSpace(dto.ValidFrom)?new DateOnly(DateTime.Today.Year,1,1):DomainRules.Date(dto.ValidFrom,"valid_from",true);
        if(from.Year<2000||from>DateOnly.FromDateTime(DateTime.Today)) throw new ArgumentException("Data d'ingresso: non nel futuro e non prima del 2000");
        return from;
    }
    private const string AddAction="add-building";
    private const string RemoveAction="remove-building";
    /// <summary>v0.4.29: a manager acts only on his own portfolios (403 otherwise, before anything else is said about the portfolio).</summary>
    private static void RequireAddRight(SqliteConnection c,SqliteTransaction? tx,Actor actor,long portfolioId)
    {
        if(actor.Role=="ADMIN") return;
        if(!AuthService.CanPortfolio(c,tx,actor,portfolioId,true)) throw new UnauthorizedAccessException("Portafoglio non assegnato: puoi aggiungere edifici solo ai tuoi portafogli");
    }
    /// <summary>
    /// v0.4.26: does this add need the federal register? No when the same request was already answered (idempotent replay) or the
    /// EGID is already in <c>buildings</c>: the route then does not call the register at all. Same refusals as <see cref="AddBuilding"/>.
    /// </summary>
    public bool AddNeedsRegistry(Actor actor,BuildingAdd dto,string idempotencyKey,string requestHash)
    {
        CheckAdd(actor,dto,idempotencyKey);
        using var c=db.Read();
        RequireAddRight(c,null,actor,dto.PortfolioId);
        if(!SqliteStore.Exists(c,null,"SELECT 1 FROM portfolios WHERE id=@p0",dto.PortfolioId)) throw new KeyNotFoundException("Portafoglio assente");
        var prior=SqliteStore.Row(c,null,"SELECT request_hash FROM fm_idempotency WHERE actor_user_id=@p0 AND action=@p1 AND request_key=@p2",actor.Id,AddAction,idempotencyKey);
        if(prior is not null)
        {
            if((string)prior["request_hash"]! != requestHash) throw new InvalidOperationException("Idempotency-Key non riutilizzabile con payload diverso");
            return false;
        }
        return !SqliteStore.Exists(c,null,"SELECT 1 FROM buildings WHERE egid=@p0",dto.Egid);
    }
    /// <summary>
    /// v0.4.3: registers the building (if this database does not know the EGID yet) and puts it in the portfolio, in one transaction.
    /// v0.4.26: a known building needs no register data (<paramref name="facts"/> null) and keeps its saved name, municipality and position;
    /// the register values of a new one are passed in by the caller, which has just read them online; nothing is invented here.
    /// Idempotent per user and key (like CreateAsset): same key and body, same answer; same key and another body, refused.
    /// </summary>
    public object AddBuilding(Actor actor,BuildingAdd dto,string idempotencyKey,string requestHash,NewBuildingFacts? facts)
    {
        var from=CheckAdd(actor,dto,idempotencyKey);
        string iso=from.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        return db.Transaction<object>((c,tx)=>
        {
            RequireAddRight(c,tx,actor,dto.PortfolioId);
            if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolios WHERE id=@p0",dto.PortfolioId)) throw new KeyNotFoundException("Portafoglio assente");
            var prior=SqliteStore.Row(c,tx,"SELECT request_hash,response_json FROM fm_idempotency WHERE actor_user_id=@p0 AND action=@p1 AND request_key=@p2",actor.Id,AddAction,idempotencyKey);
            if(prior is not null)
            {
                if((string)prior["request_hash"]! != requestHash) throw new InvalidOperationException("Idempotency-Key non riutilizzabile con payload diverso");
                return JsonSerializer.Deserialize<JsonElement>((string)prior["response_json"]!);
            }
            var known=SqliteStore.Rows(c,tx,"SELECT id,name,lv95_e,lv95_n,lat,lon FROM buildings WHERE egid=@p0",dto.Egid);
            bool created=known.Count==0;
            long building;string name;bool located;string? coordinateSource=null;
            if(created)
            {
                if(facts is null) throw new InvalidOperationException("Edificio non ancora nella banca dati: servono i dati del registro federale");
                // The municipality is the register's own field. Without it the building is not added: the postal locality is not a municipality.
                if(string.IsNullOrWhiteSpace(facts.Municipality)) throw new RegistryDataException(502,"Il registro federale non indica il Comune di questo edificio: non è stato aggiunto");
                name=string.IsNullOrWhiteSpace(dto.Name)?Req(facts.Name,"name",160):Req(dto.Name,"name",160);
                located=facts.East is >=2_400_000 and <=2_900_000&&facts.North is >=1_000_000 and <=1_400_000&&facts.Lat is >=45 and <=48&&facts.Lon is >=5 and <=12;
                coordinateSource=located?facts.CoordinateSource:null;
                building=SqliteStore.Execute(c,tx,"""
                    INSERT INTO buildings(egid,name,municipality,canton,construction_year,footprint_m2,lv95_e,lv95_n,lat,lon,source,source_imported_at)
                    VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,'REA',CURRENT_TIMESTAMP)
                    """,dto.Egid,name,facts.Municipality.Trim(),(facts.Canton??"").Trim(),facts.ConstructionYear,facts.FootprintM2,
                    located?facts.East:null,located?facts.North:null,located?facts.Lat:null,located?facts.Lon:null);
            }
            else
            {
                // ADR 0004: the curated values stay; nothing from the register overwrites them.
                building=Convert.ToInt64(known[0]["id"],CultureInfo.InvariantCulture);
                name=(string)known[0]["name"]!;
                located=known[0]["lv95_e"] is not null&&known[0]["lv95_n"] is not null&&known[0]["lat"] is not null&&known[0]["lon"] is not null;
            }
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND removed_at IS NULL AND (valid_to IS NULL OR valid_to>=@p2)",
                dto.PortfolioId,building,iso))
                throw new InvalidOperationException("L'edificio è già in questo portafoglio");
            bool shared=!created&&SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolio_buildings WHERE portfolio_id<>@p0 AND building_id=@p1 AND (valid_to IS NULL OR valid_to>=@p2)",
                dto.PortfolioId,building,IsoToday);
            string evidence=string.IsNullOrWhiteSpace(dto.EvidenceRef)
                ?(created
                    ?"Registro federale REA, EGID "+dto.Egid.ToString(CultureInfo.InvariantCulture)+(facts!.ReferenceDate is null?"":", stato "+facts.ReferenceDate)
                    :"Edificio già nella banca dati, EGID "+dto.Egid.ToString(CultureInfo.InvariantCulture))
                :Req(dto.EvidenceRef,"evidence_ref");
            // v0.4.29: a building taken out with «Togli dal portafoglio» comes back on the same membership (its history is reactivated, not duplicated)
            var removed=created?null:SqliteStore.Row(c,tx,"SELECT id FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND removed_at IS NOT NULL ORDER BY valid_from DESC,id DESC LIMIT 1",dto.PortfolioId,building);
            long membership;bool reactivated=removed is not null;
            if(reactivated)
            {
                membership=Convert.ToInt64(removed!["id"],CultureInfo.InvariantCulture);
                SqliteStore.Execute(c,tx,"UPDATE portfolio_buildings SET valid_to=NULL,removed_at=NULL,removed_by=NULL,added_by=@p0,evidence_ref=@p1 WHERE id=@p2",actor.Id,evidence,membership);
            }
            else membership=SqliteStore.Execute(c,tx,"INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref,added_by) VALUES(@p0,@p1,@p2,NULL,@p3,@p4)",
                dto.PortfolioId,building,iso,evidence,actor.Id);
            AuthService.Log(c,tx,actor.Id,created?"NET_REGISTER_BUILDING":"NET_ASSIGN_BUILDING","OK");
            Activity(c,tx,dto.PortfolioId,membership,actor,reactivated?"MEMBERSHIP_REACTIVATED":"MEMBERSHIP_ADDED",evidence);
            var result=new {building_id=building,membership_id=membership,created,name,located,coordinate_source=coordinateSource,shared,reactivated};
            SqliteStore.Execute(c,tx,"INSERT INTO fm_idempotency(actor_user_id,action,request_key,request_hash,response_json) VALUES(@p0,@p1,@p2,@p3,@p4)",actor.Id,AddAction,idempotencyKey,requestHash,JsonSerializer.Serialize(result));
            return result;
        });
    }
    /// <summary>
    /// v0.4.26: for each EGID of the search results: is it in the database, in this portfolio, in another one. «In» = membership not closed
    /// before today (<c>valid_to IS NULL OR valid_to&gt;=today</c>, the rule <see cref="AddBuilding"/> applies). Administrator, or the manager of that portfolio (v0.4.29); 1 to 50 EGID.
    /// </summary>
    public object EgidStatus(Actor actor,long pid,string? egids)
    {
        if(actor.Role is not ("ADMIN" or "MANAGER")) throw new UnauthorizedAccessException("Solo l'amministratore o il responsabile del portafoglio può vedere lo stato degli EGID");
        var list=new List<long>();
        foreach(var part in (egids??"").Split(',',StringSplitOptions.TrimEntries))
        {
            if(!long.TryParse(part,NumberStyles.None,CultureInfo.InvariantCulture,out long egid)||egid<1||egid>=10_000_000_000L) throw new ArgumentException("EGID non valido");
            if(!list.Contains(egid)) list.Add(egid);
        }
        if(list.Count==0) throw new ArgumentException("EGID non valido");
        if(list.Count>50) throw new ArgumentException("Al massimo 50 EGID per richiesta");
        using var c=db.Read();
        RequireAddRight(c,null,actor,pid);
        if(!SqliteStore.Exists(c,null,"SELECT 1 FROM portfolios WHERE id=@p0",pid)) throw new KeyNotFoundException("Portafoglio assente");
        var items=new List<object>();
        foreach(long egid in list)
        {
            var row=SqliteStore.Row(c,null,"SELECT id FROM buildings WHERE egid=@p0",egid);
            bool inHere=false,inOther=false;
            if(row is not null)
            {
                long b=Convert.ToInt64(row["id"],CultureInfo.InvariantCulture);
                inHere=SqliteStore.Exists(c,null,"SELECT 1 FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND (valid_to IS NULL OR valid_to>=@p2)",pid,b,IsoToday);
                inOther=SqliteStore.Exists(c,null,"SELECT 1 FROM portfolio_buildings WHERE portfolio_id<>@p0 AND building_id=@p1 AND (valid_to IS NULL OR valid_to>=@p2)",pid,b,IsoToday);
            }
            items.Add(new{egid,known=row is not null,in_portfolio=inHere,in_other=inOther});
        }
        return new{items};
    }
    /// <summary>Since when (and until when) the building is in the portfolio; what the administrator sees before changing it.</summary>
    public object Membership(Actor actor,long pid,long bid)
    {
        using var c=db.Read();
        AuthService.RequireBuilding(c,null,actor,pid,bid);
        var row=SqliteStore.Row(c,null,"SELECT id,valid_from,valid_to,evidence_ref FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 ORDER BY valid_from DESC LIMIT 1",pid,bid)
            ??throw new KeyNotFoundException("Appartenenza assente");
        return new{portfolio_id=pid,building_id=bid,valid_from=row["valid_from"],valid_to=row["valid_to"],can_change=actor.Role=="ADMIN",can_remove=CanRemove(c,actor,pid,bid)};
    }
    /// <summary>
    /// v0.4.4: moves the start of the current membership. Earlier is always allowed (it only makes earlier years visible).
    /// Later is refused when a budget or an invoice already exists for a year that would fall outside: nothing may disappear from the pages.
    /// </summary>
    public object SetMembershipStart(Actor actor,MembershipStart dto)
    {
        if(actor.Role!="ADMIN") throw new UnauthorizedAccessException("Solo l'amministratore può cambiare la data d'ingresso");
        var from=DomainRules.Date(dto.ValidFrom,"valid_from",true);
        if(from.Year<2000||from>DateOnly.FromDateTime(DateTime.Today)) throw new ArgumentException("Data d'ingresso: non nel futuro e non prima del 2000");
        string iso=from.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        return db.Transaction<object>((c,tx)=>
        {
            var row=SqliteStore.Row(c,tx,"SELECT id,valid_from,valid_to FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 ORDER BY valid_from DESC LIMIT 1",dto.PortfolioId,dto.BuildingId)
                ??throw new KeyNotFoundException("L'edificio non è in questo portafoglio");
            long id=Convert.ToInt64(row["id"],CultureInfo.InvariantCulture);string old=(string)row["valid_from"]!;
            if(row["valid_to"] is string until&&string.CompareOrdinal(iso,until)>0) throw new ArgumentException("La data d'ingresso non può seguire la data d'uscita");
            if(SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND id<>@p2 AND (valid_to IS NULL OR valid_to>=@p3)",dto.PortfolioId,dto.BuildingId,id,iso))
                throw new InvalidOperationException("La nuova data si sovrappone a un periodo precedente dello stesso edificio in questo portafoglio");
            if(string.CompareOrdinal(iso,old)>0)
            {
                // Years that would no longer overlap the membership: every year strictly before the new start year.
                long hidden=SqliteStore.Count(c,tx,"""
                    SELECT (SELECT COUNT(*) FROM fm_budget_lines_v030 g WHERE g.portfolio_id=@p0 AND g.building_id=@p1 AND g.fiscal_year<@p2)
                         + (SELECT COUNT(*) FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id
                              WHERE a.building_id=@p1 AND a.fiscal_year<@p2 AND EXISTS(SELECT 1 FROM fm_resource_scopes sc
                                WHERE sc.resource_type='document' AND sc.resource_id=l.document_id AND sc.portfolio_id=@p0))
                    """,dto.PortfolioId,dto.BuildingId,from.Year);
                if(hidden>0) throw new InvalidOperationException($"Esistono {hidden} voci di budget o fatture per esercizi precedenti al {from.Year}: con questa data non comparirebbero più. La data non è stata cambiata.");
            }
            string evidence=string.IsNullOrWhiteSpace(dto.EvidenceRef)?"Data d'ingresso corretta dall'amministratore (prima: "+old+")":Req(dto.EvidenceRef,"evidence_ref");
            SqliteStore.Execute(c,tx,"UPDATE portfolio_buildings SET valid_from=@p0,evidence_ref=@p1 WHERE id=@p2",iso,evidence,id);
            AuthService.Log(c,tx,actor.Id,"NET_MEMBERSHIP_START","OK");
            return new{portfolio_id=dto.PortfolioId,building_id=dto.BuildingId,valid_from=iso,previous=old};
        });
    }
    private static void Activity(SqliteConnection c,SqliteTransaction tx,long pid,long membership,Actor actor,string operation,string evidence)
        =>SqliteStore.Execute(c,tx,"INSERT INTO fm_activity_log_v030(portfolio_id,resource_type,resource_id,actor_id,operation,evidence_ref) VALUES(@p0,'building_membership',@p1,@p2,@p3,@p4)",pid,membership,actor.Id,operation,evidence);
    private static string Yesterday=>DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static string Plural(long n,string one,string many)=>n.ToString(CultureInfo.InvariantCulture)+" "+(n==1?one:many);
    private static string JoinItalian(List<string> parts)=>parts.Count<=1?string.Concat(parts):string.Join(", ",parts.Take(parts.Count-1))+" e "+parts[^1];
    /// <summary>The current membership of the building in the portfolio (the rule of <see cref="AddBuilding"/>: not closed before today), or null.</summary>
    private static Dictionary<string,object?>? CurrentMembership(SqliteConnection c,SqliteTransaction? tx,long pid,long bid)
        =>SqliteStore.Row(c,tx,"SELECT id,valid_from,valid_to,added_by FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND valid_from<=@p2 AND (valid_to IS NULL OR valid_to>=@p2) ORDER BY valid_from DESC,id DESC LIMIT 1",pid,bid,IsoToday);
    /// <summary>
    /// v0.4.29: what ties the building to the portfolio's work. Interventions: work orders, maintenance plans, investment items.
    /// Costs: invoice lines allocated to it (documents of this portfolio), budget lines, legacy expenses, contracts, meter readings.
    /// Only what belongs to this portfolio counts (a shared building keeps the data of the other portfolios, which this removal does not touch).
    /// </summary>
    internal static (long Interventions,long Invoices,long Contracts,long Readings) Ties(SqliteConnection c,SqliteTransaction? tx,long pid,long bid)
    {
        long interventions=SqliteStore.Count(c,tx,"""
            SELECT (SELECT COUNT(*) FROM fm_work_orders_v030 WHERE portfolio_id=@p0 AND building_id=@p1)
                 + (SELECT COUNT(*) FROM fm_maintenance_plans_v030 WHERE portfolio_id=@p0 AND building_id=@p1)
                 + (SELECT COUNT(*) FROM fm_investment_items_v0318 WHERE portfolio_id=@p0 AND building_id=@p1)
            """,pid,bid);
        long invoices=SqliteStore.Count(c,tx,"""
            SELECT (SELECT COUNT(*) FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id
                      WHERE a.building_id=@p1 AND EXISTS(SELECT 1 FROM fm_resource_scopes sc WHERE sc.resource_type='document' AND sc.resource_id=l.document_id AND sc.portfolio_id=@p0))
                 + (SELECT COUNT(*) FROM fm_budget_lines_v030 WHERE portfolio_id=@p0 AND building_id=@p1)
                 + (SELECT COUNT(*) FROM expenses WHERE building_id=@p1)
            """,pid,bid);
        long contracts=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_contracts k JOIN fm_resource_scopes sc ON sc.resource_type='contract' AND sc.resource_id=k.id AND sc.portfolio_id=@p0 WHERE k.building_id=@p1",pid,bid);
        long readings=SqliteStore.Count(c,tx,"""
            SELECT (SELECT COUNT(*) FROM fm_meter_consumption r JOIN fm_meters m ON m.id=r.meter_id
                      WHERE m.building_id=@p1 AND EXISTS(SELECT 1 FROM fm_resource_scopes sc WHERE sc.resource_type='meter' AND sc.resource_id=m.id AND sc.portfolio_id=@p0))
                 + (SELECT COUNT(*) FROM fm_meter_indexes_v030 i JOIN fm_meters m ON m.id=i.meter_id WHERE i.portfolio_id=@p0 AND m.building_id=@p1)
                 + (SELECT COUNT(*) FROM energy_readings WHERE building_id=@p1)
            """,pid,bid);
        return (interventions,invoices,contracts,readings);
    }
    /// <summary>
    /// v0.4.29: the sentence and code that stop a MANAGER from taking this membership out, or null when he may (he added it, and nothing is tied to it).
    /// The administrator is never stopped. One place for the rule: <see cref="RemoveBuilding"/> enforces it, <see cref="Membership"/> tells the page.
    /// </summary>
    private static (string Code,string Sentence)? ManagerStop(SqliteConnection c,SqliteTransaction? tx,Actor actor,long pid,long bid,Dictionary<string,object?> membership)
    {
        if(actor.Role=="ADMIN") return null;
        if(membership["added_by"] is not long by||by!=actor.Id)
            return("REMOVE_NOT_ADDED_BY_YOU","Questo edificio non l'hai aggiunto tu: solo l'amministratore può toglierlo.");
        var t=Ties(c,tx,pid,bid);
        if(t.Interventions>0)
            return("REMOVE_HAS_INTERVENTIONS","L'edificio ha già "+Plural(t.Interventions,"intervento","interventi")+": solo l'amministratore può toglierlo.");
        var costs=new List<string>();
        if(t.Invoices>0) costs.Add(Plural(t.Invoices,"fattura o voce di costo","fatture o voci di costo"));
        if(t.Contracts>0) costs.Add(Plural(t.Contracts,"contratto","contratti"));
        if(t.Readings>0) costs.Add(Plural(t.Readings,"lettura","letture"));
        if(costs.Count>0)
            return("REMOVE_HAS_COSTS","L'edificio ha già "+JoinItalian(costs)+": solo l'amministratore può toglierlo.");
        return null;
    }
    private static bool CanRemove(SqliteConnection c,Actor actor,long pid,long bid)
    {
        if(actor.Role=="ADMIN") return true;
        if(actor.Role!="MANAGER") return false;
        var current=CurrentMembership(c,null,pid,bid);
        return current is not null&&ManagerStop(c,null,actor,pid,bid,current) is null;
    }
    /// <summary>
    /// v0.4.29 «Togli dal portafoglio»: the building is not deleted; its membership ends yesterday (<c>valid_to</c>, the filter every list, map and
    /// «Oggi» already applies) and records when and by whom (<c>removed_at</c>, <c>removed_by</c>); every earlier year stays readable. Adding it again
    /// reactivates the same membership. A MANAGER may take out only a building he added himself to one of his portfolios, and only while nothing is
    /// tied to it (<see cref="Ties"/>); anything else is for the ADMIN, with a 409 that says why. Idempotent per user and key, like the add.
    /// A membership that began today ended «yesterday» would be upside down: it is moved to yesterday as a zero-length period (it never counted).
    /// </summary>
    public object RemoveBuilding(Actor actor,BuildingRemove dto,string idempotencyKey,string requestHash)
    {
        if(actor.Role is not ("ADMIN" or "MANAGER")) throw new UnauthorizedAccessException("Solo l'amministratore o il responsabile del portafoglio può togliere edifici");
        if(dto.PortfolioId<1||dto.BuildingId<1) throw new ArgumentException("Portafoglio o edificio non valido");
        if(idempotencyKey is null||idempotencyKey.Length<16||idempotencyKey.Length>96) throw new ArgumentException("Idempotency-Key richiesta");
        return db.Transaction<object>((c,tx)=>
        {
            RequireAddRight(c,tx,actor,dto.PortfolioId);
            if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolios WHERE id=@p0",dto.PortfolioId)) throw new KeyNotFoundException("Portafoglio assente");
            var prior=SqliteStore.Row(c,tx,"SELECT request_hash,response_json FROM fm_idempotency WHERE actor_user_id=@p0 AND action=@p1 AND request_key=@p2",actor.Id,RemoveAction,idempotencyKey);
            if(prior is not null)
            {
                if((string)prior["request_hash"]! != requestHash) throw new InvalidOperationException("Idempotency-Key non riutilizzabile con payload diverso");
                return JsonSerializer.Deserialize<JsonElement>((string)prior["response_json"]!);
            }
            if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM buildings WHERE id=@p0",dto.BuildingId)) throw new KeyNotFoundException("Edificio assente");
            var m=CurrentMembership(c,tx,dto.PortfolioId,dto.BuildingId)
                ??throw new RuleConflictException("BUILDING_NOT_IN_PORTFOLIO","L'edificio non è in questo portafoglio (forse è già stato tolto).");
            if(ManagerStop(c,tx,actor,dto.PortfolioId,dto.BuildingId,m) is {} stop) throw new RuleConflictException(stop.Code,stop.Sentence);
            long id=Convert.ToInt64(m["id"],CultureInfo.InvariantCulture);string from=(string)m["valid_from"]!,yesterday=Yesterday;
            string today=IsoToday;
            if(string.CompareOrdinal(from,yesterday)<=0)
                SqliteStore.Execute(c,tx,"UPDATE portfolio_buildings SET valid_to=@p0,removed_at=@p1,removed_by=@p2 WHERE id=@p3",yesterday,today,actor.Id,id);
            else
            {
                if(SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND valid_from=@p2 AND id<>@p3",dto.PortfolioId,dto.BuildingId,yesterday,id))
                    throw new RuleConflictException("REMOVE_PERIOD_CONFLICT","Per questo edificio esiste già un periodo di ieri nel portafoglio: non si può togliere oggi. Riprovare domani o chiedere all'amministratore.");
                SqliteStore.Execute(c,tx,"UPDATE portfolio_buildings SET valid_from=@p0,valid_to=@p0,removed_at=@p1,removed_by=@p2 WHERE id=@p3",yesterday,today,actor.Id,id);
            }
            string evidence="Tolto dal portafoglio il "+today+" da "+actor.Username+(string.CompareOrdinal(from,yesterday)<=0?"":" (ingresso del "+from+" nello stesso giorno)");
            AuthService.Log(c,tx,actor.Id,"NET_REMOVE_BUILDING","OK");
            Activity(c,tx,dto.PortfolioId,id,actor,"MEMBERSHIP_REMOVED",evidence);
            var result=new{building_id=dto.BuildingId,portfolio_id=dto.PortfolioId,membership_id=id,removed=true,removed_on=today,valid_to=yesterday};
            SqliteStore.Execute(c,tx,"INSERT INTO fm_idempotency(actor_user_id,action,request_key,request_hash,response_json) VALUES(@p0,@p1,@p2,@p3,@p4)",actor.Id,RemoveAction,idempotencyKey,requestHash,JsonSerializer.Serialize(result));
            return result;
        });
    }
    public object AssignBuilding(Actor actor,MembershipCreate dto)
    {
        if(actor.Role!="ADMIN") throw new UnauthorizedAccessException("Operazione riservata all'amministratore.");
        var from=DomainRules.Date(dto.ValidFrom,"valid_from",true);
        var to=OptionalDate(dto.ValidTo,"valid_to");
        if(to is not null && string.CompareOrdinal(to,dto.ValidFrom)<0) throw new ArgumentException("Periodo di assegnazione invertito");
        var evidence=Req(dto.EvidenceRef,"evidence_ref");
        return db.Transaction<object>((c,tx)=>
        {
            if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM portfolios WHERE id=@p0",dto.PortfolioId) ||
               !SqliteStore.Exists(c,tx,"SELECT 1 FROM buildings WHERE id=@p0",dto.BuildingId))
                throw new KeyNotFoundException("Portafoglio o edificio assente");
            if(SqliteStore.Exists(c,tx,"""
                SELECT 1 FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1
                 AND valid_from<=COALESCE(@p2,'9999-12-31') AND (valid_to IS NULL OR valid_to>=@p3)
                """,dto.PortfolioId,dto.BuildingId,to,dto.ValidFrom))
                throw new InvalidOperationException("Appartenenza temporalmente sovrapposta");
            long id=SqliteStore.Execute(c,tx,"""
              INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,valid_to,evidence_ref,added_by)
              VALUES(@p0,@p1,@p2,@p3,@p4,@p5)
              """,dto.PortfolioId,dto.BuildingId,from.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),to,evidence,actor.Id);
            AuthService.Log(c,tx,actor.Id,"NET_ASSIGN_BUILDING","OK");
            return new {id};
        });
    }
    public object CloseMembership(Actor actor,MembershipClose dto)
    {
        if(actor.Role!="ADMIN") throw new UnauthorizedAccessException("Operazione riservata all'amministratore.");
        var end=DomainRules.Date(dto.ValidTo,"valid_to",true);
        var evidence=Req(dto.EvidenceRef,"evidence_ref");
        return db.Transaction<object>((c,tx)=>
        {
            var r=SqliteStore.Row(c,tx,"SELECT * FROM portfolio_buildings WHERE id=@p0 AND portfolio_id=@p1",dto.MembershipId,dto.PortfolioId);
            if(r is null || r["valid_to"] is not null || end.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture).CompareTo((string)r["valid_from"]!)<0)
                throw new InvalidOperationException("Membership già chiusa o data invalida");
            SqliteStore.Execute(c,tx,"UPDATE portfolio_buildings SET valid_to=@p0 WHERE id=@p1",end.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),dto.MembershipId);
            AuthService.Log(c,tx,actor.Id,"NET_CLOSE_MEMBERSHIP:"+dto.MembershipId,"OK:"+evidence[..Math.Min(80,evidence.Length)]);
            return new {id=dto.MembershipId,status="CLOSED"};
        });
    }
    public object AddArea(Actor actor,AreaCreate dto)
    {
        if(dto.AreaCode is not ("SIA416_GF" or "SIA416_NF" or "EBF") ||
           dto.VerificationStatus is not ("PENDING" or "VERIFIED") ||
           !double.IsFinite(dto.AreaM2) || dto.AreaM2<=0 || dto.AreaM2>50_000_000)
            throw new ArgumentException("Superficie non valida");
        var from=DomainRules.Date(dto.ValidFrom,"valid_from",true);
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,dto.PortfolioId,dto.BuildingId,true);
            if(dto.VerificationStatus=="VERIFIED" && SqliteStore.Exists(c,tx,"""
                SELECT 1 FROM building_areas a WHERE a.building_id=@p0 AND a.area_code=@p1
                AND a.verification_status='VERIFIED' AND a.valid_from<= '9999-12-31'
                AND (a.valid_to IS NULL OR a.valid_to>=@p2)
                """,dto.BuildingId,dto.AreaCode,dto.ValidFrom))
                throw new InvalidOperationException("Superficie verificata sovrapposta");
            long id=SqliteStore.Execute(c,tx,"""
              INSERT INTO building_areas(building_id,area_code,area_m2,valid_from,verification_status,source_document)
              VALUES(@p0,@p1,@p2,@p3,@p4,@p5)
              """,dto.BuildingId,dto.AreaCode,dto.AreaM2,from.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),dto.VerificationStatus,
                Req(dto.SourceDocument,"source_document"));
            AuthService.Scope(c,tx,"area",id,dto.PortfolioId,actor,dto.SourceDocument);
            return new {id};
        });
    }
    public object CloseArea(Actor actor,AreaClose dto)
    {
        var date=DomainRules.Date(dto.ValidTo,"valid_to",true);
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,dto.PortfolioId,true);
            AuthService.RequireResource(c,tx,"area",dto.AreaId,dto.PortfolioId);
            var row=SqliteStore.Row(c,tx,"SELECT building_id,valid_from,valid_to FROM building_areas WHERE id=@p0",dto.AreaId);
            if(row is null || row["valid_to"] is not null ||
                string.CompareOrdinal(date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),(string)row["valid_from"]!)<0)
                throw new InvalidOperationException("Superficie già chiusa o data non valida");
            AuthService.RequireBuilding(c,tx,actor,dto.PortfolioId,Convert.ToInt64(row["building_id"],CultureInfo.InvariantCulture),true);
            SqliteStore.Execute(c,tx,"UPDATE building_areas SET valid_to=@p0 WHERE id=@p1",dto.ValidTo,dto.AreaId);
            AuthService.Log(c,tx,actor.Id,"NET_CLOSE_AREA:"+dto.AreaId,"OK:"+Req(dto.EvidenceRef,"evidence_ref"));
            return new {id=dto.AreaId,status="CLOSED"};
        });
    }
    public object CreateAsset(Actor actor,CreateAsset dto,string idempotencyKey,string requestHash)
        => db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,dto.PortfolioId,dto.BuildingId,true);
            if (idempotencyKey.Length<16 || idempotencyKey.Length>96) throw new ArgumentException("Idempotency-Key richiesta");
            var prior=SqliteStore.Row(c,tx,"SELECT request_hash,response_json FROM fm_idempotency WHERE actor_user_id=@p0 AND action='create-asset' AND request_key=@p1",
                actor.Id,idempotencyKey);
            if(prior!=null)
            {
                if((string)prior["request_hash"]! != requestHash) throw new InvalidOperationException("Idempotency-Key non riutilizzabile con payload diverso");
                return JsonSerializer.Deserialize<JsonElement>((string)prior["response_json"]!);
            }
            if(dto.ConditionGrade is <1 or >5) throw new ArgumentException("Voto tecnico: intero 1-5");
            string? inspected=OptionalDate(dto.InspectedOn,"inspected_on");
            long id=SqliteStore.Execute(c,tx,"""
               INSERT INTO assets(building_id,name,condition_grade,inspected_on,evidence_ref)
               VALUES(@p0,@p1,@p2,@p3,@p4)
               """,dto.BuildingId,Req(dto.Name,"name",160),dto.ConditionGrade,inspected,
                Req(dto.EvidenceRef,"evidence_ref"));
            AuthService.Scope(c,tx,"asset",id,dto.PortfolioId,actor,dto.EvidenceRef);
            var result=new {id};
            SqliteStore.Execute(c,tx,"INSERT INTO fm_idempotency(actor_user_id,action,request_key,request_hash,response_json) VALUES(@p0,'create-asset',@p1,@p2,@p3)",actor.Id,idempotencyKey,requestHash,JsonSerializer.Serialize(result));
            return result;
        });
    public object CreateMeter(Actor actor,MeterCreate dto)
    {
        var vector=Req(dto.Vector,"vector",20);
        string unit=Req(dto.Unit,"unit",10);
        bool valid=vector switch {"electricity" or "heat"=>unit=="kWh", "water"=>unit=="m3",
            "gas"=>unit is "m3" or "kWh", "oil"=>unit=="L", _=>false};
        if(!valid) throw new ArgumentException("Vettore e unità non compatibili");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,dto.PortfolioId,dto.BuildingId,true);
            long id=SqliteStore.Execute(c,tx,"""
               INSERT INTO fm_meters(building_id,meter_code,vector,unit,source_ref) VALUES(@p0,@p1,@p2,@p3,@p4)
               """,dto.BuildingId,Req(dto.MeterCode,"meter_code",80),vector,unit,Req(dto.SourceRef,"source_ref"));
            AuthService.Scope(c,tx,"meter",id,dto.PortfolioId,actor,dto.SourceRef);
            return new {id};
        });
    }
    public object AddMeterReading(Actor actor,MeterReading dto)
    {
        var start=DomainRules.Date(dto.PeriodStart,"period_start");
        var end=DomainRules.Date(dto.PeriodEnd,"period_end");
        if(end<start) throw new ArgumentException("La data di fine viene prima della data di inizio.");
        string raw=(dto.Quantity??"").Trim().Replace(',','.');
        if(!decimal.TryParse(raw,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var qty) ||
            qty<0 || qty>9000000000000m || decimal.Truncate(qty*1000m)!=qty*1000m)
            throw new ArgumentException("Quantità non valida (max 3 decimali)");
        long milli=checked((long)(qty*1000m));
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,dto.PortfolioId,true);
            AuthService.RequireResource(c,tx,"meter",dto.MeterId,dto.PortfolioId);
            var meter=SqliteStore.Row(c,tx,"SELECT building_id,unit FROM fm_meters WHERE id=@p0",dto.MeterId);
            if(meter is null) throw new KeyNotFoundException("Contatore non trovato in questo edificio: controllare il numero.");
            AuthService.RequireBuilding(c,tx,actor,dto.PortfolioId,Convert.ToInt64(meter["building_id"],CultureInfo.InvariantCulture),true);
            if(SqliteStore.Exists(c,tx,"""
              SELECT 1 FROM fm_meter_consumption WHERE meter_id=@p0 AND period_start<=@p1 AND period_end>=@p2
              """,dto.MeterId,dto.PeriodEnd,dto.PeriodStart))
                throw new InvalidOperationException("Periodo contatore sovrapposto");
            long id=SqliteStore.Execute(c,tx,"""
              INSERT INTO fm_meter_consumption(meter_id,period_start,period_end,quantity_milli,source_ref)
              VALUES(@p0,@p1,@p2,@p3,@p4)
              """,dto.MeterId,dto.PeriodStart,dto.PeriodEnd,milli,Req(dto.SourceRef,"source_ref"));
            return new {id,quantity=qty.ToString(CultureInfo.InvariantCulture),unit=meter["unit"]};
        });
    }
    public object CreateContract(Actor actor,ContractCreate dto)
    {
        var from=DomainRules.Date(dto.ValidFrom,"valid_from",true);
        var to=OptionalDate(dto.ValidTo,"valid_to",DomainRules.ContractYears); // a lease can run for decades: 100 years, not 30
        if(to is not null && string.CompareOrdinal(to,dto.ValidFrom)<0) throw new ArgumentException("La data di fine viene prima della data di inizio.");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,dto.PortfolioId,dto.BuildingId,true);
            long id=SqliteStore.Execute(c,tx,"""
              INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref,notes)
              VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)
              """,dto.BuildingId,Req(dto.ServiceCode,"service_code",20),Req(dto.Provider,"provider",160),
              Req(dto.ContractRef,"contract_ref",160),from.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),to,
              Req(dto.DocumentRef,"document_ref"),DomainRules.Optional(dto.Notes,"notes",2000));
            AuthService.Scope(c,tx,"contract",id,dto.PortfolioId,actor,dto.DocumentRef);
            return new {id};
        });
    }
    public object CreateControl(Actor actor,ControlCreate dto)
        => db.Transaction<object>((c,tx)=>
        {
            AuthService.RequireBuilding(c,tx,actor,dto.PortfolioId,dto.BuildingId,true);
            if(dto.Result is not ("NOT_ASSESSED" or "PASSED" or "ISSUES_RECORDED"))
                throw new ArgumentException("Risultato controllo non valido");
            if(dto.AssetId!=null)
            {
                AuthService.RequireResource(c,tx,"asset",dto.AssetId.Value,dto.PortfolioId);
                var assetBuilding=SqliteStore.Scalar(c,tx,"SELECT building_id FROM assets WHERE id=@p0",dto.AssetId.Value);
                if(assetBuilding is null || Convert.ToInt64(assetBuilding,CultureInfo.InvariantCulture)!=dto.BuildingId)
                    throw new UnauthorizedAccessException("Il componente del controllo deve appartenere allo stesso edificio");
            }
            string? checkedOn=OptionalDate(dto.CheckedOn,"checked_on");
            string? dueOn=OptionalDate(dto.DueOn,"due_on");
            // v0.4.3: a control cannot have been carried out in the future, and its next deadline cannot precede it.
            string todayIso=DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            if(checkedOn is not null&&string.CompareOrdinal(checkedOn,todayIso)>0) throw new ArgumentException("La data di esecuzione del controllo non può essere nel futuro");
            if(checkedOn is not null&&dueOn is not null&&string.CompareOrdinal(dueOn,checkedOn)<0) throw new ArgumentException("La prossima scadenza non può precedere la data di esecuzione");
            if(dto.Result=="NOT_ASSESSED" && checkedOn is not null ||
               dto.Result!="NOT_ASSESSED" && checkedOn is null)
                throw new ArgumentException("Coerenza controllo: data esecuzione e risultato non compatibili");
            long id=SqliteStore.Execute(c,tx,"""
              INSERT INTO fm_controls(building_id,asset_id,title,standard_ref,checked_on,due_on,result,document_ref,notes)
              VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)
              """,dto.BuildingId,dto.AssetId,Req(dto.Title,"title",160),DomainRules.Optional(dto.StandardRef,"standard_ref"),checkedOn,dueOn,
              dto.Result,Req(dto.DocumentRef,"document_ref"),DomainRules.Optional(dto.Notes,"notes",2000));
            AuthService.Scope(c,tx,"control",id,dto.PortfolioId,actor,dto.DocumentRef);
            return new {id};
        });
}
