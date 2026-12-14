using System.Globalization;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>
/// v0.4.29 · the late notice (docs/designs/disdetta-tardiva.md): recorded even after the term, but only for the last term passed; what counts is the day the other
/// party received it; it waits for a second person (four eyes, as invoices); once confirmed the invoices dated after the term are listed «da contestare o stornare».
/// </summary>
static class V0429Checks3
{
    private static string Refused(Action f){try{f();}catch(Exception e)when(e is ArgumentException or InvalidOperationException){return e.Message;}throw new Exception("accepted, expected a refusal");}
    private static string S(JsonElement e,string name)=>e.GetProperty(name).ValueKind==JsonValueKind.Null?"null":e.GetProperty(name).ToString();

    /// <summary>Contract C-8 of the beta test: starts 15.01.2025, renews every 6 months, two months' notice. The terms end 14.07 and 14.01; the last day for a notice is 14.05 and 14.11.</summary>
    private sealed class Scene:IDisposable
    {
        public readonly World W;public DateTime Clock;public readonly ContractService Svc;public readonly long K;
        public Scene(string root,DateTime clock)
        {
            W=new World(root);Clock=clock;Svc=new ContractService(W.Db,()=>Clock);var ops=new OperationsService(W.Db);
            K=W.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA','C-8','2025-01-15','2025-07-14','doc')",W.B1);
            W.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",K,W.Pid,W.Admin.Id);
            ops.SetContractTerms(W.Manager,new ContractTermsCreate(W.Pid,K,null,null,"YEAR",null,"AUTOMATIC","","contratto"));
            Svc.SetNotice(W.Manager,new ContractNotice(W.Pid,K,"SERVICE",2,6,"TERM_END","art. 8"));
            Clock=clock;
        }
        public JsonElement One()
        {
            var l=Tree(Svc.List(W.Analyst,W.Pid,null));
            return l.GetProperty("dated").EnumerateArray().Concat(l.GetProperty("ended").EnumerateArray()).Single(i=>i.GetProperty("id").GetInt64()==K);
        }
        public ContractDecision Late(string term,string? sent,string? received,string? proof)=>new(W.Pid,K,term,"TERMINATE",sent,null){ReceivedOn=received,Proof=proof};
        public void Dispose()=>W.Dispose();
    }

