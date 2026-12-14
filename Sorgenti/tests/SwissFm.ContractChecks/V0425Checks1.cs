using System.Globalization;
using System.Text.Json;
using System.Runtime.ExceptionServices;
using Microsoft.Data.Sqlite;
using SwissFm.Application;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.25 · agent A25, defects of the services audit: the diagnosis board with invoice lines without a service, the scheduled alarm
/// evaluation (one failing rule, more than 500 rules, read outside the write lock, local day), null items in the lists of an invoice,
/// exceptions used to get a null, the unbounded duplicate scan under the write lock, and dates written with the current culture.
/// </summary>
static class V0425Checks1
{
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

    /// <summary>An invoice with one line and one allocation; the service of the line may be absent (CAPEX).</summary>
    private static long LineWithoutService(DiagnosticsChecks.World w,long building,string supplier,string docRef,string date,string start,string end)
    {
        long d=w.Sql("INSERT INTO fm_documents(supplier,document_ref,document_type,document_date,gross_rappen,verification_status,evidence_ref) VALUES(@p0,@p1,'INVOICE',@p2,100000,'VERIFIED','test')",supplier,docRef,date);
        w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('document',@p0,@p1,@p2,'test')",d,w.Pid,w.Admin.Id);
        long l=w.Sql("INSERT INTO fm_document_lines(document_id,line_no,service_code,cost_type,gross_rappen,period_start,period_end) VALUES(@p0,1,NULL,'CAPEX',100000,@p1,@p2)",d,start,end);
        w.Sql("INSERT INTO fm_cost_allocations(line_id,building_id,fiscal_year,allocated_rappen,allocation_method,approval_status,evidence_ref) VALUES(@p0,@p1,2026,100000,'DIRECT','APPROVED','test')",l,building);
        return d;
    }

