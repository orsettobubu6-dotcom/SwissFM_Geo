using System.Globalization;
using System.Text.Json;
using SwissFm.Application;
using SwissFm.Infrastructure;
using static DiagnosticsChecks;

/// <summary>v0.4.19 · Contracts, terms and notices: a notice recorded late, the oldest sending date for every rule, first periods from the 29th or the 31st.</summary>
static class V0419Checks3
{
    private static DateOnly Day(string s)=>DateOnly.ParseExact(s,"yyyy-MM-dd",CultureInfo.InvariantCulture);
    // the same fingerprint as DiagnosticsChecks (private there): every table except the security log
    private static string Fingerprint(SqliteStore db)
    {
        using var c=db.Read();var sb=new System.Text.StringBuilder();
        foreach(var t in SqliteStore.Rows(c,null,"SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name NOT IN ('fm_security_events') ORDER BY name"))
            sb.Append(t["name"]).Append(':').Append(JsonSerializer.Serialize(SqliteStore.Rows(c,null,$"SELECT * FROM \"{t["name"]}\""))).Append('\n');
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString())));
    }
    private static string Refused(Action f){try{f();}catch(Exception e)when(e is ArgumentException or InvalidOperationException){return e.Message;}throw new Exception("accepted, expected a refusal");}

    public static void Run(Action<string,Action> check,string root)
    {
        check("CONTRACT v0.4.19 first period from the start: 29.02 and the 31st end on the last day of the month; ordinary days unchanged",()=>
        {
            DateOnly? End(string from,int months)=>ContractDeadline.Compute(Day(from),null,"AUTOMATIC",0,null,months,"TERM_END",Day(from)).EndsOn;
            Must(End("2024-02-29",12)==Day("2025-02-28"),"29.02.2024 + 12 months: "+End("2024-02-29",12));
            Must(End("2024-01-31",1)==Day("2024-02-29"),"31.01.2024 + 1 month: "+End("2024-01-31",1));
            Must(End("2025-03-31",1)==Day("2025-04-30"),"31.03.2025 + 1 month: "+End("2025-03-31",1));
            Must(End("2025-08-31",6)==Day("2026-02-28"),"31.08.2025 + 6 months: "+End("2025-08-31",6));
            // ordinary starts keep exactly the terms they had (the day before the same day-of-month)
            Must(End("2025-01-01",12)==Day("2025-12-31")&&End("2025-01-15",12)==Day("2026-01-14")&&End("2025-03-31",12)==Day("2026-03-30")&&End("2025-03-01",1)==Day("2025-03-31"),"ordinary starts unchanged");
            foreach(var (from,months) in new[]{("2025-01-01",12),("2025-01-15",12),("2025-03-31",12),("2025-01-15",6),("2025-03-01",1)})
            {
                var f=Day(from);Must(ContractDeadline.FirstEnd(f,months)==f.AddMonths(months).AddDays(-1),$"{from} + {months}: same as before");
            }
            // the renewals that follow keep the end of February
            var later=ContractDeadline.Compute(Day("2024-02-29"),null,"AUTOMATIC",1,null,12,"TERM_END",Day("2026-06-15"));
            Must(later.EndsOn==Day("2027-02-28")&&later.PreviousEnd==Day("2026-02-28"),"renewals of a contract started on 29.02: "+later.EndsOn+" / "+later.PreviousEnd);
        });
        check("CONTRACT v0.4.19 previous term and oldest sending date, computed by the same function as the terms, for the four rules",()=>
        {
            var today=Day("2026-11-26");
            ContractDeadline C(string from,string? to,int? months,int? days,int? every,string rule,DateOnly? on=null)=>ContractDeadline.Compute(Day(from),to is null?null:Day(to),"AUTOMATIC",months,days,every,rule,on??today);
            void Is(ContractDeadline d,string end,string? prev,string? prevBy,string earliest,string? prevEarliest,string what)
                =>Must(d.EndsOn==Day(end)&&d.PreviousEnd==(prev is null?null:Day(prev))&&d.PreviousNoticeBy==(prevBy is null?null:Day(prevBy))&&d.EarliestSend==Day(earliest)&&d.PreviousEarliestSend==(prevEarliest is null?null:Day(prevEarliest)),
                    $"{what}: end {d.EndsOn} prev {d.PreviousEnd} prev-by {d.PreviousNoticeBy} earliest {d.EarliestSend} prev-earliest {d.PreviousEarliestSend}");
            Is(C("2020-01-01","2020-12-31",1,null,12,"TERM_END"),"2026-12-31","2025-12-31","2025-11-30","2025-12-01","2024-12-01","end of the period, yearly");
            Is(C("2020-01-01",null,1,null,null,"YEAR_END"),"2026-12-31","2025-12-31","2025-11-30","2025-12-01","2024-12-01","end of a year");
            Is(C("2020-01-01",null,1,null,null,"QUARTER_END"),"2026-12-31","2026-09-30","2026-08-31","2026-09-01","2026-06-01","end of a quarter");
            Is(C("2020-01-01",null,1,null,null,"MONTH_END"),"2026-12-31","2026-11-30","2026-10-31","2026-11-01","2026-10-01","end of a month");
            // contract n. 8 of the beta test: renews every 6 months, two months' notice
            Is(C("2025-01-15","2025-07-14",2,null,6,"TERM_END"),"2027-07-14","2027-01-14","2026-11-14","2026-11-15","2026-05-15","six-month renewal, notice day of 14.01.2027 passed");
            // first term: no term before, the start counts
            Is(C("2026-06-01","2027-05-31",3,null,12,"TERM_END"),"2027-05-31",null,null,"2026-06-01",null,"first term");
            // a minimum duration: no calendar term before it
            Is(C("2026-01-01","2026-12-15",1,null,null,"MONTH_END"),"2026-12-31",null,null,"2026-01-01",null,"month end, the minimum duration ends 15.12: the first possible end is 31.12");
            // the two approximations of v0.4.17 that were wrong
            Is(C("2026-01-01","2026-01-31",null,30,1,"TERM_END"),"2026-12-31","2026-11-30","2026-10-31","2026-11-01","2026-10-02","monthly renewal, 30 days' notice");
            Is(C("2026-01-01","2026-01-31",1,null,1,"TERM_END",Day("2027-04-10")),"2027-05-31","2027-04-30","2027-03-31","2027-04-01","2027-03-01","monthly renewal, one month's notice");
        });
        check("CONTRACT v0.4.19 oldest sending date: exact day before / day of, three renewal and notice combinations and the four rules",()=>
        {
            using var w=new World(root);var clock=new DateTime(2026,11,26,10,0,0);var svc=new ContractService(w.Db,()=>clock);var ops=new OperationsService(w.Db);
            long Tacit(string reference,string from,string? to,int? months,int? days,int? every,string rule)
            {
                long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA',@p1,@p2,@p3,'doc')",w.B1,reference,from,to);
                w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
                ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",days,"AUTOMATIC","","contratto"));
                svc.SetNotice(w.Manager,new ContractNotice(w.Pid,k,"SERVICE",months,every,rule,"art. 8"));return k;
            }
            void Edge(long k,string term,string dayBefore,string earliest,string what)
            {
                string why=Refused(()=>svc.Decide(w.Manager,new ContractDecision(w.Pid,k,term,"TERMINATE",dayBefore,"")));
                Must(why.StartsWith($"Data di spedizione troppo vecchia per il termine del {Day(term):dd.MM.yyyy}: al più presto il {Day(earliest):dd.MM.yyyy}.",StringComparison.Ordinal),what+" day before: "+why);
                svc.Decide(w.Manager,new ContractDecision(w.Pid,k,term,"TERMINATE",earliest,""));
                svc.Decide(w.Manager,new ContractDecision(w.Pid,k,term,"REOPEN",null,""));
            }
            // three combinations of renewal and notice
            Edge(Tacit("M30","2026-01-01","2026-01-31",null,30,1,"TERM_END"),"2026-12-31","2026-10-31","2026-11-01","monthly renewal, 30 days (01.11 was refused before)");
            Edge(Tacit("Y3","2025-01-01","2025-12-31",3,null,12,"TERM_END"),"2027-12-31","2026-09-30","2026-10-01","yearly renewal, three months");
            Edge(Tacit("S2","2025-01-15","2025-07-14",2,null,6,"TERM_END"),"2027-07-14","2026-11-14","2026-11-15","six-month renewal, two months");
            // the four rules (the check ran only for "end of the period": a sending of 2024 was accepted for the term of 2026)
            long month=Tacit("ME","2020-01-01",null,1,null,null,"MONTH_END"),quarter=Tacit("QE","2020-01-01",null,1,null,null,"QUARTER_END"),year=Tacit("YE","2020-01-01",null,1,null,null,"YEAR_END"),term=Tacit("TE","2020-01-01","2020-12-31",1,null,12,"TERM_END");
            foreach(var k in new[]{month,quarter,year,term})
                Must(Refused(()=>svc.Decide(w.Manager,new ContractDecision(w.Pid,k,"2026-12-31","TERMINATE","2024-03-05",""))).StartsWith("Data di spedizione troppo vecchia",StringComparison.Ordinal),"a sending of 2024 for 2026, contract "+k);
            Edge(month,"2026-12-31","2026-10-31","2026-11-01","end of a month");
            Edge(quarter,"2026-12-31","2026-08-31","2026-09-01","end of a quarter");
            Edge(year,"2026-12-31","2025-11-30","2025-12-01","end of a year");
            Edge(term,"2026-12-31","2025-11-30","2025-12-01","end of the period");
            // one month's notice, monthly renewal, seen on 10.04.2027: 31.03.2027 belonged to the term before (it was accepted)
            clock=new DateTime(2027,4,10,10,0,0);
            long m1=Tacit("M1","2026-01-01","2026-01-31",1,null,1,"TERM_END");
            Edge(m1,"2027-05-31","2027-03-31","2027-04-01","monthly renewal, one month");
            Must(Refused(()=>svc.Decide(w.Manager,new ContractDecision(w.Pid,m1,"2027-05-31","TERMINATE","2027-03-31",""))).Contains("registrarla come disdetta tardiva per quel termine",StringComparison.Ordinal),"a date in time for the term before: the refusal says where it belongs (v0.4.29: the late notice, with reception and proof)");
        });
        // v0.4.29: the two v0.4.19 checks on the late notice are rewritten for the new rule (received by the last day; last term passed even after the term;
        // proof; confirmed by a second person). The rest of what they checked (previous term shown, refusals change nothing, taken back like any decision) stays.
        check("CONTRACT v0.4.19/v0.4.29 late notice: needs reception date and proof, a notice received after the last day is refused, it waits for a second person; ends on that term; can be taken back",()=>
        {
            using var w=new World(root);var clock=new DateTime(2026,11,26,10,0,0);var svc=new ContractService(w.Db,()=>clock);var ops=new OperationsService(w.Db);
            long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA','C-8','2025-01-15','2025-07-14','doc')",w.B1);
            w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
            ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",null,"AUTOMATIC","","contratto"));
            svc.SetNotice(w.Manager,new ContractNotice(w.Pid,k,"SERVICE",2,6,"TERM_END","art. 8"));
            JsonElement One()=>Tree(svc.List(w.Analyst,w.Pid,null)) is var l?l.GetProperty("dated").EnumerateArray().Concat(l.GetProperty("ended").EnumerateArray()).Single(i=>i.GetProperty("id").GetInt64()==k):default;
            string S(JsonElement e,string name)=>e.GetProperty(name).ValueKind==JsonValueKind.Null?"null":e.GetProperty(name).ToString();
            ContractDecision D(string term,string code,string? sent,string? received=null,string? proof=null)=>new(w.Pid,k,term,code,sent,null){ReceivedOn=received,Proof=proof};
            bool Window(){using var c=w.Db.Read();return ContractService.Running(c,null,w.Pid,w.B1,DateOnly.FromDateTime(clock)).Any(x=>x.Id==k);}

            var t0=One();var p=t0.GetProperty("previous_term");
            Must(S(t0,"state")=="TERMINABLE"&&S(t0,"ends_on")=="2027-07-14"&&S(t0,"earliest_send")=="2026-11-15"&&t0.GetProperty("running").GetBoolean()
                &&S(p,"ends_on")=="2027-01-14"&&S(p,"notice_by")=="2026-11-14"&&S(p,"earliest_send")=="2026-05-15","the list gives the previous term and its last day: "+t0);
            string before=Fingerprint(w.Db);
            Must(Refused(()=>svc.Decide(w.Manager,D("2027-01-14","TERMINATE","2026-11-10"))).Contains("con la data in cui l'altra parte l'ha ricevuta",StringComparison.Ordinal),"without reception date and proof: refused");
            Must(Refused(()=>svc.Decide(w.Manager,D("2027-01-14","TERMINATE","2026-11-10","2026-11-12","  ok  "))).Contains("almeno 10 caratteri",StringComparison.Ordinal),"a proof of two letters is no proof");
            Must(Refused(()=>svc.Decide(w.Manager,D("2027-01-14","TERMINATE","2026-11-10","2026-11-15","Raccomandata 98.123"))).Contains("arrivata tardi",StringComparison.Ordinal),"received the day after the last day: refused, it counts for the running term");
            Must(Refused(()=>svc.Decide(w.Manager,D("2027-01-14","TERMINATE","2026-05-10","2026-05-14","Raccomandata 98.123"))).StartsWith("Data di ricezione troppo vecchia per il termine del 14.01.2027: al più presto il 15.05.2026.",StringComparison.Ordinal),"too old for the previous term");
            Must(Refused(()=>svc.Decide(w.Manager,D("2027-01-14","TERMINATE","2026-11-10","2026-11-27","Raccomandata 98.123")))=="La data di ricezione non può essere futura.","future reception");
            Must(Refused(()=>svc.Decide(w.Manager,D("2027-01-14","TERMINATE","2026-11-12","2026-11-10","Raccomandata 98.123"))).Contains("non può arrivare prima di essere spedita",StringComparison.Ordinal),"received before it was sent");
            Must(Refused(()=>svc.Decide(w.Manager,D("2027-01-14","RENEW",null))).Contains("si può solo registrare una disdetta tardiva",StringComparison.Ordinal),"nothing else can be decided for a term already passed");
            Must(Refused(()=>svc.Decide(w.Manager,D("2026-07-14","TERMINATE","2026-04-10","2026-04-12","Raccomandata 98.123"))).Contains("è già passato e il contratto è continuato",StringComparison.Ordinal),"two terms back: refused, with the true reason");
            Throws<UnauthorizedAccessException>(()=>svc.Decide(w.Analyst,D("2027-01-14","TERMINATE","2026-11-10","2026-11-12","Raccomandata 98.123")));
            Must(before==Fingerprint(w.Db),"a refused late notice changed something");

            // the last day itself, recorded twelve days later with the proof: it waits for a second person
            svc.Decide(w.Manager,D("2027-01-14","TERMINATE","2026-11-12","2026-11-14"," Raccomandata 98.123 "));
            var t1=One();var lp=t1.GetProperty("late_pending");
            Must(S(t1,"state")=="TERMINABLE"&&S(t1,"ends_on")=="2027-07-14"&&S(t1,"previous_term")=="null"&&S(t1,"decision")=="null"&&S(lp,"received_on")=="2026-11-14"&&S(lp,"proof")=="Raccomandata 98.123"
                &&S(t1,"sentence").Contains("Disdetta tardiva in attesa di conferma",StringComparison.Ordinal),"pending, not effective: "+t1);
            Must(Window(),"still running");
            // a second person is needed: the proposer cannot confirm
            Throws<UnauthorizedAccessException>(()=>svc.ResolveLate(w.Manager,new ContractLateResolve(w.Pid,k,lp.GetProperty("id").GetInt64(),"CONFIRM",null)));
            svc.ResolveLate(w.Admin,new ContractLateResolve(w.Pid,k,lp.GetProperty("id").GetInt64(),"CONFIRM",null));
            var t2=One();
            Must(S(t2,"state")=="TERMINATED"&&S(t2,"ends_on")=="2027-01-14"&&t2.GetProperty("days_left").GetInt32()==49&&S(t2,"alert")=="null"&&S(t2,"renewed")=="null"&&S(t2,"previous_term")=="null"&&S(t2,"late_pending")=="null"
                &&t2.GetProperty("running").GetBoolean()&&t2.GetProperty("decision").GetProperty("late").GetBoolean()&&S(t2,"decision")!="null"&&S(t2.GetProperty("late"),"confirmed_by")=="capo","terminated on the previous term: "+t2);
            Must(S(t2,"sentence")=="Disdetta tardiva confermata (spedita il 12.11.2026; disdetta tardiva: ricevuta dall'altra parte il 14.11.2026, ultimo giorno utile 14.11.2026, proposta da anna e confermata da capo il 26.11.2026; prova: Raccomandata 98.123): il contratto termina il 14.01.2027 e non si rinnova.","sentence: "+S(t2,"sentence"));
            Must(Window(),"still running until 14.01.2027: invoices can be booked on it");
            var board=Tree(svc.List(w.Analyst,w.Pid,null)).GetProperty("alerts");Must(board.GetProperty("total").GetInt32()==0&&board.GetProperty("decided").GetInt32()==1&&board.GetProperty("late_pending").GetInt32()==0,"Oggi: no reminder, one term decided: "+board);
            Throws<InvalidOperationException>(()=>svc.Decide(w.Manager,D("2027-07-14","RENEW",null)));
            // after the term: ended, not renewed until July
            clock=new DateTime(2027,1,15,10,0,0);
            var t3=One();Must(S(t3,"state")=="ENDED"&&S(t3,"ends_on")=="2027-01-14"&&!t3.GetProperty("running").GetBoolean()&&S(t3,"sentence").StartsWith("Terminato il 14.01.2027 per disdetta tardiva (spedita il 12.11.2026",StringComparison.Ordinal),"after the term: "+t3);
            Must(!Window(),"no longer proposed for invoices");
            // taken back like any other decision
            clock=new DateTime(2026,11,27,10,0,0);
            svc.Decide(w.Manager,new ContractDecision(w.Pid,k,"2027-01-14","REOPEN",null,"Prova non valida"));
            var t4=One();Must(S(t4,"state")=="TERMINABLE"&&S(t4,"ends_on")=="2027-07-14"&&S(t4,"decision")=="null"&&S(t4,"late")=="null"&&S(t4.GetProperty("previous_term"),"ends_on")=="2027-01-14","taken back: "+t4);
            long n=w.Count("SELECT COUNT(*) FROM fm_contract_decision_v0410 WHERE contract_id=@p0",k);Must(n==2,"two rows: "+n);
        });
        check("CONTRACT v0.4.19/v0.4.29 late notice, the term before the last one passed: refused even with reception and proof, nothing changes; the last one passed is accepted (pending)",()=>
        {
            using var w=new World(root);var clock=new DateTime(2026,11,26,10,0,0);var svc=new ContractService(w.Db,()=>clock);var ops=new OperationsService(w.Db);
            long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA','C-tacito','2019-01-01','2019-12-31','doc')",w.B1);
            w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
            ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",null,"AUTOMATIC","","contratto"));
            svc.SetNotice(w.Manager,new ContractNotice(w.Pid,k,"SERVICE",1,12,"TERM_END","art"));
            string refused=Refused(()=>svc.Decide(w.Manager,new ContractDecision(w.Pid,k,"2024-12-31","TERMINATE","2024-11-30",null){ReceivedOn="2024-11-30",Proof="Raccomandata RR 1234"}));
            Must(refused.Contains("è già passato e il contratto è continuato",StringComparison.Ordinal)&&refused.Contains("31.12.2026",StringComparison.Ordinal),"a term older than the last one passed: refused with the true reason: "+refused);
            Must(w.Count("SELECT COUNT(*) FROM sqlite_master WHERE name='fm_contract_decision_v0410'")==0||w.Count("SELECT COUNT(*) FROM fm_contract_decision_v0410 WHERE contract_id=@p0",k)==0,"nothing recorded");
            svc.Decide(w.Manager,new ContractDecision(w.Pid,k,"2025-12-31","TERMINATE","2025-11-30",null){ReceivedOn="2025-11-30",Proof="Raccomandata RR 1234"});
            var l=Tree(svc.List(w.Analyst,w.Pid,null));var e=l.GetProperty("dated").EnumerateArray().Single(i=>i.GetProperty("id").GetInt64()==k);
            Must(e.GetProperty("state").GetString()=="TERMINABLE"&&e.GetProperty("ends_on").GetString()=="2026-12-31"&&e.GetProperty("running").GetBoolean()
                &&e.GetProperty("late_pending").GetProperty("term_end").GetString()=="2025-12-31","the last term passed is accepted, pending: "+e);
        });
        check("CONTRACT v0.4.19 words: one word for an ended contract; a decision to let renew says nothing about sending; running flag and not yet started",()=>
        {
            Must(ContractDeadline.Compute(Day("2025-01-01"),Day("2026-05-31"),"NO_RENEWAL",null,null,null,null,Day("2026-06-15")).Sentence=="Terminato il 31.05.2026, non rinnovabile.","fixed term over");
            Must(ContractDeadline.Compute(Day("2025-01-01"),Day("2026-06-14"),"MANUAL",2,null,null,null,Day("2026-06-15")).Sentence=="Terminato il 14.06.2026 senza un rinnovo registrato.","manual over");
            using var w=new World(root);var clock=new DateTime(2026,11,26,10,0,0);var svc=new ContractService(w.Db,()=>clock);var ops=new OperationsService(w.Db);
            long Contract(string reference,string from,string? to,string? renewal)
            {
                long k=w.Sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,valid_to,document_ref) VALUES(@p0,'PUL','Fornitore SA',@p1,@p2,@p3,'doc')",w.B1,reference,from,to);
                w.Sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',@p0,@p1,@p2,'test')",k,w.Pid,w.Admin.Id);
                if(renewal is not null)ops.SetContractTerms(w.Manager,new ContractTermsCreate(w.Pid,k,null,null,"YEAR",null,renewal,"","contratto"));return k;
            }
            long tacit=Contract("C-t","2025-01-01","2025-12-31","AUTOMATIC");svc.SetNotice(w.Manager,new ContractNotice(w.Pid,tacit,"SERVICE",1,12,"TERM_END","art"));
            long manual=Contract("C-m","2025-01-01","2027-01-31","MANUAL");long future=Contract("C-f","2027-01-04","2027-12-31","NO_RENEWAL");long bare=Contract("C-b","2025-01-01",null,null);long fixedEnd=Contract("C-e","2025-01-01","2027-02-28","NO_RENEWAL");
            svc.Decide(w.Manager,new ContractDecision(w.Pid,tacit,"2026-12-31","RENEW",null,""));
            svc.Decide(w.Manager,new ContractDecision(w.Pid,manual,"2027-01-31","RENEW",null,""));
            svc.Decide(w.Manager,new ContractDecision(w.Pid,fixedEnd,"2027-02-28","TERMINATE",null,""));
            var l=Tree(svc.List(w.Analyst,w.Pid,null));
            JsonElement One(long id)=>l.GetProperty("dated").EnumerateArray().Concat(l.GetProperty("insufficient").EnumerateArray()).Single(i=>i.GetProperty("id").GetInt64()==id);
            string t=One(tacit).GetProperty("sentence").GetString()!;
            Must(!t.Contains("spedirla entro",StringComparison.Ordinal)&&!t.Contains("23.11",StringComparison.Ordinal)&&t.Contains("deciso di lasciarlo rinnovare",StringComparison.Ordinal)&&t.Contains("01.01.2027",StringComparison.Ordinal),"let renew: "+t);
            Must(One(manual).GetProperty("sentence").GetString()!.Contains("registrare il rinnovo firmato",StringComparison.Ordinal),"renew a manual one: "+One(manual).GetProperty("sentence"));
            Must(One(fixedEnd).GetProperty("sentence").GetString()=="Termina il 28.02.2027, come deciso: non serve disdetta.","let end: "+One(fixedEnd).GetProperty("sentence"));
            Must(!One(future).GetProperty("running").GetBoolean()&&One(future).GetProperty("sentence").GetString()!.StartsWith("Inizia il 04.01.2027. ",StringComparison.Ordinal),"not started yet: "+One(future));
            Must(One(bare).GetProperty("running").GetBoolean()&&One(tacit).GetProperty("running").GetBoolean()&&One(manual).GetProperty("running").GetBoolean(),"running: a contract without data and with no end, a tacit one, a manual one");
        });
    }
}
