using Microsoft.Data.Sqlite;
using SwissFm.Domain;
using SwissFm.Infrastructure;
using System.Globalization;
using System.Text.Json;

namespace SwissFm.Application;

// v0.4.8 · Contracts: the last day to give notice, also for tacit renewal, and a list where nothing disappears in silence.
// The dates are arithmetic on what was entered from the contract (start, end, renewal, notice, the date a notice takes
// effect). They are an operational help, not legal advice: the contract itself and, for leases and insurance, the law decide.
// A contract that lacks a piece of data is listed apart with what is missing; no date is ever guessed.

/// <summary>What is needed on top of the existing terms to compute a notice date. Null = not known.</summary>
public sealed record ContractNotice(long PortfolioId,long ContractId,string ContractType,int? NoticeMonths,int? RenewalMonths,string TerminationRule,string EvidenceRef);

/// <summary>v0.4.10 · What was decided for one term of a contract. Decision: RENEW, TERMINATE, RENEGOTIATE, or REOPEN to take a decision back.</summary>
public sealed record ContractDecision(long PortfolioId,long ContractId,string TermEnd,string Decision,string? SentOn,string? Note)
{
    /// <summary>v0.4.29 · Late notice (for the last term passed): the day the other party RECEIVED it. This is the day that counts.</summary>
    public string? ReceivedOn{get;init;}
    /// <summary>v0.4.29 · Late notice: the proof (for example "raccomandata n. …", "conferma scritta del …").</summary>
    public string? Proof{get;init;}
}
/// <summary>v0.4.29 · Second person on a late notice: Action CONFIRM or REJECT. The proposer cannot confirm (four eyes, as for invoices).</summary>
public sealed record ContractLateResolve(long PortfolioId,long ContractId,long RequestId,string Action,string? Note);

public sealed record ContractDeadline(string State,DateOnly? EndsOn,DateOnly? NoticeBy,DateOnly? SendBy,int? DaysLeft,string Sentence,string[] Missing)
{
    /// <summary>v0.4.19 · Tacit renewal: the term just before the running one (its notice day has passed), and its last day for a notice. Null during the first term.</summary>
    public DateOnly? PreviousEnd{get;init;}
    public DateOnly? PreviousNoticeBy{get;init;}
    /// <summary>v0.4.19 · The oldest plausible sending date of a notice for the running term: the day after the last day for a notice of the term before, else the start.</summary>
    public DateOnly? EarliestSend{get;init;}
    /// <summary>v0.4.19 · The same for the previous term (a notice sent in time but recorded late).</summary>
    public DateOnly? PreviousEarliestSend{get;init;}
    /// <summary>v0.4.19 · The last day a notice must have arrived for a term ending on <paramref name="end"/>.</summary>
    public static DateOnly NoticeDay(DateOnly end,int? noticeMonths,int? noticeDays)=>noticeMonths is int m?end.AddDays(1).AddMonths(-m).AddDays(-1):end.AddDays(-(noticeDays??0));
    /// <summary>
    /// v0.4.19 · The last day of a first period of <paramref name="months"/> months starting on <paramref name="from"/>: the day before the same
    /// day-of-month, or the last day of the month when that day does not exist (29.02.2024 + 12 months → 28.02.2025, not 27.02).
    /// </summary>
    public static DateOnly FirstEnd(DateOnly from,int months){var e=from.AddMonths(months);return e.Day<from.Day?e:e.AddDays(-1);}
    /// <summary>v0.4.19 · The calendar term before <paramref name="end"/> (an end of month, quarter or year).</summary>
    private static DateOnly PreviousOf(DateOnly end,string rule)=>new DateOnly(end.Year,end.Month,1).AddMonths(-(rule switch{"MONTH_END"=>0,"QUARTER_END"=>2,_=>11})).AddDays(-1);
    /// <summary>v0.4.19 · How long one term lasts with a calendar rule, in months.</summary>
    public static int CalendarMonths(string? rule)=>rule switch{"MONTH_END"=>1,"QUARTER_END"=>3,_=>12};
    /// <summary>Days kept free between sending a notice and the day it must have arrived (registered mail, a weekend).</summary>
    public const int MailMarginDays=7;

    /// <summary>v0.4.9 · The reminder steps of "Oggi", in days before the date to respect.</summary>
    public static readonly int[] AlertDays={90,30,7};
    /// <summary>Which reminder step a contract is in: D7, D30, D90, or null when the date is further away or there is none.</summary>
    public static string? Stage(string state,int? daysLeft)=>
        state is not("TERMINABLE" or "DECIDE" or "ENDS")||daysLeft is not int d||d<0?null:d<=7?"D7":d<=30?"D30":d<=90?"D90":null;

