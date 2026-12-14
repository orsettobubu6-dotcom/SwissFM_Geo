using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;

namespace SwissFm.Application;

public sealed class PortfolioService
{
    private readonly SqliteStore db;
    public PortfolioService(SqliteStore d) => db=d;
    private static long Num(object? v) => Convert.ToInt64(v,CultureInfo.InvariantCulture);
    private static double? Gf(SqliteConnection c,SqliteTransaction tx,long bid,int year,long pid)
    {
        var rows=SqliteStore.Rows(c,tx,"""
          SELECT a.area_m2 FROM building_areas a WHERE a.building_id=@p0 AND a.area_code='SIA416_GF'
          AND a.verification_status='VERIFIED' AND a.valid_from<=@p1 AND (a.valid_to IS NULL OR a.valid_to>=@p1)
          AND EXISTS (SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='area' AND s.resource_id=a.id AND s.portfolio_id=@p2)
          """,bid,$"{year}-12-31",pid);
        return rows.Count==1?Convert.ToDouble(rows[0]["area_m2"],CultureInfo.InvariantCulture):null;
    }
    public object Portfolios(Actor actor)
    {
        using var c=db.Read();
        using var tx=c.BeginTransaction(deferred:true);
        return actor.Role=="ADMIN" ? SqliteStore.Rows(c,tx,"SELECT id,name,created_at FROM portfolios ORDER BY name,id") :
            SqliteStore.Rows(c,tx,"""
            SELECT p.id,p.name,p.created_at FROM portfolios p JOIN fm_user_portfolios acl
            ON acl.portfolio_id=p.id WHERE acl.user_id=@p0 ORDER BY p.name,p.id
            """,actor.Id);
    }
    public object Overview(Actor actor,long pid,int year,string region="TI", bool currentOnly=false)
    {
        DomainRules.Year(year);
        if(region is not ("TI" or "CH")) throw new ArgumentException("Regione TI o CH");
        using var c=db.Read();
        using var tx=c.BeginTransaction(deferred:true); // consistent snapshot for all financial KPI queries
        AuthService.RequirePortfolio(c,tx,actor,pid);
        var members=SqliteStore.Rows(c,tx,"""
           SELECT DISTINCT b.id,b.egid,b.name,b.municipality,b.canton,b.lat,b.lon,
           b.lv95_e,b.lv95_n,b.source FROM buildings b
           JOIN portfolio_buildings pb ON pb.building_id=b.id
           WHERE pb.portfolio_id=@p0 AND (@p1='CH' OR b.canton=@p1)
           AND pb.valid_from<=@p2 AND (pb.valid_to IS NULL OR pb.valid_to>=@p2)
           ORDER BY b.municipality,b.egid,b.id
           """,pid,region,$"{year}-12-31");
        if(currentOnly)
        {
            var today=DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            members=members.Where(b=>SqliteStore.Exists(c,tx,"""
                SELECT 1 FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1
                AND valid_from<=@p2 AND (valid_to IS NULL OR valid_to>=@p2)
                """,pid,Num(b["id"]),today)).ToList();
        }
        var services = new Dictionary<string,(string Name,long Total,int Entries)>();
        var issues = new List<object>();
        int reconciled=0;
        long reconciledRappen=0,verifiedPartialRappen=0;
        bool anyPartial=false,allGf=true;
        double totalGf=0;
        foreach(var b in members)
        {
            long bid=Num(b["id"]);
            var (postings,errors)=LedgerService.Postings(c,tx,bid,year,pid);
            long sum=postings.Aggregate(0L,(a,r)=>checked(a+Num(r["allocated_rappen"])));
            var coverage=SqliteStore.Row(c,tx,"""
              SELECT coverage_status,gl_opex_total_rappen FROM fm_ledger_coverage
              WHERE portfolio_id=@p0 AND building_id=@p1 AND fiscal_year=@p2
              """,pid,bid,year);
            string? priorSeal=SqliteStore.Scalar(c,tx,"""
              SELECT postings_sha256 FROM fm_coverage_seals WHERE portfolio_id=@p0 AND building_id=@p1 AND fiscal_year=@p2
              """,pid,bid,year) as string;
            var sealValid=priorSeal is not null && priorSeal==LedgerSignature.Compute(c,tx,bid,year,pid);
            bool legacy=SqliteStore.Exists(c,tx,"SELECT 1 FROM expenses WHERE building_id=@p0 AND incurred_on>=@p1 AND incurred_on<@p2 LIMIT 1",
                bid,$"{year}-01-01",$"{year+1}-01-01");
            bool complete=coverage!=null && (string?)coverage["coverage_status"]=="COMPLETE" &&
                coverage["gl_opex_total_rappen"]!=null && Num(coverage["gl_opex_total_rappen"])==sum &&
                errors.Count==0 && !legacy && sealValid;
            double? area=Gf(c,tx,bid,year,pid);
            b["status"]=complete?"RECONCILED":"INCOMPLETE";
            b["actual_chf"]=complete?sum/100m:null;
            b["verified_partial_chf"]=postings.Count!=0?sum/100m:null;
            b["area_gf_m2"]=area;
            b["document_count"]=postings.Select(r=>Num(r["document_id"])).Distinct().Count();
            var buildingIssues=new List<string>();
            if(!complete) buildingIssues.Add("ANNUAL_LEDGER_NOT_RECONCILED");
            if(coverage!=null && (string?)coverage["coverage_status"]=="COMPLETE" && !sealValid)
                buildingIssues.Add("LEDGER_SNAPSHOT_STALE");
            if(errors.Count!=0) buildingIssues.Add("PENDING_OR_MISMATCHED_DOCUMENT");
            if(legacy) buildingIssues.Add("LEGACY_EXPENSES_NOT_RECONCILED");
            if(area is null) buildingIssues.Add("VERIFIED_GF_AREA_MISSING");
            if(b["lat"] is null || b["lon"] is null) buildingIssues.Add("MAP_COORDINATES_MISSING");
            b["issues"]=buildingIssues;
            foreach(var code in buildingIssues) issues.Add(new {building_id=bid,egid=b["egid"],code});
            if(complete)
            {
                reconciled++; reconciledRappen=checked(reconciledRappen+sum);
                if(area!=null) totalGf+=area.Value;
                else allGf=false;
                foreach(var posting in postings)
                {
                    string code=(string)posting["service_code"]!;
                    var item=services.GetValueOrDefault(code,(Name:(string)posting["service_name"]!,Total:0L,Entries:0));
                    services[code]=(item.Name,checked(item.Total+Num(posting["allocated_rappen"])),item.Entries+1);
                }
            }
            if(postings.Count!=0) {anyPartial=true;verifiedPartialRappen=checked(verifiedPartialRappen+sum);}
        }
        bool allComplete=members.Count>0 && reconciled==members.Count;
        var categories=services.Select(p=>new {service_code=p.Key,service_name=p.Value.Name,amount_rappen=p.Value.Total,
            entry_count=p.Value.Entries,actual_chf=p.Value.Total/100m}).OrderByDescending(x=>Math.Abs(x.amount_rappen)).ToList();
        var operations=Operations(c,tx,pid,year,members);
        return new {
            filters=new {mode="PORTFOLIO",portfolio_id=pid,region,building_type="ALL",metric="COST",year,cohort="MEMBERSHIP_ON_31_DEC"},
            buildings_count=members.Count,reconciled_count=reconciled,incomplete_count=members.Count-reconciled,
            portfolio_total_chf=allComplete?(decimal?)(reconciledRappen/100m):null,
            reconciled_subset_chf=reconciled>0?(decimal?)(reconciledRappen/100m):null,
            verified_entries_partial_chf=anyPartial?(decimal?)(verifiedPartialRappen/100m):null,
            portfolio_chf_per_gf_m2=allComplete&&allGf&&totalGf>0?(decimal?)Math.Round(reconciledRappen/100m/(decimal)totalGf,2):null,
            area_m2=allComplete&&allGf?(double?)Math.Round(totalGf,2):null,
            data_state=members.Count==0?"EMPTY":allComplete?"COMPLETE":reconciled>0?"PARTIAL":"NOT_RECONCILED",
            buildings=members,categories_reconciled_only=categories,quality_issues=issues,
            provenance=new { financial="Solo OPEX documentati e chiusi",surface="Solo SIA416_GF verificata",
                geography="REA GeoPackage: fotografia, non storico certificato",estimates_included=false },operations
        };
    }
    private static object Operations(SqliteConnection c,SqliteTransaction tx,long pid,int year,List<Dictionary<string,object?>> members)
    {
        if(members.Count==0) return new {asset_count=0L,inspected_assets=0L,contracts_active=0L,controls_recorded=0L,
            controls_due_as_of=0L,meters_registered=0L,document_count_reconciled=0L};
        long assets=0,inspected=0,contracts=0,controls=0,due=0,meters=0;
        string cutoff=DateOnly.FromDateTime(DateTime.Today)<new DateOnly(year,12,31) ?
            DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture) : $"{year}-12-31";
        foreach(var b in members)
        {
            long bid=Num(b["id"]);
            assets+=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM assets t WHERE t.building_id=@p0 AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='asset' AND s.resource_id=t.id AND s.portfolio_id=@p1)",bid,pid);
            inspected+=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM assets t WHERE t.building_id=@p0 AND t.condition_grade BETWEEN 1 AND 5 AND t.evidence_ref IS NOT NULL AND t.inspected_on IS NOT NULL AND t.inspected_on<=@p2 AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='asset' AND s.resource_id=t.id AND s.portfolio_id=@p1)",bid,pid,cutoff);
            contracts+=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_contracts t WHERE t.building_id=@p0 AND t.valid_from<=@p2 AND (t.valid_to IS NULL OR t.valid_to>=@p2) AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='contract' AND s.resource_id=t.id AND s.portfolio_id=@p1)",bid,pid,$"{year}-12-31");
            controls+=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_controls t WHERE t.building_id=@p0 AND t.checked_on IS NOT NULL AND t.checked_on<=@p2 AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='control' AND s.resource_id=t.id AND s.portfolio_id=@p1)",bid,pid,cutoff);
            due+=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_controls t WHERE t.building_id=@p0 AND t.due_on IS NOT NULL AND t.due_on<@p2 AND t.result='NOT_ASSESSED' AND t.checked_on IS NULL AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='control' AND s.resource_id=t.id AND s.portfolio_id=@p1)",bid,pid,cutoff);
            meters+=SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM fm_meters t WHERE t.building_id=@p0 AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='meter' AND s.resource_id=t.id AND s.portfolio_id=@p1)",bid,pid);
        }
        // Current inventory is not a certified historic snapshot.
        return new {asset_count=assets,inspected_assets=inspected,contracts_active=contracts,controls_recorded=controls,
            controls_due_as_of=due,meters_registered=meters,
            document_count_reconciled=(long)members.Where(b=>(string?)b["status"]=="RECONCILED").Sum(b=>Convert.ToInt32(b["document_count"],CultureInfo.InvariantCulture)),
            year_end=$"{year}-12-31",as_of=cutoff,
            asset_meter_scope="Inventario corrente per gli edifici della coorte, non una fotografia storica"};
    }
    public object Management(Actor actor,long pid,long bid,int year,int page=1)
    {
        DomainRules.Year(year);
        if(page<1 || page>10000) throw new ArgumentException("Numero di pagina non valido: da 1 a 10000.");
        using var c=db.Read();
        using var tx=c.BeginTransaction(deferred:true); // authorization and visible rows from one snapshot
        AuthService.RequireBuilding(c,tx,actor,pid,bid);
        var building=SqliteStore.Row(c,tx,"SELECT * FROM buildings WHERE id=@p0",bid);
        if(building is null) throw new KeyNotFoundException("Edificio inesistente");
        var pagination=new Dictionary<string,object>();
        object Listed(string kind,string table,int limit)
        {
            string where="t.building_id=@p0 AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type=@p1 AND s.resource_id=t.id AND s.portfolio_id=@p2)";
            long count=SqliteStore.Count(c,tx,$"SELECT COUNT(*) FROM {table} t WHERE "+where,bid,kind,pid);
            var data=SqliteStore.Rows(c,tx,$"SELECT t.* FROM {table} t WHERE "+where+" ORDER BY t.id DESC LIMIT @p3 OFFSET @p4",
                bid,kind,pid,limit,checked((page-1)*limit));
            pagination[kind]=new {page,page_size=limit,total=count,returned=data.Count,has_more=(long)page*limit<count};
            return data;
        }
        var assets=Listed("asset","assets",200);
        var contracts=Listed("contract","fm_contracts",100);
        var controls=Listed("control","fm_controls",100);
        var docs=SqliteStore.Rows(c,tx,"""
           SELECT d.id,d.document_type,d.document_ref,d.supplier,d.document_date,d.gross_rappen,
            d.verification_status,l.cost_type,l.service_code,a.allocated_rappen,a.fiscal_year,a.building_id
           FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id
           JOIN fm_documents d ON d.id=l.document_id
           WHERE a.building_id=@p0 AND a.fiscal_year=@p1
           AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='document' AND s.resource_id=d.id AND s.portfolio_id=@p2)
           ORDER BY d.id DESC,a.id DESC LIMIT @p3 OFFSET @p4
           """,bid,year,pid,200,checked((page-1)*200));
        long docTotal=SqliteStore.Count(c,tx,"""
           SELECT COUNT(*) FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id
           JOIN fm_documents d ON d.id=l.document_id
           WHERE a.building_id=@p0 AND a.fiscal_year=@p1 AND EXISTS(SELECT 1 FROM fm_resource_scopes s
            WHERE s.resource_type='document' AND s.resource_id=d.id AND s.portfolio_id=@p2)
           """,bid,year,pid);
        pagination["documents"]=new {page,page_size=200,total=docTotal,returned=docs.Count,has_more=(long)page*200<docTotal};
        // v0.4.20: where the position comes from, as the map says it («manual» after a position was set by hand); `source` stays as it was
        string? positionSource=building["lv95_e"] is null&&building["lat"] is null?null:MapService.SourceOf(c,tx,bid,building.TryGetValue("source",out var rs)?rs as string:null);
        building["position_source"]=positionSource;
        return new {building,year,portfolio_id=pid,position_source=positionSource,assets,contracts,controls,documents=docs,pagination,
            estimated_costs_included=false};
    }
}