    public static void Run(Action<string,Action> check,string root)
    {
        check("CONTRACT v0.4.29 late notice, the current term: an ordinary notice for the running term is decided at once, no confirmation, no reception date",()=>
        {
            using var s=new Scene(root,new DateTime(2026,11,26,10,0,0));var w=s.W;
            s.Svc.Decide(w.Manager,new ContractDecision(w.Pid,s.K,"2027-07-14","TERMINATE","2026-11-20",""));
            var e=s.One();
            Must(S(e,"state")=="TERMINATED"&&S(e,"ends_on")=="2027-07-14"&&S(e,"late_pending")=="null"&&S(e,"late")=="null"&&!e.GetProperty("decision").GetProperty("late").GetBoolean(),"decided at once on the current term: "+e);
            Must(w.Count("SELECT COUNT(*) FROM sqlite_master WHERE name='fm_contract_late_v0429'")==0,"no late request was created");
        });

        check("CONTRACT v0.4.29 late notice, the last term passed: accepted AFTER the term, with reception date and proof, pending until a second person confirms",()=>
        {
            using var s=new Scene(root,new DateTime(2027,2,1,10,0,0));var w=s.W;           // the term of 14.01.2027 is over; the contract has continued to 14.07.2027
            var t0=s.One();
            Must(S(t0,"state")=="TERMINABLE"&&S(t0,"ends_on")=="2027-07-14"&&S(t0.GetProperty("previous_term"),"ends_on")=="2027-01-14"&&S(t0.GetProperty("previous_term"),"notice_by")=="2026-11-14","the previous term, already over, is offered: "+t0);
            var res=Tree(s.Svc.Decide(w.Manager,s.Late("2027-01-14","2026-11-10","2026-11-12","Raccomandata n. 98.123")));
            Must(S(res,"late_status")=="PENDING"&&S(res,"sentence").Contains("in attesa di conferma",StringComparison.Ordinal),"pending: "+res);
            var e=s.One();var lp=e.GetProperty("late_pending");
            Must(S(e,"state")=="TERMINABLE"&&S(e,"decision")=="null"&&S(e,"ends_on")=="2027-07-14"&&S(e,"running")=="True"&&S(e,"previous_term")=="null"
                &&S(lp,"received_on")=="2026-11-12"&&S(lp,"sent_on")=="2026-11-10"&&S(lp,"last_day")=="2026-11-14"&&S(lp,"proposed_by")=="anna"&&S(lp,"proof")=="Raccomandata n. 98.123"
                &&S(e,"sentence").Contains("Disdetta tardiva in attesa di conferma: ricevuta dall'altra parte il 12.11.2026 per il termine del 14.01.2027, proposta da anna",StringComparison.Ordinal),"waiting, the contract goes on: "+e);
            Must(S(lp,"proposed_by_you")=="False"&&S(lp,"can_confirm")=="False","an analyst can neither confirm nor propose: "+lp);   // the list was read as the analyst
            var asProposer=Tree(s.Svc.List(w.Manager,w.Pid,null)).GetProperty("dated").EnumerateArray().Single(i=>i.GetProperty("id").GetInt64()==s.K).GetProperty("late_pending");
            Must(S(asProposer,"proposed_by_you")=="True"&&S(asProposer,"can_confirm")=="False"&&S(asProposer,"can_reject")=="True","the proposer sees it is hers or his: "+asProposer);
            var asOther=Tree(s.Svc.List(w.Admin,w.Pid,null)).GetProperty("dated").EnumerateArray().Single(i=>i.GetProperty("id").GetInt64()==s.K).GetProperty("late_pending");
            Must(S(asOther,"can_confirm")=="True","another person with the right can confirm: "+asOther);
            var board=Tree(s.Svc.List(w.Analyst,w.Pid,null)).GetProperty("alerts");Must(board.GetProperty("late_pending").GetInt32()==1,"Oggi counts the pending request: "+board);
            Must(Refused(()=>s.Svc.Decide(w.Manager,s.Late("2027-01-14","2026-11-10","2026-11-12","Raccomandata n. 98.123"))).Contains("già una disdetta tardiva in attesa di conferma",StringComparison.Ordinal),"one request at a time");
            long id=lp.GetProperty("id").GetInt64();
            s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,id,"CONFIRM","Controllato l'avviso di ritorno"));
            var done=s.One();
            Must(S(done,"state")=="ENDED"&&S(done,"ends_on")=="2027-01-14"&&S(done,"running")=="False"&&S(done,"late_pending")=="null"&&S(done.GetProperty("late"),"confirmed_by")=="capo"&&S(done.GetProperty("late"),"proposed_by")=="anna"
                &&S(done,"sentence").StartsWith("Terminato il 14.01.2027 per disdetta tardiva (spedita il 10.11.2026; disdetta tardiva: ricevuta dall'altra parte il 12.11.2026, ultimo giorno utile 14.11.2026, proposta da anna e confermata da capo il 01.02.2027; prova: Raccomandata n. 98.123)",StringComparison.Ordinal),"confirmed, ended on the term of the notice: "+done);
            Must(w.Count("SELECT COUNT(*) FROM fm_security_events WHERE event IN ('NET_CONTRACT_LATE_PROPOSE','NET_CONTRACT_LATE_CONFIRM')")==2,"both steps are in the security log");
            Must(Refused(()=>s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,id,"CONFIRM",null))).Contains("non è più in attesa",StringComparison.Ordinal),"a request is resolved once");
        });

        check("CONTRACT v0.4.29 late notice: the term before the last one passed stays closed; a notice received after the last day is refused with a clear sentence; nothing changes",()=>
        {
            using var s=new Scene(root,new DateTime(2027,2,1,10,0,0));var w=s.W;
            string before=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Dump(w.Db))));
            // the term before: 14.07.2026
            Must(Refused(()=>s.Svc.Decide(w.Manager,s.Late("2026-07-14","2026-04-10","2026-04-12","Raccomandata n. 98.123"))).Contains("è già passato e il contratto è continuato",StringComparison.Ordinal),"penultimate term: refused");
            // two years back
            Must(Refused(()=>s.Svc.Decide(w.Manager,s.Late("2025-01-14","2024-11-01","2024-11-02","Raccomandata n. 98.123"))).Contains("è già passato e il contratto è continuato",StringComparison.Ordinal),"older terms: refused");
            // received the day after the last day: it was sent in time but arrived late
            string late=Refused(()=>s.Svc.Decide(w.Manager,s.Late("2027-01-14","2026-11-12","2026-11-15","Raccomandata n. 98.123")));
            Must(late.Contains("La disdetta è arrivata tardi: ricevuta il 15.11.2026, dopo l'ultimo giorno utile (14.11.2026)",StringComparison.Ordinal)&&late.Contains("Conta la data in cui l'altra parte l'ha ricevuta, non quella di spedizione",StringComparison.Ordinal)&&late.Contains("14.07.2027",StringComparison.Ordinal),"received late: "+late);
            // sent in time, received late: the sending date does not help
            Must(Refused(()=>s.Svc.Decide(w.Manager,s.Late("2027-01-14","2026-11-01","2026-11-20","Raccomandata n. 98.123"))).Contains("arrivata tardi",StringComparison.Ordinal),"sent on 01.11, received on 20.11: late");
            Must(Refused(()=>s.Svc.Decide(w.Manager,s.Late("2027-01-14",null,null,"Raccomandata n. 98.123"))).Contains("data in cui l'altra parte l'ha ricevuta",StringComparison.Ordinal),"reception date required");
            Must(Refused(()=>s.Svc.Decide(w.Manager,s.Late("2027-01-14",null,"2026-11-12",null))).Contains("scrivere la prova",StringComparison.Ordinal),"proof required");
            Must(Refused(()=>s.Svc.Decide(w.Manager,s.Late("2027-01-14",null,"2026-11-12","raccom."))).Contains("almeno 10 caratteri",StringComparison.Ordinal),"proof too short");
            Must(Refused(()=>s.Svc.Decide(w.Manager,s.Late("2027-01-14",null,"2027-02-02","Raccomandata n. 98.123"))).Contains("futura",StringComparison.Ordinal),"future reception");
            Throws<ArgumentException>(()=>s.Svc.Decide(w.Manager,s.Late("2027-01-14",null,"12.11.2026","Raccomandata n. 98.123")));
            Throws<UnauthorizedAccessException>(()=>s.Svc.Decide(w.Analyst,s.Late("2027-01-14",null,"2026-11-12","Raccomandata n. 98.123")));
            Must(before==Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Dump(w.Db)))),"a refused late notice changed something");
            // the last day itself is valid, without a sending date
            Must(S(Tree(s.Svc.Decide(w.Manager,s.Late("2027-01-14",null,"2026-11-14","Raccomandata n. 98.123"))),"late_status")=="PENDING","received on the last day itself: accepted");
        });

        check("CONTRACT v0.4.29 late notice, four eyes: the proposer cannot confirm, anyone with the right can reject (with a reason), it is taken back like any decision; analysts cannot act",()=>
        {
            using var s=new Scene(root,new DateTime(2027,2,1,10,0,0));var w=s.W;
            long Propose(){s.Svc.Decide(w.Manager,s.Late("2027-01-14","2026-11-10","2026-11-12","Raccomandata n. 98.123"));
                return s.One().GetProperty("late_pending").GetProperty("id").GetInt64();}
            long a=Propose();
            Throws<UnauthorizedAccessException>(()=>s.Svc.ResolveLate(w.Manager,new ContractLateResolve(w.Pid,s.K,a,"CONFIRM",null)));
            Throws<UnauthorizedAccessException>(()=>s.Svc.ResolveLate(w.Analyst,new ContractLateResolve(w.Pid,s.K,a,"CONFIRM",null)));
            Throws<UnauthorizedAccessException>(()=>s.Svc.ResolveLate(w.Outsider,new ContractLateResolve(w.Pid,s.K,a,"CONFIRM",null)));
            Throws<ArgumentException>(()=>s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,a,"BOH",null)));
            Must(Refused(()=>s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,a,"REJECT",null))).Contains("scrivere il motivo",StringComparison.Ordinal),"a rejection needs its reason");
            Must(Refused(()=>s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,a+99,"CONFIRM",null))).Contains("non è più in attesa",StringComparison.Ordinal),"unknown request");
            Must(S(s.One(),"late_pending")!="null"&&S(s.One(),"decision")=="null","refusals changed nothing");
            s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,a,"REJECT","Avviso di ritorno non trovato"));
            var e=s.One();Must(S(e,"late_pending")=="null"&&S(e,"late")=="null"&&S(e,"state")=="TERMINABLE"&&S(e.GetProperty("previous_term"),"ends_on")=="2027-01-14","rejected: the term is offered again: "+e);
            // the proposer may reject her or his own request, and a request is taken back with the usual «annulla la decisione»
            long b=Propose();
            s.Svc.ResolveLate(w.Manager,new ContractLateResolve(w.Pid,s.K,b,"REJECT","Data sbagliata, la rifaccio"));
            long c=Propose();
            s.Svc.Decide(w.Manager,new ContractDecision(w.Pid,s.K,"2027-01-14","REOPEN",null,"Proposta per errore"));
            Must(S(s.One(),"late_pending")=="null"&&w.Count("SELECT COUNT(*) FROM fm_contract_late_v0429 WHERE status='CANCELLED' AND id=@p0",c)==1&&w.Count("SELECT COUNT(*) FROM fm_contract_late_v0429 WHERE status='REJECTED'")==2,"cancelled and rejected stay in the history");
            Must(w.Count("SELECT COUNT(*) FROM sqlite_master WHERE name='fm_contract_decision_v0410'")==0||w.Count("SELECT COUNT(*) FROM fm_contract_decision_v0410 WHERE contract_id=@p0",s.K)==0,"no decision was ever written without a confirmation");
            // a confirmed one is taken back like any decision: the contract goes on, the term is offered again
            long d=Propose();s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,d,"CONFIRM",null));
            Must(S(s.One(),"state")=="ENDED","confirmed: ended");
            s.Svc.Decide(w.Admin,new ContractDecision(w.Pid,s.K,"2027-01-14","REOPEN",null,"Prova non valida"));
            var t=s.One();Must(S(t,"state")=="TERMINABLE"&&S(t,"late")=="null"&&S(t,"decision")=="null"&&S(t.GetProperty("previous_term"),"ends_on")=="2027-01-14","taken back: "+t);
        });

        check("CONTRACT v0.4.29 late notice: a request whose term is no longer the last one passed cannot be confirmed (only rejected)",()=>
        {
            using var s=new Scene(root,new DateTime(2027,2,1,10,0,0));var w=s.W;
            s.Svc.Decide(w.Manager,s.Late("2027-01-14","2026-11-10","2026-11-12","Raccomandata n. 98.123"));
            long id=s.One().GetProperty("late_pending").GetProperty("id").GetInt64();
            s.Clock=new DateTime(2027,5,20,10,0,0);   // the last day for the term of 14.07.2027 (14.05.2027) has passed: that is now the last term passed
            var e=s.One();Must(S(e,"ends_on")=="2028-01-14"&&e.GetProperty("late_pending").GetProperty("stale").GetBoolean()&&!e.GetProperty("late_pending").GetProperty("can_confirm").GetBoolean()
                &&S(e,"sentence").Contains("non si può più confermare",StringComparison.Ordinal),"stale: "+e);
            Must(Refused(()=>s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,id,"CONFIRM",null))).Contains("non è più l'ultimo termine passato",StringComparison.Ordinal),"confirm refused");
            s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,id,"REJECT","Scaduta: è passato un altro termine"));
            Must(S(s.One(),"late_pending")=="null","rejected");
        });

        check("CONTRACT v0.4.29 invoices after the term: once confirmed, the contract lists the invoices of its supplier on its building dated after the term, «da contestare o stornare»",()=>
        {
            using var s=new Scene(root,new DateTime(2027,2,1,10,0,0));var w=s.W;
            w.Invoice(w.B1,"PUL","2027-01-14",100_000);                                   // on the day of the term: not after
            long a=w.Invoice(w.B1,"PUL","2027-01-20",120_000);                            // after: counted
            long b=w.Invoice(w.B1,"PUL","2027-01-28",230_050,"Fornitore  SA");     // same supplier (spacing): counted
            w.Invoice(w.B1,"PUL","2027-01-25",50_000,"Altro Fornitore SA");               // another supplier: not counted
            w.Invoice(w.B2,"PUL","2027-01-25",70_000);                                    // same supplier, another building: not counted
            w.Invoice(w.B1,"PUL","2027-01-26",90_000,status:"REJECTED");                  // rejected: not counted
            s.Svc.Decide(w.Manager,s.Late("2027-01-14",null,"2026-11-12","Raccomandata n. 98.123"));
            var e0=s.One();Must(S(e0,"late_invoices")=="null","nothing is flagged before the confirmation: "+S(e0,"late_invoices"));
            long id=e0.GetProperty("late_pending").GetProperty("id").GetInt64();
            var res=Tree(s.Svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,s.K,id,"CONFIRM",null)));
            Must(res.GetProperty("invoices_after_term").GetInt32()==2,"the answer says how many: "+res);
            var e=s.One();var inv=e.GetProperty("late_invoices");
            Must(inv.GetProperty("count").GetInt32()==2&&S(inv,"total_chf")=="3500.50"&&S(inv,"after")=="2027-01-14"&&inv.GetProperty("items").GetArrayLength()==2
                &&inv.GetProperty("items")[0].GetProperty("id").GetInt64()==a&&inv.GetProperty("items")[1].GetProperty("id").GetInt64()==b
                &&S(inv,"sentence")=="2 fatture di Fornitore SA con data dopo il 14.01.2027 (CHF 3500.50): da contestare o stornare.","two invoices: "+inv);
            var board=Tree(s.Svc.List(w.Analyst,w.Pid,null)).GetProperty("alerts");Must(board.GetProperty("late_invoices").GetInt32()==1,"Oggi counts the contract with invoices to contest: "+board);
            // no invoice: said so
            using var s2=new Scene(root,new DateTime(2027,2,1,10,0,0));
            s2.Svc.Decide(s2.W.Manager,s2.Late("2027-01-14",null,"2026-11-12","Raccomandata n. 98.123"));
            s2.Svc.ResolveLate(s2.W.Admin,new ContractLateResolve(s2.W.Pid,s2.K,s2.One().GetProperty("late_pending").GetProperty("id").GetInt64(),"CONFIRM",null));
            var none=s2.One().GetProperty("late_invoices");Must(none.GetProperty("count").GetInt32()==0&&S(none,"sentence")=="Nessuna fattura di Fornitore SA dopo il 14.01.2027.","none: "+none);
            Must(Tree(s2.Svc.List(s2.W.Analyst,s2.W.Pid,null)).GetProperty("alerts").GetProperty("late_invoices").GetInt32()==0,"no flag without invoices");
        });
    }
    private static string Dump(SqliteStore db)
    {
        using var c=db.Read();var sb=new System.Text.StringBuilder();
        foreach(var t in SqliteStore.Rows(c,null,"SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name NOT IN ('fm_security_events') ORDER BY name"))
            sb.Append(t["name"]).Append(':').Append(JsonSerializer.Serialize(SqliteStore.Rows(c,null,$"SELECT * FROM \"{t["name"]}\""))).Append('\n');
        return sb.ToString();
    }
}