    private static string It(DateOnly d)=>d.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture);
    private static ContractDeadline Missing_(params string[] what)=>new("INSUFFICIENT",null,null,null,null,"Dati insufficienti per calcolare un termine: manca "+string.Join(", ",what)+".",what);
    private static DateOnly EndOf(DateOnly day,string rule)=>rule switch
    {
        "MONTH_END"=>new DateOnly(day.Year,day.Month,DateTime.DaysInMonth(day.Year,day.Month)),
        "QUARTER_END"=>new DateOnly(day.Year,(day.Month-1)/3*3+3,DateTime.DaysInMonth(day.Year,(day.Month-1)/3*3+3)),
        _=>new DateOnly(day.Year,12,31),
    };

    /// <summary>
    /// Pure calculation. renewal: AUTOMATIC (tacit), MANUAL (ends unless renewed), NO_RENEWAL (ends), UNKNOWN/null.
    /// rule: TERM_END (the notice takes effect at the end of the running term), MONTH_END, QUARTER_END, YEAR_END.
    /// The notice is "N months before the end" when noticeMonths is given, otherwise noticeDays days before.
    /// </summary>
    public static ContractDeadline Compute(DateOnly validFrom,DateOnly? validTo,string? renewal,int? noticeMonths,int? noticeDays,int? renewalMonths,string? rule,DateOnly today)
    {
        rule=string.IsNullOrEmpty(rule)?"TERM_END":rule;
        bool hasNotice=noticeMonths is >=0||noticeDays is >=0;
        DateOnly Before(DateOnly end)=>NoticeDay(end,noticeMonths,noticeDays);
        string noticeText=noticeMonths is int nm?(nm==1?"1 mese":nm+" mesi"):(noticeDays??0)==1?"1 giorno":(noticeDays??0)+" giorni";
        switch(renewal)
        {
            case "NO_RENEWAL":
                if(validTo is not DateOnly fixedEnd)return Missing_("la data di scadenza");
                return fixedEnd<today
                    ?new("ENDED",fixedEnd,null,null,null,$"Terminato il {It(fixedEnd)}, non rinnovabile.",Array.Empty<string>())
                    :new("ENDS",fixedEnd,null,null,fixedEnd.DayNumber-today.DayNumber,$"Termina il {It(fixedEnd)} e non si rinnova: non serve disdetta.",Array.Empty<string>());
            case "MANUAL":
                if(validTo is not DateOnly manualEnd)return Missing_("la data di scadenza");
                if(manualEnd<today)return new("ENDED",manualEnd,null,null,null,$"Terminato il {It(manualEnd)} senza un rinnovo registrato.",Array.Empty<string>());
                var decide=hasNotice?Before(manualEnd):manualEnd;if(decide<today)decide=today;
                return new("DECIDE",manualEnd,decide,decide,decide.DayNumber-today.DayNumber,
                    $"Termina il {It(manualEnd)} se non viene rinnovato: decidere entro il {It(decide)}"+(hasNotice?$" (preavviso di {noticeText}).":"."),Array.Empty<string>());
            case "AUTOMATIC":
                if(!hasNotice)return Missing_("il preavviso di disdetta");
                DateOnly end;DateOnly? prev=null,prev2=null;
                if(rule=="TERM_END")
                {
                    if(renewalMonths is <=0)renewalMonths=null;
                    DateOnly? first=validTo??(renewalMonths is int rm?FirstEnd(validFrom,rm):null);
                    if(first is not DateOnly e)return Missing_("la fine del primo periodo oppure la durata di ogni rinnovo");
                    for(int guard=0;Before(e)<today;guard++)
                    {
                        // the term that was running has passed its notice date: the contract continues for one more renewal
                        if(renewalMonths is not int step)return Missing_("la durata di ogni rinnovo (il termine per disdire per il "+It(e)+" è già passato)");
                        if(guard>1200)return Missing_("una durata di rinnovo utilizzabile");
                        prev2=prev;prev=e;
                        e=e.AddDays(1).AddMonths(step).AddDays(-1);
                    }
                    end=e;
                }
                else
                {
                    end=EndOf(today,rule);
                    for(int guard=0;Before(end)<today||(validTo is DateOnly minimum&&end<minimum);guard++)
                    {
                        if(guard>1200)return Missing_("un termine di disdetta utilizzabile");
                        end=EndOf(end.AddDays(1),rule);
                    }
                    // v0.4.19: the calendar terms before this one, if the contract already allowed them (started, minimum duration reached)
                    bool IsTerm(DateOnly t)=>t>=validFrom&&(validTo is not DateOnly min||t>=min);
                    var p1=PreviousOf(end,rule);
                    if(IsTerm(p1)){prev=p1;var p2=PreviousOf(p1,rule);if(IsTerm(p2))prev2=p2;}
                }
                var by=Before(end);var send=by.AddDays(-MailMarginDays);
                string effect=rule switch{"MONTH_END"=>"per la fine di un mese","QUARTER_END"=>"per la fine di un trimestre","YEAR_END"=>"per la fine di un anno",_=>"per la fine del periodo in corso"};
                string sending=send<today
                    ?$"la disdetta deve arrivare entro il {It(by)}: i {MailMarginDays} giorni di margine per la posta sono già passati, consegnarla subito"
                    :$"la disdetta deve arrivare entro il {It(by)}: spedirla entro il {It(send)}";
                // v0.4.19: a notice for a term is sent after the last day for a notice of the term before it (the same function computes both)
                DateOnly Earliest(DateOnly? before){var x=before is DateOnly b?Before(b).AddDays(1):validFrom;return x<validFrom?validFrom:x;}
                return new ContractDeadline("TERMINABLE",end,by,send,by.DayNumber-today.DayNumber,
                    $"Rinnovo tacito, disdetta {effect} con preavviso di {noticeText}. Prossima data utile: {It(end)}; {sending}. Senza disdetta continua dal {It(end.AddDays(1))}.",Array.Empty<string>())
                    {PreviousEnd=prev,PreviousNoticeBy=prev is DateOnly pp?Before(pp):null,EarliestSend=Earliest(prev),PreviousEarliestSend=prev is null?null:Earliest(prev2)};
            default:
                return Missing_("il tipo di rinnovo (tacito, da rinnovare, non rinnovabile)");
        }
    }
}

public sealed class ContractService(SqliteStore db,Func<DateTime>? clock=null)
{
    private const string DecisionSchema="""
        CREATE TABLE IF NOT EXISTS fm_contract_decision_v0410(
          id INTEGER PRIMARY KEY,
          contract_id INTEGER NOT NULL REFERENCES fm_contracts(id) ON DELETE RESTRICT,
          portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
          term_end TEXT NOT NULL CHECK(length(term_end)=10),
          decision TEXT NOT NULL CHECK(decision IN ('RENEW','TERMINATE','RENEGOTIATE','REOPEN')),
          sent_on TEXT CHECK(sent_on IS NULL OR (length(sent_on)=10 AND decision='TERMINATE')),
          note TEXT NOT NULL DEFAULT '' CHECK(length(note)<=300),
          decided_by INTEGER NOT NULL REFERENCES fm_users(id),
          decided_at_utc TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_fm_contract_decision_v0410 ON fm_contract_decision_v0410(contract_id,term_end,id);
        """;
    /// <summary>v0.4.29 · A late notice waits here until a second person confirms it; only then a TERMINATE decision is written.</summary>
    private const string LateSchema="""
        CREATE TABLE IF NOT EXISTS fm_contract_late_v0429(
          id INTEGER PRIMARY KEY,
          contract_id INTEGER NOT NULL REFERENCES fm_contracts(id) ON DELETE RESTRICT,
          portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
          term_end TEXT NOT NULL CHECK(length(term_end)=10),
          sent_on TEXT CHECK(sent_on IS NULL OR length(sent_on)=10),
          received_on TEXT NOT NULL CHECK(length(received_on)=10),
          proof TEXT NOT NULL CHECK(length(trim(proof))>0 AND length(proof)<=300),
          status TEXT NOT NULL CHECK(status IN ('PENDING','CONFIRMED','REJECTED','CANCELLED')),
          proposed_by INTEGER NOT NULL REFERENCES fm_users(id), proposed_at_utc TEXT NOT NULL,
          resolved_by INTEGER REFERENCES fm_users(id), resolved_at_utc TEXT, resolve_note TEXT NOT NULL DEFAULT '' CHECK(length(resolve_note)<=300),
          decision_id INTEGER REFERENCES fm_contract_decision_v0410(id));
        CREATE INDEX IF NOT EXISTS ix_fm_contract_late_v0429 ON fm_contract_late_v0429(contract_id,status,id);
        """;
    private const string Schema="""
        CREATE TABLE IF NOT EXISTS fm_contract_notice_v048(
          contract_id INTEGER PRIMARY KEY REFERENCES fm_contracts(id) ON DELETE RESTRICT,
          portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
          contract_type TEXT NOT NULL CHECK(contract_type IN ('SERVICE','UTILITY','LEASE','INSURANCE','OTHER')),
          notice_months INTEGER CHECK(notice_months IS NULL OR notice_months BETWEEN 0 AND 120),
          renewal_months INTEGER CHECK(renewal_months IS NULL OR renewal_months BETWEEN 1 AND 600),
          termination_rule TEXT NOT NULL CHECK(termination_rule IN ('TERM_END','MONTH_END','QUARTER_END','YEAR_END')),
          evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
          updated_by INTEGER NOT NULL REFERENCES fm_users(id), updated_at_utc TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS fm_contract_notice_events_v048(
          id INTEGER PRIMARY KEY, contract_id INTEGER NOT NULL REFERENCES fm_contracts(id), portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
          snapshot_json TEXT NOT NULL, actor_id INTEGER NOT NULL REFERENCES fm_users(id), at_utc TEXT NOT NULL);
        """;
    public static readonly (string Code,string Label)[] Types={("SERVICE","Servizio"),("UTILITY","Utenza"),("LEASE","Locazione"),("INSURANCE","Assicurazione"),("OTHER","Altro")};
    public static readonly (string Code,string Label)[] Rules={("TERM_END","Fine del periodo in corso"),("MONTH_END","Fine di un mese"),("QUARTER_END","Fine di un trimestre"),("YEAR_END","Fine di un anno")};
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static long L(object? v)=>Convert.ToInt64(v,Inv);
    private static int? I(object? v)=>v is null or DBNull?null:Convert.ToInt32(v,Inv);
    private static DateOnly D(string s)=>DateOnly.ParseExact(s[..10],"yyyy-MM-dd",Inv);
    private static string? Iso(DateOnly? d)=>d?.ToString("yyyy-MM-dd",Inv);
    private DateOnly Today()=>DateOnly.FromDateTime((clock??(()=>DateTime.Now))());
    private static bool HasSchema(SqliteConnection c,SqliteTransaction? tx)=>SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_contract_notice_v048'");
    private static string Caveat(string? type)=>type switch
    {
        "LEASE"=>"Locazione: termini, scadenze e forma della disdetta sono fissati dal Codice delle obbligazioni (art. 266a e seguenti) e possono prevalere su quanto scritto qui. Il calcolo è solo indicativo.",
        "INSURANCE"=>"Assicurazione: la legge sul contratto d'assicurazione prevede diritti di disdetta propri, che possono prevalere su quanto scritto qui. Il calcolo è solo indicativo.",
        _=>"",
    };