    /// <summary>An approved STALE rule (no samples: outcome NO_DATA) written by hand; the approver is a different user.</summary>
    private static long ActiveRule(DiagnosticsChecks.World w,long building,long point,string code)
        =>w.Db.Transaction<long>((c,tx)=>
        {
            long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_alarm_rules_v032(portfolio_id,building_id,point_id,rule_code,comparator,threshold_milli,consecutive_samples,max_gap_seconds,stale_after_seconds,severity,procedure_ref,evidence_ref,created_by) VALUES(@p0,@p1,@p2,@p3,'STALE',NULL,1,3600,3600,'INFO','proc','ev',@p4)",w.Pid,building,point,code,w.Admin.Id);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) VALUES(@p0,'APPROVE',@p1,'ev')",id,w.Manager.Id);
            return id;
        });

    private static long Runtime(DiagnosticsChecks.World w)=>w.Count("SELECT COUNT(*) FROM fm_alarm_runtime_v032");

    private static InvoiceCreate Invoice(long pid,long building,string supplier,string docRef,List<InvoiceLine>? lines=null)
        =>new(pid,"INVOICE",supplier,docRef,"2026-05-10","100.00","EV-A25",lines??new List<InvoiceLine>
        {
            new(1,"CAPEX",null,"100.00","2026-05-01","2026-05-31",new List<InvoiceAllocation>{new(building,2026,"100.00","DIRECT","EV-A25")})
        });

    private static string Key()=>"a25-"+Guid.NewGuid().ToString("N");
    private static string Hash()=>Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");

    private static void WithCulture(string name,Action body)
    {
        var before=CultureInfo.CurrentCulture;
        try{CultureInfo.CurrentCulture=new CultureInfo(name);body();}
        finally{CultureInfo.CurrentCulture=before;}
    }

    public static void Run(Action<string,Action> check,string root)
    {
        // ------------------------------------------------------------------ 1 · diagnosis
        check("DIAGNOSI v0.4.25 (1) two CAPEX invoices without a service, same supplier and building, overlapping periods: the board does not throw and reports the overlap",()=>
        {
            using var w=new World(root);
            LineWithoutService(w,w.B1,"Impresa Edile SA","CAPEX-1","2026-03-05","2026-02-01","2026-02-28");
            long second=LineWithoutService(w,w.B1,"impresa edile sa","CAPEX-2","2026-04-05","2026-02-10","2026-03-12");
            var found=w.Board()
                .GetProperty("findings").EnumerateArray().Where(f=>f.GetProperty("rule").GetString()=="BILLING"&&f.GetProperty("object_id").GetInt64()==second).ToList();
            Must(found.Any(f=>f.GetProperty("what").GetString()!.Contains("sovrapposto per",StringComparison.Ordinal)),"overlap finding present for the second invoice: "+string.Join(" | ",found));
            Must(found.All(f=>!f.GetProperty("what").GetString()!.StartsWith(":",StringComparison.Ordinal)),"the sentence does not start with a bare colon");
        });

        // ------------------------------------------------------------------ 2 · scheduled alarms
        check("ALLARMI v0.4.25 (2a) a rule that throws does not stop the following ones: it is counted and described in the result",()=>
        {
            using var w=new World(root);var alarms=new AlarmService(w.Db);
            long bad=w.Point(w.B1,"A25-BAD"),good=w.Point(w.B1,"A25-GOOD");
            w.Sql("INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality) VALUES(@p0,'abcd-ef-ghTij:kl:mnZ',1000,'VALID')",bad);   // passes the GLOB, cannot be parsed as a date
            long ruleBad=ActiveRule(w,w.B1,bad,"A25_BAD"),ruleGood=ActiveRule(w,w.B1,good,"A25_GOOD");
            Must(ruleBad<ruleGood,"the failing rule comes first");
            var run=alarms.EvaluateScheduledDetailed(new DateOnly(2026,6,15));
            Must(run.Failed==1&&run.Errors.Count==1&&run.Errors[0].Contains(ruleBad.ToString(Inv),StringComparison.Ordinal),"one failure, named by rule: "+run);
            Must(run.Evaluated==1&&Runtime(w)==1&&w.Count("SELECT COUNT(*) FROM fm_alarm_runtime_v032 WHERE rule_id=@p0",ruleGood)==1,"the healthy rule after it was evaluated: "+run);
        });
        check("ALLARMI v0.4.25 (2b) more than 500 active rules are all evaluated, in pages of 500, without an error",()=>
        {
            using var w=new World(root);var alarms=new AlarmService(w.Db);
            long point=w.Point(w.B1,"A25-MANY");
            w.Db.Transaction<object?>((c,tx)=>
            {
                for(int i=0;i<520;i++)
                {
                    long id=SqliteStore.Execute(c,tx,"INSERT INTO fm_alarm_rules_v032(portfolio_id,building_id,point_id,rule_code,comparator,threshold_milli,consecutive_samples,max_gap_seconds,stale_after_seconds,severity,procedure_ref,evidence_ref,created_by) VALUES(@p0,@p1,@p2,@p3,'STALE',NULL,1,3600,3600,'INFO','proc','ev',@p4)",w.Pid,w.B1,point,"A25_"+i.ToString("0000"),w.Admin.Id);
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) VALUES(@p0,'APPROVE',@p1,'ev')",id,w.Manager.Id);
                }
                return null;
            });
            var run=alarms.EvaluateScheduledDetailed(new DateOnly(2026,6,15));
            Must(run.Evaluated==520&&run.Failed==0&&Runtime(w)==520,"520 evaluated: "+run+", runtime rows "+Runtime(w));
        });
        check("ALLARMI v0.4.25 (2c) the list of the rules is read with the read connection: with the write lock held elsewhere the run still returns, with the failure counted",()=>
        {
            using var w=new World(root);var alarms=new AlarmService(w.Db);
            ActiveRule(w,w.B1,w.Point(w.B1,"A25-LOCK"),"A25_LOCK");
            using var holder=new SqliteConnection("Data Source="+w.Path);holder.Open();
            using(var cmd=holder.CreateCommand()){cmd.CommandText="BEGIN IMMEDIATE";cmd.ExecuteNonQuery();}
            try
            {
                var run=alarms.EvaluateScheduledDetailed(new DateOnly(2026,6,15));
                Must(run.Failed==1&&run.Evaluated==0,"listing did not need the write lock, the evaluation could not write and is counted: "+run);
            }
            finally{using var cmd=holder.CreateCommand();cmd.CommandText="ROLLBACK";cmd.ExecuteNonQuery();}
        });
        check("ALLARMI v0.4.25 (2d) the membership of the building is judged on the local day passed in, not on the UTC day of SQLite",()=>
        {
            using var w=new World(root);var alarms=new AlarmService(w.Db);
            long late=w.Building(104,"Via Quattro 4",w.Pid);
            w.Sql("UPDATE portfolio_buildings SET valid_from='2026-06-16' WHERE building_id=@p0",late);
            long rule=ActiveRule(w,late,w.Point(late,"A25-DAY"),"A25_DAY");
            var before=alarms.EvaluateScheduledDetailed(new DateOnly(2026,6,15));
            Must(before.Evaluated==0&&before.Skipped==1&&Runtime(w)==0,"on 15.06.2026 the building is not yet a member: "+before);
            var after=alarms.EvaluateScheduledDetailed(new DateOnly(2026,6,16));
            Must(after.Evaluated==1&&after.Skipped==0&&w.Count("SELECT COUNT(*) FROM fm_alarm_runtime_v032 WHERE rule_id=@p0",rule)==1,"on 16.06.2026 it is: "+after);
        });

        // ------------------------------------------------------------------ 3 · null items
        check("FATTURE v0.4.25 (3a) a null item in Lines is a validation error (ArgumentException, Italian), not a NullReferenceException",()=>
        {
            using var w=new World(root);var fin=new FinancialService(w.Db);
            var ex=Throws<ArgumentException>(()=>fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Null SA","N-1",new List<InvoiceLine>{null!}),Key(),Hash()));
            Must(ex.Message.Contains("riga",StringComparison.OrdinalIgnoreCase),"Italian sentence about the line: "+ex.Message);
        });
        check("FATTURE v0.4.25 (3b) a null item in Allocations is a validation error (ArgumentException, Italian), not a NullReferenceException",()=>
        {
            using var w=new World(root);var fin=new FinancialService(w.Db);
            var line=new InvoiceLine(1,"CAPEX",null,"100.00","2026-05-01","2026-05-31",new List<InvoiceAllocation>{null!});
            var ex=Throws<ArgumentException>(()=>fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Null SA","N-2",new List<InvoiceLine>{line}),Key(),Hash()));
            Must(ex.Message.Contains("ripartizion",StringComparison.OrdinalIgnoreCase),"Italian sentence about the allocation: "+ex.Message);
            Must(w.Count("SELECT COUNT(*) FROM fm_documents")==0,"nothing written");
        });

        // ------------------------------------------------------------------ 4 · no exception for a null
        check("FATTURE v0.4.25 (4) the amount typed in the duplicate warning is judged without throwing and catching: same answers, no first-chance exception",()=>
        {
            using var w=new World(root);var fin=new FinancialService(w.Db);
            var line=new InvoiceLine(1,"CAPEX",null,"12.50","2026-05-01","2026-05-31",new List<InvoiceAllocation>{new(w.B1,2026,"12.50","DIRECT","EV-A25")});
            fin.CreateInvoice(w.Manager,new InvoiceCreate(w.Pid,"INVOICE","Duplicati SA","D-1","2026-05-10","12.50","EV-A25",new List<InvoiceLine>{line}),Key(),Hash());
            int Similar(string? amount)=>Tree(fin.InvoiceDuplicates(w.Manager,w.Pid,"Duplicati SA","D-2",amount,"2026-05-12")).GetProperty("similar").GetArrayLength();
            foreach(string ok in new[]{"12.50","12,50","12.5","+12.50"," 12.50 ","1'2.50","1’2.50"})
                Must(Similar(ok)==1,"valid amount «"+ok+"» finds the invoice of the same amount");
            int thrown=0;EventHandler<FirstChanceExceptionEventArgs> count=(_,_)=>Interlocked.Increment(ref thrown);
            AppDomain.CurrentDomain.FirstChanceException+=count;
            try
            {
                foreach(string bad in new[]{"abc","12.505","99999999999999","12.50.1","1e3","-12.50","","  "})
                    Must(Similar(bad)==0,"amount «"+bad+"» finds nothing and does not fail");
            }
            finally{AppDomain.CurrentDomain.FirstChanceException-=count;}
            Must(thrown==0,"no exception was raised to get a null: "+thrown);
        });

        // ------------------------------------------------------------------ 5 · duplicate scan
        check("FATTURE v0.4.25 (5a) a duplicate of an old document without a row in the identity table is still refused, and so is an ordinary duplicate",()=>
        {
            using var w=new World(root);var fin=new FinancialService(w.Db);
            w.Sql("INSERT INTO fm_documents(supplier,document_ref,document_type,document_date,gross_rappen,evidence_ref) VALUES('Müller Straße AG','R-1','INVOICE','2025-01-10',10000,'old')");
            var legacy=Throws<InvalidOperationException>(()=>fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"MÜLLER STRASSE AG","r-1"),Key(),Hash()));
            Must(legacy.Message.Contains("già registrato",StringComparison.Ordinal),legacy.Message);
            fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Nuova Impresa SA","N-1"),Key(),Hash());
            var plain=Throws<InvalidOperationException>(()=>fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"NUOVA impresa sa","n-1"),Key(),Hash()));
            Must(plain.Message.Contains("già registrato",StringComparison.Ordinal),plain.Message);
        });
        check("FATTURE v0.4.25 (5b) the in-memory comparison looks only at documents without an identity row: a document that has one is not read again",()=>
        {
            using var w=new World(root);var fin=new FinancialService(w.Db);
            // A document whose identity row holds other keys than its own text: only a scan of every document would find a match with it.
            long d=w.Sql("INSERT INTO fm_documents(supplier,document_ref,document_type,document_date,gross_rappen,evidence_ref) VALUES('Straße Prüfung AG','S-1','INVOICE','2025-01-10',10000,'old')");
            w.Sql("INSERT INTO fm_invoice_identity(document_id,supplier_key,reference_key,document_type) VALUES(@p0,'other-key','other-ref','INVOICE')",d);
            fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"STRASSE PRÜFUNG AG","s-1"),Key(),Hash());
            Must(w.Count("SELECT COUNT(*) FROM fm_documents")==2,"the new invoice was accepted: only identity-less documents are compared in memory");
        });

        // ------------------------------------------------------------------ 6 · culture
        check("DATE v0.4.25 (6a) with the Thai culture (Buddhist calendar) the invoice date is written in the Gregorian calendar",()=>
        {
            using var w=new World(root);var fin=new FinancialService(w.Db);
            WithCulture("th-TH",()=>fin.CreateInvoice(w.Manager,Invoice(w.Pid,w.B1,"Thai SA","T-1"),Key(),Hash()));
            Must(w.Db.Transaction((c,tx)=>(string)SqliteStore.Rows(c,tx,"SELECT document_date FROM fm_documents")[0]["document_date"]!)=="2026-05-10","document_date");
        });
        check("DATE v0.4.25 (6b) with the Thai culture memberships, areas and contracts keep Gregorian dates, and the checks against the start date still work",()=>
        {
            using var w=new World(root);var fm=new FacilityService(w.Db);
            long other=w.Building(201,"Via Altra 1",w.Other);
            WithCulture("th-TH",()=>
            {
                long member=Tree(fm.AssignBuilding(w.Admin,new MembershipCreate(w.Pid,other,"2026-06-01",null,"EV-A25"))).GetProperty("id").GetInt64();
                Must(w.Db.Transaction((c,tx)=>(string)SqliteStore.Rows(c,tx,"SELECT valid_from FROM portfolio_buildings WHERE id=@p0",member)[0]["valid_from"]!)=="2026-06-01","membership valid_from");
                Throws<InvalidOperationException>(()=>fm.CloseMembership(w.Admin,new MembershipClose(w.Pid,member,"2026-03-01","EV-A25")));   // before its start
                fm.CloseMembership(w.Admin,new MembershipClose(w.Pid,member,"2026-12-31","EV-A25"));
                Must(w.Db.Transaction((c,tx)=>(string)SqliteStore.Rows(c,tx,"SELECT valid_to FROM portfolio_buildings WHERE id=@p0",member)[0]["valid_to"]!)=="2026-12-31","membership valid_to");

                long area=Tree(fm.AddArea(w.Admin,new AreaCreate(w.Pid,w.B1,"SIA416_GF",120.5,"2026-06-01","PENDING","DOC-A25"))).GetProperty("id").GetInt64();
                Must(w.Db.Transaction((c,tx)=>(string)SqliteStore.Rows(c,tx,"SELECT valid_from FROM building_areas WHERE id=@p0",area)[0]["valid_from"]!)=="2026-06-01","area valid_from");
                Throws<InvalidOperationException>(()=>fm.CloseArea(w.Admin,new AreaClose(w.Pid,area,"2026-03-01","EV-A25")));

                long contract=Tree(fm.CreateContract(w.Admin,new ContractCreate(w.Pid,w.B1,"ADM","Studio A","K-A25","2026-06-01","2027-05-31","DOC-A25",null))).GetProperty("id").GetInt64();
                Must(w.Db.Transaction((c,tx)=>(string)SqliteStore.Rows(c,tx,"SELECT valid_from FROM fm_contracts WHERE id=@p0",contract)[0]["valid_from"]!)=="2026-06-01","contract valid_from");
            });
        });
    }
}
