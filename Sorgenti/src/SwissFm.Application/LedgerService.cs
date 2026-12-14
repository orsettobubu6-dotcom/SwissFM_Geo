using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SwissFm.Application;

/// <summary>
/// Python-compatible candidate ledger serialization, not enabled for issuing new seals
/// until byte parity is proven against real golden fixtures on an installed .NET SDK.
/// </summary>
public static class LedgerSignature
{
    private static readonly JsonSerializerOptions Options = new() { Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static List<object?[]> TupleRows(SqliteConnection c,SqliteTransaction? tx,string sql,params object?[] args)
    {
        using var cmd=SqliteStore.Cmd(c,tx,sql,args);
        using var r=cmd.ExecuteReader();
        var result=new List<object?[]>();
        while(r.Read())
        {
            var v=new object?[r.FieldCount];
            for(int i=0;i<v.Length;i++) v[i]=r.IsDBNull(i)?null:r.GetValue(i);
            result.Add(v);
        }
        return result;
    }
    public static string Compute(SqliteConnection c,SqliteTransaction? tx,long bid,int year,long? pid)
    {
        string query="""
            SELECT a.id AS alloc_id,a.line_id,a.fiscal_year,a.allocated_rappen,
            a.approval_status,a.allocation_method,a.evidence_ref AS alloc_evidence,
            l.document_id,l.line_no,l.cost_type,l.service_code,l.gross_rappen AS line_gross,
            l.period_start,l.period_end,d.gross_rappen AS doc_gross,d.document_type,
            d.verification_status,d.evidence_ref AS doc_evidence,d.document_ref,d.supplier
            FROM fm_cost_allocations a
            JOIN fm_document_lines l ON l.id=a.line_id
            JOIN fm_documents d ON d.id=l.document_id
            WHERE a.building_id=@p0 AND a.fiscal_year=@p1
            """;
        if (pid != null) query += " AND EXISTS (SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='document' AND s.resource_id=d.id AND s.portfolio_id=@p2)";
        query += " ORDER BY a.id";
        var records = pid == null ? SqliteStore.Rows(c,tx,query,bid,year) : SqliteStore.Rows(c,tx,query,bid,year,pid);
        var list=new List<SortedDictionary<string,object?>>();
        foreach (var r in records)
        {
            var map=new SortedDictionary<string,object?>(r,StringComparer.Ordinal);
            long docId=Convert.ToInt64(r["document_id"],CultureInfo.InvariantCulture);
            if (pid != null)
            {
                var review=TupleRows(c,tx,"SELECT reviewed_by,review_evidence,reviewed_at FROM fm_document_reviews WHERE document_id=@p0 AND portfolio_id=@p1",docId,pid.Value);
                map["four_eyes_review"]=review.Count==0?null:review[0];
            }
            map["all_doc_lines"]=TupleRows(c,tx,
                "SELECT id,line_no,service_code,cost_type,gross_rappen,period_start,period_end FROM fm_document_lines WHERE document_id=@p0 ORDER BY id",docId);
            map["all_document_allocations"]=TupleRows(c,tx,
                "SELECT a.id,a.line_id,a.building_id,a.fiscal_year,a.allocated_rappen,a.approval_status,a.evidence_ref FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id WHERE l.document_id=@p0 ORDER BY a.id",docId);
            map["all_document_taxes"]=TupleRows(c,tx,
                "SELECT t.line_id,t.vat_status,t.net_rappen,t.vat_rappen,t.recoverability,t.evidence_ref FROM fm_line_tax_details t JOIN fm_document_lines l ON l.id=t.line_id WHERE l.document_id=@p0 ORDER BY t.line_id",docId);
            list.Add(map);
        }
        string serialized=JsonSerializer.Serialize(list,Options);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(serialized))).ToLowerInvariant();
    }
}