    private sealed record Decided(long ContractId,DateOnly TermEnd,string Code,DateOnly? SentOn,string Note,string By,string At){public long Id{get;init;}}
    /// <summary>v0.4.29 · A late notice: waiting for a second person (PENDING) or confirmed (CONFIRMED, linked to the decision it created).</summary>
    private sealed record Late(long Id,long ContractId,DateOnly TermEnd,DateOnly? SentOn,DateOnly ReceivedOn,string Proof,string Status,long ProposedById,string ProposedBy,string ProposedAt,string? ResolvedBy,string? ResolvedAt,long? DecisionId);
    private static DateOnly? recorded0(Decided d)=>DateOnly.TryParseExact(d.At.Length>=10?d.At[..10]:"","yyyy-MM-dd",Inv,DateTimeStyles.None,out var at)?at:null;
    private static List<Late> LoadLates(SqliteConnection c,SqliteTransaction? tx,long pid)
    {
        var list=new List<Late>();
        if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_contract_late_v0429'"))return list;
        foreach(var r in SqliteStore.Rows(c,tx,"""
            SELECT l.id,l.contract_id,l.term_end,l.sent_on,l.received_on,l.proof,l.status,l.proposed_by,p.username AS proposer,l.proposed_at_utc,q.username AS resolver,l.resolved_at_utc,l.decision_id
            FROM fm_contract_late_v0429 l JOIN fm_users p ON p.id=l.proposed_by LEFT JOIN fm_users q ON q.id=l.resolved_by
            WHERE l.portfolio_id=@p0 AND l.status IN ('PENDING','CONFIRMED') ORDER BY l.id
            """,pid))
            list.Add(new(L(r["id"]),L(r["contract_id"]),D((string)r["term_end"]!),r["sent_on"] is string so?D(so):null,D((string)r["received_on"]!),(string)r["proof"]!,(string)r["status"]!,
                L(r["proposed_by"]),(string)r["proposer"]!,(string)r["proposed_at_utc"]!,r["resolver"] as string,r["resolved_at_utc"] as string,r["decision_id"] is null or DBNull?null:L(r["decision_id"])));
        return list;
    }
    private static string It(DateOnly d)=>d.ToString("dd.MM.yyyy",Inv);
    /// <summary>v0.4.19 · The shortest note accepted as proof for a notice recorded after its last day.</summary>
    public const int LateNoteMin=5;
    /// <summary>v0.4.29 · The shortest proof accepted for a late notice ("raccomandata n. 98", "conferma scritta del 12.11").</summary>
    public const int LateProofMin=10;
    public static readonly (string Code,string Label)[] Decisions={("RENEW","Rinnovare"),("TERMINATE","Disdire"),("RENEGOTIATE","Rinegoziare")};

    /// <summary>The decision in force for each term of each contract: the last one written; a REOPEN removes it.</summary>
    private static Dictionary<(long,DateOnly),Decided> CurrentDecisions(SqliteConnection c,SqliteTransaction? tx,long pid)
    {
        var map=new Dictionary<(long,DateOnly),Decided>();
        if(!SqliteStore.Exists(c,tx,"SELECT 1 FROM sqlite_master WHERE type='table' AND name='fm_contract_decision_v0410'"))return map;
        foreach(var r in SqliteStore.Rows(c,tx,"""
            SELECT d.id,d.contract_id,d.term_end,d.decision,d.sent_on,d.note,u.username,d.decided_at_utc FROM fm_contract_decision_v0410 d JOIN fm_users u ON u.id=d.decided_by
            WHERE d.portfolio_id=@p0 AND d.id IN (SELECT MAX(id) FROM fm_contract_decision_v0410 WHERE portfolio_id=@p0 GROUP BY contract_id,term_end)
            """,pid))
        {
            if((string)r["decision"]! =="REOPEN")continue;
            var term=D((string)r["term_end"]!);
            map[(L(r["contract_id"]),term)]=new(L(r["contract_id"]),term,(string)r["decision"]!,r["sent_on"] is string so?D(so):null,(string)r["note"]!,(string)r["username"]!,(string)r["decided_at_utc"]!){Id=L(r["id"])};
        }
        return map;
    }
    private sealed record Item(long Id,long BuildingId,string Building,string? ServiceCode,string? ServiceName,string Provider,string ContractRef,DateOnly From,DateOnly? To,string? Type,string? RecurringChf,
        string? BillingPeriod,string Renewal,int? NoticeDays,int? NoticeMonths,int? RenewalMonths,string? Rule,ContractDeadline Base,
        string State,DateOnly? EndsOn,DateOnly? NoticeBy,DateOnly? SendBy,int? DaysLeft,string Sentence,string? Alert,Decided? Decision,string[] Options,DateOnly? RenewedFrom,string? RenewedDecision)
    {
        /// <summary>v0.4.19 · The term just passed for a notice, while a notice sent in time for it can still be recorded late (with a note); else null.</summary>
        public DateOnly? LateEnd{get;init;}
        /// <summary>v0.4.19 · The recorded notice was sent in time for its term but entered after the last day for a notice.</summary>
        public bool LateNotice{get;init;}
        /// <summary>v0.4.29 · The late notice confirmed by a second person that ended this contract.</summary>
        internal Late? Late{get;init;}
        /// <summary>v0.4.29 · A late notice waiting for confirmation, and whether it is stale (its term is no longer the last one passed).</summary>
        internal Late? LatePending{get;init;}
        public bool LateStale{get;init;}
        /// <summary>v0.4.29 · The last day for a notice for the term of the late notice (pending or confirmed).</summary>
        public DateOnly? LateLastDay{get;init;}
    }

    /// <summary>Contracts with their dates, and on top of them what has been decided: a notice that was sent ends the contract instead of renewing it.</summary>
    /// <summary>
    /// v0.4.13 · The one rule for "this contract is running today", shared by the list, the number at the top of the pages
    /// and the invoice window. A tacit renewal keeps a contract running after its first end date; a notice that was sent
    /// ends it on its term; a contract without enough data counts as running unless its written end date has passed.
    /// </summary>
    private static bool IsRunning(Item i,DateOnly today)=>
        i.From<=today&&i.State!="ENDED"&&(i.State!="INSUFFICIENT"||i.To is null||i.To>=today||i.Renewal=="AUTOMATIC");
    /// <summary>The contracts of a building that are running today, for the invoice window.</summary>
    public static List<(long Id,string? ServiceCode,string Provider,string ContractRef)> Running(SqliteConnection c,SqliteTransaction? tx,long pid,long building,DateOnly today)=>
        Load(c,tx,pid,building,null,today).Where(i=>IsRunning(i,today)).OrderBy(i=>i.ServiceCode,StringComparer.Ordinal).ThenBy(i=>i.Id).Select(i=>(i.Id,i.ServiceCode,i.Provider,i.ContractRef)).ToList();
    /// <summary>How many contracts have a notice, decision or end date within 90 days that still asks for something: the same number "Oggi" shows.</summary>
    public static int AlertCount(SqliteConnection c,SqliteTransaction? tx,long pid,DateOnly today)=>Load(c,tx,pid,null,null,today).Count(i=>i.Alert is not null);

