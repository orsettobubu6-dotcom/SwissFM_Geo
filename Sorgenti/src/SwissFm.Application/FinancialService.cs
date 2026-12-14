using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

namespace SwissFm.Application;

/// <summary>Accounting operations on the original SwissFM schema, always in a single immediate transaction.</summary>
public sealed class FinancialService
{
    private readonly SqliteStore db;
    public FinancialService(SqliteStore db) => this.db=db;
    private static string Today() => DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
    private static string Required(string? val,string name,int max=240) => DomainRules.Required(val,name,max);
    private static string Sha(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private static long ToLong(object? o) => Convert.ToInt64(o, CultureInfo.InvariantCulture);
    private static bool Is(object? o,string value) => string.Equals(o?.ToString(),value,StringComparison.Ordinal);
    private static long MoneyValue(string val,bool allowNegative=true) => Money.Parse(val,allowNegative).Rappen;
    /// <summary>
    /// v0.4.25 · Same validation as <see cref="Money.Parse"/> (Money lives in Domain, which this change does not touch) without an exception
    /// for the usual "not an amount" case: the same characters, the same shape, the same limit.
    /// </summary>
    private static bool TryMoney(string? raw,bool allowNegative,out long rappen)
    {
        rappen=0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string clean=raw.Trim().Replace("'","").Replace("’","").Replace(',','.');
        if (!Regex.IsMatch(clean,@"^[+-]?[0-9]{1,12}(?:\.[0-9]{1,2})?$",RegexOptions.CultureInvariant)) return false;
        if (!decimal.TryParse(clean,NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var amount) ||
            Math.Abs(amount)>9999999999.99m || (!allowNegative && amount<0)) return false;
        rappen=(long)(amount*100m);
        return true;
    }
    private static void Journal(SqliteConnection c,SqliteTransaction tx,Actor actor,string action,string entity,long id,string detail)
    {
        long jid=SqliteStore.Execute(c,tx,"INSERT INTO fm_journal(action,entity,entity_id,detail) VALUES(@p0,@p1,@p2,@p3)",action,entity,id,detail[..Math.Min(500,detail.Length)]);
        SqliteStore.Execute(c,tx,"INSERT INTO fm_journal_actors(journal_id,actor_user_id,source) VALUES(@p0,@p1,'HTTP')",jid,actor.Id);
    }
    /// <summary>
    /// Exactly-once replay for successful transactional commands. A conflicting replay is rejected.
    /// Requires matching request body SHA-256 and the same actor/action.
    /// </summary>
    private static object? LookupReplay(SqliteConnection c,SqliteTransaction tx,Actor actor,string action,string key,string requestHash)
    {
        if (key.Length<16 || key.Length>96) throw new ArgumentException("Idempotency-Key: 16-96 caratteri");
        var row=SqliteStore.Row(c,tx,"SELECT request_hash,response_json FROM fm_idempotency WHERE actor_user_id=@p0 AND action=@p1 AND request_key=@p2",actor.Id,action,key);
        if (row is null) return null;
        if (!Is(row["request_hash"],requestHash)) throw new InvalidOperationException("Chiave idempotenza già usata per un payload diverso");
        return JsonSerializer.Deserialize<JsonElement>((string)row["response_json"]!);
    }
    private static void StoreReplay(SqliteConnection c,SqliteTransaction tx,Actor actor,string action,string key,string requestHash,object response)
        => SqliteStore.Execute(c,tx,"INSERT INTO fm_idempotency(actor_user_id,action,request_key,request_hash,response_json) VALUES(@p0,@p1,@p2,@p3,@p4)",
            actor.Id,action,key,requestHash,JsonSerializer.Serialize(response));
    public object CreateInvoice(Actor actor,InvoiceCreate request,string key,string requestHash)
    {
        if (request.Lines is null || request.Lines.Count is <1 or >300) throw new ArgumentException("1-300 righe fattura");
        // v0.4.25: a null item ("Lines":[null]) is a validation error, not a NullReferenceException.
        if (request.Lines.Any(l=>l is null)) throw new ArgumentException("Riga della fattura mancante: ogni riga deve avere i suoi dati.");
        var dtype=Required(request.DocumentType,"document_type",20);
        if (dtype is not ("INVOICE" or "CREDIT_NOTE")) throw new ArgumentException("Tipo documento non valido");
        var supplier=Required(request.Supplier,"supplier",160);
        var refNo=Required(request.DocumentRef,"document_ref",160);
        var documentDate=DomainRules.Date(request.DocumentDate,"document_date");
        var evidence=Required(request.EvidenceRef,"evidence_ref");
        long gross=MoneyValue(request.GrossChf);
        if (dtype=="INVOICE" && gross<0 || dtype=="CREDIT_NOTE" && gross>0) throw new ArgumentException("Segno documento incoerente");
        return db.Transaction<object>((c,tx) =>
        {
            AuthService.RequirePortfolio(c,tx,actor,request.PortfolioId,true);
            var replay=LookupReplay(c,tx,actor,"create-invoice",key,requestHash);
            if (replay is not null) return replay;
            // Fail closed for old Unicode conflicts; no silent re-parenting of invoices.
            var sk=CanonicalInvoice.Canonical(supplier);
            var rk=CanonicalInvoice.Canonical(refNo);
            if (SqliteStore.Exists(c,tx,"""
                SELECT 1 FROM fm_invoice_identity WHERE supplier_key=@p0 AND reference_key=@p1 AND document_type=@p2
                """,sk,rk,dtype)) throw new InvalidOperationException("Documento già registrato");
            // Legacy invoices without a canonical identity also count as a conflict. v0.4.25: only those are read and compared in memory;
            // a document with an identity row was already covered by the lookup above (and by its UNIQUE key).
            var candidates=SqliteStore.Rows(c,tx,"""
                SELECT d.supplier,d.document_ref FROM fm_documents d
                WHERE d.document_type=@p0 AND NOT EXISTS (SELECT 1 FROM fm_invoice_identity i WHERE i.document_id=d.id)
                """,dtype);
            if (candidates.Any(x=>CanonicalInvoice.Canonical((string)x["supplier"]!)==sk &&
                CanonicalInvoice.Canonical((string)x["document_ref"]!)==rk))
                throw new InvalidOperationException("Documento già registrato");
            var prepared=new List<(InvoiceLine Line,long Gross,List<(InvoiceAllocation A,long Amount)> Allocations,long? Net,long? Vat)>();
            var lineNos=new HashSet<int>();
            foreach (var line in request.Lines)
            {
                if (line.LineNo<=0 || !lineNos.Add(line.LineNo)) throw new ArgumentException("Numero riga duplicato/non valido");
                if (line.CostType is not ("OPEX" or "CAPEX" or "FINANCING" or "OTHER")) throw new ArgumentException("Tipo costo non valido");
                string? service=string.IsNullOrWhiteSpace(line.ServiceCode) ? null : line.ServiceCode.Trim();
                if (line.CostType=="OPEX" && service==null) throw new ArgumentException("Servizio obbligatorio per OPEX");
                if (service!=null && !SqliteStore.Exists(c,tx,"SELECT 1 FROM services WHERE code=@p0",service))
                    throw new ArgumentException("Servizio sconosciuto");
                DateOnly start=DomainRules.Date(line.PeriodStart,"period_start",true);
                DateOnly end=DomainRules.Date(line.PeriodEnd,"period_end",true);
                if (end<start) throw new ArgumentException("Periodo riga invertito");
                long lineGross=MoneyValue(line.GrossChf);
                if (dtype=="INVOICE" && lineGross<0 || dtype=="CREDIT_NOTE" && lineGross>0)
                    throw new ArgumentException("Segno riga incoerente");
                if (line.Allocations is null || line.Allocations.Count is <1 or >200)
                    throw new ArgumentException("Ripartizioni obbligatorie (massimo 200)");
                if (line.Allocations.Any(a=>a is null)) throw new ArgumentException("Ripartizione della riga mancante: ogni ripartizione deve avere i suoi dati."); // v0.4.25
                var used=new HashSet<(long,int)>();
                var allocations=new List<(InvoiceAllocation A,long Amount)>();
                foreach (var a in line.Allocations)
                {
                    DomainRules.Year(a.FiscalYear,true);
                    if (a.BuildingId<1 || a.FiscalYear<start.Year || a.FiscalYear>end.Year || !used.Add((a.BuildingId,a.FiscalYear)))
                        throw new ArgumentException("Allocazione duplicata o competenza fuori periodo");
                    AuthService.RequireBuilding(c,tx,actor,request.PortfolioId,a.BuildingId,true);
                    AuthService.RequireMemberInYear(c,tx,request.PortfolioId,a.BuildingId,a.FiscalYear);
                    long value=MoneyValue(a.AllocatedChf);
                    if (lineGross<0 && value>0 || lineGross>=0 && value<0)
                        throw new ArgumentException("Segno allocazione non coerente");
                    DomainRules.AllocationMethod(a.AllocationMethod); // v0.4.17: a known method, not any word
                    Required(a.EvidenceRef,"allocation evidence");
                    allocations.Add((a,value));
                }
                DomainRules.Balanced(allocations.Select(x=>x.Amount),lineGross,$"ripartizione riga {line.LineNo}");
                if (line.VatStatus is not ("NOT_PROVIDED" or "DOCUMENTED" or "NOT_APPLICABLE"))
                    throw new ArgumentException("Stato IVA non valido");
                if (line.Recoverability is not ("UNVERIFIED" or "NON_RECOVERABLE" or "RECOVERABLE" or "PARTIAL"))
                    throw new ArgumentException("Recuperabilità IVA non valida");
                long? net=null,vat=null;
                if (line.VatStatus=="NOT_PROVIDED")
                {
                    if (line.NetChf is not null || line.VatChf is not null || line.Recoverability!="UNVERIFIED")
                        throw new ArgumentException("IVA indeterminata senza importi o recuperabilità presunta");
                }
                else
                {
                    net=MoneyValue(line.NetChf ?? throw new ArgumentException("Netto mancante"));
                    vat=MoneyValue(line.VatChf ?? throw new ArgumentException("IVA mancante"));
                    if (net+vat!=lineGross || (line.VatStatus=="NOT_APPLICABLE" && vat!=0))
                        throw new ArgumentException("Netto + IVA diverso dal lordo");
                    if (string.IsNullOrWhiteSpace(line.TaxEvidenceRef)) throw new ArgumentException("Prova IVA obbligatoria");
                }
                if ((line.SourceSystem!=null || line.AccountCode!=null || line.MappingEvidence!=null) &&
                    (string.IsNullOrWhiteSpace(line.SourceSystem) || string.IsNullOrWhiteSpace(line.AccountCode) || string.IsNullOrWhiteSpace(line.MappingEvidence)))
                    throw new ArgumentException("Mapping piano dei conti incompleto");
                prepared.Add((line,lineGross,allocations,net,vat));
            }
            DomainRules.Balanced(prepared.Select(x=>x.Gross),gross,"testata documento");
            long docId=SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_documents(supplier,document_ref,document_type,document_date,gross_rappen,evidence_ref)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5)
                """,supplier,refNo,dtype,documentDate.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),gross,evidence);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_invoice_identity(document_id,supplier_key,reference_key,document_type) VALUES(@p0,@p1,@p2,@p3)",docId,sk,rk,dtype);
            foreach (var item in prepared)
            {
                var line=item.Line;
                long lineId=SqliteStore.Execute(c,tx,"""
                    INSERT INTO fm_document_lines(document_id,line_no,service_code,cost_type,gross_rappen,period_start,period_end)
                    VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)
                    """,docId,line.LineNo,string.IsNullOrWhiteSpace(line.ServiceCode)?null:line.ServiceCode.Trim(),
                    line.CostType,item.Gross,line.PeriodStart,line.PeriodEnd);
                SqliteStore.Execute(c,tx,"""
                    INSERT INTO fm_line_tax_details(line_id,vat_status,net_rappen,vat_rappen,recoverability,evidence_ref)
                    VALUES(@p0,@p1,@p2,@p3,@p4,@p5)
                    """,lineId,line.VatStatus,item.Net,item.Vat,line.Recoverability,line.TaxEvidenceRef);
                if (!string.IsNullOrWhiteSpace(line.SourceSystem))
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_line_account_refs(line_id,source_system,account_code,mapping_evidence) VALUES(@p0,@p1,@p2,@p3)",
                        lineId,line.SourceSystem,line.AccountCode,line.MappingEvidence);
                foreach (var alloc in item.Allocations)
                    SqliteStore.Execute(c,tx,"""
                      INSERT INTO fm_cost_allocations(line_id,building_id,fiscal_year,allocated_rappen,allocation_method,evidence_ref)
                      VALUES(@p0,@p1,@p2,@p3,@p4,@p5)
                      """,lineId,alloc.A.BuildingId,alloc.A.FiscalYear,alloc.Amount,
                      alloc.A.AllocationMethod,alloc.A.EvidenceRef);
            }
            AuthService.Scope(c,tx,"document",docId,request.PortfolioId,actor,evidence);
            Journal(c,tx,actor,"CREATE_ADVANCED","document",docId,$"lines={prepared.Count}");
            var answer=new { id=docId, status="PENDING", amount_chf=gross/100m, line_count=prepared.Count };
            StoreReplay(c,tx,actor,"create-invoice",key,requestHash,answer);
            return answer;
        });
    }
    /// <summary>
    /// v0.4.6 · A pending invoice is rejected (by a colleague) or withdrawn (by whoever entered it): it never enters the costs.
    /// The reason is mandatory and is kept with the document and in the journal. Nothing is deleted; the invoice number is
    /// released, so that the corrected invoice can be entered with the same number. A verified invoice cannot be rejected.
    /// </summary>
    public object RejectInvoice(Actor actor,long id,InvoiceReject req,string key,string requestHash)
        => db.Transaction<object>((c,tx) =>
        {
            AuthService.RequirePortfolio(c,tx,actor,req.PortfolioId,true);
            AuthService.RequireResource(c,tx,"document",id,req.PortfolioId);
            string replayAction="reject-invoice:"+id.ToString(CultureInfo.InvariantCulture);
            var replay=LookupReplay(c,tx,actor,replayAction,key,requestHash);
            if (replay is not null) return replay;
            string reason=Required(req.Reason,"reason");
            if(reason.Length>300) throw new ArgumentException("Motivo: al massimo 300 caratteri");
            var doc=SqliteStore.Row(c,tx,"SELECT * FROM fm_documents WHERE id=@p0",id);
            if (doc is null || !Is(doc["verification_status"],"PENDING")) throw new InvalidOperationException("Solo una fattura ancora da verificare può essere respinta");
            bool own=ToLong(SqliteStore.Scalar(c,tx,"SELECT created_by FROM fm_resource_scopes WHERE resource_type='document' AND resource_id=@p0 AND portfolio_id=@p1",id,req.PortfolioId))==actor.Id;
            string original=(string)doc["document_ref"]!;
            string released=original+" (respinta n. "+id.ToString(CultureInfo.InvariantCulture)+")";
            SqliteStore.Execute(c,tx,"UPDATE fm_documents SET verification_status='REJECTED',document_ref=@p1 WHERE id=@p0 AND verification_status='PENDING'",id,released);
            SqliteStore.Execute(c,tx,"UPDATE fm_cost_allocations SET approval_status='REJECTED' WHERE line_id IN (SELECT id FROM fm_document_lines WHERE document_id=@p0)",id);
            SqliteStore.Execute(c,tx,"DELETE FROM fm_invoice_identity WHERE document_id=@p0",id);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_document_reviews(document_id,portfolio_id,reviewed_by,review_evidence) VALUES(@p0,@p1,@p2,@p3)",
                id,req.PortfolioId,actor.Id,(own?"RITIRATA: ":"RESPINTA: ")+reason);
            Journal(c,tx,actor,own?"ATTEST_WITHDRAWN":"ATTEST_REJECTED","document",id,"n. "+original+" · "+reason);
            var answer=new { id,status="REJECTED",withdrawn=own,document_ref=original };
            StoreReplay(c,tx,actor,replayAction,key,requestHash,answer);
            return answer;
        });

    /// <summary>
    /// v0.4.6 · What the invoice window proposes: suppliers already used in the portfolio (most recent first) and, for one
    /// building, the contracts in force today with their provider. Suggestions only: the user confirms every field.
    /// </summary>
    public object InvoiceContext(Actor actor,long pid,long? building)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        if(building is long b) AuthService.RequireBuilding(c,tx,actor,pid,b);
        // v0.4.7: for every supplier already used, what its most recent invoice was booked on. Offered as a proposal for the
        // next one; the newest document wins, a rejected one never counts.
        var seen=new HashSet<string>(StringComparer.Ordinal);var suppliers=new List<object>();var recent=new List<long>();
        foreach(var r in SqliteStore.Rows(c,tx,"""
            SELECT d.id,d.supplier,d.document_date,s.created_by,
              (SELECT l.service_code FROM fm_document_lines l WHERE l.document_id=d.id ORDER BY l.line_no LIMIT 1) AS service_code,
              (SELECT l.cost_type FROM fm_document_lines l WHERE l.document_id=d.id ORDER BY l.line_no LIMIT 1) AS cost_type,
              (SELECT COUNT(DISTINCT a.building_id) FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id WHERE l.document_id=d.id) AS buildings,
              (SELECT MIN(a.building_id) FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id WHERE l.document_id=d.id) AS building_id
            FROM fm_documents d JOIN fm_resource_scopes s ON s.resource_type='document' AND s.resource_id=d.id AND s.portfolio_id=@p0
            WHERE d.verification_status<>'REJECTED' ORDER BY d.document_date DESC,d.id DESC LIMIT 400
            """,pid))
        {
            long? lastBuilding=ToLong(r["buildings"])==1&&r["building_id"] is not null and not DBNull?ToLong(r["building_id"]):null;   // one building only: an invoice split over several proposes none
            if(lastBuilding is long lb&&ToLong(r["created_by"])==actor.Id&&!recent.Contains(lb)&&recent.Count<5)recent.Add(lb);
            if(seen.Add(CanonicalInvoice.Canonical((string)r["supplier"]!))&&suppliers.Count<60)
                suppliers.Add(new{name=(string)r["supplier"]!,last_date=(string)r["document_date"]!,last_building_id=lastBuilding,last_service_code=r["service_code"] as string,last_cost_type=r["cost_type"] as string});
        }
        string today=DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        // v0.4.13: the contracts running today by the one shared rule. Before, only the first written end date counted,
        // so a contract renewed tacitly was never proposed.
        var contracts=building is null?new List<object>():ContractService.Running(c,tx,pid,building.Value,DateOnly.FromDateTime(DateTime.Today))
            .Select(k=>(object)new{id=k.Id,service_code=k.ServiceCode,provider=k.Provider,contract_ref=k.ContractRef}).ToList();
        return new{portfolio_id=pid,building_id=building,suppliers,recent_buildings=recent,contracts};
    }

    /// <summary>
    /// v0.4.7 · Warning while typing: is this supplier and number already registered in this portfolio, or is there an invoice of
    /// the same supplier with the same amount within ten days? Answers only from the user's own portfolio; it decides nothing
    /// (the save applies the real rule) and writes nothing.
    /// </summary>
    public object InvoiceDuplicates(Actor actor,long pid,string? supplier,string? reference,string? amountChf,string? date)
    {
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        string sup=(supplier??"").Trim(),refNo=(reference??"").Trim();
        if(sup.Length is 0 or >160||refNo.Length>80)return new{exact=(object?)null,similar=Array.Empty<object>()};
        string sk=CanonicalInvoice.Canonical(sup),rk=CanonicalInvoice.Canonical(refNo);
        long? amount=null;if(TryMoney(amountChf,true,out long typed))amount=typed;
        DateOnly? day=DateOnly.TryParseExact(date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var parsed)?parsed:null;
        object? exact=null;var similar=new List<object>();
        foreach(var r in SqliteStore.Rows(c,tx,"""
            SELECT d.id,d.supplier,d.document_ref,d.document_date,d.gross_rappen,d.verification_status,
              (SELECT b.name FROM fm_cost_allocations a JOIN fm_document_lines l ON l.id=a.line_id JOIN buildings b ON b.id=a.building_id WHERE l.document_id=d.id ORDER BY a.id LIMIT 1) AS building
            FROM fm_documents d JOIN fm_resource_scopes s ON s.resource_type='document' AND s.resource_id=d.id AND s.portfolio_id=@p0
            WHERE d.verification_status<>'REJECTED' AND d.document_type='INVOICE' ORDER BY d.document_date DESC,d.id DESC LIMIT 5000
            """,pid))
        {
            if(CanonicalInvoice.Canonical((string)r["supplier"]!)!=sk)continue;
            var item=new{id=ToLong(r["id"]),document_ref=(string)r["document_ref"]!,document_date=(string)r["document_date"]!,
                gross_chf=(ToLong(r["gross_rappen"])/100m).ToString("0.00",CultureInfo.InvariantCulture),status=(string)r["verification_status"]!,building=r["building"] as string};
            if(refNo.Length>0&&CanonicalInvoice.Canonical((string)r["document_ref"]!)==rk){exact=item;continue;}
            if(amount is long want&&day is DateOnly on&&ToLong(r["gross_rappen"])==want&&similar.Count<3
               &&Math.Abs(DateOnly.ParseExact((string)r["document_date"]!,"yyyy-MM-dd",CultureInfo.InvariantCulture).DayNumber-on.DayNumber)<=10)similar.Add(item);
        }
        return new{exact,similar};
    }

    public object VerifyInvoice(Actor actor,long id,InvoiceVerify req,string key,string requestHash)
        => db.Transaction<object>((c,tx) =>
        {
            AuthService.RequirePortfolio(c,tx,actor,req.PortfolioId,true);
            AuthService.RequireResource(c,tx,"document",id,req.PortfolioId);
            // The document id travels in the URL, not in the hashed body: bind the replay to it,
            // otherwise the same key on another invoice returns the first invoice's answer.
            string replayAction="verify-invoice:"+id.ToString(CultureInfo.InvariantCulture);
            var replay=LookupReplay(c,tx,actor,replayAction,key,requestHash);
            if (replay is not null) return replay;
            var creator=SqliteStore.Scalar(c,tx,"SELECT created_by FROM fm_resource_scopes WHERE resource_type='document' AND resource_id=@p0 AND portfolio_id=@p1",id,req.PortfolioId);
            if (creator is null || ToLong(creator)==actor.Id)
                throw new UnauthorizedAccessException("Quattro occhi: creatore diverso dal revisore");
            var doc=SqliteStore.Row(c,tx,"SELECT * FROM fm_documents WHERE id=@p0",id);
            if (doc is null || !Is(doc["verification_status"],"PENDING")) throw new InvalidOperationException("Questa fattura non può essere verificata nello stato in cui si trova.");
            var lines=SqliteStore.Rows(c,tx,"SELECT * FROM fm_document_lines WHERE document_id=@p0",id);
            if (lines.Count==0 || lines.Sum(x=>ToLong(x["gross_rappen"]))!=ToLong(doc["gross_rappen"]))
                throw new InvalidOperationException("La somma delle righe non corrisponde al totale della fattura.");
            foreach (var line in lines)
            {
                long lid=ToLong(line["id"]);
                var allocations=SqliteStore.Rows(c,tx,"SELECT * FROM fm_cost_allocations WHERE line_id=@p0",lid);
                if (allocations.Count==0 || allocations.Sum(x=>ToLong(x["allocated_rappen"]))!=ToLong(line["gross_rappen"]))
                    throw new InvalidOperationException("La somma delle ripartizioni non corrisponde all'importo della riga.");
                foreach (var a in allocations)
                {
                    int y=(int)ToLong(a["fiscal_year"]);
                    if (y<int.Parse(((string)line["period_start"]!)[..4],CultureInfo.InvariantCulture) ||
                        y>int.Parse(((string)line["period_end"]!)[..4],CultureInfo.InvariantCulture))
                        throw new InvalidOperationException("L'anno della ripartizione è fuori dal periodo della riga.");
                    AuthService.RequireBuilding(c,tx,actor,req.PortfolioId,ToLong(a["building_id"]),false);
                }
            }
            SqliteStore.Execute(c,tx,"UPDATE fm_documents SET verification_status='VERIFIED' WHERE id=@p0 AND verification_status='PENDING'",id);
            SqliteStore.Execute(c,tx,"UPDATE fm_cost_allocations SET approval_status='APPROVED' WHERE line_id IN (SELECT id FROM fm_document_lines WHERE document_id=@p0)",id);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_document_reviews(document_id,portfolio_id,reviewed_by,review_evidence) VALUES(@p0,@p1,@p2,@p3)",
                id,req.PortfolioId,actor.Id,Required(req.VerificationRef,"verification_ref"));
            Journal(c,tx,actor,"ATTEST_VERIFIED","document",id,req.VerificationRef);
            var answer=new { id,status="VERIFIED",note="Attestazione interna; non revisione esterna" };
            StoreReplay(c,tx,actor,replayAction,key,requestHash,answer);
            return answer;
        });
    }