public sealed class LedgerService
{
    private readonly SqliteStore db;
    // Fail closed until a .NET run compares the exact JSON signature with Python fixtures.
    public bool ParityAttestationEnabled { get; }
    public LedgerService(SqliteStore db,bool parityVerified=false) { this.db=db;ParityAttestationEnabled=parityVerified; }
    public static (List<Dictionary<string,object?>> Valid,List<string> Errors) Postings(
        SqliteConnection c,SqliteTransaction? tx,long bid,int year,long pid)
    {
        var rows=SqliteStore.Rows(c,tx,"""
          SELECT a.id,a.allocated_rappen,l.service_code,s.name AS service_name,d.id AS document_id,
          d.supplier,d.document_ref,d.document_date,l.period_start,l.period_end,
          d.verification_status,a.approval_status,l.gross_rappen,
          db.header_rappen,db.lines_rappen,db.line_count,
          lb.line_rappen,lb.allocated_rappen AS balance_alloc,lb.allocation_count
          FROM fm_cost_allocations a
          JOIN fm_document_lines l ON l.id=a.line_id
          JOIN fm_documents d ON d.id=l.document_id
          JOIN services s ON s.code=l.service_code
          JOIN vw_fm_document_balance db ON db.document_id=d.id
          JOIN vw_fm_line_balance lb ON lb.line_id=l.id
          WHERE a.building_id=@p0 AND a.fiscal_year=@p1 AND l.cost_type='OPEX'
            AND EXISTS (SELECT 1 FROM fm_resource_scopes scope WHERE scope.resource_type='document'
                 AND scope.resource_id=d.id AND scope.portfolio_id=@p2)
          ORDER BY a.id
          """,bid,year,pid);
        var valid=new List<Dictionary<string,object?>>();var errors=new List<string>();
        foreach(var r in rows)
        {
            long did=Convert.ToInt64(r["document_id"],CultureInfo.InvariantCulture);
            // v0.4.3: same test as before, written against the lines of THIS document. Joining vw_fm_line_balance here made SQLite
            // aggregate every line of the database once per posting (3 s with 2 000 invoices); the meaning is unchanged:
            // a line with no allocation, a line whose APPROVED allocations do not add up to it, or any allocation not approved.
            long broken=SqliteStore.Count(c,tx,"""
             SELECT COUNT(*) FROM fm_document_lines l
             WHERE l.document_id=@p0 AND
              (NOT EXISTS(SELECT 1 FROM fm_cost_allocations a WHERE a.line_id=l.id)
               OR l.gross_rappen<>(SELECT COALESCE(SUM(CASE WHEN a.approval_status='APPROVED' THEN a.allocated_rappen ELSE 0 END),0)
                                   FROM fm_cost_allocations a WHERE a.line_id=l.id)
               OR EXISTS(SELECT 1 FROM fm_cost_allocations a WHERE a.line_id=l.id AND a.approval_status<>'APPROVED'))
             """,did);
            var review=SqliteStore.Row(c,tx,"""
             SELECT s.created_by,v.reviewed_by FROM fm_resource_scopes s
             LEFT JOIN fm_document_reviews v ON v.document_id=s.resource_id AND v.portfolio_id=s.portfolio_id
             WHERE s.resource_type='document' AND s.resource_id=@p0 AND s.portfolio_id=@p1
             """,did,pid);
            bool reviewed=review is not null && review["reviewed_by"]!=null &&
                Convert.ToInt64(review["created_by"],CultureInfo.InvariantCulture)!=Convert.ToInt64(review["reviewed_by"],CultureInfo.InvariantCulture);
            bool conflict=SqliteStore.Exists(c,tx,"""
                SELECT 1 FROM fm_invoice_identity_conflicts WHERE document_id=@p0 OR conflicting_with=@p0
                """,did);
            long Num(string key)=>Convert.ToInt64(r[key],CultureInfo.InvariantCulture);
            bool ok=reviewed && !conflict && broken==0 &&
                (string?)r["verification_status"]=="VERIFIED" &&
                (string?)r["approval_status"]=="APPROVED" && Num("line_count")>0 &&
                Num("header_rappen")==Num("lines_rappen") && Num("allocation_count")>0 &&
                Num("line_rappen")==Num("balance_alloc") &&
                int.Parse(((string)r["period_start"]!)[..4],CultureInfo.InvariantCulture)<=year &&
                year<=int.Parse(((string)r["period_end"]!)[..4],CultureInfo.InvariantCulture);
            if(ok) valid.Add(r); else errors.Add("PENDING_OR_MISMATCHED_DOCUMENT:"+did.ToString(CultureInfo.InvariantCulture));
        }
        return (valid,errors);
    }
    /// <summary>v0.3.16: the same acceptance rule as <see cref="Postings"/>, for every building of a portfolio in one statement.
    /// Postings asks three questions per row; on some thousand invoices that took many seconds. The contract checks compare the
    /// two results row by row, so this stays a faster reading of the same rule, never a second rule.</summary>
    public static HashSet<long> ConfirmedAllocationIds(SqliteConnection c,SqliteTransaction? tx,long pid,int year)
    {
        var rows=SqliteStore.Rows(c,tx,"""
          WITH docs AS (
            SELECT DISTINCT l.document_id AS id FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id
            WHERE a.fiscal_year=@p0 AND EXISTS(SELECT 1 FROM fm_resource_scopes sc
              WHERE sc.resource_type='document' AND sc.resource_id=l.document_id AND sc.portfolio_id=@p1)),
          lb AS (
            SELECT l.id AS line_id,l.document_id,l.gross_rappen AS line_rappen,
              COALESCE(SUM(CASE WHEN a.approval_status='APPROVED' THEN a.allocated_rappen ELSE 0 END),0) AS allocated,
              COUNT(a.id) AS n,COALESCE(SUM(CASE WHEN a.approval_status<>'APPROVED' THEN 1 ELSE 0 END),0) AS unapproved
            FROM fm_document_lines l LEFT JOIN fm_cost_allocations a ON a.line_id=l.id
            WHERE l.document_id IN (SELECT id FROM docs) GROUP BY l.id),
          db AS (
            SELECT document_id,SUM(line_rappen) AS lines_rappen,COUNT(*) AS line_count,
              SUM(CASE WHEN n=0 OR line_rappen<>allocated OR unapproved>0 THEN 1 ELSE 0 END) AS broken
            FROM lb GROUP BY document_id)
          SELECT a.id
          FROM fm_cost_allocations a
          JOIN fm_document_lines l ON l.id=a.line_id
          JOIN fm_documents d ON d.id=l.document_id
          JOIN services s ON s.code=l.service_code
          JOIN lb ON lb.line_id=l.id
          JOIN db ON db.document_id=d.id
          WHERE a.fiscal_year=@p0 AND l.cost_type='OPEX'
            AND d.verification_status='VERIFIED' AND a.approval_status='APPROVED'
            AND db.broken=0 AND db.line_count>0 AND d.gross_rappen=db.lines_rappen
            AND lb.n>0 AND lb.line_rappen=lb.allocated
            AND CAST(substr(l.period_start,1,4) AS INTEGER)<=@p0 AND @p0<=CAST(substr(l.period_end,1,4) AS INTEGER)
            AND NOT EXISTS(SELECT 1 FROM fm_invoice_identity_conflicts x WHERE x.document_id=d.id OR x.conflicting_with=d.id)
            AND COALESCE((SELECT v.reviewed_by FROM fm_resource_scopes sc
                 LEFT JOIN fm_document_reviews v ON v.document_id=sc.resource_id AND v.portfolio_id=sc.portfolio_id
                 WHERE sc.resource_type='document' AND sc.resource_id=d.id AND sc.portfolio_id=@p1 LIMIT 1)
               <>(SELECT sc.created_by FROM fm_resource_scopes sc
                 WHERE sc.resource_type='document' AND sc.resource_id=d.id AND sc.portfolio_id=@p1 LIMIT 1),0)=1
          """,year,pid);
        var ids=new HashSet<long>();
        foreach(var r in rows)ids.Add(Convert.ToInt64(r["id"],CultureInfo.InvariantCulture));
        return ids;
    }
    public object Reconcile(Actor actor, Reconcile request)
    {
        if (!ParityAttestationEnabled)
            throw new FeatureDisabledException("Sigilli disabilitati fino alla verifica byte-per-byte Python/.NET");
        DomainRules.Year(request.Year);
        if(request.Year>=DateTime.Today.Year) throw new ArgumentException("Solo esercizi terminati");
        long expected=Money.Parse(request.GlOpexTotalChf,true).Rappen;
        string refNo=DomainRules.Required(request.ReconciliationDocument,"reconciliation_document");
        return db.Transaction<object>((c,tx) =>
        {
            AuthService.RequireBuilding(c,tx,actor,request.PortfolioId,request.BuildingId,true);
            // Year-end membership is not the same as today's membership.
            string limit=request.Year.ToString("0000",CultureInfo.InvariantCulture)+"-12-31";
            if(!SqliteStore.Exists(c,tx,"""
              SELECT 1 FROM portfolio_buildings WHERE portfolio_id=@p0 AND building_id=@p1 AND
              valid_from<=@p2 AND (valid_to IS NULL OR valid_to>=@p2)
              """,request.PortfolioId,request.BuildingId,limit))
                throw new UnauthorizedAccessException("Nessuna appartenenza per l'esercizio");
            long unknown=SqliteStore.Count(c,tx,"""
              SELECT COUNT(*) FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id
              LEFT JOIN fm_resource_scopes s ON s.resource_type='document' AND s.resource_id=l.document_id
              WHERE a.building_id=@p0 AND a.fiscal_year=@p1 AND s.portfolio_id IS NULL
              """,request.BuildingId,request.Year);
            if(unknown!=0) throw new InvalidOperationException("Contabilità senza scope: chiusura bloccata");
            long own=SqliteStore.Count(c,tx,"""
              SELECT COUNT(*) FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id
              JOIN fm_resource_scopes s ON s.resource_type='document' AND s.resource_id=l.document_id
              WHERE a.building_id=@p0 AND a.fiscal_year=@p1 AND s.portfolio_id=@p2 AND s.created_by=@p3
              """,request.BuildingId,request.Year,request.PortfolioId,actor.Id);
            if(own!=0) throw new UnauthorizedAccessException("Il creatore non può attestare le proprie fatture");
            var previous=SqliteStore.Row(c,tx,"SELECT attested_by FROM fm_ledger_reviews WHERE portfolio_id=@p0 AND building_id=@p1 AND fiscal_year=@p2",
                request.PortfolioId,request.BuildingId,request.Year);
            if(previous!=null && string.IsNullOrWhiteSpace(request.ReopenReason))
                throw new InvalidOperationException("Riapertura richiede una motivazione");
            if(SqliteStore.Count(c,tx,"SELECT COUNT(*) FROM expenses WHERE building_id=@p0 AND incurred_on>=@p1 AND incurred_on<@p2",
                request.BuildingId,request.Year+"-01-01",(request.Year+1)+"-01-01")>0)
                throw new InvalidOperationException("Spese legacy non riconciliate");
            var (postings,errors)=Postings(c,tx,request.BuildingId,request.Year,request.PortfolioId);
            if(errors.Count!=0) throw new InvalidOperationException("Fatture non approvate o non quadrate");
            long actual=postings.Aggregate(0L,(sum,r)=>checked(sum+Convert.ToInt64(r["allocated_rappen"],CultureInfo.InvariantCulture)));
            if(actual!=expected) throw new InvalidOperationException("Mancata quadratura del libro mastro");
            var sealedBefore=SqliteStore.Scalar(c,tx,"SELECT postings_sha256 FROM fm_coverage_seals WHERE portfolio_id=@p0 AND building_id=@p1 AND fiscal_year=@p2",
                request.PortfolioId,request.BuildingId,request.Year);
            var signature=LedgerSignature.Compute(c,tx,request.BuildingId,request.Year,request.PortfolioId);
            if (sealedBefore is string old && old==signature) throw new InvalidOperationException("Riattestazione identica non consentita");
            SqliteStore.Execute(c,tx,"""
              INSERT INTO fm_ledger_coverage(portfolio_id,building_id,fiscal_year,coverage_status,gl_opex_total_rappen,reconciliation_document,verified_at)
              VALUES(@p0,@p1,@p2,'COMPLETE',@p3,@p4,CURRENT_TIMESTAMP)
              ON CONFLICT(portfolio_id,building_id,fiscal_year) DO UPDATE SET coverage_status='COMPLETE',
              gl_opex_total_rappen=excluded.gl_opex_total_rappen,reconciliation_document=excluded.reconciliation_document,
              verified_at=CURRENT_TIMESTAMP
              """,request.PortfolioId,request.BuildingId,request.Year,expected,refNo);
            SqliteStore.Execute(c,tx,"""
              INSERT INTO fm_coverage_seals(portfolio_id,building_id,fiscal_year,postings_sha256)
              VALUES(@p0,@p1,@p2,@p3)
              ON CONFLICT(portfolio_id,building_id,fiscal_year) DO UPDATE SET postings_sha256=excluded.postings_sha256,sealed_at=CURRENT_TIMESTAMP
              """,request.PortfolioId,request.BuildingId,request.Year,signature);
            SqliteStore.Execute(c,tx,"""
              INSERT INTO fm_ledger_reviews(portfolio_id,building_id,fiscal_year,attested_by)
              VALUES(@p0,@p1,@p2,@p3) ON CONFLICT(portfolio_id,building_id,fiscal_year)
              DO UPDATE SET attested_by=excluded.attested_by,attested_at=CURRENT_TIMESTAMP
              """,request.PortfolioId,request.BuildingId,request.Year,actor.Id);
            SqliteStore.Execute(c,tx,"""
              INSERT INTO fm_ledger_review_events(portfolio_id,building_id,fiscal_year,previous_attested_by,new_attested_by,action,reason)
              VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)
              """,request.PortfolioId,request.BuildingId,request.Year,previous?.GetValueOrDefault("attested_by"),actor.Id,
                 previous is null?"FIRST_ATTEST":"RE_ATTEST",request.ReopenReason??refNo);
            return new {building_id=request.BuildingId, year=request.Year, status="COMPLETE_ATTESTED",amount_chf=actual/100m};
        });
    }
}