    private static List<Item> Load(SqliteConnection c,SqliteTransaction? tx,long pid,long? building,long? contract,DateOnly today)
    {
        bool notice=HasSchema(c,tx);
        var rows=SqliteStore.Rows(c,tx,$"""
            SELECT k.id,k.building_id,b.name AS building,k.service_code,sv.name AS service_name,k.provider,k.contract_ref,k.valid_from,k.valid_to,
                   t.recurring_amount_rappen,t.billing_period,t.renewal_type,t.notice_days,
                   {(notice?"n.contract_type,n.notice_months,n.renewal_months,n.termination_rule":"NULL AS contract_type,NULL AS notice_months,NULL AS renewal_months,NULL AS termination_rule")}
            FROM fm_contracts k
            JOIN fm_resource_scopes s ON s.resource_type='contract' AND s.resource_id=k.id AND s.portfolio_id=@p0
            JOIN buildings b ON b.id=k.building_id
            JOIN portfolio_buildings pb ON pb.portfolio_id=@p0 AND pb.building_id=k.building_id AND pb.valid_from<=@p1 AND (pb.valid_to IS NULL OR pb.valid_to>=@p1)
            LEFT JOIN services sv ON sv.code=k.service_code
            LEFT JOIN fm_contract_terms_v030 t ON t.contract_id=k.id AND t.portfolio_id=@p0
            {(notice?"LEFT JOIN fm_contract_notice_v048 n ON n.contract_id=k.id AND n.portfolio_id=@p0":"")}
            WHERE (@p2 IS NULL OR k.building_id=@p2) AND (@p3 IS NULL OR k.id=@p3) GROUP BY k.id ORDER BY k.id LIMIT 2000
            """,pid,Iso(today),building,contract);
        var decided=CurrentDecisions(c,tx,pid);var lates=LoadLates(c,tx,pid);
        return rows.Select(r=>
        {
            long id=L(r["id"]);var from=D((string)r["valid_from"]!);DateOnly? to=r["valid_to"] is string vt?D(vt):null;
            string renewal=r["renewal_type"] as string??"UNKNOWN";int? months=I(r["renewal_months"]);string? rule=r["termination_rule"] as string;
            var d=ContractDeadline.Compute(from,to,renewal,I(r["notice_months"]),I(r["notice_days"]),months,rule,today);
            string state=d.State,sentence=d.Sentence;DateOnly? ends=d.EndsOn,by=d.NoticeBy,send=d.SendBy;int? left=d.DaysLeft;
            string? alert=ContractDeadline.Stage(d.State,d.DaysLeft);Decided? decision=null;DateOnly? renewedFrom=null;string? renewedDecision=null;
            DateOnly? lateEnd=null;bool lateNotice=false;Late? lateDone=null,latePending=null;bool lateStale=false;DateOnly? lateLast=null;
            // a notice that was sent: the contract ends on that term, whatever the calendar would compute afterwards
            var sent=decided.Values.Where(x=>x.ContractId==id&&x.Code=="TERMINATE"&&x.SentOn is not null).OrderByDescending(x=>x.TermEnd).FirstOrDefault();
            if(sent is not null)
            {
                decision=sent;ends=sent.TermEnd;by=null;send=null;alert=null;
                // v0.4.29: a late notice (received by the last day, recorded after it) is confirmed by a second person: the decision it created is linked to its request
                var lastDay=ContractDeadline.NoticeDay(sent.TermEnd,I(r["notice_months"]),I(r["notice_days"]));
                lateDone=lates.FirstOrDefault(x=>x.ContractId==id&&x.Status=="CONFIRMED"&&x.DecisionId==sent.Id);
                string late="";
                if(lateDone is not null)
                {
                    lateLast=lastDay;lateNotice=true;
                    late=$"; disdetta tardiva: ricevuta dall'altra parte il {It(lateDone.ReceivedOn)}, ultimo giorno utile {It(lastDay)}, proposta da {lateDone.ProposedBy} e confermata da {sent.By} il {It(D(sent.At))}; prova: {lateDone.Proof}";
                }
                else
                {
                    // v0.4.19 (kept for notices recorded before v0.4.29, with a note as the proof)
                    DateOnly? recorded=DateOnly.TryParseExact(sent.At.Length>=10?sent.At[..10]:"","yyyy-MM-dd",Inv,DateTimeStyles.None,out var at)?at:null;
                    lateNotice=sent.SentOn<=lastDay&&recorded>lastDay;
                    if(lateNotice)late=$", registrata il {It(recorded!.Value)} dopo l'ultimo giorno utile ({It(lastDay)}) con la prova nella nota";
                }
                if(sent.TermEnd<today){state="ENDED";left=null;sentence=lateDone is not null?$"Terminato il {It(sent.TermEnd)} per disdetta tardiva (spedita il {It(sent.SentOn!.Value)}{late})."
                    :$"Terminato il {It(sent.TermEnd)} per disdetta (spedita il {It(sent.SentOn!.Value)}{late}"+(lateNotice&&recorded0(sent)>sent.TermEnd?"; quando è stata registrata il contratto era già finito":"")+").";}
                else{state="TERMINATED";left=sent.TermEnd.DayNumber-today.DayNumber;sentence=lateDone is not null?$"Disdetta tardiva confermata (spedita il {It(sent.SentOn!.Value)}{late}): il contratto termina il {It(sent.TermEnd)} e non si rinnova."
                    :$"Disdetta spedita il {It(sent.SentOn!.Value)}{late}: il contratto termina il {It(sent.TermEnd)} e non si rinnova.";}
            }
            else
            {
                if(ends is DateOnly e&&decided.TryGetValue((id,e),out var now)&&state is "TERMINABLE" or "DECIDE" or "ENDS")
                {
                    decision=now;
                    // closed: nothing left to do before the date. Open: renegotiating, or a notice decided but not sent yet.
                    bool open=now.Code=="RENEGOTIATE"||(now.Code=="TERMINATE"&&state=="TERMINABLE");
                    if(!open)alert=null;
                    // v0.4.19: once decided, the sentence says only what still holds (no "send it by" for a notice that was ruled out)
                    if(now.Code=="RENEW")sentence=state=="TERMINABLE"
                        ?$"Rinnovo tacito: deciso di lasciarlo rinnovare, non c'è nulla da spedire. Continua dal {It(e.AddDays(1))}."
                        :$"Deciso di rinnovare: registrare il rinnovo firmato, altrimenti il contratto termina il {It(e)}.";
                    else if(now.Code=="TERMINATE"&&state is "DECIDE" or "ENDS")sentence=$"Termina il {It(e)}, come deciso: non serve disdetta.";
                }
                // the term before the running one, computed by the same function as the terms (v0.4.19; it was approximated by subtracting months)
                if(state=="TERMINABLE"&&d.PreviousEnd is DateOnly previous)
                {
                    if(rule is null or "" or "TERM_END"){renewedFrom=previous.AddDays(1);renewedDecision=decided.TryGetValue((id,previous),out var was)?was.Code:null;}
                    // v0.4.29: a notice received by the last day for the term just before the running one can be recorded even after that
                    // term has passed, but only for that one (never an older term: a contract could be ended years back, v0.4.19). It waits for a second person.
                    lateEnd=previous;
                }
                // a late notice waiting for confirmation: said in the sentence of the contract
                latePending=lates.FirstOrDefault(x=>x.ContractId==id&&x.Status=="PENDING");
                if(latePending is not null)
                {
                    lateStale=lateEnd!=latePending.TermEnd;lateLast=ContractDeadline.NoticeDay(latePending.TermEnd,I(r["notice_months"]),I(r["notice_days"]));
                    sentence+=$" Disdetta tardiva in attesa di conferma: ricevuta dall'altra parte il {It(latePending.ReceivedOn)} per il termine del {It(latePending.TermEnd)}, proposta da {latePending.ProposedBy}; deve confermarla un'altra persona."
                        +(lateStale?" Il termine non è più l'ultimo passato: la richiesta non si può più confermare, solo rifiutare.":"");
                }
            }
            string[] options=state switch{"TERMINABLE" or "DECIDE"=>new[]{"RENEW","TERMINATE","RENEGOTIATE"},"ENDS"=>new[]{"TERMINATE","RENEGOTIATE"},_=>Array.Empty<string>()};
            return new Item(id,L(r["building_id"]),(string?)r["building"]??"",r["service_code"] as string,r["service_name"] as string,(string)r["provider"]!,(string)r["contract_ref"]!,from,to,r["contract_type"] as string,
                r["recurring_amount_rappen"] is null or DBNull?null:(L(r["recurring_amount_rappen"])/100m).ToString("0.00",Inv),r["billing_period"] as string,renewal,I(r["notice_days"]),I(r["notice_months"]),months,rule,d,
                state,ends,by,send,left,from>today?$"Inizia il {It(from)}. "+sentence:sentence,alert,decision,options,renewedFrom,renewedDecision){LateEnd=lateEnd,LateNotice=lateNotice,Late=lateDone,LatePending=latePending,LateStale=lateStale,LateLastDay=lateLast};
        }).ToList();
    }

    /// <summary>Every contract of the portfolio (or of one building) with its computed dates, in three groups. Reads only.</summary>
    public object List(Actor actor,long pid,long? building)
    {
        var today=Today();
        using var c=db.Read();using var tx=c.BeginTransaction(deferred:true);
        AuthService.RequirePortfolio(c,tx,actor,pid);
        if(building is long b)AuthService.RequireBuilding(c,tx,actor,pid,b);
        var loaded=Load(c,tx,pid,building,null,today);
        var lateInv=loaded.Where(i=>i.Late is not null).ToDictionary(i=>i.Id,i=>LateInvoices(c,tx,pid,i.BuildingId,i.Provider,i.Late!.TermEnd));
        var items=loaded.Select(i=>new
        {
            id=i.Id,building_id=i.BuildingId,building=i.Building,service_code=i.ServiceCode,service_name=i.ServiceName,provider=i.Provider,contract_ref=i.ContractRef,valid_from=Iso(i.From),valid_to=Iso(i.To),
            contract_type=i.Type,recurring_chf=i.RecurringChf,billing_period=i.BillingPeriod,renewal_type=i.Renewal,notice_days=i.NoticeDays,notice_months=i.NoticeMonths,
            renewal_months=i.RenewalMonths,termination_rule=i.Rule,
            state=i.State,ends_on=Iso(i.EndsOn),notice_by=Iso(i.NoticeBy),send_by=Iso(i.SendBy),days_left=i.DaysLeft,sentence=i.Sentence,missing=i.Base.Missing,caveat=Caveat(i.Type),
            alert=i.Alert,
            // v0.4.10: what was decided for the running term, what can still be decided, and the last tacit renewal
            decision=i.Decision is null?null:new{code=i.Decision.Code,term_end=Iso(i.Decision.TermEnd),sent_on=Iso(i.Decision.SentOn),note=i.Decision.Note,by=i.Decision.By,at_utc=i.Decision.At,late=i.LateNotice},
            options=i.Options,can_send=i.State=="TERMINABLE",
            renewed=i.RenewedFrom is null?null:new{from=Iso(i.RenewedFrom),decision=i.RenewedDecision},
            // v0.4.19: the one rule "running today" (the invoice window uses it), and what the notice window needs to place a sending date
            running=IsRunning(i,today),earliest_send=i.State=="TERMINABLE"?Iso(i.Base.EarliestSend):null,
            previous_term=i.LateEnd is null||i.LatePending is not null?null:new{ends_on=Iso(i.LateEnd),notice_by=Iso(i.Base.PreviousNoticeBy),earliest_send=Iso(i.Base.PreviousEarliestSend)},
            // v0.4.29: a late notice waiting for a second person, and the one confirmed that ended the contract (with the invoices dated after its term)
            late_pending=i.LatePending is null?null:new{id=i.LatePending.Id,term_end=Iso(i.LatePending.TermEnd),sent_on=Iso(i.LatePending.SentOn),received_on=Iso(i.LatePending.ReceivedOn),last_day=Iso(i.LateLastDay),
                proof=i.LatePending.Proof,proposed_by=i.LatePending.ProposedBy,proposed_at_utc=i.LatePending.ProposedAt,proposed_by_you=i.LatePending.ProposedById==actor.Id,
                stale=i.LateStale,can_confirm=actor.Role!="ANALYST"&&i.LatePending.ProposedById!=actor.Id&&!i.LateStale,can_reject=actor.Role!="ANALYST"},
            late=i.Late is null?null:new{id=i.Late.Id,term_end=Iso(i.Late.TermEnd),sent_on=Iso(i.Late.SentOn),received_on=Iso(i.Late.ReceivedOn),last_day=Iso(i.LateLastDay),proof=i.Late.Proof,
                proposed_by=i.Late.ProposedBy,proposed_at_utc=i.Late.ProposedAt,confirmed_by=i.Late.ResolvedBy,confirmed_at_utc=i.Late.ResolvedAt},
            late_invoices=lateInv.TryGetValue(i.Id,out var li)?li.Json:null,late_invoices_count=lateInv.TryGetValue(i.Id,out var li2)?li2.Count:0,
        }).ToList();
        return new
        {
            portfolio_id=pid,building_id=building,as_of=Iso(today),mail_margin_days=ContractDeadline.MailMarginDays,can_edit=actor.Role!="ANALYST",
            types=Types.Select(t=>new{code=t.Code,label=t.Label}),rules=Rules.Select(t=>new{code=t.Code,label=t.Label}),decisions=Decisions.Select(t=>new{code=t.Code,label=t.Label}),
            // with a date, the nearest first; then the ones that only end; apart: the ones that cannot be computed, and the expired ones
            dated=items.Where(i=>i.state is "TERMINABLE" or "DECIDE" or "ENDS" or "TERMINATED").OrderBy(i=>i.send_by??i.ends_on).ThenBy(i=>i.id).ToList(),
            insufficient=items.Where(i=>i.state=="INSUFFICIENT").ToList(),
            ended=items.Where(i=>i.state=="ENDED").OrderByDescending(i=>i.ends_on).ToList(),
            total=items.Count,
            // v0.4.9: what "Oggi" shows. Contracts without enough data are counted apart: they can never raise a reminder.
            alerts=new
            {
                days=ContractDeadline.AlertDays,
                within_7=items.Count(i=>i.alert=="D7"),within_30=items.Count(i=>i.alert=="D30"),within_90=items.Count(i=>i.alert=="D90"),
                total=items.Count(i=>i.alert is not null),insufficient=items.Count(i=>i.state=="INSUFFICIENT"),
                // v0.4.10: a date within 90 days that needs nothing more because it was decided. Counted, so that it does not just vanish.
                decided=items.Count(i=>i.alert is null&&i.decision is not null&&i.days_left is >=0 and <=90),
                // v0.4.29: late notices waiting for a second person, and confirmed ones with invoices dated after their term
                late_pending=items.Count(i=>i.late_pending is not null),late_invoices=items.Count(i=>i.late_invoices_count>0),
            },
            notice="Le date sono calcolate dai dati inseriti dal contratto: sono un aiuto operativo, non un parere legale. Fa stato il contratto.",
        };
    }

    /// <summary>
    /// Records what was decided for the running term. Nothing is overwritten: every decision is a new row and the last one counts.
    /// A notice with its sending date ends the contract on that term; without the date the reminder stays until it is sent.
    /// </summary>
    public object Decide(Actor actor,ContractDecision r)
    {
        string code=(r.Decision??"").Trim().ToUpperInvariant(),note=(r.Note??"").Trim();
        if(code is not("RENEW" or "TERMINATE" or "RENEGOTIATE" or "REOPEN"))throw new ArgumentException("Decisione: rinnovare, disdire, rinegoziare oppure annullare la decisione");
        if(note.Length>300)throw new ArgumentException("Nota: al massimo 300 caratteri");
        if(!DateOnly.TryParseExact(r.TermEnd??"","yyyy-MM-dd",Inv,System.Globalization.DateTimeStyles.None,out var term))throw new ArgumentException("Termine del contratto non valido");
        DateOnly? sent=null;
        if(!string.IsNullOrWhiteSpace(r.SentOn))
        {
            if(!DateOnly.TryParseExact(r.SentOn.Trim(),"yyyy-MM-dd",Inv,System.Globalization.DateTimeStyles.None,out var so))throw new ArgumentException("Data di spedizione non valida");
            sent=so;
        }
        DateOnly? received=null;string proof=(r.Proof??"").Trim();
        if(!string.IsNullOrWhiteSpace(r.ReceivedOn))
        {
            if(!DateOnly.TryParseExact(r.ReceivedOn.Trim(),"yyyy-MM-dd",Inv,System.Globalization.DateTimeStyles.None,out var ro))throw new ArgumentException("Data di ricezione non valida");
            received=ro;
        }
        if(proof.Length>300)throw new ArgumentException("Prova: al massimo 300 caratteri");
        var today=Today();
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var building=SqliteStore.Scalar(c,tx,"""
                SELECT k.building_id FROM fm_contracts k JOIN fm_resource_scopes s ON s.resource_type='contract' AND s.resource_id=k.id AND s.portfolio_id=@p1 WHERE k.id=@p0
                """,r.ContractId,r.PortfolioId)??throw new UnauthorizedAccessException("Contratto non accessibile in questo portafoglio");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,L(building),true);
            var k=Load(c,tx,r.PortfolioId,null,r.ContractId,today).SingleOrDefault()??throw new UnauthorizedAccessException("Contratto non accessibile in questo portafoglio");
            string nowUtc=(clock is null?DateTime.UtcNow:clock()).ToString("yyyy-MM-ddTHH:mm:ssZ",Inv);
            if(code=="REOPEN"&&k.LatePending is Late pend&&pend.TermEnd==term&&(k.Decision is null||k.Decision.TermEnd!=term))
            {
                // v0.4.29: a late notice still waiting for confirmation is taken back like any decision (the request stays in the history)
                using(var cmd=c.CreateCommand()){cmd.Transaction=tx;cmd.CommandText=DecisionSchema+LateSchema;cmd.ExecuteNonQuery();}
                SqliteStore.Execute(c,tx,"UPDATE fm_contract_late_v0429 SET status='CANCELLED',resolved_by=@p1,resolved_at_utc=@p2,resolve_note=@p3 WHERE id=@p0 AND status='PENDING'",pend.Id,actor.Id,nowUtc,note);
                AuthService.Log(c,tx,actor.Id,"NET_CONTRACT_LATE_CANCEL","OK");
                return new{contract_id=r.ContractId,term_end=Iso(term),decision="REOPEN",late_request_id=pend.Id,late_status="CANCELLED"};
            }
            if(code=="REOPEN")
            {
                if(k.Decision is null||k.Decision.TermEnd!=term)throw new InvalidOperationException("Per questo termine non c'è una decisione da annullare.");
            }
            else
            {
                if(k.State=="TERMINATED")throw new InvalidOperationException("Per questo contratto è già registrata una disdetta spedita: annullarla prima di decidere altro.");
                if(k.Options.Length==0)throw new InvalidOperationException(k.State=="ENDED"?"Il contratto è terminato: non c'è più nulla da decidere.":"Per questo contratto non c'è un termine su cui decidere: completare prima i dati.");
                if(k.LateEnd is DateOnly lateEnd&&term==lateEnd&&code=="TERMINATE")
                {
                    // v0.4.29: a notice received by the last day for the term just passed (the last one, never an older one), recorded afterwards.
                    // What counts is the day the other party RECEIVED it. It is not effective yet: it waits for a second person (four eyes).
                    var lastDay=k.Base.PreviousNoticeBy!.Value;var oldest=k.Base.PreviousEarliestSend??k.From;
                    if(k.LatePending is not null)throw new InvalidOperationException("Per questo contratto c'è già una disdetta tardiva in attesa di conferma: confermarla, rifiutarla o annullarla prima di registrarne un'altra.");
                    if(received is not DateOnly rc)throw new InvalidOperationException($"Per il termine del {It(lateEnd)} l'ultimo giorno utile ({It(lastDay)}) è passato: una disdetta arrivata in tempo si registra con la data in cui l'altra parte l'ha ricevuta (è quella che conta) e la prova (per esempio il numero della raccomandata).");
                    if(rc>today)throw new ArgumentException("La data di ricezione non può essere futura.");
                    if(rc<k.From)throw new ArgumentException("La data di ricezione non può precedere l'inizio del contratto.");
                    if(rc>lastDay)throw new ArgumentException($"La disdetta è arrivata tardi: ricevuta il {It(rc)}, dopo l'ultimo giorno utile ({It(lastDay)}) per il termine del {It(lateEnd)}. Conta la data in cui l'altra parte l'ha ricevuta, non quella di spedizione: non vale per quel termine. Vale per il termine del {It(k.EndsOn!.Value)}.");
                    if(sent is DateOnly ls)
                    {
                        if(ls>today)throw new ArgumentException("La data di spedizione non può essere futura.");
                        if(ls<k.From)throw new ArgumentException("La data di spedizione non può precedere l'inizio del contratto.");
                        if(ls>rc)throw new ArgumentException($"Spedita il {It(ls)} e ricevuta il {It(rc)}: la disdetta non può arrivare prima di essere spedita.");
                    }
                    if(rc<oldest)throw new ArgumentException($"Data di ricezione troppo vecchia per il termine del {It(lateEnd)}: al più presto il {It(oldest)}.");
                    if(proof.Length<LateProofMin)throw new ArgumentException($"La disdetta è registrata dopo l'ultimo giorno utile: scrivere la prova (per esempio «raccomandata n. …» o «conferma scritta del …»), almeno {LateProofMin} caratteri.");
                    using(var cmd=c.CreateCommand()){cmd.Transaction=tx;cmd.CommandText=DecisionSchema+LateSchema;cmd.ExecuteNonQuery();}
                    SqliteStore.Execute(c,tx,"INSERT INTO fm_contract_late_v0429(contract_id,portfolio_id,term_end,sent_on,received_on,proof,status,proposed_by,proposed_at_utc) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,'PENDING',@p6,@p7)",
                        r.ContractId,r.PortfolioId,Iso(term),Iso(sent),Iso(rc),proof,actor.Id,nowUtc);
                    long reqId=L(SqliteStore.Scalar(c,tx,"SELECT last_insert_rowid()"));
                    AuthService.Log(c,tx,actor.Id,"NET_CONTRACT_LATE_PROPOSE","OK");
                    return new{contract_id=r.ContractId,term_end=Iso(term),decision="TERMINATE",late_request_id=reqId,late_status="PENDING",received_on=Iso(rc),sent_on=Iso(sent),
                        sentence=$"Disdetta tardiva in attesa di conferma per il termine del {It(term)}: deve confermarla un'altra persona."};
                }
                else{
                if(k.EndsOn!=term)throw new InvalidOperationException(term==k.LateEnd&&code!="TERMINATE"
                    ?$"Per il termine del {It(term)} l'ultimo giorno utile è passato: si può solo registrare una disdetta tardiva (ricevuta in tempo, con la prova). Il termine in corso è il {It(k.EndsOn!.Value)}."
                    :term<today&&k.EndsOn is DateOnly now2&&term<now2
                    ?$"Il termine del {It(term)} è già passato e il contratto è continuato: per quel termine non si può più registrare nulla. Il termine su cui decidere è ora il {It(now2)}."
                    :$"Il termine del contratto è ora il {It(k.EndsOn!.Value)}: ricaricare la pagina e decidere di nuovo.");
                if(!k.Options.Contains(code))throw new ArgumentException("Un contratto a termine non rinnovabile non si può rinnovare: lasciarlo terminare oppure rinegoziare.");
                if(sent is DateOnly s)
                {
                    if(code!="TERMINATE"||k.State!="TERMINABLE")throw new ArgumentException("La data di spedizione vale solo per la disdetta di un contratto a rinnovo tacito.");
                    if(s>today)throw new ArgumentException("La data di spedizione non può essere futura.");
                    if(s<k.From)throw new ArgumentException("La data di spedizione non può precedere l'inizio del contratto.");
                    // v0.4.17: a notice sent on a given day counts for the first term whose last day for a notice has not passed yet.
                    // So a notice for this term was sent after the last day of the term before it; anything older is a typing
                    // mistake (a notice of 2020 was accepted for the term of 2026). During the first term there is no term before: the start counts.
                    // v0.4.19: for every termination rule (it was checked only for "end of the period"), and with the exact last day of the
                    // term before, computed by the same function as the terms (it was approximated by subtracting the renewal months).
                    var oldest=k.Base.EarliestSend is DateOnly es&&es>k.From?es:k.From;
                    if(s<oldest&&k.LateEnd is DateOnly pe0&&s<(k.Base.PreviousEarliestSend??k.From))
                        throw new ArgumentException($"Data di spedizione troppo vecchia: al più presto il {It(k.Base.PreviousEarliestSend??k.From)} per il termine del {It(pe0)} (disdetta tardiva, con ricezione e prova), oppure dal {It(oldest)} per il termine del {It(term)}.");
                    if(s<oldest)throw new ArgumentException($"Data di spedizione troppo vecchia per il termine del {It(term)}: al più presto il {It(oldest)}."
                        +(k.LateEnd is DateOnly pe&&s<=k.Base.PreviousNoticeBy&&s>=(k.Base.PreviousEarliestSend??k.From)
                            ?$" Se è arrivata in tempo per il termine del {It(pe)}, registrarla come disdetta tardiva per quel termine (data di ricezione e prova; la conferma spetta a un'altra persona).":""));
                }
                }
            }
            using(var cmd=c.CreateCommand()){cmd.Transaction=tx;cmd.CommandText=DecisionSchema;cmd.ExecuteNonQuery();}
            // v0.4.19: the recording time follows the service clock (a notice recorded late is recognised by it; tests fix the clock)
            string now=nowUtc;
            SqliteStore.Execute(c,tx,"INSERT INTO fm_contract_decision_v0410(contract_id,portfolio_id,term_end,decision,sent_on,note,decided_by,decided_at_utc) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",
                r.ContractId,r.PortfolioId,Iso(term),code,code=="TERMINATE"?Iso(sent):null,note,actor.Id,now);
            AuthService.Log(c,tx,actor.Id,"NET_CONTRACT_DECISION","OK");
            return new{contract_id=r.ContractId,term_end=Iso(term),decision=code,sent_on=code=="TERMINATE"?Iso(sent):null};
        });
    }

    /// <summary>
    /// v0.4.29 · The invoices of the contract's provider booked on the contract's building with a date after the term it ended on: «da contestare o stornare».
    /// Invoices carry no contract number, so they are matched by supplier (same canonical spelling as the duplicate check) and building. Credit notes and rejected documents are not listed.
    /// </summary>
    private static (int count,string total_chf,object[] items) LateInvoicesRaw(SqliteConnection c,SqliteTransaction? tx,long pid,long building,string provider,DateOnly termEnd)
    {
        string key=CanonicalInvoice.Canonical(provider);long total=0;int count=0;var items=new List<object>();
        foreach(var r in SqliteStore.Rows(c,tx,"""
            SELECT d.id,d.supplier,d.document_ref,d.document_date,d.gross_rappen,d.verification_status
            FROM fm_documents d JOIN fm_resource_scopes s ON s.resource_type='document' AND s.resource_id=d.id AND s.portfolio_id=@p0
            WHERE d.document_type='INVOICE' AND d.verification_status<>'REJECTED' AND d.document_date>@p1
              AND EXISTS(SELECT 1 FROM fm_document_lines l JOIN fm_cost_allocations a ON a.line_id=l.id WHERE l.document_id=d.id AND a.building_id=@p2)
            ORDER BY d.document_date,d.id LIMIT 2000
            """,pid,Iso(termEnd),building))
        {
            if(CanonicalInvoice.Canonical((string)r["supplier"]!)!=key)continue;
            count++;total+=L(r["gross_rappen"]);
            if(items.Count<20)items.Add(new{id=L(r["id"]),document_ref=(string)r["document_ref"]!,document_date=(string)r["document_date"]!,supplier=(string)r["supplier"]!,
                gross_chf=(L(r["gross_rappen"])/100m).ToString("0.00",Inv),status=(string)r["verification_status"]!});
        }
        return (count,(total/100m).ToString("0.00",Inv),items.ToArray());
    }
    private static (int Count,object Json) LateInvoices(SqliteConnection c,SqliteTransaction? tx,long pid,long building,string provider,DateOnly termEnd)
    {
        var x=LateInvoicesRaw(c,tx,pid,building,provider,termEnd);
        return (x.count,new{count=x.count,total_chf=x.total_chf,after=Iso(termEnd),items=x.items,truncated=x.count>x.items.Length,
            sentence=x.count==0?$"Nessuna fattura di {provider} dopo il {It(termEnd)}."
                :(x.count==1?$"1 fattura di {provider} con data dopo il {It(termEnd)}":$"{x.count} fatture di {provider} con data dopo il {It(termEnd)}")+$" (CHF {x.total_chf}): da contestare o stornare."});
    }

    /// <summary>
    /// v0.4.29 · The second person on a late notice. CONFIRM writes the TERMINATE decision (the contract then ends on the term of the notice);
    /// REJECT closes the request. The proposer cannot confirm (same rule as invoices: «Quattro occhi»); anyone with write rights may reject.
    /// </summary>
    public object ResolveLate(Actor actor,ContractLateResolve r)
    {
        string action=(r.Action??"").Trim().ToUpperInvariant(),note=(r.Note??"").Trim();
        if(action is not("CONFIRM" or "REJECT"))throw new ArgumentException("Azione: confermare oppure rifiutare");
        if(note.Length>300)throw new ArgumentException("Nota: al massimo 300 caratteri");
        if(action=="REJECT"&&note.Length<LateNoteMin)throw new ArgumentException($"Per rifiutare scrivere il motivo, almeno {LateNoteMin} caratteri.");
        var today=Today();
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var building=SqliteStore.Scalar(c,tx,"""
                SELECT k.building_id FROM fm_contracts k JOIN fm_resource_scopes s ON s.resource_type='contract' AND s.resource_id=k.id AND s.portfolio_id=@p1 WHERE k.id=@p0
                """,r.ContractId,r.PortfolioId)??throw new UnauthorizedAccessException("Contratto non accessibile in questo portafoglio");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,L(building),true);
            var k=Load(c,tx,r.PortfolioId,null,r.ContractId,today).SingleOrDefault()??throw new UnauthorizedAccessException("Contratto non accessibile in questo portafoglio");
            var req=k.LatePending;
            if(req is null||req.Id!=r.RequestId)throw new InvalidOperationException("Questa disdetta tardiva non è più in attesa di conferma (già confermata, rifiutata o annullata): ricaricare la pagina.");
            string now=(clock is null?DateTime.UtcNow:clock()).ToString("yyyy-MM-ddTHH:mm:ssZ",Inv);
            if(action=="REJECT")
            {
                SqliteStore.Execute(c,tx,"UPDATE fm_contract_late_v0429 SET status='REJECTED',resolved_by=@p1,resolved_at_utc=@p2,resolve_note=@p3 WHERE id=@p0 AND status='PENDING'",req.Id,actor.Id,now,note);
                AuthService.Log(c,tx,actor.Id,"NET_CONTRACT_LATE_REJECT","OK");
                return new{contract_id=r.ContractId,late_request_id=req.Id,late_status="REJECTED"};
            }
            // four eyes: the same wording and exception as the invoice check
            if(req.ProposedById==actor.Id)throw new UnauthorizedAccessException("Quattro occhi: la disdetta tardiva deve essere confermata da un'altra persona, non da chi l'ha proposta");
            if(k.State!="TERMINABLE"||k.LateEnd!=req.TermEnd||k.LateStale)
                throw new InvalidOperationException($"Il termine del {It(req.TermEnd)} non è più l'ultimo termine passato per questo contratto: non si può più confermare. Rifiutare la richiesta.");
            var lastDay=k.Base.PreviousNoticeBy!.Value;
            if(req.ReceivedOn>lastDay)throw new InvalidOperationException($"Con i dati attuali del contratto l'ultimo giorno utile per il termine del {It(req.TermEnd)} era il {It(lastDay)}: la disdetta, ricevuta il {It(req.ReceivedOn)}, è arrivata tardi. Rifiutare la richiesta.");
            using(var cmd=c.CreateCommand()){cmd.Transaction=tx;cmd.CommandText=DecisionSchema;cmd.ExecuteNonQuery();}
            SqliteStore.Execute(c,tx,"INSERT INTO fm_contract_decision_v0410(contract_id,portfolio_id,term_end,decision,sent_on,note,decided_by,decided_at_utc) VALUES(@p0,@p1,@p2,'TERMINATE',@p3,@p4,@p5,@p6)",
                r.ContractId,r.PortfolioId,Iso(req.TermEnd),Iso(req.SentOn??req.ReceivedOn),req.Proof,actor.Id,now);
            long decisionId=L(SqliteStore.Scalar(c,tx,"SELECT last_insert_rowid()"));
            SqliteStore.Execute(c,tx,"UPDATE fm_contract_late_v0429 SET status='CONFIRMED',resolved_by=@p1,resolved_at_utc=@p2,resolve_note=@p3,decision_id=@p4 WHERE id=@p0 AND status='PENDING'",req.Id,actor.Id,now,note,decisionId);
            AuthService.Log(c,tx,actor.Id,"NET_CONTRACT_LATE_CONFIRM","OK");
            var inv=LateInvoicesRaw(c,tx,r.PortfolioId,L(building),k.Provider,req.TermEnd);
            return new{contract_id=r.ContractId,late_request_id=req.Id,late_status="CONFIRMED",term_end=Iso(req.TermEnd),invoices_after_term=inv.count};
        });
    }

    /// <summary>Stores the type of contract and the three data the notice date needs. Each change is kept in the history.</summary>
    public object SetNotice(Actor actor,ContractNotice r)
    {
        string type=(r.ContractType??"").Trim().ToUpperInvariant(),rule=(r.TerminationRule??"").Trim().ToUpperInvariant();
        if(Types.All(t=>t.Code!=type))throw new ArgumentException("Tipo di contratto: servizio, utenza, locazione, assicurazione o altro");
        if(Rules.All(t=>t.Code!=rule))throw new ArgumentException("Scadenza della disdetta non valida");
        if(r.NoticeMonths is <0 or >120)throw new ArgumentException("Preavviso: da 0 a 120 mesi");
        if(r.RenewalMonths is <1 or >600)throw new ArgumentException("Durata del rinnovo: da 1 a 600 mesi");
        if(string.IsNullOrWhiteSpace(r.EvidenceRef)||r.EvidenceRef.Length>300)throw new ArgumentException("Riferimento al contratto obbligatorio (al massimo 300 caratteri)");
        return db.Transaction<object>((c,tx)=>
        {
            AuthService.RequirePortfolio(c,tx,actor,r.PortfolioId,true);
            var building=SqliteStore.Scalar(c,tx,"""
                SELECT k.building_id FROM fm_contracts k JOIN fm_resource_scopes s ON s.resource_type='contract' AND s.resource_id=k.id AND s.portfolio_id=@p1 WHERE k.id=@p0
                """,r.ContractId,r.PortfolioId)??throw new UnauthorizedAccessException("Contratto non accessibile in questo portafoglio");
            AuthService.RequireBuilding(c,tx,actor,r.PortfolioId,L(building),true);
            using(var cmd=c.CreateCommand()){cmd.Transaction=tx;cmd.CommandText=Schema;cmd.ExecuteNonQuery();}
            string now=DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ",Inv);
            SqliteStore.Execute(c,tx,"""
                INSERT INTO fm_contract_notice_v048(contract_id,portfolio_id,contract_type,notice_months,renewal_months,termination_rule,evidence_ref,updated_by,updated_at_utc)
                VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)
                ON CONFLICT(contract_id) DO UPDATE SET contract_type=excluded.contract_type,notice_months=excluded.notice_months,renewal_months=excluded.renewal_months,
                  termination_rule=excluded.termination_rule,evidence_ref=excluded.evidence_ref,updated_by=excluded.updated_by,updated_at_utc=excluded.updated_at_utc
                WHERE fm_contract_notice_v048.portfolio_id=excluded.portfolio_id
                """,r.ContractId,r.PortfolioId,type,r.NoticeMonths,r.RenewalMonths,rule,r.EvidenceRef.Trim(),actor.Id,now);
            SqliteStore.Execute(c,tx,"INSERT INTO fm_contract_notice_events_v048(contract_id,portfolio_id,snapshot_json,actor_id,at_utc) VALUES(@p0,@p1,@p2,@p3,@p4)",
                r.ContractId,r.PortfolioId,JsonSerializer.Serialize(new{contract_type=type,notice_months=r.NoticeMonths,renewal_months=r.RenewalMonths,termination_rule=rule,evidence_ref=r.EvidenceRef.Trim()}),actor.Id,now);
            AuthService.Log(c,tx,actor.Id,"NET_CONTRACT_NOTICE","OK");
            return new{contract_id=r.ContractId,contract_type=type};
        });
    }
}
